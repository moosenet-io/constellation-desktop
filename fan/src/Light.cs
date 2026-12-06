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
    public Rgb[][] Ram = { new Rgb[10], new Rgb[10] }; public Rgb RamFallback;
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
    static double[][] sparkle = { new double[120], new double[120], new double[120] };
    // Build a frame. master = 0..1 (scene brightness already folded in). Speeds 0..1 map to slow periods (nothing fast).
    public static Frame Build(Scene s, Rgb[] pal, double t, double master, bool animate) {
        Frame f = new Frame(); string a = animate ? s.Anim : "static"; double sp = Math.Max(0, Math.Min(1, s.Speed));
        int[] ring = { 1, 2, 3, 2 };   // palette walk for moving scenes (skip the near-black shadow slot)
        double k = master;
        if (a == "breathe" || a == "ripple-on-key") k *= 0.55 + 0.45 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * t / (4 + (1 - sp) * 10)));
        for (int i = 0; i < f.Zones.Length; i++) f.Zones[i] = pal[s.Zones[i % s.Zones.Length]].Scale(master);   // static zones: change only with the scene
        double drift = (a == "gradient-drift") ? Phase(t, 15 + (1 - sp) * 60) : 0;
        for (int ch = 0; ch < 3; ch++) {
            Rgb baseC = pal[s.Argb[ch]];
            for (int l = 0; l < 120; l++) {
                Rgb c;
                switch (a) {
                    case "gradient-drift": c = Ring(pal, ring, drift + l / 40.0 + ch / 3.0).Scale(k); break;
                    case "wave": { double w = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (l / 30.0 - t / (3 + (1 - sp) * 9))); c = Rgb.Lerp(pal[1], baseC, w).Scale(k); break; }
                    case "comet": {
                        double head = Phase(t, 2 + (1 - sp) * 8) * 40; double d = head - (l % 40); if (d < 0) d += 40;
                        double tail = d < 10 ? 1 - d / 10 : 0; c = Rgb.Lerp(pal[1].Scale(0.6), pal[3], tail).Scale(k); break; }
                    case "sparkle": {
                        double v = sparkle[ch][l] * 0.85; if (rnd.NextDouble() < 0.004 + sp * 0.01) v = 1; sparkle[ch][l] = v;
                        c = Rgb.Lerp(baseC.Scale(0.7), pal[3], v).Scale(k); break; }
                    default: c = baseC.Scale(k); break;
                }
                f.Argb[ch][l] = c;
            }
        }
        for (int st = 0; st < 2; st++) for (int l = 0; l < 10; l++) f.Ram[st][l] = f.Argb[st][l * 3 + st * 5];   // RAM follows the ARGB pattern (stick 2 offset)
        f.RamFallback = (s.HasFallback ? s.RamFallback : pal[2]).Scale(master);
        double pt = (a == "gradient-drift" || a == "wave") ? Phase(t, 20 + (1 - sp) * 40) : 0;
        f.Razer = (pt > 0 ? Rgb.Lerp(pal[s.Pad], pal[2], 0.5 + 0.5 * Math.Sin(2 * Math.PI * pt)) : pal[s.Pad]).Scale(k);
        f.Keyboard = (pt > 0 ? Rgb.Lerp(pal[s.Kb], pal[1], 0.5 + 0.5 * Math.Sin(2 * Math.PI * (pt + 0.33))) : pal[s.Kb]).Scale(k);
        f.Mouse = (pt > 0 ? Rgb.Lerp(pal[s.Mouse], pal[3], 0.5 + 0.5 * Math.Sin(2 * Math.PI * (pt + 0.66))) : pal[s.Mouse]).Scale(k);
        return f;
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
    static Dictionary<string, string> Kv(string path) {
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
        bool first; Mutex mx = new Mutex(true, "MooseNetLight", out first); if (!first) return;
        string ctl = Log.P("state", "light.txt");
        if (!File.Exists(ctl)) File.WriteAllText(ctl, "enabled=1\r\nscene=neon\r\ncolor=#00E5FF\r\nbrightness=60\r\nanim=1\r\nevents=1\r\ngame_scene=auto\r\n");
        Log.W("start"); Scenes.Load();
        Gigabyte gb = new Gigabyte(); gb.Open();
        Razer rz = new Razer(); SteelSeries ss = new SteelSeries();
        RamDev ram = new RamDev(); if (G(Kv(ctl), "ram", "1") == "1") ram.Open();
        DateTime t0 = DateTime.Now, lastOpen = DateTime.Now, lastLoad = DateTime.Now, lastGameCheck = DateTime.MinValue, eventUntil = DateTime.MinValue;
        string lastKey = "", lastMode = "", eventScene = "", lastState = "", gameScene = ""; bool released = false, wasGame = false;
        while (true) {
            Dictionary<string, string> c = Kv(ctl);
            if (G(c, "quit", "0") == "1") break;
            if ((DateTime.Now - lastLoad).TotalSeconds > 30) { Scenes.Load(); lastLoad = DateTime.Now; }
            if (G(c, "enabled", "1") != "1") {
                if (!released) { rz.Release(); ss.Release(); released = true; Log.W("disabled: released Razer + SteelSeries (their own profiles return)"); WriteStatus("disabled", "-", gb.Ok, true); }
                Thread.Sleep(2000); continue;
            }
            released = false;
            string scene = G(c, "scene", "neon"), mode = "scene"; bool events = G(c, "events", "1") == "1";
            // presence (tray): building / game mode -> events
            string pj = ""; try { pj = File.ReadAllText(NodeCtl(".presence.json")); } catch (Exception) { }
            string st = PresenceField(pj, "state"); bool game = PresenceField(pj, "game_mode") == "true";
            if ((DateTime.Now - lastGameCheck).TotalSeconds > 10) { lastGameCheck = DateTime.Now; gameScene = GameScene(); }
            if (gameScene != "") game = true;
            if (events) {
                if (lastState == "building" && st == "idle") { eventScene = "build-done"; eventUntil = DateTime.Now.AddSeconds(8); }
                if (game && !wasGame) { eventScene = "game-launch"; eventUntil = DateTime.Now.AddSeconds(8); }
            }
            lastState = st; wasGame = game;
            if (game) { string gs = G(c, "game_scene", "auto"); if (gs == "auto" && gameScene != "") { scene = gameScene; mode = "game"; } else if (gs != "auto" && gs != "keep") { scene = gs; mode = "game"; } }
            if (DateTime.Now < eventUntil) { scene = eventScene; mode = "event"; }
            if (events && G(c, "build_scene", "0") == "1" && st == "building" && mode == "scene") { scene = "build-running"; mode = "event"; }
            if (File.Exists(NodeCtl("OVERNIGHT")) || File.Exists(Log.P("state", "override.txt.pre-overnight"))) { scene = "off"; mode = "overnight"; }
            if (G(Kv(Log.P("state", "status.txt")), "mode", "") == "EMERGENCY") { scene = Scenes.Lib.ContainsKey("fan-emergency") ? "fan-emergency" : "off"; mode = "fan-emergency"; }
            int bri; if (!int.TryParse(G(c, "brightness", "60"), out bri)) bri = 60;
            Scene sc = Scenes.Get(scene, G(c, "color", "#00E5FF"));
            Rgb[] pal = sc.Source == "runtime-wallpaper" ? Wallpaper.Palette(sc.Pal) : sc.Pal;
            double master = Math.Min(1.0, (Math.Max(0, Math.Min(100, bri)) / 100.0) * (sc.Bright / 0.22));
            if (mode == "fan-emergency") master = Math.Max(master, 0.5);
            double t = (DateTime.Now - t0).TotalSeconds;
            Frame f = Scenes.Build(sc, pal, t, master, G(c, "anim", "1") == "1");
            string key = f.Key();
            if (key != lastKey) {
                if (!gb.Ok && (DateTime.Now - lastOpen).TotalSeconds > 60) { lastOpen = DateTime.Now; gb.Open(); }
                gb.Apply(f); lastKey = key;
            }
            rz.Apply(f.Razer); ss.Apply(f.Keyboard, f.Mouse);
            // RAM: full per-LED scene only when the bus is quiet (no game, no heavy load, not overnight); otherwise one
            // steady colour (ram_busy=static, default) or off (ram_busy=off). Animated frames are rate-limited to 4/s.
            if (G(c, "ram", "1") == "1" && ram.Ok) {
                double loadW; double.TryParse(G(Kv(Log.P("state", "status.txt")), "load_w", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out loadW);
                bool busy = game || loadW >= double.Parse(G(c, "ram_busy_w", "250"), CultureInfo.InvariantCulture);
                if (mode == "overnight" || scene == "off") ram.Apply(new Rgb[][] { new Rgb[10], new Rgb[10] }, 0);
                else if (busy || mode == "fan-emergency") {
                    Rgb fc = G(c, "ram_busy", "static") == "off" ? new Rgb(0, 0, 0) : (mode == "fan-emergency" ? f.Ram[0][0] : f.RamFallback);
                    Rgb[] one = new Rgb[10]; for (int i = 0; i < 10; i++) one[i] = fc; ram.Apply(new Rgb[][] { one, one }, 0);
                } else ram.Apply(f.Ram, 0.25);
            }
            if (mode + scene != lastMode) { Log.W("mode=" + mode + " scene=" + scene + " brightness=" + bri); lastMode = mode + scene; }
            WriteStatus(mode, scene, gb.Ok, false);
            Thread.Sleep(sc.Anim == "static" || scene == "off" ? 1000 : 100);
        }
        rz.Release(); ss.Release(); gb.Close(); ram.Close(); Log.W("stop"); GC.KeepAlive(mx);
    }
    static DateTime lastStatus = DateTime.MinValue;
    static void WriteStatus(string mode, string scene, bool gb, bool force) {
        if (!force && (DateTime.Now - lastStatus).TotalSeconds < 3) return; lastStatus = DateTime.Now;
        string name = scene; Scene s; if (Scenes.Lib.TryGetValue(scene, out s)) name = s.Name;
        try { File.WriteAllText(Log.P("state", "light-status.txt"), "mode=" + mode + "\r\nscene=" + name + "\r\nscene_id=" + scene + "\r\nmobo=" + (gb ? "ok" : "no") + "\r\nupdated=" + DateTime.UtcNow.ToString("o") + "\r\n"); } catch (Exception) { }
    }
}
