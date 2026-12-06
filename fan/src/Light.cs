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
    public string Key() {
        StringBuilder sb = new StringBuilder();
        foreach (Rgb c in Zones) sb.Append(c);
        foreach (Rgb[] ch in Argb) { sb.Append(ch[0]); sb.Append(ch[60]); sb.Append(ch[119]); }
        sb.Append(Razer); sb.Append(Keyboard); sb.Append(Mouse); return sb.ToString();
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
            if (zk != lastZones) {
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
            for (int ch = 0; ch < 3; ch++) {
                Rgb[] leds = f.Argb[ch]; int sent = 0, left = leds.Length;
                while (left > 0) {
                    int n = Math.Min(19, left); byte[] p = new byte[64];
                    p[0] = 0xCC; p[1] = (byte)Headers[ch]; int start = sent * 3; p[2] = (byte)(start & 0xFF); p[3] = (byte)(start >> 8); p[4] = (byte)(n * 3);
                    for (int k = 0; k < n; k++) { Rgb c = leds[sent + k]; p[5 + k * 3] = c.G; p[6 + k * 3] = c.R; p[7 + k * 3] = c.B; }   // GRB
                    SendBytes(p); sent += n; left -= n;
                }
            }
        } catch (Exception e) { Log.W("gigabyte apply: " + e.Message); Ok = false; try { s.Dispose(); } catch (Exception) { } }
    }
    public void Close() { try { if (s != null) s.Dispose(); } catch (Exception) { } }
}

static class Http {
    public static string Do(string method, string url, string json, int timeoutMs) {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = timeoutMs; r.ReadWriteTimeout = timeoutMs; r.Proxy = null;
        if (json != null) { byte[] b = Encoding.UTF8.GetBytes(json); r.ContentType = "application/json"; r.ContentLength = b.Length; using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length); }
        using (WebResponse rs = r.GetResponse()) using (StreamReader sr = new StreamReader(rs.GetResponseStream())) return sr.ReadToEnd();
    }
}

