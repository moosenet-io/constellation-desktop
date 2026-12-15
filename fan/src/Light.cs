// MooseNet Light - our own RGB engine (replaces SignalRGB). C# 5, in-box csc, HidSharp (ships with LibreHardwareMonitor).
// Devices (v1): Gigabyte IT5711 motherboard controller (static zones + 3 ARGB headers incl. the CPU block),
//               Razer via Chroma SDK REST (cooperative session), SteelSeries via GameSense (cooperative "game").
// Gated OFF (need a supervised first test): GPU (NVAPI I2C 0x64) and RAM (SMBus 0x19/0x1B).
// Cooperation: Razer Synapse and SteelSeries GG keep running; we take lighting through their official app APIs, so
// they never fight over the USB device. Exiting (or enabled=0) releases both: their own profiles come back.
// Control: ..\state\light.txt  (enabled=1, scene=neon|deep|emerald|ocean|static|off, color=#RRGGBB, brightness=0-100, anim=1)
// Modes: Overnight (fan override .pre-overnight present) = all off; fan EMERGENCY = red.
// Status: ..\state\light-status.txt ; log ..\logs\light.log
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using HidSharp;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

struct Rgb {
    public byte R, G, B;
    public Rgb(int r, int g, int b) { R = (byte)Math.Max(0, Math.Min(255, r)); G = (byte)Math.Max(0, Math.Min(255, g)); B = (byte)Math.Max(0, Math.Min(255, b)); }
    public static Rgb Hex(string h) { h = h.Trim().TrimStart('#'); if (h.Length != 6) return new Rgb(0, 0, 0); int v = int.Parse(h, NumberStyles.HexNumber); return new Rgb(v >> 16, (v >> 8) & 255, v & 255); }
    public Rgb Scale(double k) { return new Rgb((int)(R * k), (int)(G * k), (int)(B * k)); }
    public static Rgb Lerp(Rgb a, Rgb b, double t) { return new Rgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    public bool IsBlack { get { return R == 0 && G == 0 && B == 0; } }
    public override string ToString() { return "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2"); }
}

class Frame {
    public Rgb[] Zones = new Rgb[9];            // mobo static zones in ZoneIds order
    public Rgb[][] Argb = { new Rgb[120], new Rgb[120], new Rgb[120] };
    public Rgb Razer, Keyboard, Mouse;
    public Rgb[][] Ram = { new Rgb[10], new Rgb[10] }; public Rgb RamFallback;
    public Rgb Gpu; public Rgb[] DeckGrid = new Rgb[DeckCanvas.W * DeckCanvas.H]; public Rgb[] KbGrid = new Rgb[132]; public Rgb[] PadGrid = new Rgb[20]; public Rgb[] MouseZ = new Rgb[12];
    public string Key() {
        StringBuilder sb = new StringBuilder();
        foreach (Rgb c in Zones) sb.Append(c);
        foreach (Rgb[] ch in Argb) foreach (Rgb c in ch) sb.Append(c);   // every LED (the CPU block is LEDs 12-19 on argb1)
        sb.Append(Razer); sb.Append(Keyboard); sb.Append(Mouse); sb.Append(Gpu); sb.Append(KbGrid[0]); sb.Append(KbGrid[66]); sb.Append(PadGrid[10]);
        foreach (Rgb[] st in Ram) sb.Append(st[5]); return sb.ToString();
    }
}

static class Log {
    public static string Root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
    public static string P(string sub, string f) { return Path.Combine(Root, sub, f); }
    public static void W(string m) { try { File.AppendAllText(P("logs", "light.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch (Exception) { } }
}

// ---------------- Gigabyte IT5711 (USB HID 048D:5711, interface 1, report 0xCC feature reports) ----------------
class Gigabyte {
    public static readonly int[] ZoneIds = { 0x20, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x91, 0x92 };
    static readonly int[] Headers = { 0x58, 0x59, 0x62 };
    HidStream s; int len; public bool Ok; string lastZones = "";
    public bool Open() {
        try {
            foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x048D, 0x5711)) {
                if (d.DevicePath.ToLowerInvariant().IndexOf("mi_01") < 0) continue;
                int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { }
                if (fl < 64) continue;
                HidStream st; if (!d.TryOpen(out st)) continue;
                s = st; len = fl; Ok = true; Log.W("gigabyte: opened " + d.DevicePath + " feature len " + fl);
                Init(); return true;
            }
        } catch (Exception e) { Log.W("gigabyte open: " + e.Message); }
        Log.W("gigabyte: controller not found"); return false;
    }
    void Send(params int[] b) {
        byte[] buf = new byte[len]; for (int i = 0; i < b.Length && i < len; i++) buf[i] = (byte)b[i];
        s.SetFeature(buf); Thread.Sleep(2);
    }
    void SendFast(byte[] b) { byte[] buf = new byte[len]; Array.Copy(b, buf, Math.Min(b.Length, len)); s.SetFeature(buf); }
        void SendBytes(byte[] b) { byte[] buf = new byte[len]; Array.Copy(b, buf, Math.Min(b.Length, len)); s.SetFeature(buf); Thread.Sleep(2); }
    void Commit() { Send(0xCC, 0x28, 0xFF, 0x07); }
    void Init() {
        for (int i = 0x20; i <= 0x27; i++) Send(0xCC, i);
        for (int i = 0x90; i <= 0x92; i++) Send(0xCC, i);
        Commit();
        Send(0xCC, 0x32, 0x0B);                 // ARGB headers -> direct (software) mode
        Send(0xCC, 0x34, 0x22, 0x02);           // LED-count enums: 3 channels x "<=256"
    }
    public void Apply(Frame f) {
        if (!Ok) return;
        try {
            string zk = string.Join(",", f.Zones.Select(z => z.ToString()).ToArray());
            if (zk != lastZones && (DateTime.Now - lastZoneWrite).TotalMilliseconds >= 250) { lastZoneWrite = DateTime.Now;
                for (int i = 0; i < ZoneIds.Length; i++) {
                    int z = ZoneIds[i]; Rgb c = f.Zones[i];
                    byte[] p = new byte[64]; p[0] = 0xCC; p[1] = (byte)z;
                    int sh = Math.Abs(0x20 - z); p[2] = (byte)(sh < 8 ? (1 << sh) : 0);
                    p[3] = (byte)(z == 0x91 ? 0x02 : z == 0x92 ? 0x04 : 0); p[0x0B] = 1; p[0x0C] = 0x5A; p[0x0D] = 0;
                    if (z == 0x24) { p[0x0E] = c.R; p[0x0F] = c.G; p[0x10] = c.B; }      // 12 V header: RGB
                    else { p[0x0E] = c.B; p[0x0F] = c.G; p[0x10] = c.R; }               // mainboard zones: BGR
                    SendBytes(p); Commit();
                }
                lastZones = zk;
            }
            bool slowAll = (DateTime.Now - lastFull).TotalMilliseconds >= 250; if (slowAll) lastFull = DateTime.Now;
            for (int ch = 0; ch < 3; ch++) {
                // live chain (argb1: fan ring + CPU block, LEDs 0-19) every frame; headers with nothing visible 4x/s
                int live = ch < LiveLeds.Length ? LiveLeds[ch] : 120; if (live <= 0 && !slowAll) continue;
                Rgb[] leds = f.Argb[ch]; int sent = 0, left = live > 0 ? Math.Min(live, leds.Length) : leds.Length;
                while (left > 0) {
                    int n = Math.Min(19, left); byte[] p = new byte[64];
                    p[0] = 0xCC; p[1] = (byte)Headers[ch]; int start = sent * 3; p[2] = (byte)(start & 0xFF); p[3] = (byte)(start >> 8); p[4] = (byte)(n * 3);
                    for (int k = 0; k < n; k++) { Rgb c = leds[sent + k]; p[5 + k * 3] = c.G; p[6 + k * 3] = c.R; p[7 + k * 3] = c.B; }   // GRB
                    SendFast(p); sent += n; left -= n;
                }
            }
        } catch (Exception e) { Log.W("gigabyte apply: " + e.Message); Ok = false; try { s.Dispose(); } catch (Exception) { } }
    }
    DateTime lastFull = DateTime.MinValue, lastZoneWrite = DateTime.MinValue; public static int[] LiveLeds = { 0, 20, 0 };   // light.txt argb_live=0,20,0 (0 = slow refresh only)
    public void Close() { try { if (s != null) s.Dispose(); } catch (Exception) { } }
}

static class TimerRes { [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms); }
static class Http {
    public static string Do(string method, string url, string json, int timeoutMs) {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = timeoutMs; r.ReadWriteTimeout = timeoutMs; r.Proxy = null;
        if (json != null) { byte[] b = Encoding.UTF8.GetBytes(json); r.ContentType = "application/json"; r.ContentLength = b.Length; using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length); }
        using (WebResponse rs = r.GetResponse()) using (StreamReader sr = new StreamReader(rs.GetResponseStream())) return sr.ReadToEnd();
    }
}

// ---------------- Razer Chroma SDK REST (cooperative: Synapse arbitrates) ----------------
// Direct Tartarus Pro lighting (no Synapse/Chroma): the same class 0F packets RzDeviceManager streams.
// One row of 22 LEDs: keys 01-20 in order, then the thumb/wheel accents. Shares a mutex with MooseNetInput.
static class RazerPadHid {
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint acc, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
    static SafeFileHandle h; static DateTime lastTry = DateTime.MinValue, lastSend = DateTime.MinValue; static string last = "";
    static Mutex mx = new Mutex(false, "Global\\MooseNet.RazerPad");
    static bool Open() {
        if (h != null && !h.IsInvalid) return true; if ((DateTime.Now - lastTry).TotalSeconds < 20) return false; lastTry = DateTime.Now;
        try {
            foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x1532, 0x0244)) {
                int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { } if (fl < 91) continue;
                SafeFileHandle x = CreateFile(d.DevicePath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (!x.IsInvalid) { h = x; Log.W("razer: direct HID lighting (Tartarus Pro)"); return true; }
            }
        } catch (Exception e) { Log.W("razer hid: " + e.Message); }
        return false;
    }
    static void Cmd(byte cls, byte id, byte size, byte[] args) { Cmd(cls, id, size, args, true); }
    static void Cmd(byte cls, byte id, byte size, byte[] args, bool readBack) {
        byte[] p = new byte[91]; p[2] = 0x0C; p[6] = size; p[7] = cls; p[8] = id; Array.Copy(args, 0, p, 9, Math.Min(80, args.Length));
        byte c = 0; for (int i = 3; i < 89; i++) c ^= p[i]; p[89] = c;
        if (!HidD_SetFeature(h, p, 91)) { h.Dispose(); h = null; return; }
        if (readBack) { byte[] r = new byte[91]; HidD_GetFeature(h, r, 91); }
    }
    public static bool Test, Test2, DeadWarm; public static int[] Dead = new int[0]; static DateTime dumpAt = DateTime.MinValue;
    public static bool Apply(Rgb[] pad, Rgb accent) {
        if (!Open()) return false;
        StringBuilder k = new StringBuilder(); foreach (Rgb q in pad) k.Append(q); k.Append(accent); string key = k.ToString();
        if (key == last && (DateTime.Now - lastSend).TotalSeconds < 5) return true;
        if ((DateTime.Now - lastSend).TotalMilliseconds < 16) return true;
        if ((DateTime.Now - dumpAt).TotalSeconds >= 2) { dumpAt = DateTime.Now; try { StringBuilder d = new StringBuilder(); for (int i = 0; i < pad.Length; i++) d.Append((i + 1).ToString("00") + "=" + pad[i] + " "); d.Append("accent=" + accent); File.WriteAllText(Log.P("state", "pad-frame.txt"), d.ToString()); } catch (Exception) { } }
        byte[] a = new byte[5 + 66]; a[4] = 0x14;
        int ph = (int)(DateTime.Now.TimeOfDay.TotalSeconds / 2) % 3; for (int i = 0; i < 22; i++) { Rgb c = i < 20 ? pad[i] : accent; if (Test2) c = ph == 0 ? new Rgb(255, 0, 0) : ph == 1 ? new Rgb(0, 255, 0) : new Rgb(0, 0, 255); else if (Test) { double h = i / 22.0 * 6; int sx = (int)h; double fr = h - sx; byte up = (byte)(255 * fr), dn = (byte)(255 * (1 - fr)); c = sx == 0 ? new Rgb(255, up, 0) : sx == 1 ? new Rgb(dn, 255, 0) : sx == 2 ? new Rgb(0, 255, up) : sx == 3 ? new Rgb(0, dn, 255) : sx == 4 ? new Rgb(up, 0, 255) : new Rgb(255, 0, dn); }
            if (!Test && !Test2 && i < 20 && Array.IndexOf(Dead, i + 1) >= 0) c = DeadWarm ? new Rgb(Math.Max(c.R, c.B) / 2, c.G / 2, 0) : new Rgb(0, 0, 0);   // keys with a failed blue LED
            a[5 + i * 3] = c.R; a[6 + i * 3] = c.G; a[7 + i * 3] = c.B; }
        bool got = false; try { got = mx.WaitOne(50); } catch (AbandonedMutexException) { got = true; }
        try { Cmd(0x0F, 0x03, 0x47, a, false); if (h != null) Cmd(0x0F, 0x02, 0x0C, new byte[] { 0x00, 0x00, 0x08 }); } finally { if (got) mx.ReleaseMutex(); }
        last = key; lastSend = DateTime.Now; return h != null;
    }
}

