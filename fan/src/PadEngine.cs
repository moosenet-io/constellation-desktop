// MooseNet Input - Razer Tartarus Pro engine (replaces Synapse key handling). C# 5 (in-box csc).
// Pad in driver mode (0x03): keys 01-20 stop typing and stream analog depth (MI_01 COL06, report 06, byte i = key i, 0-255).
// We turn depth into actions: per-key actuation + release points, dual-step second action, Hypershift layer, macros,
// per-game profiles (foreground process). Output: SendInput scan codes. Thumbstick / thumb button / wheel still come
// from the pad's normal interfaces and pass through untouched (v1).
// Safety: never runs while Synapse is running (unless --force); always puts the pad back in normal mode (0x00) on exit,
// so if the engine stops the pad types its default keys again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using HidSharp;
using Microsoft.Win32.SafeHandles;

static class PadWin {
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string n, uint acc, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; [FieldOffset(8)] public MOUSEINPUT mi; }
}

static class PadMutex { public static Mutex M = new Mutex(false, "Global\\MooseNet.RazerPad"); }
// ---- device -------------------------------------------------------------------------------------------------------
class RzPad {
    SafeFileHandle ctl; HidStream analog; public string Error = "";
    public bool Open() {
        foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x1532, 0x0244)) {
            string p = d.DevicePath.ToLowerInvariant(); int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { }
            if (fl >= 91 && ctl == null) { SafeFileHandle h = PadWin.CreateFile(d.DevicePath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (!h.IsInvalid) ctl = h; }
            if (p.Contains("mi_01&col06") && analog == null) { HidStream s; if (d.TryOpen(out s)) { s.ReadTimeout = 250; analog = s; } }
        }
        if (ctl == null) Error = "control interface not found"; else if (analog == null) Error = "analog interface not found";
        return ctl != null && analog != null;
    }
    public byte[] Cmd(byte cls, byte id, byte size, params byte[] args) {
        byte[] p = new byte[91]; p[2] = 0x1F; p[6] = size; p[7] = cls; p[8] = id;
        for (int i = 0; i < args.Length && i < 80; i++) p[9 + i] = args[i];
        byte c = 0; for (int i = 3; i < 89; i++) c ^= p[i]; p[89] = c;
        bool got = false; try { got = PadMutex.M.WaitOne(200); } catch (AbandonedMutexException) { got = true; }
        try {
            PadWin.HidD_SetFeature(ctl, p, 91); Thread.Sleep(2);
            byte[] r = new byte[91]; for (int t = 0; t < 10; t++) { PadWin.HidD_GetFeature(ctl, r, 91); if (r[1] != 0x01) break; Thread.Sleep(2); }   // 01 = busy
            return r;
        } finally { if (got) PadMutex.M.ReleaseMutex(); }
    }
    public int Mode() { byte[] r = Cmd(0x00, 0x84, 0x02); return r[9]; }
    public void SetMode(byte m) { Cmd(0x00, 0x04, 0x02, m, 0x00); }
    // per-LED frame: one row, 20 key LEDs + extras; same packets Synapse/Chroma send (class 0F)
    public void Frame(byte[] rgb, int count) {
        byte[] a = new byte[5 + count * 3]; a[0] = 0; a[1] = 0; a[2] = 0; a[3] = 0; a[4] = (byte)(count - 1);
        Array.Copy(rgb, 0, a, 5, Math.Min(rgb.Length, count * 3));
        Cmd(0x0F, 0x03, (byte)a.Length, a); Cmd(0x0F, 0x02, 0x0C, 0x00, 0x00, 0x08);
    }
    public int ReadDepth(byte[] depth) {   // returns 1 if a frame was read
        byte[] r = new byte[24];
        try { int n = analog.Read(r); if (n > 21 && r[0] == 0x06) { Array.Copy(r, 1, depth, 1, 20); return 1; } } catch (TimeoutException) { }
        catch (IOException e) { return e.InnerException is System.ComponentModel.Win32Exception ? -1 : 0; }   // Win32 error (e.g. "device is not connected") = device gone
        catch (ObjectDisposedException) { return -1; }
        return 0;
    }
    public void Close() { try { if (analog != null) analog.Dispose(); } catch (Exception) { } try { if (ctl != null) ctl.Dispose(); } catch (Exception) { } }
}

