// MooseNet app sets: companion apps that run only while a trigger app runs (or a panel flag is on),
// instead of starting with Windows. Config: config\appsets.txt   Status: state\appsets-status.txt
using System.Threading;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

static class AppSets {
    class Set { public string Name; public List<string> Triggers = new List<string>(); public string Flag; public List<string> Start = new List<string>(); public bool StopAfter = true; public int Grace = 60;
                public bool Active; public DateTime OffSince = DateTime.MinValue; public List<int> Pids = new List<int>(); }
    static List<Set> sets = new List<Set>(); static DateTime loaded = DateTime.MinValue, cfgTime = DateTime.MinValue;
    static string Cfg { get { return Log.P("config", "appsets.txt"); } }
    static void Load() {
        try {
            DateTime t = File.Exists(Cfg) ? File.GetLastWriteTime(Cfg) : DateTime.MinValue; if (t == cfgTime) return; cfgTime = t;
            Dictionary<string, Set> old = sets.ToDictionary(s => s.Name, s => s); sets = new List<Set>(); Set cur = null;
            if (!File.Exists(Cfg)) return;
            foreach (string raw in File.ReadAllLines(Cfg)) {
                string l = raw.Trim(); if (l == "" || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]")) { string n = l.Substring(1, l.Length - 2).Trim(); cur = old.ContainsKey(n) ? old[n] : new Set { Name = n }; cur.Triggers.Clear(); cur.Start.Clear(); cur.Flag = null; sets.Add(cur); continue; }
                int eq = l.IndexOf('='); if (eq < 0 || cur == null) continue; string k = l.Substring(0, eq).Trim().ToLowerInvariant(), v = l.Substring(eq + 1).Trim();
                if (k == "trigger") cur.Triggers.AddRange(v.Split(',').Select(x => Path.GetFileNameWithoutExtension(x.Trim())).Where(x => x != ""));
                else if (k == "flag") cur.Flag = v;
                else if (k == "start") cur.Start.Add(v);
                else if (k == "stop_after") cur.StopAfter = v == "1" || v.ToLowerInvariant() == "true";
                else if (k == "grace") int.TryParse(v, out cur.Grace);
            }
            Log.W("appsets: loaded " + sets.Count + " set(s)");
        } catch (Exception e) { Log.W("appsets load: " + e.Message); }
    }
    static bool Running(string exeName) { try { return Process.GetProcessesByName(exeName).Length > 0; } catch (Exception) { return false; } }
    // the lighting engine runs elevated (RAM/SMBus); apps it launches should not, so hand them to Explorer (runs as the user)
    public static void StartAsUser(string exe) {
        bool admin = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        if (admin) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + exe + "\"") { UseShellExecute = false });
        else Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
    }
    public static void Tick() {
        Load(); List<string> status = new List<string>();
        foreach (Set s in sets) {
            bool on = s.Triggers.Any(Running) || (s.Flag != null && File.Exists(Log.P("state", s.Flag)));
            if (on) {
                s.OffSince = DateTime.MinValue;
                if (!s.Active) { s.Active = true; Log.W("appsets: " + s.Name + " on"); }
                foreach (string exe in s.Start) {   // (re)start any companion that is not running
                    string n = Path.GetFileNameWithoutExtension(exe); if (Running(n) || !File.Exists(exe)) continue;
                    try { StartAsUser(exe); Log.W("appsets: started " + n); }
                    catch (Exception e) { Log.W("appsets: start " + n + ": " + e.Message); }
                }
            } else if (s.Active) {
                if (s.OffSince == DateTime.MinValue) s.OffSince = DateTime.Now;
                if ((DateTime.Now - s.OffSince).TotalSeconds >= s.Grace) {
                    s.Active = false; Log.W("appsets: " + s.Name + " off");
                    if (s.StopAfter) foreach (string exe in s.Start) {   // close companions by name (only the ones this set owns)
                        string n = Path.GetFileNameWithoutExtension(exe);
                        foreach (Process p in Process.GetProcessesByName(n)) { try { if (!p.CloseMainWindow() || !p.WaitForExit(4000)) p.Kill(); Log.W("appsets: closed " + n + " " + p.Id); } catch (Exception) { } }
                    }
                    s.Pids.Clear();
                }
            }
            status.Add(s.Name + "=" + (s.Active ? "on" : "off"));
        }
        try { File.WriteAllLines(Log.P("state", "appsets-status.txt"), status.ToArray()); } catch (Exception) { }
    }
}