class Razer {
    string uri; DateTime lastBeat = DateTime.MinValue, lastTry = DateTime.MinValue; string lastColor = "";
    static int Bgr(Rgb c) { return c.R | (c.G << 8) | (c.B << 16); }
    bool Connect() {
        if ((DateTime.Now - lastTry).TotalSeconds < 30) return false; lastTry = DateTime.Now; if (System.Diagnostics.Process.GetProcessesByName("SteelSeriesGG").Length == 0) return false;
        try {
            string body = "{\"title\":\"MooseNet Light\",\"description\":\"MooseNet lighting engine\",\"author\":{\"name\":\"MooseNet\",\"contact\":\"moosenet.online\"},\"device_supported\":[\"keyboard\",\"mouse\",\"keypad\",\"mousepad\",\"headset\",\"chromalink\"],\"category\":\"application\"}";
            string res = Http.Do("POST", "http://localhost:54235/razer/chromasdk", body, 5000);
            Match m = Regex.Match(res, "\"uri\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) { Log.W("razer: no uri: " + res); return false; }
            uri = m.Groups[1].Value; Log.W("razer: session " + uri); Thread.Sleep(1500); lastColor = ""; return true;
        } catch (Exception e) { Log.W("razer connect: " + e.Message); return false; }
    }
    DateTime lastSendR = DateTime.MinValue;
    static bool SdkRunning() { try { return System.Diagnostics.Process.GetProcessesByName("RzSDKServer").Length > 0; } catch (Exception) { return false; } }
    DateTime lastSdkCheck = DateTime.MinValue; bool sdk = true;
    public void Apply(Rgb c, Rgb[] pad) {
        if ((DateTime.Now - lastSdkCheck).TotalSeconds > 15) { lastSdkCheck = DateTime.Now; bool was = sdk; sdk = SdkRunning(); if (was != sdk) { uri = null; Log.W(sdk ? "razer: Chroma SDK present" : "razer: Chroma SDK gone - direct HID"); } }
        if (!sdk) { RazerPadHid.Apply(pad, c.IsBlack ? (pad.Length > 0 ? pad[pad.Length - 1] : c) : c); return; }
        if (uri == null && !Connect()) return;
        try {
            StringBuilder pk = new StringBuilder(); foreach (Rgb p0 in pad) pk.Append(p0);
            string key = c.ToString() + pk;
            if (key != lastColor && (DateTime.Now - lastSendR).TotalSeconds >= 0.2) {
                lastSendR = DateTime.Now;
                StringBuilder g = new StringBuilder("{\"effect\":\"CHROMA_CUSTOM\",\"param\":[");
                for (int r = 0; r < 4; r++) { if (r > 0) g.Append(','); g.Append('['); for (int cc = 0; cc < 5; cc++) { if (cc > 0) g.Append(','); g.Append(Bgr(pad[r * 5 + cc])); } g.Append(']'); }
                g.Append("]}");
                try { Http.Do("PUT", uri + "/keypad", g.ToString(), 3000); } catch (Exception) { }
                string eff = c.IsBlack ? "{\"effect\":\"CHROMA_NONE\"}" : "{\"effect\":\"CHROMA_STATIC\",\"param\":{\"color\":" + Bgr(c) + "}}";
                foreach (string dev in new string[] { "mouse", "keyboard", "mousepad", "headset", "chromalink" }) {
                    try { Http.Do("PUT", uri + "/" + dev, eff, 3000); } catch (Exception) { }
                }
                lastColor = key;
            }
            if ((DateTime.Now - lastBeat).TotalSeconds > 5) { Http.Do("PUT", uri + "/heartbeat", "", 3000); lastBeat = DateTime.Now; }
        } catch (Exception e) { Log.W("razer: " + e.Message + " (reconnect)"); uri = null; }
    }
    public void Release() { if (uri == null) return; try { Http.Do("DELETE", uri, null, 3000); Log.W("razer: released"); } catch (Exception) { } uri = null; }
}

// ---------------- SteelSeries GameSense (cooperative: GG arbitrates) ----------------
class SteelSeries {
    const string Game = "MOOSENET_LIGHT"; string addr; bool bound; DateTime lastSend = DateTime.MinValue, lastTry = DateTime.MinValue; string last = ""; int counter;
    static readonly string[][] Handlers = {   // event, device-type, zone
        new string[] { "KBMAP", "rgb-per-key-zones", "bitmap" }, new string[] { "MOUSE_WHEEL", "mouse", "wheel" }, new string[] { "MOUSE_LOGO", "mouse", "logo" },
        new string[] { "Z1", "rgb-1-zone", "one" }, new string[] { "Z2", "rgb-2-zone", "one" }, new string[] { "Z2B", "rgb-2-zone", "two" } };
    bool Setup() {
        if ((DateTime.Now - lastTry).TotalSeconds < 30) return false; lastTry = DateTime.Now;
        try {
            string cp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SteelSeries", "SteelSeries Engine 3", "coreProps.json");
            Match m = Regex.Match(File.ReadAllText(cp), "\"address\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) return false; addr = "http://" + m.Groups[1].Value;
            Http.Do("POST", addr + "/game_metadata", "{\"game\":\"" + Game + "\",\"game_display_name\":\"MooseNet Light\",\"developer\":\"MooseNet\",\"deinitialize_timer_length_ms\":60000}", 4000);
            foreach (string[] h in Handlers) {
                string hd = h[2] == "bitmap" ? "{\"device-type\":\"" + h[1] + "\",\"mode\":\"bitmap\"}"
                    : "{\"device-type\":\"" + h[1] + "\",\"zone\":\"" + h[2] + "\",\"mode\":\"context-color\",\"context-frame-key\":\"zone-color\"}";
                string b = "{\"game\":\"" + Game + "\",\"event\":\"" + h[0] + "\",\"min_value\":0,\"max_value\":100,\"icon_id\":0,\"value_optional\":true,\"handlers\":[" + hd + "]}";
                try { Http.Do("POST", addr + "/bind_game_event", b, 4000); Log.W("steelseries: bound " + h[0]); } catch (Exception e) { Log.W("steelseries: bind " + h[0] + " failed: " + e.Message); }
            }
            // Multi-zone devices (e.g. Rival 5): one event, a handler per zone for rgb-3-zone .. rgb-12-zone, each zone its own colour key.
            string[] nm = { "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };
            StringBuilder hs = new StringBuilder();
            for (int n = 3; n <= 12; n++) for (int z = 0; z < n; z++) { if (hs.Length > 0) hs.Append(','); hs.Append("{\"device-type\":\"rgb-" + n + "-zone\",\"zone\":\"" + nm[z] + "\",\"mode\":\"context-color\",\"context-frame-key\":\"z" + (z + 1) + "\"}"); }
            try { Http.Do("POST", addr + "/bind_game_event", "{\"game\":\"" + Game + "\",\"event\":\"MZ\",\"min_value\":0,\"max_value\":100,\"icon_id\":0,\"value_optional\":true,\"handlers\":[" + hs + "]}", 4000); Log.W("steelseries: bound MZ (3-12 zone devices)"); }
            catch (Exception e) { Log.W("steelseries: bind MZ failed: " + e.Message); }
            bound = true; last = ""; return true;
        } catch (Exception e) { Log.W("steelseries setup: " + e.Message); return false; }
    }
    public Rgb[] mouseZ = new Rgb[12];
    public void Apply(Rgb[] kbGrid, Rgb mouse) {
        if (!bound && !Setup()) return;
        StringBuilder kk = new StringBuilder(); foreach (Rgb c0 in kbGrid) kk.Append(c0); foreach (Rgb c1 in mouseZ) kk.Append(c1); string key = kk.ToString() + mouse;
        if (key == last && (DateTime.Now - lastSend).TotalSeconds < 10) return;
        if (key != last && (DateTime.Now - lastSend).TotalMilliseconds < 30) return;   // animated: up to ~30 frames/s through GG
        try {
            counter = (counter % 99) + 1;
            // one batched request per frame (GG's multiple_game_events) instead of seven sequential POSTs
            StringBuilder ev = new StringBuilder();
            bool direct = Direct && ApexDirect.Open();   // keyboard goes straight to the Apex on its own worker; GG keeps mouse/mat zones
            if (direct && !kbParked) { kbParked = true; }      // first direct frame: stop streaming bitmaps through GG
            if (!direct) kbParked = false;
            StringBuilder bm = new StringBuilder("["); for (int i = 0; i < kbGrid.Length; i++) { if (i > 0) bm.Append(','); bm.Append('[').Append(kbGrid[i].R).Append(',').Append(kbGrid[i].G).Append(',').Append(kbGrid[i].B).Append(']'); } bm.Append(']');
            if (!direct || !kbSentOnce) { ev.Append("{\"event\":\"KBMAP\",\"data\":{\"value\":" + counter + ",\"frame\":{\"bitmap\":" + bm + "}}},"); if (direct) kbSentOnce = true; }
            StringBuilder mz = new StringBuilder();
            for (int z = 0; z < 12; z++) { if (z > 0) mz.Append(','); mz.Append("\"z" + (z + 1) + "\":{\"red\":" + mouseZ[z].R + ",\"green\":" + mouseZ[z].G + ",\"blue\":" + mouseZ[z].B + "}"); }
            ev.Append("{\"event\":\"MZ\",\"data\":{\"value\":" + counter + ",\"frame\":{" + mz + "}}}");
            foreach (string[] h in Handlers) {
                if (h[0] == "KBMAP") continue; Rgb c = mouse;
                ev.Append(",{\"event\":\"" + h[0] + "\",\"data\":{\"value\":" + counter + ",\"frame\":{\"zone-color\":{\"red\":" + c.R + ",\"green\":" + c.G + ",\"blue\":" + c.B + "}}}}");
            }
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            if (batch) {
                try { Http.Do("POST", addr + "/multiple_game_events", "{\"game\":\"" + Game + "\",\"events\":[" + ev + "]}", 3000); }
                catch (WebException we) { HttpWebResponse hr = we.Response as HttpWebResponse; if (hr != null && (int)hr.StatusCode == 404) { batch = false; Log.W("steelseries: batch endpoint missing - per-event fallback"); } else throw; }
            }
            if (!batch) foreach (string one in SplitEvents(ev.ToString())) { try { Http.Do("POST", addr + "/game_event", "{\"game\":\"" + Game + "\"," + one.Substring(1), 3000); } catch (Exception) { } }
            postMs += sw.Elapsed.TotalMilliseconds; posts++;
            if ((DateTime.Now - statAt).TotalSeconds >= 30) { Log.W(string.Format(CultureInfo.InvariantCulture, "steelseries: {0} frames/30s, avg send {1:0.0} ms ({2})", posts, posts > 0 ? postMs / posts : 0, batch ? "batched" : "per-event")); posts = 0; postMs = 0; statAt = DateTime.Now; }
            last = key; lastSend = DateTime.Now;
        } catch (Exception e) { Log.W("steelseries: " + e.Message); bound = false; }
    }
    bool batch = true, kbParked, kbSentOnce; double postMs; int posts; DateTime statAt = DateTime.Now;
    public static bool Direct = true;   // light.txt ss_direct=0 sends the keyboard through GG instead
    static List<string> SplitEvents(string evs) {   // top-level {...} objects of the event list
        List<string> l = new List<string>(); int depth = 0, st = 0;
        for (int i = 0; i < evs.Length; i++) { if (evs[i] == '{') { if (depth == 0) st = i; depth++; } else if (evs[i] == '}') { depth--; if (depth == 0) l.Add(evs.Substring(st, i - st + 1)); } }
        return l;
    }
    DateTime lastBeat = DateTime.MinValue;
    public void KeepAlive(Rgb[] kb, Rgb[] mz, Rgb m) {   // GG present: one full frame every 10 s keeps our game active and GG quiet
        if ((DateTime.Now - lastBeat).TotalSeconds < 10) return; lastBeat = DateTime.Now;
        if (System.Diagnostics.Process.GetProcessesByName("SteelSeriesGG").Length == 0) return;
        mouseZ = mz; last = ""; lastSend = DateTime.MinValue; Apply(kb, m);
    }
    public void Release() { if (!bound) return; try { Http.Do("POST", addr + "/stop_game", "{\"game\":\"" + Game + "\"}", 3000); Log.W("steelseries: released"); } catch (Exception) { } bound = false; }
}

// ---------------- Stream Deck (Elgato, VID 0FD9): brightness over HID feature report 0x03 0x08 <0-100>.
// Coexists with the Elgato app (verified 2026-12-06: brightness and key images both take while it runs). ----------------
class StreamDeck {
    public static bool SetBrightness(int pct) {
        try {
            foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x0FD9)) {
                HidStream st; if (!d.TryOpen(out st)) continue;
                using (st) { byte[] r = new byte[d.GetMaxFeatureReportLength()]; r[0] = 0x03; r[1] = 0x08; r[2] = (byte)Math.Max(0, Math.Min(100, pct)); st.SetFeature(r); }
                return true;
            }
        } catch (Exception e) { Log.W("streamdeck: " + e.Message); }
        return false;
    }
}

// ---------------- scenes ----------------
// Scene library: fan\config\scenes.txt (art lane rgb-scenes-1206, one scene per line, '|' separated) + built-ins.
class Scene {
    public string Id, Name, Category, Source = "fixed", Anim = "static"; public Rgb[] Pal; public double Speed, Bright = 0.22;
    public int[] Zones = { 1, 1, 2, 2, 0, 1, 2 }, Argb = { 2, 3, 1 }; public int Kb = 2, Mouse = 2, Pad = 3; public Rgb RamFallback = new Rgb(0, 0, 0); public bool HasFallback;
    public static Scene Parse(string line) {
        string[] f = line.Split('|'); if (f.Length < 14) return null;
        Scene s = new Scene(); s.Id = f[0]; s.Name = f[1]; s.Category = f[2];
        s.Pal = f[3].Split(',').Select(h => Rgb.Hex(h)).ToArray(); s.Source = f[4]; s.Anim = f[5];
        s.Speed = double.Parse(f[6], CultureInfo.InvariantCulture); s.Bright = double.Parse(f[7], CultureInfo.InvariantCulture);
        s.Zones = f[8].Split(',').Select(int.Parse).ToArray(); s.Argb = f[9].Split(',').Select(int.Parse).ToArray();
        s.Kb = int.Parse(f[10]); s.Mouse = int.Parse(f[12]); s.Pad = int.Parse(f[13]);
        if (f.Length > 14 && f[14].StartsWith("#")) { s.RamFallback = Rgb.Hex(f[14]); s.HasFallback = true; } return s;
    }
    public static Scene Simple(string id, string anim, double speed, params string[] hex) {
        Scene s = new Scene(); s.Id = id; s.Name = id; s.Category = "builtin"; s.Anim = anim; s.Speed = speed;
        Rgb[] p = hex.Select(h => Rgb.Hex(h)).ToArray(); s.Pal = new Rgb[] { new Rgb(0, 0, 0), p[0], p[1 % p.Length], p[2 % p.Length] };
        s.Zones = new int[] { 1, 2, 3, 1, 2, 3, 1 }; s.Argb = new int[] { 1, 2, 3 }; s.Kb = 2; s.Mouse = 1; s.Pad = 3; s.Bright = 0.22; return s;
    }
}

static class Scenes {
    public static Dictionary<string, Scene> Lib = new Dictionary<string, Scene>();
    static DateTime loaded = DateTime.MinValue;
    public static void Load() {
        string f = Log.P("config", "scenes.txt");
        try { if (File.Exists(f) && File.GetLastWriteTimeUtc(f) <= loaded) return; } catch (Exception) { }
        Dictionary<string, Scene> d = new Dictionary<string, Scene>();
        d["neon"] = Scene.Simple("neon", "gradient-drift", 0.2, "8A2BFF", "00E5FF", "00FF88");
        d["deep"] = Scene.Simple("deep", "gradient-drift", 0.15, "3A0CA3", "0B3D91", "005F49");
        d["emerald"] = Scene.Simple("emerald", "breathe", 0.15, "00FF80", "00B060", "00BFFF");
        d["ocean"] = Scene.Simple("ocean", "wave", 0.2, "0064FF", "00B1FF", "001BB1");
        d["violet"] = Scene.Simple("violet", "breathe", 0.15, "9000EA", "6A00FF", "B300FF");
        d["rain"] = Scene.Simple("rain", "rain", 0.5, "00140A", "00FF7A", "B8FFE0");
        d["plasma"] = Scene.Simple("plasma", "plasma", 0.5, "6A00FF", "00E5FF", "00FF80");
        d["scanner"] = Scene.Simple("scanner", "scanner", 0.5, "0A0030", "7A00FF", "00E5FF");
        d["stars"] = Scene.Simple("stars", "stars", 0.5, "04001A", "B300FF", "00E5FF");
        d["fire-violet"] = Scene.Simple("fire-violet", "fire", 0.6, "12002A", "6A00FF", "FF40FF");
        d["aquarium"] = Scene.Simple("aquarium", "aquarium", 0.5, "000A1F", "00E5FF", "B300FF");
        d["hyperspace"] = Scene.Simple("hyperspace", "hyperspace", 0.6, "000000", "6A00FF", "00E5FF");
        d["fireworks"] = Scene.Simple("fireworks", "fireworks", 0.6, "02000A", "00FF80", "B300FF");
        d["bubbles"] = Scene.Simple("bubbles", "bubbles", 0.5, "001428", "00BFFF", "00FFD0");
        d["neural"] = Scene.Simple("neural", "neural", 0.5, "000F15", "6A00FF", "00FFDA");
        d["lava"] = Scene.Simple("lava", "lava", 0.4, "0B0312", "6A00FF", "00E5FF");
        d["radar"] = Scene.Simple("radar", "radar", 0.5, "001704", "00FF80", "00FF2A");
        d["aurora"] = Scene.Simple("aurora", "aurora", 0.5, "000A10", "00FF80", "9000EA");
        d["off"] = Scene.Simple("off", "static", 0, "000000", "000000", "000000");
        try { if (File.Exists(f)) { foreach (string l in File.ReadAllLines(f)) { if (l.Trim().Length == 0 || l.StartsWith("#")) continue; try { Scene s = Scene.Parse(l); if (s != null) d[s.Id] = s; } catch (Exception e) { Log.W("scene parse: " + e.Message); } } loaded = File.GetLastWriteTimeUtc(f); } } catch (Exception) { }
        Lib = d; Log.W("scenes loaded: " + d.Count);
    }
    public static Scene Get(string id, string color) {
        if (id == "static") { Rgb c = Rgb.Hex(color); Scene s = Scene.Simple("static", "static", 0, color, color, color); s.Pal[0] = c; return s; }
        Scene r; return Lib.TryGetValue(id, out r) ? r : Lib["off"];
    }
    static double Phase(double t, double period) { return (t / period) - Math.Floor(t / period); }
    static Rgb Ring(Rgb[] p, int[] order, double pos) {
        pos = pos - Math.Floor(pos); double x = pos * order.Length; int i = (int)x % order.Length;
        return Rgb.Lerp(p[order[i]], p[order[(i + 1) % order.Length]], x - Math.Floor(x));
    }
    static readonly Random rnd = new Random();
    // album art palette (MooseNet deck: Spotify "Album -> Room") from state\album-palette.txt: three #hex colours
    static string albumRaw = ""; static Rgb[] albumPal; static DateTime albumAt = DateTime.MinValue;
    public static Rgb[] AlbumPalette(Rgb[] fallback) {
        if ((DateTime.Now - albumAt).TotalSeconds >= 1) { albumAt = DateTime.Now; try { string r = File.ReadAllText(Log.P("state", "album-palette.txt")).Trim(); if (r != albumRaw) { albumRaw = r; string[] h = r.Split(','); if (h.Length >= 3) albumPal = new Rgb[] { new Rgb(0, 0, 0), Rgb.Hex(h[0]), Rgb.Hex(h[1]), Rgb.Hex(h[2]) }; } } catch (Exception) { } }
        return albumPal ?? fallback;
    }
    static double[][] sparkle = { new double[120], new double[120], new double[120] };
    // Build a frame. master = 0..1 (scene brightness already folded in). Speeds 0..1 map to slow periods (nothing fast).
    // ---- canvas: every LED has a position on a 320 x 200 canvas (case front view left, desk right). Effects are
    // functions of (x, y, t); each LED samples its own point, so motion flows across all devices as one picture. ----
    public static CanvasFx Fx; public static string FxAnim = "", FxScene = ""; static double FxT;
    static double Hash(double x, double y) { double h = Math.Sin(x * 12.9898 + y * 78.233) * 43758.5453; return h - Math.Floor(h); }
    public static Rgb Col(Scene s, Rgb[] pal, string a, double sp, double t, double x, double y) {
        if (Fx != null && FxAnim == a) return Fx.Sample(x, y);
        double u = x / 320.0, v = y / 200.0; int[] ring = { 1, 2, 3, 2 };
        switch (a) {
            case "gradient-drift": return Ring(pal, ring, (u * 0.9 + v * 0.35) * 0.7 + Phase(t, 15 + (1 - sp) * 60));
            case "wave": { double w = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (u * 1.6 + v * 0.3 - t / (3 + (1 - sp) * 9))); return Rgb.Lerp(pal[1], pal[2], w); }
            case "comet": {
                double head = Phase(t, 3 + (1 - sp) * 9) * 1.5 - 0.25; double d = head - (u * 0.85 + v * 0.15);
                double i = d >= 0 ? Math.Exp(-d * 9) : Math.Exp(-(d * d) * 900); return Rgb.Lerp(pal[1].Scale(0.55), pal[3], Math.Min(1, i)); }
            case "sparkle": {
                double ph = Hash(Math.Round(x), Math.Round(y)) * 6.283; double tw = Math.Max(0, Math.Sin(2 * Math.PI * t / (3 + (1 - sp) * 6) + ph));
                return Rgb.Lerp(Rgb.Lerp(pal[1], pal[2], v), pal[3], Math.Pow(tw, 10)); }
            case "ripple-on-key": {
                double d = Math.Sqrt((u - 0.5) * (u - 0.5) + (v - 0.5) * (v - 0.5));
                double w = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (d * 3 - t / (3 + (1 - sp) * 6))); return Rgb.Lerp(pal[1], pal[3], w * 0.8); }
            // ---- detail effects: features about one key wide, so every key/LED shows its own part of the picture ----
            case "rain": {   // digital rain: each 3.5-unit column has its own drop speed, phase and trail
                double col = Math.Floor(x / 3.5), spd = 0.6 + Hash(col, 7) * 0.9, per = 1.6 + (1 - sp) * 2.4;
                double head = (Phase(t * spd / per + Hash(col, 3), 1.0)) * 48 - 6, yy = y - 48 * Math.Floor(y / 48);
                double d = head - yy; double i = d < 0 ? (d > -1.5 ? 1 : 0) : Math.Exp(-d / 7.0);
                Rgb baseC = pal[1].Scale(0.10); return d >= 0 && d < 2.2 ? Rgb.Lerp(pal[3], new Rgb(255, 255, 255), 0.35) : Rgb.Lerp(baseC, pal[2], Math.Min(1, i)); }
            case "plasma": {
                double w = Math.Sin(x / 6.5 + t * 0.9) + Math.Sin(y / 4.5 - t * 1.1) + Math.Sin((x + y) / 9.0 + t * 0.7) + Math.Sin(Math.Sqrt((x - 160) * (x - 160) + (y - 100) * (y - 100)) / 6.0 - t);
                return Ring(pal, ring, w / 8.0 + 0.5 + Phase(t, 30)); }
            case "scanner": {   // bright bar sweeping left->right->left with a fading trail
                double per = 2.5 + (1 - sp) * 5, ph = Phase(t, per), pos = ph < 0.5 ? ph * 2 : 2 - ph * 2, dir = ph < 0.5 ? 1 : -1;
                double d = (u - pos) * dir; double i = d > 0 ? Math.Exp(-d * d * 4000) : Math.Exp(d * 18);
                return Rgb.Lerp(pal[1].Scale(0.12), Rgb.Lerp(pal[2], pal[3], Math.Min(1, i * 1.3)), Math.Min(1, i)); }
            case "stars": {   // per-key twinkles: every 4x4 cell gets its own random period and colour
                double cx = Math.Floor(x / 4), cy = Math.Floor(y / 4), h = Hash(cx, cy), per = 1.5 + h * 3.5 + (1 - sp) * 2;
                double tw = Math.Max(0, Math.Sin(2 * Math.PI * (t / per + Hash(cy, cx))));
                Rgb star = Hash(cx + 1, cy) > 0.5 ? pal[3] : pal[2]; return Rgb.Lerp(pal[1].Scale(0.08), star, Math.Pow(tw, 6)); }
            case "fire": {
                double n = Math.Sin(x / 3.1 + t * 2.3) * 0.5 + Math.Sin(x / 1.7 - t * 3.1) * 0.3 + Hash(Math.Floor(x / 3.5), Math.Floor(t * 6)) * 0.4;
                double yy = 1 - (y - 48 * Math.Floor(y / 48)) / 48.0, hgt = 0.35 + n * 0.25; double i = Math.Max(0, Math.Min(1, (hgt - yy) * 3 + 0.4));
                return Rgb.Lerp(pal[1].Scale(0.1), Rgb.Lerp(pal[2], pal[3], i), i); }
            default: return Ring(pal, ring, (u * 0.9 + v * 0.35) * 0.7);
        }
    }
    public static Frame Build(Scene s, Rgb[] pal, double t, double master, bool animate) {
        Frame f = new Frame(); string a = animate ? s.Anim : "static"; double sp = Math.Max(0, Math.Min(1, s.Speed));
        // stateful canvas effects (CanvasFx.cs): one instance per scene, advanced by real time, sampled by every LED
        if (a != FxAnim || s.Id != FxScene) { Fx = CanvasFx.Create(a); FxAnim = a; FxScene = s.Id; FxT = t; }
        if (Fx != null) { Fx.Pal = pal; Fx.Speed = sp; double dt = Math.Max(0, Math.Min(0.25, t - FxT)); FxT = t; Fx.Advance(dt); }
        double k = master;
        if (a == "breathe") k *= 0.55 + 0.45 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * t / (4 + (1 - sp) * 10)));
        if (s.Id == "off") return f;
        Layout L = Layout.Current;
        for (int i = 0; i < f.Zones.Length; i++) f.Zones[i] = Col(s, pal, "static", sp, t, L.ZoneX, L.ZoneY).Scale(master);   // static zones: hardware-slow, scene colour only
        for (int ch = 0; ch < 3; ch++) for (int l = 0; l < 120; l++) { double[] p = L.Argb(ch, l); f.Argb[ch][l] = Col(s, pal, a, sp, t, p[0], p[1]).Scale(k); }
        for (int st = 0; st < 2; st++) for (int l = 0; l < 10; l++) { double[] p = L.Ram(st, l); f.Ram[st][l] = Col(s, pal, a, sp, t, p[0], p[1]).Scale(k); }
        f.RamFallback = (s.HasFallback ? s.RamFallback : pal[2]).Scale(master);
        f.Gpu = Col(s, pal, a, sp, t, L.GpuX, L.GpuY).Scale(k);
        for (int r = 0; r < 6; r++) for (int c = 0; c < 22; c++) { double[] p = L.Key(r, c); f.KbGrid[r * 22 + c] = Col(s, pal, a, sp, t, p[0], p[1]).Scale(k); }
        for (int r = 0; r < 4; r++) for (int c = 0; c < 5; c++) { double[] p = L.Pad(r, c); f.PadGrid[r * 5 + c] = Col(s, pal, a, sp, t, p[0], p[1]).Scale(k); }
        for (int r = 0; r < DeckCanvas.H; r++) for (int c = 0; c < DeckCanvas.W; c++) {   // Stream Deck surface (6 x 6 cells per key)
            double x = L.DeckR[0] + (L.DeckR[2] - L.DeckR[0]) * (c + 0.5) / DeckCanvas.W, y = L.DeckR[1] + (L.DeckR[3] - L.DeckR[1]) * (r + 0.5) / DeckCanvas.H;
            f.DeckGrid[r * DeckCanvas.W + c] = Col(s, pal, a, sp, t, x, y).Scale(master > 0 ? Math.Min(1.0, k / master) : 0); }   // full strength: the LCD has its own brightness
        f.Keyboard = f.KbGrid[2 * 22 + 8]; f.Razer = f.PadGrid[7];
        f.Mouse = Col(s, pal, a, sp, t, L.MouseX, L.MouseY).Scale(k);
        for (int z = 0; z < 12; z++) f.MouseZ[z] = Col(s, pal, a, sp, t, L.MouseX - 4 + z * 0.7, L.MouseY - 6 + z * 1.1).Scale(k);   // multi-zone mice (Rival 5 strip)
        return f;
    }
}