// ---- actions --------------------------------------------------------------------------------------------------------
class Act {
    public List<ushort> Keys = new List<ushort>();   // virtual keys, pressed in order, released in reverse
    public string Macro;                             // macro name
    public string Special;                           // hypershift | none
    public static Act Parse(string s) {
        Act a = new Act(); s = s.Trim(); if (s.Length == 0 || s.ToLowerInvariant() == "none") { a.Special = "none"; return a; }
        if (s.ToLowerInvariant() == "hypershift") { a.Special = "hypershift"; return a; }
        if (s.ToLowerInvariant() == "keymap-cycle") { a.Special = "none"; return a; }
        if (s.ToLowerInvariant().StartsWith("macro ")) { a.Macro = s.Substring(6).Trim(); return a; }
        foreach (string part in s.Split('+')) { ushort vk = Vk.Of(part.Trim()); if (vk != 0) a.Keys.Add(vk); }
        return a;
    }
}
static class Vk {
    static Dictionary<string, ushort> map;
    public static ushort Of(string n) {
        if (map == null) {
            map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
            for (char c = 'A'; c <= 'Z'; c++) map[c.ToString()] = (ushort)c;
            for (char c = '0'; c <= '9'; c++) map[c.ToString()] = (ushort)c;
            for (int i = 1; i <= 24; i++) map["F" + i] = (ushort)(0x6F + i);
            string[] kv = { "SPACE=20", "TAB=09", "ENTER=0D", "RETURN=0D", "ESC=1B", "ESCAPE=1B", "BACKSPACE=08", "SHIFT=A0", "LSHIFT=A0", "RSHIFT=A1",
                "CTRL=A2", "LCTRL=A2", "RCTRL=A3", "ALT=A4", "LALT=A4", "RALT=A5", "WIN=5B", "CAPS=14", "CAPSLOCK=14", "UP=26", "DOWN=28", "LEFT=25", "RIGHT=27",
                "INSERT=2D", "DELETE=2E", "HOME=24", "END=23", "PGUP=21", "PGDN=22", "MINUS=BD", "EQUALS=BB", "LBRACKET=DB", "RBRACKET=DD", "SEMICOLON=BA",
                "QUOTE=DE", "COMMA=BC", "PERIOD=BE", "SLASH=BF", "BACKSLASH=DC", "GRAVE=C0", "TILDE=C0", "NUM0=60", "NUM1=61", "NUM2=62", "NUM3=63", "NUM4=64",
                "NUM5=65", "NUM6=66", "NUM7=67", "NUM8=68", "NUM9=69", "LMB=01", "RMB=02", "MMB=04", "MB4=05", "MB5=06", "MUTE=AD", "VOLDOWN=AE", "VOLUP=AF",
                "PLAYPAUSE=B3", "NEXTTRACK=B0", "PREVTRACK=B1", "WHEELUP=E8", "WHEELDOWN=E9", "NUMMUL=6A", "NUMMINUS=6D", "NUMPLUS=6B", "NUMDEL=6E", "NUMENTER=0D",
                "SCROLLLOCK=91", "NUMLOCK=90", "PAUSE=13", "PRINTSCREEN=2C", "APPS=5D" };
            foreach (string e in kv) { string[] p = e.Split('='); map[p[0]] = Convert.ToUInt16(p[1], 16); }
        }
        ushort v; return map.TryGetValue(n, out v) ? v : (ushort)0;
    }
}
static class Out {
    static bool Mouse(ushort vk) { return vk == 1 || vk == 2 || vk == 4 || vk == 5 || vk == 6; }
    public static void Wheel(int delta) { PadWin.INPUT[] i = new PadWin.INPUT[1]; i[0].type = 0; i[0].mi.dwFlags = 0x0800; i[0].mi.mouseData = (uint)delta; PadWin.SendInput(1, i, Marshal.SizeOf(typeof(PadWin.INPUT))); }
    public static void Key(ushort vk, bool down) {
        if (vk == 0xE8 || vk == 0xE9) { if (down) Wheel(vk == 0xE8 ? 120 : -120); return; }   // pseudo-keys for wheel output
        PadWin.INPUT[] i = new PadWin.INPUT[1];
        if (Mouse(vk)) {
            i[0].type = 0; uint f = 0; uint data = 0;
            if (vk == 1) f = down ? 0x0002u : 0x0004u; else if (vk == 2) f = down ? 0x0008u : 0x0010u; else if (vk == 4) f = down ? 0x0020u : 0x0040u;
            else { f = down ? 0x0080u : 0x0100u; data = vk == 5 ? 1u : 2u; }
            i[0].mi.dwFlags = f; i[0].mi.mouseData = data;
        } else {
            i[0].type = 1; uint sc = PadWin.MapVirtualKey(vk, 0); bool ext = vk >= 0x21 && vk <= 0x2E || vk == 0xA3 || vk == 0xA5 || vk == 0x5B;
            if (vk >= 0xAD && vk <= 0xB3) { i[0].ki.wVk = vk; i[0].ki.dwFlags = down ? 0u : 2u; }   // media keys by VK
            else { i[0].ki.wScan = (ushort)sc; i[0].ki.dwFlags = 0x0008u | (down ? 0u : 2u) | (ext ? 1u : 0u); }
        }
        PadWin.SendInput(1, i, Marshal.SizeOf(typeof(PadWin.INPUT)));
    }
    public static void Press(Act a, bool down) {
        if (a == null || a.Keys.Count == 0) return;
        if (down) for (int k = 0; k < a.Keys.Count; k++) Key(a.Keys[k], true);
        else for (int k = a.Keys.Count - 1; k >= 0; k--) Key(a.Keys[k], false);
    }
}