// One background thread per device: the render loop posts the newest frame; the worker sends it as fast as the device
// allows (min interval per device). A slow device (HTTP, SMBus) never holds up the others; stale frames are dropped.
class Worker {
    int runs; double busyMs; DateTime statAt = DateTime.Now;
    readonly object lk = new object(); Action pending; volatile bool stop; readonly int minMs; readonly string name; Thread th;
    public Worker(string name, int minMs) { this.name = name; this.minMs = minMs; th = new Thread(Run) { IsBackground = true, Name = "light-" + name }; th.Start(); }
    public void Post(Action a) { lock (lk) { pending = a; Monitor.Pulse(lk); } }
    public void Stop() { stop = true; lock (lk) Monitor.Pulse(lk); th.Join(2000); }
    void Run() {
        while (!stop) {
            Action a; lock (lk) { while (pending == null && !stop) Monitor.Wait(lk, 500); a = pending; pending = null; }
            if (a == null) continue; DateTime t0 = DateTime.Now;
            try { a(); } catch (Exception e) { Log.W("worker " + name + ": " + e.Message); }
            runs++; busyMs += (DateTime.Now - t0).TotalMilliseconds;
            if ((DateTime.Now - statAt).TotalSeconds >= 60) { Log.W(string.Format(System.Globalization.CultureInfo.InvariantCulture, "worker {0}: {1:0.0} runs/s, avg {2:0.0} ms", name, runs / 60.0, runs > 0 ? busyMs / runs : 0)); runs = 0; busyMs = 0; statAt = DateTime.Now; }
            int left = minMs - (int)(DateTime.Now - t0).TotalMilliseconds; if (left > 0) Thread.Sleep(left);
        }
    }
}