// Canvas layout (fan\config\layout.txt; defaults below until webcam calibration writes the real positions).
// Lines: argb<ch> x0 y0 x1 y1 | ram<n> x y0 y1 | gpu x y | zones x y | kb x0 y0 x1 y1 | pad x0 y0 x1 y1 | mouse x y
class Layout {
    public static Layout Current = new Layout(); static DateTime loaded = DateTime.MinValue;
    public double[][] ArgbLine = { new double[] { 70, 30, 150, 30 }, new double[] { 70, 60, 150, 60 }, new double[] { 70, 90, 150, 90 } };
    public double[][] RamCol = { new double[] { 112, 35, 75 }, new double[] { 120, 35, 75 } };
    public double GpuX = 105, GpuY = 125, ZoneX = 125, ZoneY = 105, MouseX = 312, MouseY = 178;
    public double[] Kb = { 180, 150, 300, 190 }, PadR = { 150, 150, 175, 190 }, DeckR = { 196, 100, 270, 138 };   // deck: Stream Deck XL on the desk, behind the keyboard
    public double[][] ArgbPts = new double[3][];   // optional explicit per-LED points (from camera calibration)
    // calibrated LED rings (fan ring, CPU block) are small on the canvas; spread each ring about its own centre so the
    // LEDs sample different parts of the motion. Rings = runs of consecutive LEDs less than 9 units apart.
    Dictionary<int, double[]> ringCentre = new Dictionary<int, double[]>();
    double[] RingCentre(int ch, int l) {
        double[] pp = ArgbPts[ch]; int n = pp.Length / 2; int key = ch * 1000 + l; double[] c; if (ringCentre.TryGetValue(key, out c)) return c;
        int a = l, b = l;
        while (a > 0 && Math.Abs(pp[a * 2] - pp[a * 2 - 2]) + Math.Abs(pp[a * 2 + 1] - pp[a * 2 - 1]) < 9) a--;
        while (b < n - 1 && Math.Abs(pp[b * 2 + 2] - pp[b * 2]) + Math.Abs(pp[b * 2 + 3] - pp[b * 2 + 1]) < 9) b++;
        double sx = 0, sy = 0; for (int i = a; i <= b; i++) { sx += pp[i * 2]; sy += pp[i * 2 + 1]; }
        c = new double[] { sx / (b - a + 1), sy / (b - a + 1) }; ringCentre[key] = c; return c;
    }
    public double[] Argb(int ch, int l) { double[] pp = ArgbPts[ch];
        if (pp != null && l * 2 + 1 < pp.Length) { double[] c = RingCentre(ch, l); double k = BlockSpread;
            return new double[] { Math.Max(0, Math.Min(319, c[0] + (pp[l * 2] - c[0]) * k)), Math.Max(0, Math.Min(199, c[1] + (pp[l * 2 + 1] - c[1]) * k)) }; } double[] q = ArgbLine[ch]; double f = l / 119.0; return new double[] { q[0] + (q[2] - q[0]) * f, q[1] + (q[3] - q[1]) * f }; }
    public static double RamSpread = 3.0, BlockSpread = 3.0;   // light.txt ram_spread / block_spread: sample a wider canvas area so each LED shows its own part of the motion
    public double[] Ram(int st, int l) { double[] q = RamCol[st]; double y0 = q[2], y1 = q[1], mid = (y0 + y1) / 2, half = (y1 - y0) / 2 * RamSpread;
        return new double[] { q[0], Math.Max(0, Math.Min(199, mid - half + 2 * half * l / 9.0)) }; }
    public double[] Key(int r, int c) { return new double[] { Kb[0] + (Kb[2] - Kb[0]) * c / 21.0, Kb[1] + (Kb[3] - Kb[1]) * r / 5.0 }; }
    public static double PadSpread = 3.0;   // light.txt pad_spread: the pad is small on the canvas; widen its sampling about its centre
    public double[] Pad(int r, int c) { double cx = (PadR[0] + PadR[2]) / 2, cy = (PadR[1] + PadR[3]) / 2, hw = (PadR[2] - PadR[0]) / 2 * PadSpread, hh = (PadR[3] - PadR[1]) / 2 * PadSpread;
        return new double[] { Math.Max(0, Math.Min(319, cx - hw + 2 * hw * c / 4.0)), Math.Max(0, Math.Min(199, cy - hh + 2 * hh * r / 3.0)) }; }
    public static void Load() {
        string f = Log.P("config", "layout.txt");
        try {
            if (!File.Exists(f) || File.GetLastWriteTimeUtc(f) <= loaded) return;
            Layout L = new Layout();
            foreach (string raw in File.ReadAllLines(f)) {
                string l = raw.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
                string[] w = l.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                double[] n = new double[w.Length - 1]; for (int i = 1; i < w.Length; i++) n[i - 1] = double.Parse(w[i], CultureInfo.InvariantCulture);
                if (w[0].StartsWith("argbpts")) L.ArgbPts[int.Parse(w[0].Substring(7))] = n;
                else if (w[0].StartsWith("argb") && n.Length >= 4) L.ArgbLine[int.Parse(w[0].Substring(4))] = n;
                else if (w[0].StartsWith("ram") && n.Length >= 3) L.RamCol[int.Parse(w[0].Substring(3))] = n;
                else if (w[0] == "gpu") { L.GpuX = n[0]; L.GpuY = n[1]; }
                else if (w[0] == "zones") { L.ZoneX = n[0]; L.ZoneY = n[1]; }
                else if (w[0] == "mouse") { L.MouseX = n[0]; L.MouseY = n[1]; }
                else if (w[0] == "deck") L.DeckR = n; else if (w[0] == "kb") L.Kb = n; else if (w[0] == "pad") L.PadR = n;
            }
            Current = L; loaded = File.GetLastWriteTimeUtc(f); Log.W("layout loaded");
        } catch (Exception e) { Log.W("layout: " + e.Message); }
    }
}

