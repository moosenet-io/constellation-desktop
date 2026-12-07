// Philips Hue, native: runs the Elgato Hue plugin's keys (com.elgato.philips-hue.*) straight against the bridge (CLIP v1 on
// the LAN), reusing each key's saved settings (light "g-N" group / "l-N" light, scene id, brightness %, cycle colours).
// The bridge app key lives in fan\state\hue.txt (never logged). Pairing: press the bridge's link button, then tap
// net.moosenet.hue.pair (Room page) within 30 s. C# 5 only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

static class HueNative {
    public static string FanRoot = "";
    static string Cfg { get { return Path.Combine(FanRoot, "state", "hue.txt"); } }
    static JavaScriptSerializer Js = new JavaScriptSerializer();
    static string ip = "", key = "", bridgeId = ""; static DateTime loaded = DateTime.MinValue;
    public static string Status = "";
    public static bool Handles(DAction a) { return a != null && a.Uuid != null && (a.Uuid.StartsWith("com.elgato.philips-hue") || a.Uuid == "net.moosenet.hue.pair"); }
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
    // bridge address: saved ip if it still answers, else Philips' discovery service (matches the bridge id the keys were set up with)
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
    static string Target(Dictionary<string, object> s, out bool group) {
        string l = s != null && s.ContainsKey("light") ? Convert.ToString(s["light"]) : "g-0"; group = !l.StartsWith("l-");
        string id = l.Length > 2 ? l.Substring(2) : "0"; return group ? "groups/" + id + "/action" : "lights/" + id + "/state";
    }
    static string Api(string path) { return "http://" + ip + "/api/" + key + "/" + path; }
    static int cycleIdx;
    public static void Run(DAction a) {
        if (a.Uuid == "net.moosenet.hue.pair") { a.TitleOverride = Pair(); return; }
        Load(); if (!Paired) { string want = a.Settings != null && a.Settings.ContainsKey("bridge") ? Convert.ToString(a.Settings["bridge"]) : ""; if (bridgeId == "") bridgeId = want; Status = "not paired: Room page > Pair Hue"; a.Flash = DateTime.Now; a.FlashOk = false; return; }
        bool group; string t = Target(a.Settings, out group); string body = null;
        try {
            switch (a.Uuid) {
                case "com.elgato.philips-hue.power": {
                    string st = Http("GET", Api(group ? t.Replace("/action", "") : t.Replace("/state", "")), null, 2500);
                    bool on = group ? st.Contains("\"any_on\":true") : st.Contains("\"on\":true"); body = "{\"on\":" + (on ? "false" : "true") + "}"; break; }
                case "com.elgato.philips-hue.brightness": {
                    double pct = 100; object v; if (a.Settings.TryGetValue("brightness", out v)) double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out pct);
                    body = "{\"on\":true,\"bri\":" + Math.Max(1, Math.Min(254, (int)Math.Round(pct * 2.54))) + "}"; break; }
                case "com.elgato.philips-hue.scene": {
                    string sc = Convert.ToString(a.Settings["scene"]); body = "{\"scene\":\"" + sc + "\"}";
                    if (!group) { t = "groups/0/action"; } break; }
                case "com.elgato.philips-hue.cycle": case "com.elgato.philips-hue.color": {
                    List<string> cols = new List<string>(); object v;
                    if (a.Settings.TryGetValue("colors", out v) && v is System.Collections.ArrayList) foreach (object c in (System.Collections.ArrayList)v) cols.Add(Convert.ToString(c));
                    else if (a.Settings.TryGetValue("color", out v)) cols.Add(Convert.ToString(v));
                    if (cols.Count == 0) return; string hex = cols[cycleIdx++ % cols.Count]; double x, y; Xy(hex, out x, out y);
                    body = string.Format(CultureInfo.InvariantCulture, "{{\"on\":true,\"xy\":[{0:0.0000},{1:0.0000}]}}", x, y); break; }
                case "com.elgato.philips-hue.temperature": {
                    object v; int k = 3500; if (a.Settings.TryGetValue("temperature", out v)) int.TryParse(Convert.ToString(v), out k);
                    body = "{\"on\":true,\"ct\":" + Math.Max(153, Math.Min(500, 1000000 / Math.Max(2000, k))) + "}"; break; }
                default: Status = "unsupported Hue action " + a.Uuid; return;
            }
            string resp = Http("PUT", Api(t), body, 3000); a.Flash = DateTime.Now; a.FlashOk = resp.Contains("success"); Status = a.FlashOk ? "ok" : "bridge refused";
        } catch (Exception e) { Status = "hue: " + e.Message; a.Flash = DateTime.Now; a.FlashOk = false; loaded = DateTime.MinValue; Discover(bridgeId); }
    }
    static void Xy(string hex, out double x, out double y) {   // sRGB -> CIE xy (Philips' wide-gamut formula)
        int v = int.Parse(hex.TrimStart('#'), NumberStyles.HexNumber); double r = ((v >> 16) & 255) / 255.0, g = ((v >> 8) & 255) / 255.0, b = (v & 255) / 255.0;
        Func<double, double> gm = delegate (double c) { return c > 0.04045 ? Math.Pow((c + 0.055) / 1.055, 2.4) : c / 12.92; }; r = gm(r); g = gm(g); b = gm(b);
        double X = r * 0.664511 + g * 0.154324 + b * 0.162028, Y = r * 0.283881 + g * 0.668433 + b * 0.047685, Z = r * 0.000088 + g * 0.072310 + b * 0.986039, s = X + Y + Z;
        if (s <= 0) { x = 0.3127; y = 0.3290; } else { x = X / s; y = Y / s; }
    }
}
