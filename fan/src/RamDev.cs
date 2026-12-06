// RAM RGB device for MooseNet Light (Corsair DDR5 RGB protocol, AMD PIIX4 SMBus via PawnIO). See RamRgb.cs for the probe tool.
// Only 0x18-0x1B are addressed (verified by vendor 0x1A / model 3|4 first); every transaction holds Global\Access_SMBUS.HTP.Method.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

static class PawnSmb {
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


class RamDev {
    static readonly byte[] Pec = {
        0,7,14,9,28,27,18,21,56,63,54,49,36,35,42,45,112,119,126,121,108,107,98,101,72,79,70,65,84,83,90,93,224,231,238,233,252,251,242,245,216,223,214,209,196,195,202,205,
        144,151,158,153,140,139,130,133,168,175,166,161,180,179,186,189,199,192,201,206,219,220,213,210,255,248,241,246,227,228,237,234,183,176,185,190,171,172,165,162,143,136,129,134,147,148,157,154,
        39,32,41,46,59,60,53,50,31,24,17,22,3,4,13,10,87,80,89,94,75,76,69,66,111,104,97,102,115,116,125,122,137,142,135,128,149,146,155,156,177,182,191,184,173,170,163,164,
        249,254,247,240,229,226,235,236,193,198,207,200,221,218,211,212,105,110,103,96,117,114,123,124,81,86,95,88,77,74,67,68,25,30,23,16,5,2,11,12,33,38,47,40,61,58,51,52,
        78,73,64,71,82,85,92,91,118,113,120,127,106,109,100,99,62,57,48,55,34,37,44,43,6,1,8,15,26,29,20,19,174,169,160,167,178,181,188,187,150,145,152,159,138,141,132,131,
        222,217,208,215,194,197,204,203,230,225,232,239,250,253,244,243 };
    Mutex smb; List<int> sticks = new List<int>(); public bool Ok; string last = ""; DateTime lastWrite = DateTime.MinValue;
    public bool Open() {
        try {
            bool c; smb = new Mutex(false, @"Global\Access_SMBUS.HTP.Method", out c);
            PawnSmb.Open(); sticks.Clear();
            foreach (int a in new int[] { 0x18, 0x19, 0x1A, 0x1B }) if (ReadByte(a, 0x43) == 0x1A) { int m = ReadByte(a, 0x44); if (m == 3 || m == 4) sticks.Add(a); }
            Ok = sticks.Count > 0; Log.W("ram: " + sticks.Count + " stick(s) verified" + (Ok ? " at 0x" + string.Join(",0x", sticks.ConvertAll(x => x.ToString("X2")).ToArray()) : ""));
            return Ok;
        } catch (Exception e) { Log.W("ram open: " + e.Message); Ok = false; return false; }
    }
    bool Lock() { try { return smb.WaitOne(500); } catch (AbandonedMutexException) { return true; } }
    int ReadByte(int addr, int reg) {
        if (!Lock()) return -1;
        try { byte[] d = new byte[34]; return PawnSmb.Xfer(addr, 1, reg, 2, d) < 0 ? -1 : d[0]; } finally { smb.ReleaseMutex(); }
    }
    int Block(int addr, int reg, byte[] p, int off, int len) {
        if (!Lock()) return -1;
        try { byte[] d = new byte[34]; d[0] = (byte)len; Array.Copy(p, off, d, 1, len); return PawnSmb.Xfer(addr, 0, reg, 5, d); } finally { smb.ReleaseMutex(); }
    }
    // leds: per stick 10 colours. minInterval: animated writes are rate-limited (bus courtesy); identical frames are never re-sent.
    public void Apply(Rgb[][] leds, double minIntervalS) {
        if (!Ok) return;
        System.Text.StringBuilder k = new System.Text.StringBuilder(); foreach (Rgb[] st in leds) foreach (Rgb c in st) k.Append(c);
        string key = k.ToString(); if (key == last) return;
        if ((DateTime.Now - lastWrite).TotalSeconds < minIntervalS) return;
        for (int i = 0; i < sticks.Count; i++) {
            Rgb[] st = leds[Math.Min(i, leds.Length - 1)];
            byte[] p = new byte[35]; p[0] = 0x0B;
            for (int l = 0; l < 10; l++) { p[1 + l * 3] = st[l].R; p[2 + l * 3] = st[l].G; p[3 + l * 3] = st[l].B; }
            byte crc = 0; for (int j = 0; j < 34; j++) crc = Pec[crc ^ p[j]]; p[34] = crc;
            int h1 = Block(sticks[i], 0x31, p, 0, 32); Thread.Sleep(1); int h2 = Block(sticks[i], 0x32, p, 32, 3);
            if (h1 < 0 || h2 < 0) { Log.W("ram write failed at 0x" + sticks[i].ToString("X2") + " (hr " + h1 + "/" + h2 + "); RAM disabled until restart"); Ok = false; return; }
        }
        last = key; lastWrite = DateTime.Now;
    }
    public void Close() { try { PawnSmb.Close(); } catch (Exception) { } }
}
