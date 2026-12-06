// MooseNet RAM RGB (Corsair Vengeance RGB DDR5 / Dominator: same protocol) over the AMD PIIX4 SMBus via PawnIO.
// Safety: only addresses 0x18-0x1B are ever touched (the RGB controllers; SPD EEPROMs live at 0x50-0x57 and are never
// addressed). Every transaction holds the cross-app SMBus mutex "Global\Access_SMBUS.HTP.Method" (also used by
// LibreHardwareMonitor / our fan service), so we never interleave with sensor reads.
// Usage: RamRgb.exe probe                      read-only: vendor (0x43) + model (0x44) bytes per candidate address
//        RamRgb.exe set <addr hex> <RRGGBB>     one stick, one colour (10 LEDs)
//        RamRgb.exe setall <RRGGBB>             every verified stick
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

static class Pawn {
    [DllImport(@"C:\Program Files\PawnIO\PawnIOLib.dll")] static extern int pawnio_open(out IntPtr h);
    [DllImport(@"C:\Program Files\PawnIO\PawnIOLib.dll")] static extern int pawnio_load(IntPtr h, byte[] blob, UIntPtr size);
    [DllImport(@"C:\Program Files\PawnIO\PawnIOLib.dll", CharSet = CharSet.Ansi)]
    static extern int pawnio_execute(IntPtr h, string name, ulong[] inp, UIntPtr inSize, ulong[] outp, UIntPtr outSize, out UIntPtr ret);
    [DllImport(@"C:\Program Files\PawnIO\PawnIOLib.dll")] static extern int pawnio_close(IntPtr h);
    static IntPtr h = IntPtr.Zero;
    public static void Open() {
        Assembly a = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LibreHardwareMonitorLib.dll"));
        byte[] blob;
        using (Stream s = a.GetManifestResourceStream("LibreHardwareMonitor.Resources.PawnIo.SmbusPIIX4.bin")) { blob = new byte[s.Length]; s.Read(blob, 0, blob.Length); }
        int hr = pawnio_open(out h); if (hr < 0) throw new Exception("pawnio_open 0x" + hr.ToString("X8") + " (needs admin)");
        hr = pawnio_load(h, blob, (UIntPtr)blob.Length); if (hr < 0) throw new Exception("pawnio_load 0x" + hr.ToString("X8"));
    }
    public static void Close() { if (h != IntPtr.Zero) pawnio_close(h); h = IntPtr.Zero; }
    // SMBus transfer. rw: 0 write, 1 read. size: 2 byte-data, 5 block-data. data: i2c_smbus_data (34 bytes, block[0] = length)
    public static int Xfer(int addr, int rw, int cmd, int size, byte[] data) {
        ulong[] inp = new ulong[9]; inp[0] = (ulong)addr; inp[1] = (ulong)rw; inp[2] = (ulong)cmd; inp[3] = (ulong)size;
        if (data != null) { byte[] d = new byte[40]; Array.Copy(data, d, Math.Min(34, data.Length)); for (int i = 0; i < 5; i++) inp[4 + i] = BitConverter.ToUInt64(d, i * 8); }
        ulong[] outp = new ulong[5]; UIntPtr ret;
        int hr = pawnio_execute(h, "ioctl_smbus_xfer", inp, (UIntPtr)9, outp, (UIntPtr)5, out ret);
        if (data != null && hr >= 0) { byte[] d = new byte[40]; for (int i = 0; i < 5; i++) Array.Copy(BitConverter.GetBytes(outp[i]), 0, d, i * 8, 8); Array.Copy(d, data, Math.Min(34, data.Length)); }
        return hr;
    }
    public static int PortSel(int port) {
        ulong[] inp = { (ulong)port }; ulong[] outp = new ulong[1]; UIntPtr ret;
        int hr = pawnio_execute(h, "ioctl_piix4_port_sel", inp, (UIntPtr)1, outp, (UIntPtr)1, out ret);
        return hr < 0 ? -1 : (int)outp[0];
    }
}

