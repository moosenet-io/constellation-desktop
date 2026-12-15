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
    const byte Addr = 0x64; public bool Ok; public bool Supported { get { return supported; } } bool supported, dbg; int fails; DateTime retryAt = DateTime.MinValue; string last = ""; DateTime lastWrite = DateTime.MinValue;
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

    // Colour shift (hardware mode 0x06): the card fades through an 8-colour list on its own, so the bus sees a handful of
    // writes per scene change instead of a stream. The list goes into both colour banks (0xB0-0xB3 and 0xB4-0xB7):
    // the probe tool used the first, Gigabyte's GvLedLib names the second for the light-bar zone; both are 8-byte writes.
    string lastShift = ""; DateTime lastShiftAt = DateTime.MinValue;
    public static Rgb[] ShiftList(Rgb[] pal, Rgb fallback) {
        System.Collections.Generic.List<Rgb> ok = new System.Collections.Generic.List<Rgb>();
        foreach (Rgb c in pal) {
            int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
            if (mx < 30 || mn > 185 || mx - mn < 40) continue;   // skip black, white and washed-out greys: no white on the card
            Rgb v = new Rgb(c.R * 255 / mx, c.G * 255 / mx, c.B * 255 / mx); bool dup = false;
            foreach (Rgb o in ok) if (Math.Abs(o.R - v.R) + Math.Abs(o.G - v.G) + Math.Abs(o.B - v.B) < 40) dup = true;
            if (!dup) ok.Add(v);
        }
        if (ok.Count == 0) { int m = Math.Max(1, (int)Math.Max(fallback.R, Math.Max(fallback.G, fallback.B))); ok.Add(new Rgb(fallback.R * 255 / m, fallback.G * 255 / m, fallback.B * 255 / m)); }
        if (ok.Count == 1) { Rgb a = ok[0]; ok.Add(new Rgb(a.R * 2 / 5, a.G * 2 / 5, a.B * 2 / 5)); }   // one colour: fade between it and a deep version of it
        Rgb[] r = new Rgb[8]; for (int i = 0; i < 8; i++) r[i] = ok[i % ok.Count]; return r;
    }
    public void Shift(Rgb[] list, double speed, double bright) {
        if (!Ok) { if (!supported || DateTime.Now < retryAt) return; if (Open()) { lastMode = ""; last = ""; lastShift = ""; fails = 0; Log.W("gpu: reopened"); } else { Fail("reopen failed"); return; } }
        byte sp = SpeedByte(Math.Max(0, Math.Min(1, speed)) * 0.5), br = (byte)Math.Max(8, Math.Min(0x63, Math.Round(0x63 * bright)));
        string k = sp + "/" + br + "/" + string.Join(",", Array.ConvertAll(list, c => c.ToString()));
        if (k == lastShift || (DateTime.Now - lastShiftAt).TotalSeconds < 3) return;
        try {
            for (int bank = 0; bank < 2; bank++) for (int j = 0; j < 4; j++) {
                Rgb a = list[j * 2], b = list[j * 2 + 1];
                int rb = Nv.Write8(Addr, (byte)(0xB0 + bank * 4 + j), 0x06, a.R, a.G, a.B, b.R, b.G, b.B); if (rb != 0) { Fail("shift bank rc " + rb); return; }
            }
            int rm = Nv.Write8(Addr, 0x88, 0x06, sp, br, 0x08, 0x02); if (rm != 0) { Fail("shift mode rc " + rm); return; }
            lastShift = k; lastShiftAt = DateTime.Now; lastMode = "shift"; last = "";
            Log.W("gpu: colour shift " + k);
        } catch (Exception e) { Fail(e.Message); }
    }

    // Recolour only (2026-12-08 tests): this card ignores mode packets and always runs its built-in animation;
    // the 0x40 colour write retints that animation (dark colours deepen it, pure black falls back to white).
    // So: one colour write per LED group, only when the colour changes, at most every 3 s. No streaming.
    string lastTint = ""; DateTime lastTintAt = DateTime.MinValue;
    public static readonly Rgb Dark = new Rgb(0, 0, 0);   // brightness 0 = true off on all four zones
    // Static per zone, the way GvLedLib's RTX 30 WATERFORCE path does it (camera-verified 2026-12-08):
    // zones are numbered 1-4 (zone 1 is the main bar), mode packet [88 01 06 bright 08 zone 00 00] then colour
    // [40 R G B zone], 10 ms between writes. Brightness 0 is a true off. Only sent when the colour changes.
    public void Tint(Rgb c) {
        if (!Ok) { if (!supported || DateTime.Now < retryAt) return; if (Open()) { lastTint = ""; fails = 0; Log.W("gpu: reopened"); } else { Fail("reopen failed"); return; } }
        string k = c.ToString(); if (k == lastTint || (DateTime.Now - lastTintAt).TotalSeconds < 3) return;
        byte br = (byte)(c.IsBlack ? 0 : 0x63);
        try {
            for (byte z = 1; z <= 4; z++) {
                int rm = Nv.Write8(Addr, 0x88, 0x01, 0x06, br, 0x08, z, 0x00, 0x00); System.Threading.Thread.Sleep(10);
                int rc = Nv.Write8(Addr, 0x40, c.R, c.G, c.B, z); System.Threading.Thread.Sleep(10);
                if (rm != 0 || rc != 0) { Fail("zone " + z + " rc " + rm + "/" + rc); return; }
            }
            lastTint = k; lastTintAt = DateTime.Now; Log.W("gpu: solid " + k + (c.IsBlack ? " (off)" : ""));
        } catch (Exception e) { Fail(e.Message); }
    }

    // Live: zone 1 (the whole visible block, camera-mapped 2026-12-08) follows the scene canvas.
    // Static mode is set once; after that each update is a single colour packet, paced >= 10 ms, capped at Hz.
    // Bench 2026-12-08: 3 x 60 s at 4/10/16 updates/s, zero health failures. Black = brightness 0 (true off).
    bool liveMode; double liveCredit; DateTime liveTick = DateTime.Now; int liveWrites; DateTime liveCountAt = DateTime.Now; string liveLast = ""; DateTime liveAt = DateTime.MinValue, liveHealth = DateTime.MinValue; int liveFails;
    public static int Hz = 20;
    public void Live(Rgb c) {
        if (hwKey != "") { hwKey = ""; liveMode = false; }
        if (!Ok) { if (!supported || DateTime.Now < retryAt) return; if (Open()) { liveMode = false; liveLast = ""; fails = 0; liveFails = 0; Log.W("gpu: reopened"); } else { Fail("reopen failed"); return; } }
        // Token bucket: the lighting loop posts ~30 frames/s, so a fixed gap can only land on every frame (30/s) or every
        // other frame (15/s). Credits accrue at Hz per second and a write spends one, which averages exactly Hz.
        double dt = Math.Min(0.25, (DateTime.Now - liveTick).TotalSeconds); liveTick = DateTime.Now;
        liveCredit = Math.Min(1.5, liveCredit + dt * Math.Max(1, Math.Min(20, Hz)));
        if (liveCredit < 1) return;
        string k = c.ToString(); if (k == liveLast && (DateTime.Now - liveAt).TotalSeconds < 5) return;
        try {
            bool off = c.IsBlack;
            if (!liveMode || off != (liveLast == "off")) {
                for (byte z = 1; z <= 4; z++) { Nv.Write8(Addr, 0x88, 0x01, 0x06, (byte)(off ? 0 : (z == 1 ? 0x63 : 0)), 0x08, z, 0x00, 0x00); System.Threading.Thread.Sleep(10); }
                liveMode = true; Log.W("gpu: live " + (off ? "off" : "on") + " (zone 1, " + Hz + "/s)");
                if (off) { liveLast = "off"; liveAt = DateTime.Now; return; }
            }
            if (off) { liveAt = DateTime.Now; return; }
            int rc = Nv.Write8(Addr, 0x40, c.R, c.G, c.B, 0x01);
            liveAt = DateTime.Now; liveCredit -= 1;
            if (rc != 0) { if (++liveFails >= 3) { liveMode = false; liveFails = 0; Fail("live rc " + rc + " x3"); } return; }
            liveFails = 0; liveLast = k; liveWrites++;
            if ((DateTime.Now - liveCountAt).TotalSeconds >= 60) { Log.W("gpu: live " + (liveWrites / (DateTime.Now - liveCountAt).TotalSeconds).ToString("0.0") + " writes/s (target " + Hz + ")"); liveWrites = 0; liveCountAt = DateTime.Now; }
            if ((DateTime.Now - liveHealth).TotalSeconds > 30) {   // cheap responsiveness check; a dead answer means re-open
                liveHealth = DateTime.Now; System.Threading.Thread.Sleep(10);
                Nv.Write8(Addr, 0xAB); byte[] r = new byte[4]; Nv.Read(Addr, r); if (r[0] != 0xAB) { liveMode = false; Fail("health check failed"); }
            }
        } catch (Exception e) { liveMode = false; Fail(e.Message); }
    }

    // Hardware animation on zone 1 (GvLedLib order): mode packet, 10 ms, then one colour (40 R G B 01) or the
    // 8-colour list in registers B0-B3 ([reg, mode, c0 RGB, c1 RGB]). Sent only when the request changes.
    string hwKey = "";
    public void Hw(byte mode, byte speed, Rgb[] cols, byte bright) {
        if (!Ok) { if (!supported || DateTime.Now < retryAt) return; if (Open()) { hwKey = ""; liveMode = false; fails = 0; Log.W("gpu: reopened"); } else { Fail("reopen failed"); return; } }
        string k = mode + "/" + speed + "/" + bright + "/" + (cols == null ? "" : string.Join(",", Array.ConvertAll(cols, x => x.ToString())));
        if (k == hwKey) return;
        try {
            if (hwKey == "" ) { for (byte z = 2; z <= 4; z++) { Nv.Write8(Addr, 0x88, 0x01, 0x06, 0x00, 0x08, z, 0, 0); System.Threading.Thread.Sleep(10); } }   // back-plate zones dark
            int rm = Nv.Write8(Addr, 0x88, mode, speed, bright, 0x08, 0x01, 0x00, 0x00); System.Threading.Thread.Sleep(10);
            if (rm != 0) { Fail("hw mode rc " + rm); return; }
            if (cols != null && cols.Length == 1) { Nv.Write8(Addr, 0x40, cols[0].R, cols[0].G, cols[0].B, 0x01); System.Threading.Thread.Sleep(10); }
            else if (cols != null) {
                Rgb[] l = new Rgb[8]; for (int i = 0; i < 8; i++) l[i] = cols[i % cols.Length];
                for (int j = 0; j < 4; j++) { Rgb a = l[j * 2], b = l[j * 2 + 1]; Nv.Write8(Addr, (byte)(0xB0 + j), mode, a.R, a.G, a.B, b.R, b.G, b.B); System.Threading.Thread.Sleep(10); }
            }
            hwKey = k; liveMode = false; liveLast = "";
        } catch (Exception e) { Fail(e.Message); }
    }
}
