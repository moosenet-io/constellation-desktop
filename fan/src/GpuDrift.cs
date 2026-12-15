// GpuDrift: measure how fast the WATERFORCE zones can be driven from software without jamming.
// zonemap            : zone 1 red, 2 green, 3 blue, 4 yellow (static) for the camera
// drift <hz> <secs>  : static mode once, then a hue drift on all 4 zones (zones offset in phase), colour packets only
// health check every 2 s (handshake read); logs write timing, failures and recoveries to gpudrift.log
using System; using System.Runtime.InteropServices; using System.IO; using System.Diagnostics; using System.Threading;
static class Nv {
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr QI(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitD();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EnumD([Out] IntPtr[] h, out int n);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int PciD(IntPtr h, out uint dev, out uint sub, out uint rev, out uint ext);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int I2CD(IntPtr h, ref I2CInfo info, ref uint unknown);
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    public struct I2CInfo {
        [FieldOffset(0)] public uint version; [FieldOffset(4)] public uint displayMask; [FieldOffset(8)] public byte isDDC; [FieldOffset(9)] public byte devAddr;
        [FieldOffset(16)] public IntPtr regAddr; [FieldOffset(24)] public uint regAddrSize; [FieldOffset(32)] public IntPtr data; [FieldOffset(40)] public uint size;
        [FieldOffset(44)] public uint speed; [FieldOffset(48)] public uint speedKhz; [FieldOffset(52)] public byte portId; [FieldOffset(56)] public uint portIdSet;
    }
    static T F<T>(uint id) where T : class { IntPtr p = QI(id); if (p == IntPtr.Zero) throw new Exception("nvapi function 0x" + id.ToString("X8") + " missing"); return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T; }
    static I2CD wr, rd; public static IntPtr Gpu;
    public static void Init(out uint dev, out uint sub) {
        if (F<InitD>(0x0150E828)() != 0) throw new Exception("NvAPI_Initialize failed");
        IntPtr[] hs = new IntPtr[64]; int n; if (F<EnumD>(0xE5AC921F)(hs, out n) != 0 || n < 1) throw new Exception("no NVIDIA GPU");
        Gpu = hs[0]; uint rev, ext; F<PciD>(0x2DDFB66E)(Gpu, out dev, out sub, out rev, out ext);
        wr = F<I2CD>(0x283AC65A); rd = F<I2CD>(0x4D7B0709);
    }
    static int Xfer(bool write, byte addr, byte[] buf) {
        GCHandle g = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try {
            I2CInfo i = new I2CInfo(); i.version = 64u | (3u << 16); i.devAddr = (byte)(addr << 1); i.data = g.AddrOfPinnedObject(); i.size = (uint)buf.Length;
            i.speed = 0xFFFF; i.speedKhz = 0; i.portId = 1; i.portIdSet = 1; uint u = 0;
            return write ? wr(Gpu, ref i, ref u) : rd(Gpu, ref i, ref u);
        } finally { g.Free(); }
    }
    public static int Write8(byte addr, params byte[] d) { byte[] b = new byte[8]; Array.Copy(d, b, Math.Min(8, d.Length)); return Xfer(true, addr, b); }
    public static int Read(byte addr, byte[] buf) { return Xfer(false, addr, buf); }
}


static class GpuDrift {
    const byte A = 0x64; static StreamWriter log;
    static void L(string m) { string s = DateTime.Now.ToString("HH:mm:ss.fff") + " " + m; log.WriteLine(s); log.Flush(); Console.WriteLine(s); }
    static bool Health() { byte[] r = new byte[4]; int w = Nv.Write8(A, 0xAB); Thread.Sleep(5); int rr = Nv.Read(A, r); return w == 0 && rr == 0 && r[0] == 0xAB; }
    static void Hsv(double h, double s, double v, out byte r, out byte g, out byte b) {
        h = ((h % 1) + 1) % 1 * 6; int i = (int)h; double f = h - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f)); double R, G, B;
        switch (i) { case 0: R = v; G = t; B = p; break; case 1: R = q; G = v; B = p; break; case 2: R = p; G = v; B = t; break; case 3: R = p; G = q; B = v; break; case 4: R = t; G = p; B = v; break; default: R = v; G = p; B = q; break; }
        r = (byte)(R * 255); g = (byte)(G * 255); b = (byte)(B * 255);
    }
    static int Main(string[] a) {
        log = new StreamWriter(@"B:\MooseNet\gigabyte-re\gpudrift.log", true);
        uint dev, sub; Nv.Init(out dev, out sub); if (sub != 0x40381458) { L("wrong card " + sub.ToString("X8")); return 2; }
        if (!Health()) { L("handshake failed at start"); return 3; }
        string m = a.Length > 0 ? a[0] : "zonemap";
        if (m == "zonemap") {
            byte[][] c = { new byte[] { 255, 0, 0 }, new byte[] { 0, 255, 0 }, new byte[] { 0, 0, 255 }, new byte[] { 255, 200, 0 } };
            for (byte z = 1; z <= 4; z++) { Nv.Write8(A, 0x88, 0x01, 0x06, 0x63, 0x08, z, 0, 0); Thread.Sleep(10); Nv.Write8(A, 0x40, c[z - 1][0], c[z - 1][1], c[z - 1][2], z); Thread.Sleep(10); }
            L("zonemap set: z1 red, z2 green, z3 blue, z4 yellow"); return 0;
        }
        if (m == "one") { byte zz = byte.Parse(a[1]); for (byte z = 1; z <= 4; z++) { Nv.Write8(A, 0x88, 0x01, 0x06, (byte)(z == zz ? 0x63 : 0), 0x08, z, 0, 0); Thread.Sleep(10); Nv.Write8(A, 0x40, 255, 255, 255, z); Thread.Sleep(10); } L("only zone " + zz + " lit"); return 0; }
        if (m == "drift") {
            double hz = double.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture); int secs = int.Parse(a[2]); int gap = a.Length > 3 ? int.Parse(a[3]) : 10;
            for (byte z = 1; z <= 4; z++) { Nv.Write8(A, 0x88, 0x01, 0x06, 0x63, 0x08, z, 0, 0); Thread.Sleep(gap); }
            Stopwatch sw = Stopwatch.StartNew(); long frames = 0, fails = 0, unhealthy = 0; double maxMs = 0, sumMs = 0; DateTime nextHealth = DateTime.Now.AddSeconds(2);
            L("drift start hz=" + hz + " secs=" + secs + " gap=" + gap + "ms");
            while (sw.Elapsed.TotalSeconds < secs) {
                double t = sw.Elapsed.TotalSeconds; Stopwatch f = Stopwatch.StartNew();
                for (byte z = 1; z <= 4; z++) { byte r, g, b; Hsv(t / 20.0 + (z - 1) * 0.08, 1, 1, out r, out g, out b); int rc = Nv.Write8(A, 0x40, r, g, b, z); if (rc != 0) fails++; Thread.Sleep(gap); }
                double ms = f.Elapsed.TotalMilliseconds; sumMs += ms; if (ms > maxMs) maxMs = ms; frames++;
                if (DateTime.Now > nextHealth) { nextHealth = DateTime.Now.AddSeconds(2); if (!Health()) { unhealthy++; L("HEALTH FAIL at " + t.ToString("0.0") + "s"); } }
                int wait = (int)(1000.0 / hz - f.Elapsed.TotalMilliseconds); if (wait > 0) Thread.Sleep(wait);
            }
            L(string.Format("drift done hz={0} frames={1} actual={2:0.00}/s avgFrame={3:0.0}ms maxFrame={4:0.0}ms writeFails={5} healthFails={6}", hz, frames, frames / sw.Elapsed.TotalSeconds, sumMs / Math.Max(1, frames), maxMs, fails, unhealthy));
            return 0;
        }
        return 1;
    }
}