// SteelSeries Apex 7 (1038:1612) direct per-key lighting: feature report on MI_01, [0][0x3A][count]{hidUsage,R,G,B}...
// ~3 ms per frame vs ~150 ms for a GameSense bitmap, so the keyboard can follow the canvas at full frame rate.
static class ApexDirect {
    static HidSharp.HidStream hs; static int flen; static DateTime lastTry = DateTime.MinValue; public static bool Failed;
    // 2026-12-08: a stalled write jammed the Apex firmware. Now: <=12 frames/s, unchanged frames skipped,
    // and a failure backs off and retries (20 s, then 2 min) instead of giving up until restart.
    static DateTime retryAt = DateTime.MinValue, lastSend = DateTime.MinValue; static int fails; static long lastSum = -1;
    // [row, col] on the 22x6 GameSense grid -> HID usage (full-size ANSI)
    static readonly int[,] Map = {
        {0,0,0x29},{0,2,0x3A},{0,3,0x3B},{0,4,0x3C},{0,5,0x3D},{0,6,0x3E},{0,7,0x3F},{0,8,0x40},{0,9,0x41},{0,10,0x42},{0,11,0x43},{0,12,0x44},{0,13,0x45},{0,15,0x46},{0,16,0x47},{0,17,0x48},
        {1,0,0x35},{1,1,0x1E},{1,2,0x1F},{1,3,0x20},{1,4,0x21},{1,5,0x22},{1,6,0x23},{1,7,0x24},{1,8,0x25},{1,9,0x26},{1,10,0x27},{1,11,0x2D},{1,12,0x2E},{1,13,0x2A},{1,15,0x49},{1,16,0x4A},{1,17,0x4B},{1,18,0x53},{1,19,0x54},{1,20,0x55},{1,21,0x56},
        {2,0,0x2B},{2,1,0x14},{2,2,0x1A},{2,3,0x08},{2,4,0x15},{2,5,0x17},{2,6,0x1C},{2,7,0x18},{2,8,0x0C},{2,9,0x12},{2,10,0x13},{2,11,0x2F},{2,12,0x30},{2,13,0x31},{2,15,0x4C},{2,16,0x4D},{2,17,0x4E},{2,18,0x5F},{2,19,0x60},{2,20,0x61},{2,21,0x57},
        {3,0,0x39},{3,1,0x04},{3,2,0x16},{3,3,0x07},{3,4,0x09},{3,5,0x0A},{3,6,0x0B},{3,7,0x0D},{3,8,0x0E},{3,9,0x0F},{3,10,0x33},{3,11,0x34},{3,13,0x28},{3,18,0x5C},{3,19,0x5D},{3,20,0x5E},
        {4,0,0xE1},{4,1,0x1D},{4,2,0x1B},{4,3,0x06},{4,4,0x19},{4,5,0x05},{4,6,0x11},{4,7,0x10},{4,8,0x36},{4,9,0x37},{4,10,0x38},{4,13,0xE5},{4,16,0x52},{4,18,0x59},{4,19,0x5A},{4,20,0x5B},{4,21,0x58},
        {5,0,0xE0},{5,1,0xE3},{5,2,0xE2},{5,6,0x2C},{5,10,0xE6},{5,11,0xE7},{5,12,0x65},{5,13,0xE4},{5,15,0x50},{5,16,0x51},{5,17,0x4F},{5,18,0x62},{5,20,0x63}
    };
    public static bool Open() {
        if (hs != null) return true; if ((Failed && DateTime.Now < retryAt) || (DateTime.Now - lastTry).TotalSeconds < 15) return false; lastTry = DateTime.Now;
        try {
            foreach (HidSharp.HidDevice d in HidSharp.DeviceList.Local.GetHidDevices(0x1038, 0x1612)) {
                int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { } if (fl < 600) continue;
                HidSharp.HidStream s; if (d.TryOpen(out s)) { hs = s; flen = fl; Log.W("steelseries: Apex 7 direct per-key (" + Map.GetLength(0) + " keys)"); return true; }
            }
        } catch (Exception e) { Log.W("apex open: " + e.Message); }
        return false;
    }
    public static bool Send(Rgb[] grid) {
        if (!Open()) return false;
        int n = Map.GetLength(0); byte[] b = new byte[flen]; b[0] = 0; b[1] = 0x3A; b[2] = (byte)n;
        for (int i = 0; i < n; i++) { Rgb c = grid[Map[i, 0] * 22 + Map[i, 1]]; int o = 3 + i * 4; b[o] = (byte)Map[i, 2]; b[o + 1] = c.R; b[o + 2] = c.G; b[o + 3] = c.B; }
        long sum = 0; for (int i = 3; i < 3 + n * 4; i++) sum = sum * 31 + b[i];
        double since = (DateTime.Now - lastSend).TotalMilliseconds;
        if (since < 30 || (sum == lastSum && since < 2000)) return true;
        try { hs.SetFeature(b); lastSend = DateTime.Now; lastSum = sum; if (fails > 0) { Log.W("apex: direct lighting back"); fails = 0; } Failed = false; return true; }
        catch (Exception e) { fails++; Log.W("apex send: " + e.Message + " - pause, retry in " + (fails < 5 ? "20 s" : "2 min")); try { hs.Dispose(); } catch (Exception) { } hs = null; Failed = true; retryAt = DateTime.Now.AddSeconds(fails < 5 ? 20 : 120); lastSum = -1; return false; }
    }
}

