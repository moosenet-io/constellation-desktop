// GPU RGB device for MooseNet Light: Gigabyte Gen2 protocol over NVAPI I2C (see GpuRgb.cs probe tool).
// Opens only for subsystem 1458:4038 after a recognised handshake; every write is exactly 8 bytes.
using System;
using System.Runtime.InteropServices;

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


class GpuDev {
    const byte Addr = 0x64; public bool Ok; bool supported, dbg; int fails; DateTime retryAt = DateTime.MinValue; string last = ""; DateTime lastWrite = DateTime.MinValue;
    public bool Open() {
        try {
            uint dev, sub; Nv.Init(out dev, out sub);
            if (sub != 0x40381458) { Log.W("gpu: subsystem " + sub.ToString("X8") + " is not 1458:4038, GPU lighting off"); return false; }
            Nv.Write8(Addr, 0xAB); byte[] r = new byte[4]; Nv.Read(Addr, r);
            Ok = r[0] == 0xAB && (r[1] == 0x10 || r[1] == 0x11 || r[1] == 0x12 || r[1] == 0x14);
            if (Ok) supported = true; Log.W("gpu: handshake " + r[0].ToString("X2") + " " + r[1].ToString("X2") + (Ok ? " ok" : " not recognised, GPU lighting off")); return Ok;
        } catch (Exception e) { Log.W("gpu open: " + e.Message); return false; }
    }
    // Card facts (from Gigabyte's own GvLedLib, RTX 30 WATERFORCE path): the light bar is zone 2 (mode packet byte 5 = 0x02),
    // one colour via 0x40 (zone-2 bank 0xB4-0xB7 holds the 8-colour list used sequentially by colour-shift style modes).
    // Hardware modes: 0x01 static, 0x02 breathing, 0x05 gradient (colour -> white wave along the bar), 0x07 wave, 0x06 colour shift.
    string lastMode = ""; byte curMode = 0;
    static byte SpeedByte(double s) { return (byte)Math.Max(0, Math.Min(5, Math.Round(s * 6))); }   // scene speed 0..1 -> 0 (slowest) .. 5
    public void Apply(Rgb c, double minIntervalS) { Apply(c, 0x01, 0, 1.0, minIntervalS); }
    void Fail(string why) { Ok = false; fails++; double wait = Math.Min(300, 15 * Math.Pow(2, Math.Min(5, fails - 1))); retryAt = DateTime.Now.AddSeconds(wait); Log.W("gpu: " + why + "; retry in " + wait + " s"); }
    public void Apply(Rgb c, byte mode, double speed, double bright, double minIntervalS) {
        if (!dbg) { dbg = true; Log.W("gpu: first apply mode " + mode + " rgb " + c.R + "," + c.G + "," + c.B + " ok=" + Ok); }
        if (!Ok) { if (!supported || DateTime.Now < retryAt) return; if (Open()) { lastMode = ""; last = ""; fails = 0; Log.W("gpu: reopened"); } else { Fail("reopen failed"); return; } }
        try {
            if (c.R == 0 && c.G == 0 && c.B == 0) {   // off: this card keeps glowing on a black colour, so drop the bar's brightness to 0 instead
                if (lastMode == "off") return;
                int ro = Nv.Write8(Addr, 0x88, 0x01, 0x06, 0x00, 0x08, 0x02); if (ro != 0) { Fail("off rc " + ro); return; }
                Nv.Write8(Addr, 0x40, 0, 0, 0, 0x01); lastMode = "off"; last = ""; Log.W("gpu: off (brightness 0)"); return;
            }
            byte sp = SpeedByte(speed), br = (byte)Math.Max(8, Math.Min(0x63, Math.Round(0x63 * bright)));
            string mk = mode + "/" + sp + "/" + (mode == 0x01 ? "" : br.ToString());
            if (mk != lastMode) {
                byte flag = (byte)(mode == 0x02 ? 0x00 : 0x08);
                int rm = mode == 0x01 ? Nv.Write8(Addr, 0x88, 0x01, 0x06, 0x63, 0x08, 0x02) : Nv.Write8(Addr, 0x88, mode, sp, br, flag, 0x02);
                if (rm != 0) { Fail("mode rc " + rm); return; }
                lastMode = mk; curMode = mode; last = ""; Log.W("gpu: hardware mode " + mode.ToString("X2") + " speed " + sp);
            }
            string k = c.ToString(); if (k == last) return;
            if ((DateTime.Now - lastWrite).TotalSeconds < minIntervalS) return;
            // In animated hardware modes the card applies its own brightness; send the hue at full value so it stays vivid.
            Rgb send = c;
            if (mode != 0x01) { int mx = Math.Max(c.R, Math.Max(c.G, c.B)); if (mx > 0) send = new Rgb(c.R * 255 / mx, c.G * 255 / mx, c.B * 255 / mx); }
            int rc = Nv.Write8(Addr, 0x40, send.R, send.G, send.B, 0x01);
            if (rc != 0) { Fail("write rc " + rc); return; }
            last = k; lastWrite = DateTime.Now;
        } catch (Exception e) { Fail(e.Message); }
    }
}