// Wallpaper palette (static wallpapers only): four luminance roles shadow / midtones / accent / highlight, every 5 min.
static class Wallpaper {
    static Rgb[] cache; static DateTime at = DateTime.MinValue; static string lastFile = "";
    public static Rgb[] Palette(Rgb[] fallback) {
        if (cache != null && (DateTime.Now - at).TotalMinutes < 5) return cache;
        at = DateTime.Now;
        try {
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
            if (!File.Exists(f)) return cache ?? fallback;
            string sig = File.GetLastWriteTimeUtc(f).Ticks.ToString();
            if (sig == lastFile && cache != null) return cache;
            using (System.Drawing.Bitmap src = new System.Drawing.Bitmap(f))
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(src, new System.Drawing.Size(64, 36))) {
                List<Rgb> px = new List<Rgb>();
                for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) { System.Drawing.Color c = b.GetPixel(x, y); px.Add(new Rgb(c.R, c.G, c.B)); }
                List<Rgb> s = px.OrderBy(p => p.R * 0.3 + p.G * 0.59 + p.B * 0.11).ToList();
                Rgb[] r = new Rgb[4];
                for (int q = 0; q < 4; q++) {
                    List<Rgb> part = s.Skip(q * s.Count / 4).Take(s.Count / 4).ToList();
                    // accent/highlight: prefer the most saturated half of the band
                    if (q >= 2) part = part.OrderByDescending(p => Math.Max(p.R, Math.Max(p.G, p.B)) - Math.Min(p.R, Math.Min(p.G, p.B))).Take(Math.Max(1, part.Count / 2)).ToList();
                    r[q] = new Rgb((int)part.Average(p => p.R), (int)part.Average(p => p.G), (int)part.Average(p => p.B));
                }
                cache = r; lastFile = sig; Log.W("wallpaper palette: " + string.Join(" ", r.Select(c => c.ToString()).ToArray()));
            }
        } catch (Exception e) { Log.W("wallpaper: " + e.Message); }
        return cache ?? fallback;
    }
}