// SteelSeries Rival 5 (1038:183C) and QcK Prism Cloth (1038:150D) direct lighting, so GG is not needed for lighting.
// Rival 5 (rivalcfg profile): output report [0][0x21][flagLo][flagHi][R][G][B] per zone; 10 zones (wheel, logo, 8 strip).
// QcK Prism (OpenRGB): feature report 525 bytes [0][0x0E][0][0x02] + two zone blocks, then output [0][0x0D] to apply.
// Both are written gently (only changed zones, <= 10 frames/s) so the mouse never has to service a flood of reports.
static class SsDirect {
    static HidSharp.HidStream mouse, mat; static int mouseLen, matFeat, matOut; static DateTime lastTry = DateTime.MinValue, lastMouse = DateTime.MinValue, lastMat = DateTime.MinValue;
    static DateTime lastMouseWarn = DateTime.MinValue; static Rgb[] sentMouse = new Rgb[10]; static string sentMat = ""; public static bool MouseOk { get { return mouse != null; } } public static bool MatOk { get { return mat != null; } }
    static readonly byte[][] Flags = { new byte[] { 0x01, 0x00 }, new byte[] { 0x00, 0x02 }, new byte[] { 0x02, 0x00 }, new byte[] { 0x04, 0x00 }, new byte[] { 0x08, 0x00 }, new byte[] { 0x10, 0x00 }, new byte[] { 0x20, 0x00 }, new byte[] { 0x40, 0x00 }, new byte[] { 0x80, 0x00 }, new byte[] { 0x00, 0x01 } };
    public static void Open() {
        if ((mouse != null && mat != null) || (DateTime.Now - lastTry).TotalSeconds < 15) return; lastTry = DateTime.Now;
        try {
            if (mouse == null) foreach (HidSharp.HidDevice d in HidSharp.DeviceList.Local.GetHidDevices(0x1038, 0x183C)) {
                if (d.DevicePath.ToLowerInvariant().IndexOf("mi_00") < 0) continue; int ol = 0; try { ol = d.GetMaxOutputReportLength(); } catch (Exception) { } if (ol < 8) continue;
                HidSharp.HidStream s; if (d.TryOpen(out s)) { mouse = s; mouseLen = ol; for (int i = 0; i < 10; i++) sentMouse[i] = new Rgb(1, 2, 3); Log.W("steelseries: Rival 5 direct (10 zones)"); break; }
                if ((DateTime.Now - lastMouseWarn).TotalMinutes > 5) { lastMouseWarn = DateTime.Now; Log.W("rival5: open failed on " + d.DevicePath.Substring(Math.Max(0, d.DevicePath.Length - 40)) + " (in use by another app?)"); } }
            if (mat == null) foreach (HidSharp.HidDevice d in HidSharp.DeviceList.Local.GetHidDevices(0x1038, 0x150D)) {
                int fl = 0, ol = 0; try { fl = d.GetMaxFeatureReportLength(); ol = d.GetMaxOutputReportLength(); } catch (Exception) { } if (fl < 500) continue;
                HidSharp.HidStream s; if (d.TryOpen(out s)) { mat = s; matFeat = fl; matOut = ol; Log.W("steelseries: QcK Prism direct (2 zones)"); break; } }
        } catch (Exception e) { Log.W("ss direct open: " + e.Message); }
    }
    static bool Near(Rgb a, Rgb b) { return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 6; }
    public static void Mouse(Rgb[] z) {   // z: 10+ zone colours in Rival order (wheel, logo, strips top->bottom L/R)
        if (mouse == null || (DateTime.Now - lastMouse).TotalMilliseconds < 50) return; lastMouse = DateTime.Now;
        try {
            for (int i = 0; i < 10 && i < z.Length; i++) {
                if (Near(z[i], sentMouse[i])) continue;
                int pad = i == 0 ? 0 : (i == 1 ? 9 : i - 1);   // rivalcfg: the colour sits after one zero triplet per zone index (wheel 0, strips 1-8, logo 9)
                int o = 4 + pad * 3; if (o + 2 >= mouseLen) continue;
                byte[] b = new byte[mouseLen]; b[0] = 0; b[1] = 0x21; b[2] = Flags[i][0]; b[3] = Flags[i][1]; b[o] = z[i].R; b[o + 1] = z[i].G; b[o + 2] = z[i].B;
                mouse.Write(b); sentMouse[i] = z[i];
            }
        } catch (Exception e) { Log.W("rival5: " + e.Message); try { mouse.Dispose(); } catch (Exception) { } mouse = null; }
    }
    public static void Mat(Rgb a, Rgb b2) {
        if (mat == null || (DateTime.Now - lastMat).TotalMilliseconds < 100) return; string k = a.ToString() + b2; if (k == sentMat) return; lastMat = DateTime.Now;
        try {
            byte[] b = new byte[matFeat]; b[0] = 0x00; b[1] = 0x0E; b[3] = 0x02;
            b[0x05] = a.R; b[0x06] = a.G; b[0x07] = a.B; b[0x08] = 0xFF; b[0x09] = 0x32; b[0x0A] = 0xC8; b[0x0E] = 0x01;
            b[0x11] = b2.R; b[0x12] = b2.G; b[0x13] = b2.B; b[0x14] = 0xFF; b[0x15] = 0x32; b[0x16] = 0xC8; b[0x19] = 0x01; b[0x1A] = 0x01; b[0x1C] = 0x01;
            mat.SetFeature(b);
            byte[] c = new byte[Math.Max(matOut, 65)]; c[0] = 0; c[1] = 0x0D; byte[] cc = new byte[matOut]; Array.Copy(c, cc, matOut); mat.Write(cc);
            sentMat = k;
        } catch (Exception e) { Log.W("qck: " + e.Message); try { mat.Dispose(); } catch (Exception) { } mat = null; }
    }
}
