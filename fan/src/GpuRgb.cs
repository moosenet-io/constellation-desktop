// Gigabyte Gen2 ("Master" protocol) GPU RGB over NVAPI I2C. Card must be 10DE / subsystem 1458:4038 (RTX 3080 XTREME
// WATERFORCE 10GB), address 0x64, 4 zones, every write exactly 8 bytes (a wrong length can soft-lock the card).
// probe | set <zone 1-4> <RRGGBB> | setall <RRGGBB>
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

static class GpuRgb {
    const byte Addr = 0x64;
    static int Main(string[] a) {
        try {
            uint dev, sub; Nv.Init(out dev, out sub);
            Console.WriteLine("gpu pci device {0:X8} subsystem {1:X8}", dev, sub);
            if (sub != 0x40381458) { Console.WriteLine("refused: subsystem is not 1458:4038 (RTX 3080 XTREME WATERFORCE)"); return 2; }
            int w = Nv.Write8(Addr, 0xAB); byte[] r = new byte[4]; int rr = Nv.Read(Addr, r);
            bool ok = r[0] == 0xAB && (r[1] == 0x10 || r[1] == 0x11 || r[1] == 0x12 || r[1] == 0x14);
            Console.WriteLine("handshake write rc {0} read rc {1}: {2:X2} {3:X2} {4:X2} {5:X2} -> {6}", w, rr, r[0], r[1], r[2], r[3], ok ? "OK" : "NOT RECOGNISED");
            if (!ok) return 3;
            string m = a.Length > 0 ? a[0] : "probe";
            if (m == "probe") return 0;
            if (m == "set" || m == "setall") {
                int c = Convert.ToInt32(a[m == "set" ? 2 : 1].TrimStart('#'), 16); byte R = (byte)(c >> 16), G = (byte)(c >> 8), B = (byte)c;
                int from = m == "set" ? int.Parse(a[1]) : 1, to = m == "set" ? from : 4;
                for (int led = from; led <= to; led++) {
                    int r1 = Nv.Write8(Addr, 0x88, 0x01, 0x06, 0x63, 0x08, (byte)(led + 1));   // static mode, zone
                    int r2 = Nv.Write8(Addr, 0x40, R, G, B, (byte)led);                         // colour, led
                    Console.WriteLine("zone {0} -> #{1:X6}: rc {2}/{3}", led, c, r1, r2);
                }
                return 0;
            }
            if (m == "zones" && a.Length >= 5) {   // OpenRGB RGBFusion2GPU static per zone: 0/1 via 0xB0 (two colours), 2 via 0xB1, 3 via 0x40
                int[] c = new int[4]; for (int i = 0; i < 4; i++) c[i] = Convert.ToInt32(a[1 + i].TrimStart('#'), 16);
                for (int z = 0; z < 4; z++) {
                    int r1 = Nv.Write8(Addr, 0x88, 0x01, 0x02, 0x63, 0x00, (byte)(z + 1), 0x00, 0x00);
                    int r2;
                    if (z < 2) r2 = Nv.Write8(Addr, 0xB0, 0x01, (byte)(c[0] >> 16), (byte)(c[0] >> 8), (byte)c[0], (byte)(c[1] >> 16), (byte)(c[1] >> 8), (byte)c[1]);
                    else if (z == 2) r2 = Nv.Write8(Addr, 0xB1, 0x01, (byte)(c[2] >> 16), (byte)(c[2] >> 8), (byte)c[2]);
                    else r2 = Nv.Write8(Addr, 0x40, (byte)(c[3] >> 16), (byte)(c[3] >> 8), (byte)c[3], 0x04);
                    Console.WriteLine("zone {0}: rc {1}/{2}", z + 1, r1, r2);
                }
                return 0;
            }
            if (m == "hwmode" && a.Length >= 5) {   // hwmode <mode hex> <speed> <flag hex> <8 colours comma-separated>
                byte mode = (byte)Convert.ToInt32(a[1], 16), speed = byte.Parse(a[2]), flag = (byte)Convert.ToInt32(a[3], 16);
                string[] cs = a[4].Split(','); int[] c = new int[8]; for (int i = 0; i < 8; i++) c[i] = Convert.ToInt32(cs[i % cs.Length], 16);
                int r1 = Nv.Write8(Addr, 0x88, mode, speed, 0x63, flag, 0x01, 0x00, 0x00);
                for (int b = 0; b < 4; b++) {
                    int x = c[b * 2], y = c[b * 2 + 1];
                    Nv.Write8(Addr, (byte)(0xB0 + b), mode, (byte)(x >> 16), (byte)(x >> 8), (byte)x, (byte)(y >> 16), (byte)(y >> 8), (byte)y);
                }
                Console.WriteLine("hwmode {0:X2} speed {1} flag {2:X2}: rc {3}", mode, speed, flag, r1); return 0;
            }
            if (m == "raw") {   // raw <hex bytes...> : one 8-byte write (padded), e.g. raw 88 05 00 63 08 01
                byte[] b = new byte[a.Length - 1]; for (int i = 1; i < a.Length; i++) b[i - 1] = (byte)Convert.ToInt32(a[i], 16);
                Console.WriteLine("raw rc " + Nv.Write8(Addr, b)); return 0;
            }
            Console.WriteLine("usage: probe | set | setall | zones | hwmode <mode> <speed> <flag> <c1,..,c8>"); return 1;
        } catch (Exception e) { Console.WriteLine("error: " + e.Message); return 1; }
    }
}