// ---- profiles -------------------------------------------------------------------------------------------------------
class PadKey { public Act Main, Hyper, Dual; public int Actuate = -1, Release = -1, DualAt = -1; }
class Profile {
    public string Name = "Default", File = ""; public List<string> Games = new List<string>();
    public int Actuate = 110, Release = 80, DualGap = 25; public string DualMode = "replace"; public bool AntiCheat;
    public PadKey[] K = new PadKey[21];
    public Dictionary<string, Act> X = new Dictionary<string, Act>(StringComparer.OrdinalIgnoreCase);   // stick_*, thumb, wheel_* (h-prefixed = Hypershift)
    public Act Extra(string name, bool hyper) { Act a; if (hyper && X.TryGetValue("h" + name, out a)) return a; return X.TryGetValue(name, out a) ? a : null; }
    public Profile() { for (int i = 0; i <= 20; i++) K[i] = new PadKey(); }
    // Hardware default layout of the Tartarus Pro (what the pad types in normal mode)
    static readonly string[] Default = { "", "1", "2", "3", "4", "5", "TAB", "Q", "W", "E", "R", "CAPS", "A", "S", "D", "F", "SHIFT", "Z", "X", "C", "SPACE" };
    public static Profile Load(string path) {
        Profile p = new Profile(); p.File = path;
        for (int i = 1; i <= 20; i++) p.K[i].Main = Act.Parse(Default[i]);
        if (path == null || !System.IO.File.Exists(path)) return p;
        p.Name = Path.GetFileNameWithoutExtension(path);
        foreach (string raw in System.IO.File.ReadAllLines(path)) {
            string line = raw; int c = line.IndexOf('#'); if (c >= 0) line = line.Substring(0, c); line = line.Trim(); if (line.Length == 0) continue;
            int eq = line.IndexOf('='); if (eq < 0) continue;
            string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
            if (k == "name") p.Name = v;
            else if (k == "games") foreach (string g in v.Split(',')) { if (g.Trim().Length > 0) p.Games.Add(g.Trim().ToLowerInvariant()); }
            else if (k == "actuation") p.Actuate = int.Parse(v);
            else if (k == "release") p.Release = int.Parse(v);
            else if (k == "dual_mode") p.DualMode = v.ToLowerInvariant();
            else if (k == "anticheat") p.AntiCheat = v == "1" || v.ToLowerInvariant() == "true";
            else if (System.Text.RegularExpressions.Regex.IsMatch(k, "^h?(stick_(up|down|left|right)|thumb|wheel_(up|down|click))$")) p.X[k] = Act.Parse(v);
            else if (k.Length == 3 && (k[0] == 'k' || k[0] == 'h')) {
                int n; if (!int.TryParse(k.Substring(1), out n) || n < 1 || n > 20) continue;
                // value: ACTION [@ actuation[/release]] [; dual DEPTH = ACTION]
                string dual = null; int sc = v.IndexOf(';'); if (sc >= 0) { dual = v.Substring(sc + 1).Trim(); v = v.Substring(0, sc).Trim(); }
                int at = v.IndexOf('@'); string pts = null; if (at >= 0) { pts = v.Substring(at + 1).Trim(); v = v.Substring(0, at).Trim(); }
                PadKey pk = p.K[n]; Act a = Act.Parse(v);
                if (k[0] == 'k') pk.Main = a; else pk.Hyper = a;
                if (pts != null) { string[] q = pts.Split('/'); pk.Actuate = int.Parse(q[0]); if (q.Length > 1) pk.Release = int.Parse(q[1]); }
                if (dual != null && dual.ToLowerInvariant().StartsWith("dual")) { string d = dual.Substring(4).Trim(); int e2 = d.IndexOf('='); if (e2 > 0) { pk.DualAt = int.Parse(d.Substring(0, e2).Trim()); pk.Dual = Act.Parse(d.Substring(e2 + 1)); } }
            }
        }
        return p;
    }
}

