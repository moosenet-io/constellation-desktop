// Philips Hue, native (CLIP v1 on the LAN). Runs the Elgato Hue plugin's keys (com.elgato.philips-hue.*) with their saved
// settings, plus MooseNet Hue keys (net.moosenet.hue {op, target, value}) with live state, scene previews, moods and routines.
// The bridge app key lives in fan\state\hue.txt (never logged). C# 5 only.
//   op: toggle | bri (value = step %) | briset (value %) | color (hex) | ct (kelvin) | scene (id) | mood (name) | random |
//       effect (colorloop toggle) | alert | allon | alloff | routine (name) | sync (PC lighting follow toggle)
//   target: g-<group> | l-<light> | all
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

static class HueNative {
    public static string FanRoot = "", NodeRoot = "";
    static string Cfg { get { return Path.Combine(FanRoot, "state", "hue.txt"); } }
    static JavaScriptSerializer Js = new JavaScriptSerializer();
    static string ip = "", key = "", bridgeId = ""; static DateTime loaded = DateTime.MinValue;
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    public static string Status = "";
    public static bool Handles(DAction a) { return a != null && a.Uuid != null && (a.Uuid.StartsWith("com.elgato.philips-hue") || a.Uuid == "net.moosenet.hue.pair" || a.Uuid == "net.moosenet.hue"); }
    public static bool Paired { get { Load(); return ip != "" && key != ""; } }
    static void Load() {
        if ((DateTime.Now - loaded).TotalSeconds < 5) return; loaded = DateTime.Now;
        try { foreach (string l in File.ReadAllLines(Cfg)) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i), v = l.Substring(i + 1).Trim();
                if (k == "ip") ip = v; else if (k == "key") key = v; else if (k == "bridge") bridgeId = v; } } catch (Exception) { }
    }
    static void Save() { try { File.WriteAllLines(Cfg, new[] { "bridge=" + bridgeId, "ip=" + ip, "key=" + key }); } catch (Exception) { } loaded = DateTime.MinValue; }
    static string Http(string method, string url, string body, int timeoutMs) {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = timeoutMs; r.ReadWriteTimeout = timeoutMs; r.Proxy = null;
        if (body != null) { byte[] b = Encoding.UTF8.GetBytes(body); r.ContentType = "application/json"; r.ContentLength = b.Length; using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length); }
        using (WebResponse w = r.GetResponse()) using (StreamReader sr = new StreamReader(w.GetResponseStream())) return sr.ReadToEnd();
    }
    static bool Discover(string wantId) {
        Load();
        if (ip != "") { try { if (Http("GET", "http://" + ip + "/api/config", null, 2500).Contains("bridgeid")) return true; } catch (Exception) { } }
        try {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            object[] list = Js.Deserialize<object[]>(Http("GET", "https://discovery.meethue.com/", null, 6000));
            foreach (object o in list) { Dictionary<string, object> d = o as Dictionary<string, object>; if (d == null) continue;
                string id = Convert.ToString(d["id"]), addr = Convert.ToString(d["internalipaddress"]);
                if (string.IsNullOrEmpty(wantId) || string.Equals(id, wantId, StringComparison.OrdinalIgnoreCase) || list.Length == 1) { ip = addr; bridgeId = id; Save(); Status = "bridge found"; return true; } }
            Status = "bridge not found on the network";
        } catch (Exception e) { Status = "discovery failed: " + e.Message; }
        return false;
    }
    public static string Pair() {
        if (!Discover(bridgeId)) return Status;
        try {
            string resp = Http("POST", "http://" + ip + "/api", "{\"devicetype\":\"moosenet_deck#dork-slayer\"}", 4000);
            if (resp.Contains("\"username\"")) { int i = resp.IndexOf("\"username\"") + 10; i = resp.IndexOf('"', i + 1) + 1; key = resp.Substring(i, resp.IndexOf('"', i) - i); Save(); Status = "paired"; return "Paired with the Hue bridge."; }
            if (resp.Contains("link button")) { Status = "press the bridge button"; return "Press the round link button on the Hue bridge, then tap Pair again within 30 s."; }
            Status = "pair: unexpected reply"; return Status;
        } catch (Exception e) { Status = "pair failed: " + e.Message; return Status; }
    }
    static string Api(string path) { return "http://" + ip + "/api/" + key + "/" + path; }
    static string Put(string path, string body) { try { return Http("PUT", Api(path), body, 3000); } catch (Exception e) { Status = "hue: " + e.Message; loaded = DateTime.MinValue; return ""; } }
    // ---------------- scope (operator 2026-12-08): moods/scenes/sync/routines drive the MAIN room only.
    // The bedroom joins "all" only when bedroom_integration=on in fan\state\hue-scope.ini (default off).
    // Explicit targets (g-<id>, l-<id>) from bedroom pages are always honoured.
    static DateTime scopeAt = DateTime.MinValue; static bool bedroomIn; static string mainGroup = "1";
    static void ScopeLoad() {
        if ((DateTime.Now - scopeAt).TotalSeconds < 10) return; scopeAt = DateTime.Now; bool b = false; string mg = "1";
        try { foreach (string l in File.ReadAllLines(Path.Combine(FanRoot, "state", "hue-scope.ini"))) { int i = l.IndexOf('='); if (i <= 0) continue; string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim().ToLowerInvariant();
            if (k == "main_group" && v.Length > 0) mg = v; else if (k == "bedroom_integration") b = v == "on" || v == "1" || v == "true"; } } catch (Exception) { }
        bedroomIn = b; mainGroup = mg;
    }
    public static bool BedroomIn() { ScopeLoad(); return bedroomIn; }
    public static string Scope(string target) { ScopeLoad(); return (target == "all" && !bedroomIn) ? "g-" + mainGroup : target; }
    static string StatePath(string target) {
        target = Scope(target);
        if (target == "all") return "groups/0/action";
        if (target.StartsWith("l-")) return "lights/" + target.Substring(2) + "/state";
        return "groups/" + (target.Length > 2 ? target.Substring(2) : "0") + "/action";
    }

    // ---------------- live inventory (polled from the deck loop, network on a worker) ----------------
    public class Light { public string Id, Name; public bool On, Reach; public int Bri; public Color Col; public bool Loop; }
    public class Group { public string Id, Name, Type; public string[] Lights = new string[0]; public bool AnyOn, AllOn; public int Bri; }
    public class SceneInfo { public string Id, Name, Group; public Color[] Cols; }
    public static Dictionary<string, Light> Lights = new Dictionary<string, Light>();
    public static Dictionary<string, Group> Groups = new Dictionary<string, Group>();
    public static Dictionary<string, SceneInfo> Scenes = new Dictionary<string, SceneInfo>();
    static DateTime pollAt = DateTime.MinValue, scenesAt = DateTime.MinValue; static volatile bool polling;
    public static void Poll() {
        if (!Paired || polling || (DateTime.Now - pollAt).TotalSeconds < 2) return; pollAt = DateTime.Now; polling = true;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                Dictionary<string, object> L = Js.Deserialize<Dictionary<string, object>>(Http("GET", Api("lights"), null, 2500));
                Dictionary<string, Light> nl = new Dictionary<string, Light>();
                foreach (KeyValuePair<string, object> kv in L) { Dictionary<string, object> v = kv.Value as Dictionary<string, object>; if (v == null) continue; Dictionary<string, object> st = (Dictionary<string, object>)v["state"];
                    Light l = new Light { Id = kv.Key, Name = Convert.ToString(v["name"]), On = Convert.ToBoolean(st["on"]), Reach = !st.ContainsKey("reachable") || Convert.ToBoolean(st["reachable"]), Bri = st.ContainsKey("bri") ? Convert.ToInt32(st["bri"]) : 254 };
                    l.Col = StateColor(st); l.Loop = st.ContainsKey("effect") && Convert.ToString(st["effect"]) == "colorloop"; nl[l.Id] = l; }
                Lights = nl;
                Dictionary<string, object> G = Js.Deserialize<Dictionary<string, object>>(Http("GET", Api("groups"), null, 2500));
                Dictionary<string, Group> ng = new Dictionary<string, Group>();
                foreach (KeyValuePair<string, object> kv in G) { Dictionary<string, object> v = kv.Value as Dictionary<string, object>; if (v == null) continue;
                    Group g = new Group { Id = kv.Key, Name = Convert.ToString(v["name"]), Type = Convert.ToString(v["type"]) };
                    System.Collections.ArrayList ls = v["lights"] as System.Collections.ArrayList; if (ls != null) g.Lights = ls.Cast<object>().Select(o => Convert.ToString(o)).ToArray();
                    Dictionary<string, object> st = v["state"] as Dictionary<string, object>; if (st != null) { g.AnyOn = Convert.ToBoolean(st["any_on"]); g.AllOn = Convert.ToBoolean(st["all_on"]); }
                    Dictionary<string, object> ac = v["action"] as Dictionary<string, object>; g.Bri = ac != null && ac.ContainsKey("bri") ? Convert.ToInt32(ac["bri"]) : 254; ng[g.Id] = g; }
                Groups = ng;
                if ((DateTime.Now - scenesAt).TotalMinutes > 10) { scenesAt = DateTime.Now;
                    Dictionary<string, object> S = Js.Deserialize<Dictionary<string, object>>(Http("GET", Api("scenes"), null, 4000));
                    Dictionary<string, SceneInfo> ns = new Dictionary<string, SceneInfo>();
                    foreach (KeyValuePair<string, object> kv in S) { Dictionary<string, object> v = kv.Value as Dictionary<string, object>; if (v == null) continue;
                        SceneInfo si; Scenes.TryGetValue(kv.Key, out si); if (si == null) si = new SceneInfo { Id = kv.Key };
                        si.Name = Convert.ToString(v["name"]); si.Group = v.ContainsKey("group") ? Convert.ToString(v["group"]) : ""; ns[kv.Key] = si; }
                    Scenes = ns; }
                // scene colour previews: fetched lazily, a few per poll
                int n = 0; foreach (SceneInfo si in Scenes.Values.Where(x => x.Cols == null).Take(3)) { n++;
                    try { Dictionary<string, object> d = Js.Deserialize<Dictionary<string, object>>(Http("GET", Api("scenes/" + si.Id), null, 2500)); Dictionary<string, object> ls = d["lightstates"] as Dictionary<string, object>;
                        si.Cols = ls == null ? new Color[0] : ls.Values.Select(o => StateColor((Dictionary<string, object>)o)).ToArray(); } catch (Exception) { si.Cols = new Color[0]; } }
                Status = "ok";
            } catch (Exception e) { Status = "hue: " + e.Message; } finally { polling = false; }
        });
    }
    static Color StateColor(Dictionary<string, object> st) {
        try {
            if (st.ContainsKey("on") && !Convert.ToBoolean(st["on"])) return Color.FromArgb(40, 40, 46);
            string cm = st.ContainsKey("colormode") ? Convert.ToString(st["colormode"]) : (st.ContainsKey("xy") ? "xy" : st.ContainsKey("ct") ? "ct" : "");
            if (cm == "xy" && st.ContainsKey("xy")) { System.Collections.ArrayList xy = (System.Collections.ArrayList)st["xy"]; return XyToRgb(Convert.ToDouble(xy[0], IC), Convert.ToDouble(xy[1], IC)); }
            if (cm == "ct" && st.ContainsKey("ct")) return KelvinToRgb(1000000.0 / Convert.ToInt32(st["ct"]));
            if (cm == "hs" && st.ContainsKey("hue")) { double h = Convert.ToInt32(st["hue"]) / 65535.0 * 360, s = (st.ContainsKey("sat") ? Convert.ToInt32(st["sat"]) : 254) / 254.0; return Hsv(h, s, 1); }
        } catch (Exception) { }
        return Color.FromArgb(255, 214, 160);
    }
    public static Color XyToRgb(double x, double y) {
        double Y = 1, X = Y / Math.Max(0.0001, y) * x, Z = Y / Math.Max(0.0001, y) * (1 - x - y);
        double r = X * 1.656492 - Y * 0.354851 - Z * 0.255038, g = -X * 0.707196 + Y * 1.655397 + Z * 0.036152, b = X * 0.051713 - Y * 0.121364 + Z * 1.011530;
        double m = Math.Max(r, Math.Max(g, b)); if (m > 1) { r /= m; g /= m; b /= m; }
        Func<double, int> gc = delegate (double c) { c = Math.Max(0, c); c = c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055; return Math.Max(0, Math.Min(255, (int)(c * 255))); };
        return Color.FromArgb(gc(r), gc(g), gc(b));
    }
    public static Color KelvinToRgb(double k) {
        double t = k / 100, r, g, b;
        if (t <= 66) { r = 255; g = 99.47 * Math.Log(t) - 161.12; b = t <= 19 ? 0 : 138.52 * Math.Log(t - 10) - 305.04; }
        else { r = 329.70 * Math.Pow(t - 60, -0.1332); g = 288.12 * Math.Pow(t - 60, -0.0755); b = 255; }
        Func<double, int> c = delegate (double v) { return Math.Max(0, Math.Min(255, (int)v)); }; return Color.FromArgb(c(r), c(g), c(b));
    }
    static Color Hsv(double h, double s, double v) { int i = (int)(h / 60) % 6; double f = h / 60 - Math.Floor(h / 60), p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
        double r, g, b; switch (i) { case 0: r = v; g = t; b = p; break; case 1: r = q; g = v; b = p; break; case 2: r = p; g = v; b = t; break; case 3: r = p; g = q; b = v; break; case 4: r = t; g = p; b = v; break; default: r = v; g = p; b = q; break; }
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255)); }
    static string XyJson(string hex) { double x, y; Xy(hex, out x, out y); return string.Format(IC, "[{0:0.0000},{1:0.0000}]", x, y); }
    static void Xy(string hex, out double x, out double y) {   // sRGB -> CIE xy (Philips' wide-gamut formula)
        int v = int.Parse(hex.TrimStart('#'), NumberStyles.HexNumber); double r = ((v >> 16) & 255) / 255.0, g = ((v >> 8) & 255) / 255.0, b = (v & 255) / 255.0;
        Func<double, double> gm = delegate (double c) { return c > 0.04045 ? Math.Pow((c + 0.055) / 1.055, 2.4) : c / 12.92; }; r = gm(r); g = gm(g); b = gm(b);
        double X = r * 0.664511 + g * 0.154324 + b * 0.162028, Y = r * 0.283881 + g * 0.668433 + b * 0.047685, Z = r * 0.000088 + g * 0.072310 + b * 0.986039, s = X + Y + Z;
        if (s <= 0) { x = 0.3127; y = 0.3290; } else { x = X / s; y = Y / s; }
    }
    public static string[] LightsOf(string target) {
        target = Scope(target);
        if (target.StartsWith("l-")) return new[] { target.Substring(2) };
        Group g; if (target != "all" && Groups.TryGetValue(target.Length > 2 ? target.Substring(2) : "0", out g)) return g.Lights;
        return Lights.Keys.ToArray();
    }
    public static bool IsOn(string target) { if (target.StartsWith("l-")) { Light l; return Lights.TryGetValue(target.Substring(2), out l) && l.On; } Group g; if (target == "all") return Lights.Values.Any(x => x.On); return Groups.TryGetValue(target.Substring(2), out g) && g.AnyOn; }
    public static int BriPct(string target) { string[] ls = LightsOf(target); Light l; int s = 0, n = 0; foreach (string id in ls) if (Lights.TryGetValue(id, out l) && l.On) { s += l.Bri; n++; } return n == 0 ? 0 : (int)Math.Round(s / (double)n / 2.54); }
    public static Color[] ColorsOf(string target) { Light l; return LightsOf(target).Where(id => Lights.ContainsKey(id)).Select(id => { l = Lights[id]; return l.Col; }).ToArray(); }
    public static string NameOf(string target) { if (target == "all") return "All lights"; Light l; Group g; if (target.StartsWith("l-")) return Lights.TryGetValue(target.Substring(2), out l) ? l.Name : target; return Groups.TryGetValue(target.Length > 2 ? target.Substring(2) : "", out g) ? g.Name : target; }

    // ---------------- moods: multi-colour palettes spread across the target's bulbs ----------------
    public static readonly Dictionary<string, string[]> Moods = new Dictionary<string, string[]> {
        { "aurora", new[] { "#16E0A0", "#2B7BFF", "#8A3BFF", "#1FD0C8", "#5B2BD8" } }, { "sunset", new[] { "#FF5E3A", "#FF9A3C", "#FF2E63", "#FFC15E", "#C8326E" } },
        { "ocean", new[] { "#0077FF", "#00C2D1", "#1A3DFF", "#00E5FF", "#0A5CAD" } }, { "neon", new[] { "#FF2BD6", "#2BE7DF", "#934BFF", "#FF2B6E", "#4BFFB0" } },
        { "forest", new[] { "#2E8B3A", "#9ACD32", "#1F6B3A", "#C8D96F", "#3FA060" } }, { "ember", new[] { "#FF4500", "#FF7A1A", "#C81E00", "#FFAA33", "#8B1A00" } },
        { "galaxy", new[] { "#3A0CA3", "#7209B7", "#F72585", "#4361EE", "#4CC9F0" } }, { "cyberpunk", new[] { "#FCEE0A", "#00F0FF", "#FF003C", "#9D00FF", "#00F0FF" } },
        { "holiday", new[] { "#E3001B", "#0B8A3B", "#FFFFFF", "#E3001B", "#0B8A3B" } }, { "halloween", new[] { "#FF6A00", "#7A00FF", "#FF6A00", "#2BFF4A", "#7A00FF" } },
        { "valentine", new[] { "#FF2E63", "#FF7AA2", "#C2185B", "#FF4D6D", "#FFB3C6" } }, { "colony", new[] { "#799143", "#E5D588", "#344122", "#B5A642", "#799143" } } };
    public static string[] PaletteOf(string mood) { string[] p; if (mood == "pc") return PcPalette(); return Moods.TryGetValue(mood, out p) ? p : Moods["aurora"]; }
    static string[] PcPalette() { string[] p = (DeckCanvas.Pal ?? "").Split(','); return p.Length >= 3 && p[0].Length == 6 ? p.Select(x => "#" + x).ToArray() : Moods["neon"]; }
    static void ApplyPalette(string target, string[] pal, int transitionDs, int bri) {
        string[] ls = LightsOf(target); for (int i = 0; i < ls.Length; i++) Put("lights/" + ls[i] + "/state", "{\"on\":true,\"effect\":\"none\",\"xy\":" + XyJson(pal[i % pal.Length]) + (bri > 0 ? ",\"bri\":" + bri : "") + ",\"transitiontime\":" + transitionDs + "}");
    }

    // ---------------- routines (one at a time; tapping the running routine stops it) ----------------
    public static string Routine = ""; public static DateTime RoutineStart; public static double RoutineMinutes; static int routineGen; public static bool Sync;
    public static readonly string[] RoutineNames = { "wake", "winddown", "movie", "focus", "party", "candle", "storm", "circadian", "goodnight", "away", "sunset", "sync" };
    static void StartRoutine(string name) {
        if (name == "sync") { Sync = !Sync; Status = Sync ? "following PC lighting" : "sync off"; return; }
        if (Routine == name) { Routine = ""; routineGen++; Put(StatePath("all"), "{\"effect\":\"none\"}"); return; }
        int gen = ++routineGen; Routine = name; RoutineStart = DateTime.Now; RoutineMinutes = 0;
        new Thread(delegate () {
            try {
                Func<bool> alive = delegate { return gen == routineGen; };
                switch (name) {
                    case "wake": RoutineMinutes = 30;   // bedroom sunrise: deep amber -> daylight over 30 min
                        Put("groups/2/action", "{\"on\":true,\"bri\":1,\"ct\":500,\"transitiontime\":0}"); Thread.Sleep(1500);
                        Put("groups/2/action", "{\"bri\":254,\"ct\":233,\"transitiontime\":18000}"); Wait(gen, 30 * 60); break;
                    case "winddown": RoutineMinutes = 20;   // everything to dim warm over 20 min, then off
                        Put(StatePath("all"), "{\"on\":true,\"effect\":\"none\",\"ct\":454,\"bri\":120,\"transitiontime\":50}"); Thread.Sleep(6000);
                        Put(StatePath("all"), "{\"bri\":1,\"ct\":500,\"transitiontime\":12000}"); if (Wait(gen, 20 * 60)) Put(StatePath("all"), "{\"on\":false,\"transitiontime\":100}"); break;
                    case "movie": Put("groups/1/action", "{\"on\":true,\"effect\":\"none\",\"bri\":36,\"ct\":454,\"transitiontime\":40}"); if (BedroomIn()) Put("groups/2/action", "{\"on\":false,\"transitiontime\":40}"); break;
                    case "focus": foreach (SceneInfo s in Scenes.Values.Where(x => x.Name == "Concentrate" && (BedroomIn() || x.Group == Scope("all").Substring(2)))) Put("groups/" + s.Group + "/action", "{\"scene\":\"" + s.Id + "\"}"); break;
                    case "party": Put(StatePath("all"), "{\"on\":true,\"bri\":254,\"sat\":254,\"effect\":\"colorloop\"}"); while (alive()) Thread.Sleep(500); break;
                    case "candle": {   // living room flicker: warm, random small brightness dips
                        Random rnd = new Random(); Put("groups/1/action", "{\"on\":true,\"effect\":\"none\",\"ct\":500,\"bri\":110,\"transitiontime\":20}");
                        string[] ls = LightsOf("g-1"); while (alive()) { string id = ls[rnd.Next(ls.Length)]; Put("lights/" + id + "/state", "{\"bri\":" + (60 + rnd.Next(90)) + ",\"transitiontime\":" + (2 + rnd.Next(4)) + "}"); Thread.Sleep(350 + rnd.Next(500)); } break; }
                    case "storm": {   // dim storm blue with lightning strikes
                        Random rnd = new Random(); Put(StatePath("all"), "{\"on\":true,\"effect\":\"none\",\"bri\":25,\"xy\":" + XyJson("#1A2A6C") + ",\"transitiontime\":30}");
                        string[] ls = LightsOf("all"); while (alive()) { Thread.Sleep(3000 + rnd.Next(9000)); if (!alive()) break; string id = ls[rnd.Next(ls.Length)];
                            Put("lights/" + id + "/state", "{\"bri\":254,\"ct\":153,\"transitiontime\":0}"); Thread.Sleep(90); Put("lights/" + id + "/state", "{\"bri\":25,\"xy\":" + XyJson("#1A2A6C") + ",\"transitiontime\":1}");
                            if (rnd.Next(3) == 0) { Thread.Sleep(160); Put("lights/" + id + "/state", "{\"bri\":200,\"ct\":153,\"transitiontime\":0}"); Thread.Sleep(70); Put("lights/" + id + "/state", "{\"bri\":25,\"xy\":" + XyJson("#1A2A6C") + ",\"transitiontime\":2}"); } } break; }
                    case "circadian": { int h = DateTime.Now.Hour; int k = h < 6 ? 2000 : h < 9 ? 3200 : h < 17 ? 5000 : h < 20 ? 3500 : 2400; int b = h < 6 ? 40 : h < 20 ? 254 : 140;
                        Put(StatePath("all"), "{\"on\":true,\"effect\":\"none\",\"ct\":" + (1000000 / k) + ",\"bri\":" + b + ",\"transitiontime\":40}"); break; }
                    case "sunset": RoutineMinutes = 2; ApplyPalette("all", Moods["sunset"], 1200, 200); Wait(gen, 120); break;
                    case "goodnight": Put(StatePath("all"), "{\"on\":false,\"effect\":\"none\",\"transitiontime\":100}");
                        try { File.AppendAllText(Path.Combine(NodeRoot, "ops", "control", "TRAY_CMD"), "overnight\r\n"); } catch (Exception) { } break;
                    case "away": Put(StatePath("all"), "{\"on\":false,\"effect\":\"none\",\"transitiontime\":20}"); break;
                }
            } catch (Exception e) { Status = "routine " + name + ": " + e.Message; }
            finally { if (gen == routineGen && name != "party" && name != "candle" && name != "storm") Routine = ""; }
        }) { IsBackground = true, Name = "hue-routine" }.Start();
    }
    static bool Wait(int gen, int seconds) { for (int i = 0; i < seconds * 2; i++) { if (gen != routineGen) return false; Thread.Sleep(500); } return gen == routineGen; }
    public static void Mood(string target, string mood) { ThreadPool.QueueUserWorkItem(delegate { if (Paired) ApplyPalette(target, PaletteOf(mood), 15, 0); }); }
    public static void RunRoutine(string name) { if (Paired) StartRoutine(name); }
    // PC lighting follow: when on, re-colour the bulbs whenever the PC scene palette changes (and drift slowly)
    static string syncPal = ""; static DateTime syncAt = DateTime.MinValue; static int syncShift;
    public static void SyncTick() {
        if (!Sync || !Paired) return; string pal = DeckCanvas.Pal ?? "";
        if (pal == syncPal && (DateTime.Now - syncAt).TotalSeconds < 20) return; bool changed = pal != syncPal; syncPal = pal; syncAt = DateTime.Now; syncShift++;
        string[] p = PcPalette(); string[] rot = p.Skip(syncShift % p.Length).Concat(p.Take(syncShift % p.Length)).ToArray();
        ThreadPool.QueueUserWorkItem(delegate { ApplyPalette("all", rot, changed ? 20 : 150, 0); });
    }

    // ---------------- run ----------------
    static int cycleIdx;
    public static void Run(DAction a) {
        if (a.Uuid == "net.moosenet.hue.pair") { a.TitleOverride = Pair(); return; }
        Load(); if (!Paired) { Status = "not paired: Room page > Pair Hue"; a.Flash = DateTime.Now; a.FlashOk = false; return; }
        Dictionary<string, object> s = a.Settings ?? new Dictionary<string, object>();
        Func<string, string, string> S = delegate (string k, string d) { object v; return s.TryGetValue(k, out v) && v != null ? Convert.ToString(v, IC) : d; };
        string resp = "";
        try {
            if (a.Uuid == "net.moosenet.hue") {
                string op = S("op", "toggle"), target = S("target", "g-1"), val = S("value", ""), path = StatePath(target);
                switch (op) {
                    case "toggle": resp = Put(path, "{\"on\":" + (IsOn(target) ? "false" : "true") + "}"); break;
                    case "allon": resp = Put(StatePath("all"), "{\"on\":true}"); break;
                    case "alloff": Routine = ""; routineGen++; resp = Put(StatePath("all"), "{\"on\":false,\"effect\":\"none\",\"transitiontime\":10}"); break;
                    case "bri": { int st = (int)Math.Round(double.Parse(val == "" ? "10" : val, IC) * 2.54); resp = Put(path, "{\"on\":true,\"bri_inc\":" + st + ",\"transitiontime\":3}"); break; }
                    case "briset": resp = Put(path, "{\"on\":true,\"bri\":" + Math.Max(1, Math.Min(254, (int)Math.Round(double.Parse(val, IC) * 2.54))) + ",\"transitiontime\":4}"); break;
                    case "color": resp = Put(path, "{\"on\":true,\"effect\":\"none\",\"xy\":" + XyJson(val) + ",\"transitiontime\":4}"); break;
                    case "ct": resp = Put(path, "{\"on\":true,\"effect\":\"none\",\"ct\":" + Math.Max(153, Math.Min(500, 1000000 / Math.Max(2000, int.Parse(val)))) + ",\"transitiontime\":4}"); break;
                    case "scene": { SceneInfo si; string grp = Scenes.TryGetValue(val, out si) && si.Group != "" ? si.Group : "0"; resp = Put("groups/" + grp + "/action", "{\"scene\":\"" + val + "\"}"); break; }
                    case "mood": ApplyPalette(target, PaletteOf(val), 8, 0); resp = "success"; break;
                    case "random": { Random r = new Random(); string[] ls = LightsOf(target); foreach (string id in ls) { Color c = Hsv(r.NextDouble() * 360, 0.75 + r.NextDouble() * 0.25, 1); Put("lights/" + id + "/state", "{\"on\":true,\"effect\":\"none\",\"xy\":" + XyJson(string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B)) + ",\"transitiontime\":6}"); } resp = "success"; break; }
                    case "effect": { bool loop = LightsOf(target).Any(id => Lights.ContainsKey(id) && Lights[id].Loop); resp = Put(path, "{\"on\":true,\"effect\":\"" + (loop ? "none" : "colorloop") + "\"}"); break; }
                    case "alert": resp = Put(path, "{\"alert\":\"lselect\"}"); ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(2500); Put(path, "{\"alert\":\"none\"}"); }); break;
                    case "routine": StartRoutine(val); resp = "success"; break;
                    case "sync": StartRoutine("sync"); resp = "success"; break;
                }
            } else {
                // Elgato plugin keys (saved settings)
                string l = S("light", "g-0"); string path = StatePath(l.StartsWith("l-") ? l : "g-" + (l.Length > 2 ? l.Substring(2) : "0"));
                switch (a.Uuid) {
                    case "com.elgato.philips-hue.power": resp = Put(path, "{\"on\":" + (IsOn(l.StartsWith("l-") ? l : "g-" + l.Substring(2)) ? "false" : "true") + "}"); break;
                    case "com.elgato.philips-hue.brightness": resp = Put(path, "{\"on\":true,\"bri\":" + Math.Max(1, Math.Min(254, (int)Math.Round(double.Parse(S("brightness", "100"), IC) * 2.54))) + "}"); break;
                    case "com.elgato.philips-hue.scene": { string sc = S("scene", ""); SceneInfo si; string grp = Scenes.TryGetValue(sc, out si) && si.Group != "" ? si.Group : (l.StartsWith("g-") ? l.Substring(2) : "0"); resp = Put("groups/" + grp + "/action", "{\"scene\":\"" + sc + "\"}"); break; }
                    case "com.elgato.philips-hue.cycle": case "com.elgato.philips-hue.color": {
                        List<string> cols = new List<string>(); object v;
                        if (s.TryGetValue("colors", out v) && v is System.Collections.ArrayList) foreach (object c in (System.Collections.ArrayList)v) cols.Add(Convert.ToString(c));
                        else if (s.TryGetValue("color", out v)) cols.Add(Convert.ToString(v));
                        if (cols.Count == 0) return; resp = Put(path, "{\"on\":true,\"xy\":" + XyJson(cols[cycleIdx++ % cols.Count]) + "}"); break; }
                    case "com.elgato.philips-hue.temperature": resp = Put(path, "{\"on\":true,\"ct\":" + Math.Max(153, Math.Min(500, 1000000 / Math.Max(2000, int.Parse(S("temperature", "3500"))))) + "}"); break;
                    default: Status = "unsupported Hue action " + a.Uuid; return;
                }
            }
            a.Flash = DateTime.Now; a.FlashOk = resp.Contains("success"); if (!a.FlashOk && Status == "ok") Status = "bridge refused";
        } catch (Exception e) { Status = "hue: " + e.Message; a.Flash = DateTime.Now; a.FlashOk = false; }
        pollAt = DateTime.MinValue;
    }
}