// ---------------- Razer Chroma SDK REST (cooperative: Synapse arbitrates) ----------------
class Razer {
    string uri; DateTime lastBeat = DateTime.MinValue, lastTry = DateTime.MinValue; string lastColor = "";
    static int Bgr(Rgb c) { return c.R | (c.G << 8) | (c.B << 16); }
    bool Connect() {
        if ((DateTime.Now - lastTry).TotalSeconds < 30) return false; lastTry = DateTime.Now;
        try {
            string body = "{\"title\":\"MooseNet Light\",\"description\":\"MooseNet lighting engine\",\"author\":{\"name\":\"MooseNet\",\"contact\":\"moosenet.online\"},\"device_supported\":[\"keyboard\",\"mouse\",\"keypad\",\"mousepad\",\"headset\",\"chromalink\"],\"category\":\"application\"}";
            string res = Http.Do("POST", "http://localhost:54235/razer/chromasdk", body, 5000);
            Match m = Regex.Match(res, "\"uri\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) { Log.W("razer: no uri: " + res); return false; }
            uri = m.Groups[1].Value; Log.W("razer: session " + uri); Thread.Sleep(1500); lastColor = ""; return true;
        } catch (Exception e) { Log.W("razer connect: " + e.Message); return false; }
    }
    public void Apply(Rgb c) {
        if (uri == null && !Connect()) return;
        try {
            string key = c.ToString();
            if (key != lastColor) {
                string eff = c.IsBlack ? "{\"effect\":\"CHROMA_NONE\"}" : "{\"effect\":\"CHROMA_STATIC\",\"param\":{\"color\":" + Bgr(c) + "}}";
                foreach (string dev in new string[] { "keypad", "mouse", "keyboard", "mousepad", "headset", "chromalink" }) {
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
        new string[] { "KB", "rgb-per-key-zones", "all" }, new string[] { "MOUSE_WHEEL", "mouse", "wheel" }, new string[] { "MOUSE_LOGO", "mouse", "logo" },
        new string[] { "Z1", "rgb-1-zone", "one" }, new string[] { "Z2", "rgb-2-zone", "one" }, new string[] { "Z2B", "rgb-2-zone", "two" } };
    bool Setup() {
        if ((DateTime.Now - lastTry).TotalSeconds < 30) return false; lastTry = DateTime.Now;
        try {
            string cp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SteelSeries", "SteelSeries Engine 3", "coreProps.json");
            Match m = Regex.Match(File.ReadAllText(cp), "\"address\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) return false; addr = "http://" + m.Groups[1].Value;
            Http.Do("POST", addr + "/game_metadata", "{\"game\":\"" + Game + "\",\"game_display_name\":\"MooseNet Light\",\"developer\":\"MooseNet\",\"deinitialize_timer_length_ms\":60000}", 4000);
            foreach (string[] h in Handlers) {
                string b = "{\"game\":\"" + Game + "\",\"event\":\"" + h[0] + "\",\"min_value\":0,\"max_value\":100,\"icon_id\":0,\"value_optional\":true,\"handlers\":[{\"device-type\":\"" + h[1] + "\",\"zone\":\"" + h[2] + "\",\"mode\":\"context-color\",\"context-frame-key\":\"zone-color\"}]}";
                try { Http.Do("POST", addr + "/bind_game_event", b, 4000); Log.W("steelseries: bound " + h[0]); } catch (Exception e) { Log.W("steelseries: bind " + h[0] + " failed: " + e.Message); }
            }
            bound = true; last = ""; return true;
        } catch (Exception e) { Log.W("steelseries setup: " + e.Message); return false; }
    }
    public void Apply(Rgb kb, Rgb mouse) {
        if (!bound && !Setup()) return;
        string key = kb.ToString() + mouse;
        if (key == last && (DateTime.Now - lastSend).TotalSeconds < 10) return;
        try {
            counter = (counter % 99) + 1;
            foreach (string[] h in Handlers) {
                Rgb c = h[0] == "KB" ? kb : mouse;
                string b = "{\"game\":\"" + Game + "\",\"event\":\"" + h[0] + "\",\"data\":{\"value\":" + counter + ",\"frame\":{\"zone-color\":{\"red\":" + c.R + ",\"green\":" + c.G + ",\"blue\":" + c.B + "}}}}";
                try { Http.Do("POST", addr + "/game_event", b, 3000); } catch (Exception) { }
            }
            last = key; lastSend = DateTime.Now;
        } catch (Exception e) { Log.W("steelseries: " + e.Message); bound = false; }
    }
    public void Release() { if (!bound) return; try { Http.Do("POST", addr + "/stop_game", "{\"game\":\"" + Game + "\"}", 3000); Log.W("steelseries: released"); } catch (Exception) { } bound = false; }
}

// ---------------- scenes ----------------
static class Scenes {
    public static readonly string[] Names = { "neon", "deep", "emerald", "ocean", "violet", "static", "off" };
    // palette, animation: 0 static, 1 breathe, 2 drift
    public static Rgb[] Palette(string scene, string color, out int anim) {
        anim = 2;
        switch (scene) {
            case "neon": return new Rgb[] { Rgb.Hex("8A2BFF"), Rgb.Hex("00E5FF"), Rgb.Hex("00FF88") };
            case "deep": anim = 2; return new Rgb[] { Rgb.Hex("3A0CA3"), Rgb.Hex("0B3D91"), Rgb.Hex("005F49") };
            case "emerald": anim = 1; return new Rgb[] { Rgb.Hex("00FF80"), Rgb.Hex("00B060"), Rgb.Hex("00BFFF") };
            case "ocean": return new Rgb[] { Rgb.Hex("0064FF"), Rgb.Hex("00B1FF"), Rgb.Hex("001BB1") };
            case "violet": anim = 1; return new Rgb[] { Rgb.Hex("9000EA"), Rgb.Hex("6A00FF"), Rgb.Hex("B300FF") };
            case "static": anim = 0; Rgb c = Rgb.Hex(color); return new Rgb[] { c, c, c };
            case "red": anim = 1; return new Rgb[] { Rgb.Hex("FF1020"), Rgb.Hex("FF0000"), Rgb.Hex("B00000") };
            default: anim = 0; return new Rgb[] { new Rgb(0, 0, 0), new Rgb(0, 0, 0), new Rgb(0, 0, 0) };
        }
    }
    static Rgb Ring(Rgb[] p, double pos) {   // pos in [0,1) around the palette ring
        pos = pos - Math.Floor(pos); double x = pos * p.Length; int i = (int)x % p.Length; return Rgb.Lerp(p[i], p[(i + 1) % p.Length], x - Math.Floor(x));
    }
    public static Frame Build(Rgb[] p, int anim, double t, double bright, bool animate) {
        Frame f = new Frame(); if (!animate) anim = 0;
        double k = bright; if (anim == 1) k *= 0.55 + 0.45 * (0.5 + 0.5 * Math.Sin(t * 2 * Math.PI / 7.0));   // breathe, 7 s
        double drift = anim == 2 ? t / 40.0 : 0;                                                                // drift, 40 s per loop
        for (int i = 0; i < f.Zones.Length; i++) f.Zones[i] = p[i % p.Length].Scale(bright);                   // static zones change only on scene change
        for (int ch = 0; ch < 3; ch++) for (int l = 0; l < 120; l++) f.Argb[ch][l] = Ring(p, drift + l / 30.0 + ch / 3.0).Scale(k);
        f.Razer = Ring(p, drift + 0.0).Scale(k); f.Keyboard = Ring(p, drift + 0.33).Scale(k); f.Mouse = Ring(p, drift + 0.66).Scale(k);
        return f;
    }
}

static class LightMain {
    static Dictionary<string, string> Kv(string path) {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try { foreach (string l in File.ReadAllLines(path)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        return d;
    }
    static string G(Dictionary<string, string> d, string k, string def) { string v; return d.TryGetValue(k, out v) && v.Length > 0 ? v : def; }

    [STAThread]
    static void Main(string[] args) {
        bool first; Mutex mx = new Mutex(true, "MooseNetLight", out first); if (!first) return;
        string ctl = Log.P("state", "light.txt");
        if (!File.Exists(ctl)) File.WriteAllText(ctl, "enabled=1\r\nscene=neon\r\ncolor=#00E5FF\r\nbrightness=60\r\nanim=1\r\n");
        Log.W("start");
        Gigabyte gb = new Gigabyte(); gb.Open();
        Razer rz = new Razer(); SteelSeries ss = new SteelSeries();
        DateTime t0 = DateTime.Now, lastOpen = DateTime.Now; string lastKey = "", lastMode = ""; bool released = false;
        while (true) {
            Dictionary<string, string> c = Kv(ctl);
            if (G(c, "quit", "0") == "1") break;
            bool enabled = G(c, "enabled", "1") == "1";
            if (!enabled) {
                if (!released) { rz.Release(); ss.Release(); released = true; Log.W("disabled: released Razer + SteelSeries (their own profiles return)"); WriteStatus("disabled", "-"); }
                Thread.Sleep(2000); continue;
            }
            released = false;
            string scene = G(c, "scene", "neon"), mode = "scene";
            bool overnight = File.Exists(Path.Combine(Path.GetDirectoryName(Log.Root), "node", "ops", "control", "OVERNIGHT")) || File.Exists(Log.P("state", "override.txt.pre-overnight"));
            Dictionary<string, string> fan = Kv(Log.P("state", "status.txt"));
            if (overnight) { scene = "off"; mode = "overnight"; }
            if (G(fan, "mode", "") == "EMERGENCY") { scene = "red"; mode = "fan-emergency"; }
            int bri; if (!int.TryParse(G(c, "brightness", "60"), out bri)) bri = 60;
            int anim; Rgb[] pal = Scenes.Palette(scene, G(c, "color", "#00E5FF"), out anim);
            double t = (DateTime.Now - t0).TotalSeconds;
            Frame f = Scenes.Build(pal, anim, t, Math.Max(0, Math.Min(100, bri)) / 100.0, G(c, "anim", "1") == "1");
            string key = f.Key();
            if (key != lastKey) {
                if (!gb.Ok && (DateTime.Now - lastOpen).TotalSeconds > 60) { lastOpen = DateTime.Now; gb.Open(); }
                gb.Apply(f);
                lastKey = key;
            }
            rz.Apply(f.Razer); ss.Apply(f.Keyboard, f.Mouse);
            if (mode + scene != lastMode) { Log.W("mode=" + mode + " scene=" + scene + " brightness=" + bri); lastMode = mode + scene; }
            WriteStatus(mode, scene, gb.Ok);
            Thread.Sleep(anim == 0 || scene == "off" ? 1000 : 100);
        }
        rz.Release(); ss.Release(); gb.Close(); Log.W("stop"); GC.KeepAlive(mx);
    }
    static DateTime lastStatus = DateTime.MinValue;
    static void WriteStatus(string mode, string scene) { WriteStatus(mode, scene, false); }
    static void WriteStatus(string mode, string scene, bool gb) {
        if ((DateTime.Now - lastStatus).TotalSeconds < 3) return; lastStatus = DateTime.Now;
        try { File.WriteAllText(Log.P("state", "light-status.txt"), "mode=" + mode + "\r\nscene=" + scene + "\r\nmobo=" + (gb ? "ok" : "no") + "\r\nupdated=" + DateTime.UtcNow.ToString("o") + "\r\n"); } catch (Exception) { }
    }
}