// ---- engine ---------------------------------------------------------------------------------------------------------
static class PadEngine {
    static string Root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
    static string Cfg(string f) { return Path.Combine(Root, "config", "pad", f); }
    static string Status = Path.Combine(Root, "state", "pad-status.txt");
    static RzPad pad = new RzPad(); static volatile bool quit;
    // Tartarus "controller" watch (2026-12-09): the pad (or Razer's filter driver under it) can enumerate an Xbox 360 controller,
    // and games then hand the camera to it (BF6 mouse-look dead). Count connected XInput slots; log every change with context.
    [StructLayout(LayoutKind.Sequential)] struct XCaps { public byte Type, SubType; public ushort Flags; public ushort b, lt_rt; public short lx, ly, rx, ry; public ushort vl, vr; }
    [DllImport("xinput1_4.dll")] static extern uint XInputGetCapabilities(uint idx, uint flags, out XCaps c);
    // Count ONLY Xbox controllers whose parent device is the Tartarus Pro (1532:0244). The operator plugs in real controllers
    // (Steam controller, yoke with a built-in Xbox pad, a second pad): those are never counted or flagged. Non-admin SetupAPI/CfgMgr.
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(IntPtr cls, string enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint idx, ref SpDevInfo info);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SpDevInfo info, StringBuilder id, int size, out int req);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint dev, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID(uint dev, StringBuilder buf, int len, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct SpDevInfo { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
    public static int XPads() {
        int n = 0; IntPtr set = IntPtr.Zero;
        try {
            set = SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero, 0x2 | 0x4);   // DIGCF_PRESENT | DIGCF_ALLCLASSES
            if (set == new IntPtr(-1)) return -1;
            SpDevInfo di = new SpDevInfo(); di.cbSize = (uint)Marshal.SizeOf(typeof(SpDevInfo));
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref di); i++) {
                StringBuilder id = new StringBuilder(512); int req; if (!SetupDiGetDeviceInstanceId(set, ref di, id, id.Capacity, out req)) continue;
                if (id.ToString().IndexOf("VID_045E&PID_028E", StringComparison.OrdinalIgnoreCase) < 0) continue;   // Xbox 360 controller class id
                uint par; if (CM_Get_Parent(out par, di.DevInst, 0) != 0) continue;
                StringBuilder pid = new StringBuilder(512); if (CM_Get_Device_ID(par, pid, pid.Capacity, 0) != 0) continue;
                if (pid.ToString().IndexOf("VID_1532&PID_0244", StringComparison.OrdinalIgnoreCase) >= 0) n++;   // parent = Razer Tartarus Pro
            }
        } catch (Exception) { return -1; } finally { if (set != IntPtr.Zero && set != new IntPtr(-1)) SetupDiDestroyDeviceInfoList(set); }
        return n;
    }
    static int xpadLast = -2; static string lastEvent = "start"; static DateTime xpadAt = DateTime.MinValue;
    static void Log(string s) { try { File.AppendAllText(Path.Combine(Root, "logs", "pad.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n"); } catch (Exception) { } }
    static bool RazerRunning() { foreach (string n in new[] { "RazerAppEngine", "RzSDKService", "RzDeviceManager" }) if (Process.GetProcessesByName(n).Length > 0) return true; return false; }
    static void GiveBack() { try { pad.SetMode(0x00); Log("pad returned to normal mode"); } catch (Exception) { } }
    static List<Profile> LoadAll() {
        List<Profile> l = new List<Profile>(); Directory.CreateDirectory(Cfg(""));
        foreach (string f in Directory.GetFiles(Cfg(""), "*.txt")) { try { l.Add(Profile.Load(f)); } catch (Exception e) { Log("profile " + f + ": " + e.Message); } }
        if (l.Count == 0) l.Add(Profile.Load(null));
        return l;
    }
    static string ForegroundExe() {
        try { uint pid; PadWin.GetWindowThreadProcessId(PadWin.GetForegroundWindow(), out pid); return Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant() + ".exe"; } catch (Exception) { return ""; }
    }
    static Dictionary<string, string[]> macros = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
    public static void Macro(string name) { RunMacro(name); }
    static volatile Profile curShared; static volatile bool hyperShared;
    static void RunMacro(string name) {
        string[] lines; if (!macros.TryGetValue(name, out lines)) { string f = Cfg(Path.Combine("macros", name + ".txt")); if (!File.Exists(f)) { Log("macro missing: " + name); return; } lines = File.ReadAllLines(f); macros[name] = lines; }
        ThreadPool.QueueUserWorkItem(delegate {
            foreach (string raw in lines) {   // down KEY | up KEY | tap KEY | wait MS
                string[] p = raw.Trim().Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2) continue;
                string op = p[0].ToLowerInvariant();
                if (op == "wait") Thread.Sleep(int.Parse(p[1]));
                else { ushort vk = Vk.Of(p[1]); if (vk == 0) continue; if (op != "up") Out.Key(vk, true); if (op == "tap") Thread.Sleep(15); if (op != "down") Out.Key(vk, false); }
            }
        });
    }
    static Mutex single;   // static: held for the life of the process (2026-12-11: a local was collected and duplicates started)
    // Tartarus Xbox-controller mode off while MSFS runs (operator 2026-12-11 21:17 PT): the pad's own "RazerHX Ersatz Xbox Controller"
    // (xusb22 child of the Tartarus MI_01) makes MSFS hand input to a gamepad. While a listed sim runs, the elevated on-demand task
    // MooseNet\TartarusXpadOff disables ONLY Xbox controllers whose parent is the Tartarus; MooseNet\TartarusXpadOn re-enables them when
    // the sim exits (the operator uses the stick as a hat in 2D games). Real Xbox controllers are never touched. config\pad\xpad-off.cfg lists exes.
    static bool xpadSimOn; static DateTime xpadSimAt = DateTime.MinValue; static bool xpadFirst = true;
    static void XpadForSims() {
        if ((DateTime.Now - xpadSimAt).TotalSeconds < 3) return; xpadSimAt = DateTime.Now;
        string[] exes = { "FlightSimulator", "FlightSimulator2024" };
        try { string f = Path.Combine(Root, "config", "pad", "xpad-off.cfg"); if (File.Exists(f)) { var l = new List<string>(); foreach (string ln in File.ReadAllLines(f)) { string t = ln.Trim(); if (t.Length > 0 && !t.StartsWith("#")) l.Add(t.Replace(".exe", "")); } exes = l.ToArray(); } } catch (Exception) { }
        bool run = false; foreach (string e in exes) if (Process.GetProcessesByName(e).Length > 0) { run = true; break; }
        if (run == xpadSimOn && !xpadFirst) return;
        int now = XPads(); xpadFirst = false; xpadSimOn = run;
        if (run && now == 0) return; if (!run && now > 0) return;   // already in the wanted state
        string task = run ? "MooseNet\\TartarusXpadOff" : "MooseNet\\TartarusXpadOn";
        try { var psi = new ProcessStartInfo("schtasks.exe", "/run /tn \"" + task + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
              using (var pr = Process.Start(psi)) { string o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd(); pr.WaitForExit(5000); Log("xpad: sim " + (run ? "running" : "closed") + " -> " + task + " (" + o.Trim().Replace("\r\n", " ") + ")"); } }
        catch (Exception ex) { Log("xpad: " + task + " failed: " + ex.Message); }
    }
    static int Main(string[] args) {
        bool force = Array.IndexOf(args, "--force") >= 0;
        bool firstInst; single = new Mutex(true, "Global\\MooseNetInput", out firstInst); if (!firstInst) return 3;
        Directory.CreateDirectory(Path.Combine(Root, "logs")); Directory.CreateDirectory(Path.Combine(Root, "state"));
        if (!force && RazerRunning()) { Log("Synapse is running - engine not started (use --force only for tests)"); File.WriteAllText(Status, "mode=standby\r\nreason=synapse running\r\n"); return 2; }
        if (!pad.Open()) { Log("pad: " + pad.Error); File.WriteAllText(Status, "mode=error\r\nreason=" + pad.Error + "\r\n"); return 1; }
        AppDomain.CurrentDomain.ProcessExit += delegate { quit = true; GiveBack(); };
        AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { Log("crash: " + e.ExceptionObject); GiveBack(); };
        Console.CancelKeyPress += delegate (object s, ConsoleCancelEventArgs e) { e.Cancel = true; quit = true; };
        pad.SetMode(0x03); Log("engine start, pad mode " + pad.Mode()); lastEvent = DateTime.Now.ToString("HH:mm:ss") + " engine start mode 03";
        PadHook.Current = () => curShared; PadHook.HyperLayer = () => hyperShared || PadHook.HyperHeld; PadHook.Log = Log;
        if (Array.IndexOf(args, "--nohook") < 0) PadHook.Start();
        List<Profile> profiles = LoadAll(); Profile cur = profiles[0]; DateTime cfgStamp = DateTime.MinValue;
        foreach (Profile p in profiles) if (p.Games.Count == 0) { cur = p; break; }
        Profile fallback = cur;
        byte[] depth = new byte[21]; bool[] on = new bool[21], dualOn = new bool[21]; Act[] held = new Act[21], heldDual = new Act[21];
        bool hyper = false; bool acMode = false; DateTime lastFg = DateTime.MinValue, lastStatus = DateTime.MinValue, lastMode = DateTime.Now; string fg = "";
        int stopAfter = 0; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--seconds") stopAfter = int.Parse(args[i + 1]);
        DateTime end = stopAfter > 0 ? DateTime.Now.AddSeconds(stopAfter) : DateTime.MaxValue;
        string quitFile = Path.Combine(Root, "state", "pad-quit");
        while (!quit && DateTime.Now < end) {
            // profile switching by foreground game, config hot reload, quit flag, keep driver mode asserted
            if ((DateTime.Now - lastFg).TotalMilliseconds > 500) {
                lastFg = DateTime.Now; fg = ForegroundExe();
                DateTime st = Directory.GetLastWriteTimeUtc(Cfg("")); foreach (string cf in Directory.GetFiles(Cfg(""), "*.txt")) { DateTime ft = File.GetLastWriteTimeUtc(cf); if (ft > st) st = ft; } if (st != cfgStamp) { cfgStamp = st; profiles = LoadAll(); fallback = profiles[0]; foreach (Profile p in profiles) if (p.Games.Count == 0) { fallback = p; break; } macros.Clear(); }
                Profile want = fallback; foreach (Profile p in profiles) if (p.Games.Contains(fg)) { want = p; break; }
                string over = ""; try { over = File.ReadAllText(Path.Combine(Root, "state", "pad-profile.txt")).Trim(); } catch (Exception) { }
                if (over != "" && over != "auto") foreach (Profile p in profiles) if (string.Equals(p.Name, over, StringComparison.OrdinalIgnoreCase)) { want = p; break; }
                if (want.Name != cur.Name) {
                    for (int k = 1; k <= 20; k++) { if (on[k]) Out.Press(held[k], false); if (dualOn[k]) Out.Press(heldDual[k], false); on[k] = dualOn[k] = false; }
                    hyper = false; cur = want; Log("profile -> " + cur.Name + " (" + fg + ")"); lastEvent = DateTime.Now.ToString("HH:mm:ss") + " profile " + cur.Name;
                }
                curShared = cur;
                if (cur.AntiCheat != acMode) { acMode = cur.AntiCheat; pad.SetMode(acMode ? (byte)0x00 : (byte)0x03); Log(acMode ? "anti-cheat profile: pad in hardware mode (types its default keys, nothing injected)" : "pad back in driver mode"); }
                if (File.Exists(quitFile)) { try { File.Delete(quitFile); } catch (Exception) { } break; }
                if ((DateTime.Now - lastMode).TotalSeconds > 10) { lastMode = DateTime.Now; try { if (!acMode && pad.Mode() != 0x03) { pad.SetMode(0x03); Log("re-asserted driver mode"); lastEvent = DateTime.Now.ToString("HH:mm:ss") + " re-asserted mode 03"; } } catch (Exception) { } }
            }
            if ((DateTime.Now - lastStatus).TotalSeconds > 2) {
                lastStatus = DateTime.Now; XpadForSims();
                int xp = xpadLast; if ((DateTime.Now - xpadAt).TotalSeconds >= 5) { xpadAt = DateTime.Now; xp = XPads(); } if (xp != xpadLast) { Log((xpadLast == -2 ? "xpad: " : "XPAD CHANGE: ") + xp + " Tartarus-made Xbox controller(s) present (was " + (xpadLast < 0 ? "?" : xpadLast.ToString()) + "); last pad event: " + lastEvent + "; fg=" + fg + "; pad mode " + (acMode ? "00" : "03")); xpadLast = xp; }
                try { File.WriteAllText(Status, "mode=active\r\nprofile=" + cur.Name + "\r\nforeground=" + fg + "\r\nhypershift=" + (hyper || PadHook.HyperHeld ? 1 : 0) + "\r\nanticheat=" + (acMode ? 1 : 0) + "\r\nxpad=" + xpadLast + "\r\nupdated=" + DateTime.Now.ToString("s") + "\r\n"); } catch (Exception) { }
            }
            hyperShared = hyper;
            int rd = pad.ReadDepth(depth);
            if (rd < 0) {   // USB reset / unplug: release everything held, then wait for the pad to come back
                Log("pad disconnected - released held keys, waiting to reopen");
                for (int k = 1; k <= 20; k++) {
                    if (on[k]) { Act a = held[k]; if (a != null && a.Special == null && a.Macro == null) try { Out.Press(a, false); } catch (Exception) { } on[k] = false; }
                    if (dualOn[k]) { try { Out.Press(heldDual[k], false); } catch (Exception) { } dualOn[k] = false; }
                }
                hyper = false; pad.Close();
                while (!File.Exists(quitFile)) { Thread.Sleep(1000); try { if (pad.Open()) { if (!acMode) pad.SetMode(0x03); Log("pad reconnected, driver mode restored"); break; } } catch (Exception) { } }
                continue;
            }
            if (rd == 0 || acMode) continue;
            for (int k = 1; k <= 20; k++) {
                PadKey pk = cur.K[k]; int act = pk.Actuate >= 0 ? pk.Actuate : cur.Actuate, rel = pk.Release >= 0 ? pk.Release : Math.Min(act - 10, cur.Release);
                int d = depth[k];
                if (!on[k] && d >= act) {
                    on[k] = true; Act a = (hyper || PadHook.HyperHeld) && pk.Hyper != null ? pk.Hyper : pk.Main; held[k] = a;
                    if (a.Special == "hypershift") hyper = true; else if (a.Macro != null) RunMacro(a.Macro); else Out.Press(a, true);
                } else if (on[k] && d < rel) {
                    on[k] = false; Act a = held[k];
                    if (a != null && a.Special == "hypershift") hyper = false; else if (a != null && a.Macro == null && !(dualOn[k] && cur.DualMode == "replace")) Out.Press(a, false);
                    if (dualOn[k]) { Out.Press(heldDual[k], false); dualOn[k] = false; }
                }
                if (on[k] && pk.Dual != null && pk.DualAt > 0) {
                    if (!dualOn[k] && d >= pk.DualAt) { dualOn[k] = true; heldDual[k] = pk.Dual; if (cur.DualMode == "replace") Out.Press(held[k], false); if (pk.Dual.Macro != null) RunMacro(pk.Dual.Macro); else Out.Press(pk.Dual, true); }
                    else if (dualOn[k] && d < pk.DualAt - cur.DualGap) { dualOn[k] = false; Out.Press(heldDual[k], false); if (cur.DualMode == "replace") Out.Press(held[k], true); }
                }
            }
        }
        for (int k = 1; k <= 20; k++) { if (on[k]) Out.Press(held[k], false); if (dualOn[k]) Out.Press(heldDual[k], false); }
        PadHook.Stop(); Thread.Sleep(100); GiveBack(); pad.Close(); try { File.WriteAllText(Status, "mode=stopped\r\nupdated=" + DateTime.Now.ToString("s") + "\r\n"); } catch (Exception) { }
        Log("engine stop"); Environment.Exit(0); return 0;   // force exit: a stuck HID read thread must not keep the process alive
    }
}