static class RamRgb {
    static readonly int[] Addrs = { 0x18, 0x19, 0x1A, 0x1B };
    static readonly byte[] Pec = {
        0,7,14,9,28,27,18,21,56,63,54,49,36,35,42,45,112,119,126,121,108,107,98,101,72,79,70,65,84,83,90,93,224,231,238,233,252,251,242,245,216,223,214,209,196,195,202,205,
        144,151,158,153,140,139,130,133,168,175,166,161,180,179,186,189,199,192,201,206,219,220,213,210,255,248,241,246,227,228,237,234,183,176,185,190,171,172,165,162,143,136,129,134,147,148,157,154,
        39,32,41,46,59,60,53,50,31,24,17,22,3,4,13,10,87,80,89,94,75,76,69,66,111,104,97,102,115,116,125,122,137,142,135,128,149,146,155,156,177,182,191,184,173,170,163,164,
        249,254,247,240,229,226,235,236,193,198,207,200,221,218,211,212,105,110,103,96,117,114,123,124,81,86,95,88,77,74,67,68,25,30,23,16,5,2,11,12,33,38,47,40,61,58,51,52,
        78,73,64,71,82,85,92,91,118,113,120,127,106,109,100,99,62,57,48,55,34,37,44,43,6,1,8,15,26,29,20,19,174,169,160,167,178,181,188,187,150,145,152,159,138,141,132,131,
        222,217,208,215,194,197,204,203,230,225,232,239,250,253,244,243 };
    static Mutex smb;
    static T Locked<T>(Func<T> f) {
        bool got = false;
        try { got = smb.WaitOne(2000); } catch (AbandonedMutexException) { got = true; }
        if (!got) throw new Exception("SMBus busy (mutex timeout)");
        try { return f(); } finally { smb.ReleaseMutex(); }
    }
    static int ReadByte(int addr, int reg) {
        return Locked(delegate { byte[] d = new byte[34]; int hr = Pawn.Xfer(addr, 1, reg, 2, d); return hr < 0 ? -1 : d[0]; });
    }
    static bool IsCorsair(int addr, out int model) {
        model = -1; int v = -1;
        for (int i = 0; i < 3 && v != 0x1A; i++) v = ReadByte(addr, 0x43);
        if (v != 0x1A) return false;
        for (int i = 0; i < 3 && model != 3 && model != 4; i++) model = ReadByte(addr, 0x44);
        return model == 3 || model == 4;
    }
    static int Block(int addr, int reg, byte[] bytes, int off, int len) {
        byte[] d = new byte[34]; d[0] = (byte)len; Array.Copy(bytes, off, d, 1, len);
        return Locked(delegate { return Pawn.Xfer(addr, 0, reg, 5, d); });
    }
    static void SetColor(int addr, byte r, byte g, byte b, int leds) {
        byte[] p = new byte[35]; p[0] = 0x0B;
        for (int i = 0; i < leds; i++) { p[1 + i * 3] = r; p[2 + i * 3] = g; p[3 + i * 3] = b; }
        byte crc = 0; for (int i = 0; i < 34; i++) crc = Pec[crc ^ p[i]]; p[34] = crc;
        int h1 = Block(addr, 0x31, p, 0, 32); Thread.Sleep(2); int h2 = Block(addr, 0x32, p, 32, 3);
        Console.WriteLine("set 0x{0:X2} -> #{1:X2}{2:X2}{3:X2}: hr {4:X8} / {5:X8}", addr, r, g, b, h1, h2);
    }
    static int Main(string[] args) {
        bool created; smb = new Mutex(false, @"Global\Access_SMBUS.HTP.Method", out created);
        try {
            Pawn.Open();
            Console.WriteLine("pawnio ok");
            string mode = args.Length > 0 ? args[0] : "probe";
            if (mode == "probe") {
                foreach (int a in Addrs) Console.WriteLine("0x{0:X2}: vendor(0x43)={1} model(0x44)={2}", a, ReadByte(a, 0x43), ReadByte(a, 0x44));
                return 0;
            }
            if (mode == "set" && args.Length >= 3) {
                int a = Convert.ToInt32(args[1], 16); int m;
                if (Array.IndexOf(Addrs, a) < 0) { Console.WriteLine("refused: address outside 0x18-0x1B"); return 2; }
                if (!IsCorsair(a, out m)) { Console.WriteLine("refused: 0x{0:X2} is not a verified Corsair RGB controller", a); return 2; }
                int c = Convert.ToInt32(args[2].TrimStart('#'), 16);
                SetColor(a, (byte)(c >> 16), (byte)(c >> 8), (byte)c, 10); return 0;
            }
            if (mode == "setall" && args.Length >= 2) {
                int c = Convert.ToInt32(args[1].TrimStart('#'), 16);
                foreach (int a in Addrs) { int m; if (IsCorsair(a, out m)) SetColor(a, (byte)(c >> 16), (byte)(c >> 8), (byte)c, 10); }
                return 0;
            }
            Console.WriteLine("usage: probe | set <addr> <RRGGBB> | setall <RRGGBB>"); return 1;
        } catch (Exception e) { Console.WriteLine("error: " + e.Message); return 1; }
        finally { Pawn.Close(); }
    }
}