static class LightMain {
    static Dictionary<string, object[]> kvCache = new Dictionary<string, object[]>();
    // cached read: re-parses only when the file's timestamp changes (checked at most every 250 ms)
    static Dictionary<string, string> Kv(string path) {
        lock (kvCache) {
            object[] e; DateTime now = DateTime.Now;
            if (kvCache.TryGetValue(path, out e) && (now - (DateTime)e[1]).TotalMilliseconds < 250) return (Dictionary<string, string>)e[0];
            DateTime mt = DateTime.MinValue; try { mt = File.GetLastWriteTimeUtc(path); } catch (Exception) { }
            if (e != null && (DateTime)e[2] == mt) { e[1] = now; return (Dictionary<string, string>)e[0]; }
            Dictionary<string, string> d = KvRead(path); kvCache[path] = new object[] { d, now, mt }; return d;
        }
    }
    static Dictionary<string, string> KvRead(string path) {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try { foreach (string l in File.ReadAllLines(path)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        return d;
    }
    static string G(Dictionary<string, string> d, string k, string def) { string v; return d.TryGetValue(k, out v) && v.Length > 0 ? v : def; }
    static string NodeCtl(string f) { return Path.Combine(Path.GetDirectoryName(Log.Root), "node", "ops", "control", f); }
    static string PresenceField(string json, string k) { Match m = Regex.Match(json, "\"" + k + "\"\\s*:\\s*(\"([^\"]*)\"|true|false|-?\\d+)"); return !m.Success ? "" : m.Groups[2].Success && m.Groups[1].Value.StartsWith("\"") ? m.Groups[2].Value : m.Groups[1].Value; }
    // Game -> scene (process names; light.txt game_scene=<id> overrides, game_scene=keep keeps the current scene).
    static readonly string[][] GameMap = {
        new string[] { "FlightSimulator", "sim-flight-calm" }, new string[] { "FlightSimulator2024", "sim-flight-calm" }, new string[] { "AceCombat", "sim-flight-calm" },
        new string[] { "RimWorldWin64", "strategy-colony" }, new string[] { "factorio", "strategy-colony" },
        new string[] { "Starfield", "space-voyage" }, new string[] { "Galactic", "racer-action" }, new string[] { "Forza", "racer-action" } };
    static string GameScene() {
        try { foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses()) { string n = p.ProcessName; foreach (string[] g in GameMap) if (n.IndexOf(g[0], StringComparison.OrdinalIgnoreCase) >= 0) return g[1]; } } catch (Exception) { }
        return "";
    }

    [STAThread]
    static void Main(string[] args) {
        if (args.Length > 0 && args[0] == "--bench") {   // per-effect Step() cost at 30 fps, 300 frames each
            List<string> outl = new List<string>(); List<string> names = new List<string>(FxExtra.All().Keys);
            foreach (string n in new[] { "aquarium", "hyperspace", "fireworks", "bubbles", "neural", "lava", "radar", "aurora" }) names.Add(n);
            foreach (string n in names) { CanvasFx fx = CanvasFx.Create(n); if (fx == null) { outl.Add(n + " missing"); continue; }
                for (int i = 0; i < 30; i++) fx.Advance(1 / 30.0);
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); double worst = 0;
                for (int i = 0; i < 300; i++) { double b0 = sw.Elapsed.TotalMilliseconds; fx.Advance(1 / 30.0); double d = sw.Elapsed.TotalMilliseconds - b0; if (d > worst) worst = d; }
                outl.Add(string.Format(CultureInfo.InvariantCulture, "{0,-16} avg {1:0.00} ms  worst {2:0.00} ms", n, sw.Elapsed.TotalMilliseconds / 300, worst)); }
            File.WriteAllLines(Log.P("state", "fx-bench.txt"), outl.ToArray()); return;
        }
        if (Array.IndexOf(args, "--boot-dark") >= 0) { BootDark(); return; }
        // RAM lighting needs admin (PawnIO SMBus). If started without it and the elevated logon task exists, hand off to it.
        bool admin = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        if (!admin && Array.IndexOf(args, "--no-elevate") < 0) {
            try { System.Diagnostics.Process p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("schtasks.exe", "/run /tn \"MooseNet\\Light\"") { UseShellExecute = false, CreateNoWindow = true });
                  p.WaitForExit(5000); if (p.ExitCode == 0) return; } catch (Exception) { }
        }
        bool first; Mutex mx; try { mx = new Mutex(true, "MooseNetLight", out first); } catch (Exception) { return; } if (!first) return;
        TimerRes.timeBeginPeriod(1);   // default 15.6 ms ticks turn a 33 ms frame into 47 ms
        ServicePointManager.Expect100Continue = false; ServicePointManager.UseNagleAlgorithm = false; ServicePointManager.DefaultConnectionLimit = 16;   // GameSense: no 100-continue stall, no Nagle delay
        string ctl = Log.P("state", "light.txt");
        if (!File.Exists(ctl)) File.WriteAllText(ctl, "enabled=1\r\nscene=neon\r\ncolor=#00E5FF\r\nbrightness=60\r\nanim=1\r\nevents=1\r\ngame_scene=auto\r\n");
        Log.W("start"); Scenes.Load(); Layout.Load();
        // companion engines: Stream Deck host (only when the Elgato app is not running)
        try {
            string deck = Log.P("bin", "MooseNetDeckHost.exe");
            if (File.Exists(deck) && System.Diagnostics.Process.GetProcessesByName("MooseNetDeckHost").Length == 0 && System.Diagnostics.Process.GetProcessesByName("StreamDeck").Length == 0) { AppSets.StartAsUser(deck); Log.W("started deck host"); }
        } catch (Exception e) { Log.W("deck host start: " + e.Message); }
        try {   // MooseNet Audio (channel mixer + headset) runs as the user
            string au = Path.Combine(Path.GetDirectoryName(Log.Root), "audio", "bin", "MooseNetAudio.exe");
            if (File.Exists(au) && System.Diagnostics.Process.GetProcessesByName("MooseNetAudio").Length == 0) { AppSets.StartAsUser(au); Log.W("started audio engine"); }
        } catch (Exception e) { Log.W("audio start: " + e.Message); }
        Gigabyte gb = new Gigabyte(); gb.Open();
        Razer rz = new Razer(); SteelSeries ss = new SteelSeries();
        RamDev ram = new RamDev(); if (G(Kv(ctl), "ram", "1") == "1") ram.Open();
        GpuDev gpu = new GpuDev(); if (G(Kv(ctl), "gpu", "1") == "1") gpu.Open();
        DateTime t0 = DateTime.Now, lastOpen = DateTime.Now, lastLoad = DateTime.Now, lastGameCheck = DateTime.MinValue, eventUntil = DateTime.MinValue;
        string pjCache = ""; DateTime pjAt = DateTime.MinValue, frameAt = DateTime.Now;
        Worker wGb = new Worker("mobo", 25), wRz = new Worker("razer", 16), wSs = new Worker("steelseries", 33), wRam = new Worker("ram", 50), wGpu = new Worker("gpu", 10), wKb = new Worker("apex", 16), wDeck = new Worker("deck", 40);
        string lastKey = "", lastMode = "", eventScene = "", lastState = "", gameScene = ""; bool released = false, wasGame = false, deckDark = false, gpuNight = false; DateTime deckAt = DateTime.MinValue;
        while (true) {
            Dictionary<string, string> c = Kv(ctl);
            if (G(c, "quit", "0") == "1") break;
            if ((DateTime.Now - lastLoad).TotalSeconds > 30) { Scenes.Load(); Layout.Load(); lastLoad = DateTime.Now; }
            if (G(c, "enabled", "1") != "1") {
                if (!released) { rz.Release(); ss.Release(); released = true; Log.W("disabled: released Razer + SteelSeries (their own profiles return)"); WriteStatus("disabled", "-", gb.Ok, true); }
                Thread.Sleep(2000); continue;
            }
            released = false;
            string scene = G(c, "scene", "neon"), mode = "scene"; bool events = G(c, "events", "1") == "1";
            // presence (tray): building / game mode -> events
            if ((DateTime.Now - pjAt).TotalSeconds >= 1) { pjAt = DateTime.Now; try { pjCache = File.ReadAllText(NodeCtl(".presence.json")); } catch (Exception) { pjCache = ""; } } string pj = pjCache;
            string st = PresenceField(pj, "state"); bool game = PresenceField(pj, "game_mode") == "true";
            if ((DateTime.Now - lastGameCheck).TotalSeconds > 10) { lastGameCheck = DateTime.Now; gameScene = GameScene(); try { AppSets.Tick(); } catch (Exception) { } }
            if (gameScene != "") game = true;
            if (events) {
                if (lastState == "building" && st == "idle" && G(c, "build_flash", "0") == "1") { eventScene = "build-done"; eventUntil = DateTime.Now.AddSeconds(8); }   // operator 2026-12-11 00:07: the 8 s build-done flash looked like a random theme change - off unless build_flash=1
                if (game && !wasGame) { eventScene = "game-launch"; eventUntil = DateTime.Now.AddSeconds(8); }
            }
            lastState = st; wasGame = game;
            if (game) { string gs = G(c, "game_scene", "auto"); if (gs == "auto" && gameScene != "") { scene = gameScene; mode = "game"; } else if (gs != "auto" && gs != "keep") { scene = gs; mode = "game"; } }
            if (DateTime.Now < eventUntil) { scene = eventScene; mode = "event"; }
            if (events && G(c, "build_scene", "0") == "1" && st == "building" && mode == "scene") { scene = "build-running"; mode = "event"; }
            if (File.Exists(NodeCtl("OVERNIGHT")) || File.Exists(Log.P("state", "override.txt.pre-overnight"))) { scene = "off"; mode = "overnight"; }
            if (G(Kv(Log.P("state", "status.txt")), "mode", "") == "EMERGENCY") { scene = Scenes.Lib.ContainsKey("fan-emergency") ? "fan-emergency" : "off"; mode = "fan-emergency"; }
            if (mode == "overnight") { if (!gpuNight && gpu.Supported) { try { GpuDirector.Last = ""; gpu.Live(GpuDev.Dark); } catch (Exception) { } gpuNight = true; Log.W("overnight: gpu dimmed"); } } else gpuNight = false;   // direct, not via the frame worker
            int bri; if (!int.TryParse(G(c, "brightness", "60"), out bri)) bri = 60;
            Scene sc = Scenes.Get(scene, G(c, "color", "#00E5FF"));
            Rgb[] pal = sc.Source == "runtime-wallpaper" ? Wallpaper.Palette(sc.Pal) : sc.Source == "runtime-album" ? Scenes.AlbumPalette(sc.Pal) : sc.Pal;
            double master = Math.Min(1.0, (Math.Max(0, Math.Min(100, bri)) / 100.0) * (sc.Bright / 0.22));
            if (mode == "fan-emergency") master = Math.Max(master, 0.5);
            double t = (DateTime.Now - t0).TotalSeconds;
            Frame f = Scenes.Build(sc, pal, t, master, G(c, "anim", "1") == "1");
            { Frame fd = f; string sid = scene, md = mode; Rgb[] pp = pal; wDeck.Post(delegate {
                byte[] buf = new byte[DeckCanvas.W * DeckCanvas.H * 3]; for (int i = 0; i < fd.DeckGrid.Length; i++) { buf[i * 3] = fd.DeckGrid[i].R; buf[i * 3 + 1] = fd.DeckGrid[i].G; buf[i * 3 + 2] = fd.DeckGrid[i].B; }
                string ph = ""; for (int i = 1; i < pp.Length && i < 4; i++) ph += (i > 1 ? "," : "") + string.Format("{0:X2}{1:X2}{2:X2}", pp[i].R, pp[i].G, pp[i].B);
                DeckCanvas.Publish(buf, sid, md, ph); }); }
            string key = f.Key();
            if (key != lastKey) {
                if (!gb.Ok && (DateTime.Now - lastOpen).TotalSeconds > 60) { lastOpen = DateTime.Now; gb.Open(); }
                Frame ff = f; wGb.Post(delegate { gb.Apply(ff); }); lastKey = key;
            }
SteelSeries.Direct = G(c, "ss_direct", "1") == "1"; double psp; if (double.TryParse(G(c, "pad_spread", "3"), NumberStyles.Float, CultureInfo.InvariantCulture, out psp)) Layout.PadSpread = psp; RazerPadHid.Test = G(c, "pad_test", "0") == "1"; RazerPadHid.Test2 = G(c, "pad_test", "0") == "2"; try { string pdd = G(c, "pad_dead", ""); RazerPadHid.Dead = pdd == "" ? new int[0] : pdd.Split(',').Select(x => int.Parse(x.Trim())).ToArray(); } catch (Exception) { } RazerPadHid.DeadWarm = G(c, "pad_dead_mode", "off") == "warm"; double rsp, bsp; if (double.TryParse(G(c, "ram_spread", "3"), NumberStyles.Float, CultureInfo.InvariantCulture, out rsp)) Layout.RamSpread = rsp; if (double.TryParse(G(c, "block_spread", "3"), NumberStyles.Float, CultureInfo.InvariantCulture, out bsp)) Layout.BlockSpread = bsp; try { Gigabyte.LiveLeds = G(c, "argb_live", "0,20,0").Split(',').Select(x => int.Parse(x.Trim())).ToArray(); } catch (Exception) { } if (SteelSeries.Direct) { Rgb[] kbf = f.KbGrid; wKb.Post(delegate { ApexDirect.Send(kbf); }); }             wRz.Post(delegate { rz.Apply(f.Razer, f.PadGrid); }); wSs.Post(delegate {
                // direct mouse/mat when present (GG no longer needed for lighting); GameSense only as fallback, plus a cheap
                // heartbeat while GG still runs so GG holds our last frame instead of playing its own effect over ours
                SsDirect.Open();
                if (SteelSeries.Direct && SsDirect.MouseOk) { SsDirect.Mouse(f.MouseZ); if (SsDirect.MatOk) SsDirect.Mat(f.MouseZ[10], f.MouseZ[11]); ss.KeepAlive(f.KbGrid, f.MouseZ, f.Mouse); }
                else { ss.mouseZ = f.MouseZ; ss.Apply(f.KbGrid, f.Mouse); } });
            // RAM: full per-LED scene only when the bus is quiet (no game, no heavy load, not overnight); otherwise one
            // steady colour (ram_busy=static, default) or off (ram_busy=off). Animated frames are rate-limited to 4/s.
            if (G(c, "ram", "1") == "1" && ram.Ok) wRam.Post(delegate {
                double loadW; double.TryParse(G(Kv(Log.P("state", "status.txt")), "load_w", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out loadW);
                bool busy = game || loadW >= double.Parse(G(c, "ram_busy_w", "250"), CultureInfo.InvariantCulture);
                if (mode == "overnight" || scene == "off") ram.Apply(new Rgb[][] { new Rgb[10], new Rgb[10] }, 0);
                else if (busy || mode == "fan-emergency") {
                    Rgb fc = G(c, "ram_busy", "static") == "off" ? new Rgb(0, 0, 0) : (mode == "fan-emergency" ? f.Ram[0][0] : f.RamFallback);
                    Rgb[] one = new Rgb[10]; for (int i = 0; i < 10; i++) one[i] = fc; ram.Apply(new Rgb[][] { one, one }, 0);
                } else { int rf; if (!int.TryParse(G(c, "ram_fps", "20"), out rf)) rf = 20; ram.Apply(f.Ram, 1.0 / Math.Max(1, Math.Min(30, rf))); }
            });
            // GPU (zone 1 = the whole visible block; zones 2-4 face the motherboard and are kept dark).
            if (G(c, "gpu", "1") == "1" && gpu.Supported) wGpu.Post(delegate {   // not gpu.Ok: Apply/Shift handle the back-off and reopen themselves
                // GPU: GpuDirector picks live canvas streaming or one of the card's own animations, plus overlays (see GpuDirector.cs).
                string an = G(c, "anim", "1") == "1" ? sc.Anim : "static";
                int ghz; if (int.TryParse(G(c, "gpu_hz", "20"), out ghz)) GpuDev.Hz = ghz;
                Layout GL2 = Layout.Current; double gsp2 = Math.Max(0, Math.Min(1, sc.Speed));
                Rgb q1 = Scenes.Col(sc, pal, an, gsp2, t, GL2.GpuX - 10, GL2.GpuY), q2 = Scenes.Col(sc, pal, an, gsp2, t, GL2.GpuX, GL2.GpuY), q3 = Scenes.Col(sc, pal, an, gsp2, t, GL2.GpuX + 10, GL2.GpuY);
                Rgb outc = new Rgb((q1.R + 2 * q2.R + q3.R) / 4, (q1.G + 2 * q2.G + q3.G) / 4, (q1.B + 2 * q2.B + q3.B) / 4).Scale(master);
                GpuDirector.Drive(gpu, c, sc, pal, scene, mode, st, game, master, outc);
            });
            // Stream Deck: dark in Overnight (re-asserted every 60 s in case the Elgato app raises it), restored after.
            if (G(c, "deck", "1") == "1") {
                bool night = mode == "overnight";
                if (night && (!deckDark || (DateTime.Now - deckAt).TotalSeconds > 60)) { if (StreamDeck.SetBrightness(0)) { if (!deckDark) Log.W("streamdeck: dark (overnight)"); deckDark = true; deckAt = DateTime.Now; } }
                else if (!night && deckDark) { int db; if (!int.TryParse(G(c, "deck_brightness", "80"), out db)) db = 80; if (StreamDeck.SetBrightness(db)) { Log.W("streamdeck: restored " + db + "%"); deckDark = false; } }
            }
            if (mode + scene != lastMode) { Log.W("mode=" + mode + " scene=" + scene + " brightness=" + bri); lastMode = mode + scene; }
            WriteStatus(mode, scene, gb.Ok, false);
            int fps; if (!int.TryParse(G(c, "fps", "30"), out fps)) fps = 30; fps = Math.Max(5, Math.Min(60, fps));
            int period = sc.Anim == "static" || scene == "off" ? 1000 : 1000 / fps;
            int spent = (int)(DateTime.Now - frameAt).TotalMilliseconds; Thread.Sleep(Math.Max(1, period - spent)); frameAt = DateTime.Now;
        }
        foreach (Worker wk in new[] { wGb, wRz, wSs, wRam, wGpu, wKb }) wk.Stop();
        rz.Release(); ss.Release(); gb.Close(); ram.Close(); Log.W("stop"); GC.KeepAlive(mx);
    }
    // 2026-12-10: boot-time dark hold. Runs from the "MooseNet\\LightBoot" task at system startup (before anyone signs in).
    // Only acts while Overnight is on (node\\ops\\control\\OVERNIGHT). Holds every device on the "off" frame until the normal
    // engine (logon task) is running or the marker goes, so a crash/reboot overnight does not leave devices on their
    // firmware rainbow at the sign-in screen. Own mutex: never blocks the normal engine.
    static void BootDark() {
        if (!File.Exists(NodeCtl("OVERNIGHT"))) return;
        bool first; Mutex mx; try { mx = new Mutex(true, "Global\\MooseNetLightBoot", out first); } catch (Exception) { return; } if (!first) return;
        Log.W("boot-dark: start (overnight marker present)");
        int me = System.Diagnostics.Process.GetCurrentProcess().Id;
        Scenes.Load(); Layout.Load();
        Scene sc = Scenes.Get("off", "#000000"); Frame f = Scenes.Build(sc, sc.Pal, 0, 0, false);
        Gigabyte gb = new Gigabyte(); Razer rz = new Razer(); SteelSeries ss = new SteelSeries(); RamDev ram = new RamDev(); GpuDev gpu = new GpuDev();
        try { gb.Open(); } catch (Exception e) { Log.W("boot-dark: mobo " + e.Message); }
        try { ram.Open(); } catch (Exception e) { Log.W("boot-dark: ram " + e.Message); }
        try { gpu.Open(); } catch (Exception e) { Log.W("boot-dark: gpu " + e.Message); }
        DateTime start = DateTime.Now, gpuAt = DateTime.MinValue; int passes = 0;
        while ((DateTime.Now - start).TotalHours < 14) {
            if (!File.Exists(NodeCtl("OVERNIGHT"))) { Log.W("boot-dark: marker gone, exit"); break; }
            bool engine = System.Diagnostics.Process.GetProcessesByName("MooseNetLight").Any(p => p.Id != me && !IsBootDark(p));
            if (engine) { Log.W("boot-dark: normal engine running, handing over"); break; }
            try { gb.Apply(f); } catch (Exception) { }
            try { rz.Apply(f.Razer, f.PadGrid); } catch (Exception) { }
            try { ApexDirect.Send(f.KbGrid); } catch (Exception) { }
            try { SsDirect.Open(); if (SsDirect.MouseOk) { SsDirect.Mouse(f.MouseZ); if (SsDirect.MatOk) SsDirect.Mat(f.MouseZ[10], f.MouseZ[11]); } } catch (Exception) { }
            try { if (ram.Ok) ram.Apply(new Rgb[][] { new Rgb[10], new Rgb[10] }, 0); } catch (Exception) { }
            try { if (gpu.Supported && (DateTime.Now - gpuAt).TotalSeconds > 60) { GpuDirector.Last = ""; gpu.Live(GpuDev.Dark); gpuAt = DateTime.Now; } } catch (Exception) { }
            try { if ((DateTime.Now - gpuAt).TotalSeconds < 3) StreamDeck.SetBrightness(0); } catch (Exception) { }
            if (++passes == 1) Log.W("boot-dark: first dark frame sent");
            Thread.Sleep(3000);
        }
        try { gb.Close(); ram.Close(); } catch (Exception) { }
        Log.W("boot-dark: stop after " + passes + " passes"); GC.KeepAlive(mx);
    }
    static bool IsBootDark(System.Diagnostics.Process p) {
        try { using (var s = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + p.Id)) foreach (var o in s.Get()) return ((o["CommandLine"] as string) ?? "").Contains("--boot-dark"); } catch (Exception) { }
        return false;
    }
    static DateTime lastStatus = DateTime.MinValue;
    static void WriteStatus(string mode, string scene, bool gb, bool force) {
        if (!force && (DateTime.Now - lastStatus).TotalSeconds < 3) return; lastStatus = DateTime.Now;
        string name = scene; Scene s; if (Scenes.Lib.TryGetValue(scene, out s)) name = s.Name;
        try { File.WriteAllText(Log.P("state", "light-status.txt"), "mode=" + mode + "\r\nscene=" + name + "\r\nscene_id=" + scene + "\r\nmobo=" + (gb ? "ok" : "no") + "\r\nupdated=" + DateTime.UtcNow.ToString("o") + "\r\n"); } catch (Exception) { }
    }
}
