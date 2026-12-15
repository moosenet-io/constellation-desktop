// Concorde flight show: data feeds for the overlay pages (/flight.json, /simbrief.json, /board.json, /history.json),
// the phase-driven scene director, and the Concorde scene builder. Part of StreamNative (same server + Streamlabs link).
using System; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading; using System.Globalization;
using System.Collections.Generic; using System.Net.Sockets;

static partial class StreamNative {
    static string StatePath(string f) { return Path.Combine(FanRoot, "state", f); }
    static string Cfg(string key, string dflt) {
        try { foreach (string l in File.ReadAllLines(StatePath("flightshow.txt"))) { int i = l.IndexOf('='); if (i > 0 && l.Substring(0, i).Trim() == key) return l.Substring(i + 1).Trim(); } } catch (Exception) { }
        return dflt;
    }
    static double CfgD(string key, double d) { double v; return double.TryParse(Cfg(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : d; }
    public static bool DirectorOn { get { return Cfg("director", "1") != "0"; } set { SetCfg("director", value ? "1" : "0"); } }
    static void SetCfg(string key, string val) {
        try { string f = StatePath("flightshow.txt"); List<string> ls = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>();
            int i = ls.FindIndex(l => l.StartsWith(key + "=")); if (i >= 0) ls[i] = key + "=" + val; else ls.Add(key + "=" + val); File.WriteAllLines(f, ls.ToArray()); } catch (Exception) { }
    }
    static void DirLog(string m) { try { File.AppendAllText(Path.Combine(FanRoot, "logs", "flight-director.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch (Exception) { } }
    static string Get(string url) {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Timeout = 15000; r.ReadWriteTimeout = 15000; if (url.StartsWith("http://192.168.") || url.StartsWith("http://127.")) r.Proxy = null; r.UserAgent = "MooseNet-FlightShow/1.0"; r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        try { using (WebResponse w = r.GetResponse()) using (StreamReader sr = new StreamReader(w.GetResponseStream())) return sr.ReadToEnd(); }
        catch (WebException e) { HttpWebResponse w = e.Response as HttpWebResponse; if (w == null) throw; using (StreamReader sr = new StreamReader(w.GetResponseStream())) return sr.ReadToEnd(); }
    }
    static object Dig(object o, params string[] path) { foreach (string k in path) { Dictionary<string, object> d = o as Dictionary<string, object>; if (d == null || !d.ContainsKey(k)) return null; o = d[k]; } return o; }
    static string DS(object o, params string[] path) { object v = Dig(o, path); return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture); }
    static double DD(object o, params string[] path) { double v; return double.TryParse(DS(o, path), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }
    static double NmD(double la1, double lo1, double la2, double lo2) {
        double r = Math.PI / 180, dla = (la2 - la1) * r, dlo = (lo2 - lo1) * r;
        double a = Math.Sin(dla / 2) * Math.Sin(dla / 2) + Math.Cos(la1 * r) * Math.Cos(la2 * r) * Math.Sin(dlo / 2) * Math.Sin(dlo / 2);
        return 3440.065 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    // ================= endpoints =================
    static bool FlightServe(NetworkStream ns, string path, string query) {
        string json = null;
        if (path == "/flight.json") json = FlightJson();
        else if (path == "/simbrief.json") { FetchSimBrief(); json = SimBriefJson(); }
        else if (path == "/board.json") { string apt = ""; foreach (string kv in query.Split('&')) if (kv.StartsWith("apt=")) apt = Uri.UnescapeDataString(kv.Substring(4)).Trim().ToUpperInvariant(); json = BoardJson(apt); }
        else if (path == "/history.json") json = HistoryJson();
        if (json == null) return false;
        Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(json)); return true;
    }
    static string FlightJson() {
        try { string t = StatePath("flight-test.json"); if (File.Exists(t) && (DateTime.Now - File.GetLastWriteTime(t)).TotalSeconds < 90) return File.ReadAllText(t); } catch (Exception) { }   // test hook: rehearse the director without the sim
        try { string f = StatePath("flight.json"); if (File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalSeconds < 10) return File.ReadAllText(f); } catch (Exception) { }
        return "{\"connected\":false,\"sim\":null,\"phase\":\"preshow\",\"events\":[],\"track\":[]}";
    }
    public static Dictionary<string, object> Flight() { try { return Js.Deserialize<Dictionary<string, object>>(FlightJson()); } catch (Exception) { return new Dictionary<string, object> { { "phase", "preshow" } }; } }

    // ---- SimBrief (public OFP fetcher, pilot ID from state\flightshow.txt) ----
    static DateTime simbriefAt = DateTime.MinValue; static volatile bool sbBusy; static string sbCache = null;
    public static void FetchSimBrief() {
        if (sbBusy || (DateTime.Now - simbriefAt).TotalMinutes < 5) return; simbriefAt = DateTime.Now; sbBusy = true;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                string id = Cfg("simbrief_id", "610152");
                Dictionary<string, object> o = Js.Deserialize<Dictionary<string, object>>(Get("https://www.simbrief.com/api/xml.fetcher.php?json=1&userid=" + Uri.EscapeDataString(id)));
                Dictionary<string, object> r;
                if (o == null || DS(o, "origin", "icao_code") == "") r = new Dictionary<string, object> { { "ok", false }, { "status", DS(o, "fetch", "status") } };
                else {
                    Func<string, Dictionary<string, object>> apt = k => new Dictionary<string, object> { { "icao", DS(o, k, "icao_code") }, { "iata", DS(o, k, "iata_code") }, { "name", DS(o, k, "name") },
                        { "lat", DD(o, k, "pos_lat") }, { "lon", DD(o, k, "pos_long") }, { "metar", DS(o, k, "metar") }, { "runway", DS(o, k, "plan_rwy") }, { "tz_offset_h", DD(o, k, "timezone") }, { "elev_ft", DD(o, k, "elevation") } };
                    List<object> fixes = new List<object>(); System.Collections.ArrayList fl = Dig(o, "navlog", "fix") as System.Collections.ArrayList;
                    if (fl != null) foreach (object fx in fl) fixes.Add(new Dictionary<string, object> { { "ident", DS(fx, "ident") }, { "type", DS(fx, "type") }, { "lat", DD(fx, "pos_lat") }, { "lon", DD(fx, "pos_long") }, { "alt_ft", DD(fx, "altitude_feet") } });
                    Func<string, string> iso = k => { double ep = DD(o, "times", k); return ep > 0 ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(ep).ToString("o") : null; };
                    string units = DS(o, "params", "units").StartsWith("lb") ? "lbs" : "kg";
                    r = new Dictionary<string, object> { { "ok", true }, { "fetched", DateTime.UtcNow.ToString("o") }, { "callsign", DS(o, "atc", "callsign") != "" ? DS(o, "atc", "callsign") : DS(o, "general", "icao_airline") + DS(o, "general", "flight_number") },
                        { "aircraft", new Dictionary<string, object> { { "icao", DS(o, "aircraft", "icaocode") }, { "name", DS(o, "aircraft", "name") }, { "reg", DS(o, "aircraft", "reg") } } },
                        { "orig", apt("origin") }, { "dest", apt("destination") }, { "altn", apt("alternate") }, { "route", DS(o, "general", "route") }, { "fixes", fixes },
                        { "cruise_fl", Math.Round(DD(o, "general", "initial_altitude") / 100) }, { "dist_nm", DD(o, "general", "route_distance") }, { "block_s", DD(o, "times", "est_block") }, { "air_s", DD(o, "times", "est_time_enroute") },
                        { "sched_out", iso("sched_out") }, { "sched_in", iso("sched_in") }, { "cost_index", DS(o, "general", "costindex") },
                        { "fuel", new Dictionary<string, object> { { "ramp", DD(o, "fuel", "plan_ramp") }, { "burn", DD(o, "fuel", "enroute_burn") }, { "units", units } } },
                        { "weights", new Dictionary<string, object> { { "pax", DD(o, "weights", "pax_count") }, { "payload", DD(o, "weights", "payload") }, { "zfw", DD(o, "weights", "est_zfw") }, { "tow", DD(o, "weights", "est_tow") }, { "units", units } } } };
                }
                sbCache = Js.Serialize(r); File.WriteAllText(StatePath("simbrief.json"), sbCache);
                DirLog("simbrief: " + ((bool)r["ok"] ? DS(r, "orig", "icao") + "-" + DS(r, "dest", "icao") + " " + DS(r, "callsign") : "no plan (" + DS(r, "status") + ")"));
            } catch (Exception e) { DirLog("simbrief: " + e.Message); } finally { sbBusy = false; }
        });
    }
    static string SimBriefJson() { if (sbCache == null) try { sbCache = File.ReadAllText(StatePath("simbrief.json")); } catch (Exception) { } return sbCache ?? "{\"ok\":false,\"status\":\"loading\"}"; }
    static Dictionary<string, object> Plan() { try { Dictionary<string, object> p = Js.Deserialize<Dictionary<string, object>>(SimBriefJson()); return p != null && DS(p, "ok") == "True" ? p : null; } catch (Exception) { return null; } }

    // ---- VATSIM board (public data feed, cached 60 s) ----
    static object vatsim; static DateTime vatsimAt = DateTime.MinValue; static volatile bool vBusy;
    static Dictionary<string, string> boardCache = new Dictionary<string, string>();
    static string BoardJson(string apt) {
        Dictionary<string, object> p = Plan(); if (apt == "" && p != null) apt = DS(p, "orig", "icao"); if (apt == "") apt = Cfg("board_default", "EGLL");
        if ((DateTime.Now - vatsimAt).TotalSeconds > 60 && !vBusy) { vBusy = true; ThreadPool.QueueUserWorkItem(delegate { try { vatsim = Js.Deserialize<Dictionary<string, object>>(Get("https://data.vatsim.net/v3/vatsim-data.json")); vatsimAt = DateTime.Now; lock (boardCache) boardCache.Clear(); } catch (Exception e) { DirLog("vatsim: " + e.Message); vatsimAt = DateTime.Now.AddSeconds(-30); } finally { vBusy = false; } }); }
        lock (boardCache) { string c; if (boardCache.TryGetValue(apt, out c)) return c; }
        if (vatsim == null) return "{\"apt\":\"" + apt + "\",\"updated\":null,\"departures\":[],\"arrivals\":[],\"status\":\"loading\"}";
        string mine = p != null ? DS(p, "callsign") : "";
        double alat = 0, alon = 0; bool have = false;
        if (p != null) foreach (string k in new[] { "orig", "dest", "altn" }) if (DS(p, k, "icao") == apt) { alat = DD(p, k, "lat"); alon = DD(p, k, "lon"); have = true; }
        System.Collections.ArrayList pilots = Dig(vatsim, "pilots") as System.Collections.ArrayList ?? new System.Collections.ArrayList(), pre = Dig(vatsim, "prefiles") as System.Collections.ArrayList ?? new System.Collections.ArrayList();
        if (!have) { var g = pilots.Cast<object>().Where(x => DS(x, "flight_plan", "departure") == apt && DD(x, "groundspeed") < 5).ToList(); if (g.Count > 0) { alat = g.Average(x => DD(x, "latitude")); alon = g.Average(x => DD(x, "longitude")); have = true; } }
        Func<string, string> hhmm = t => t != null && t.Length == 4 ? t.Substring(0, 2) + ":" + t.Substring(2) : "--:--";
        List<Dictionary<string, object>> dep = new List<Dictionary<string, object>>(), arr = new List<Dictionary<string, object>>();
        foreach (object x in pilots) {
            string cs = DS(x, "callsign"), d = DS(x, "flight_plan", "departure"), a = DS(x, "flight_plan", "arrival"), type = DS(x, "flight_plan", "aircraft_short"); double gs = DD(x, "groundspeed");
            double dist = have ? NmD(alat, alon, DD(x, "latitude"), DD(x, "longitude")) : 9999;
            if (d == apt) { string st = dist < 15 && gs < 5 ? "Boarding" : dist < 15 && gs < 50 ? "Taxi" : dist < 300 ? "Departed" : null;
                if (st != null) dep.Add(new Dictionary<string, object> { { "callsign", cs }, { "type", type }, { "dest", a }, { "status", st }, { "time", hhmm(DS(x, "flight_plan", "deptime")) }, { "mine", cs == mine } }); }
            if (a == apt) { string st = dist < 10 && gs < 60 ? "Landed" : dist < 60 ? "Approach" : "En route"; string eta = "--:--";
                if (gs > 60 && have) eta = DateTime.UtcNow.AddHours(dist / gs).ToString("HH:mm"); else if (st == "Landed") eta = DateTime.UtcNow.ToString("HH:mm");
                else { string dt = DS(x, "flight_plan", "deptime"), et = DS(x, "flight_plan", "enroute_time"); int a1, a2; if (dt.Length == 4 && et.Length == 4 && int.TryParse(dt, out a1) && int.TryParse(et, out a2)) { int m = (a1 / 100 * 60 + a1 % 100 + a2 / 100 * 60 + a2 % 100) % 1440; eta = (m / 60).ToString("00") + ":" + (m % 60).ToString("00"); } }
                arr.Add(new Dictionary<string, object> { { "callsign", cs }, { "type", type }, { "orig", d }, { "status", st }, { "time", eta }, { "mine", cs == mine } }); }
        }
        foreach (object x in pre) if (DS(x, "flight_plan", "departure") == apt) dep.Add(new Dictionary<string, object> { { "callsign", DS(x, "callsign") }, { "type", DS(x, "flight_plan", "aircraft_short") }, { "dest", DS(x, "flight_plan", "arrival") }, { "status", "Prefiled" }, { "time", hhmm(DS(x, "flight_plan", "deptime")) }, { "mine", DS(x, "callsign") == mine } });
        Func<Dictionary<string, object>, int> rank = r => (bool)r["mine"] ? 0 : 1;
        var outp = new Dictionary<string, object> { { "apt", apt }, { "updated", vatsimAt.ToUniversalTime().ToString("o") }, { "source", "VATSIM" },
            { "departures", dep.OrderBy(rank).ThenBy(r => (string)r["time"]).Take(40).ToList() }, { "arrivals", arr.OrderBy(rank).ThenBy(r => (string)r["time"]).Take(40).ToList() } };
        string js = Js.Serialize(outp); lock (boardCache) boardCache[apt] = js; return js;
    }

    // ---- flight history: our own log + optional import (Volanta export converted to the same schema) ----
    static string HistoryJson() {
        List<Dictionary<string, object>> fl = new List<Dictionary<string, object>>();
        try { string f = StatePath("flight-log.jsonl"); if (File.Exists(f)) foreach (string l in File.ReadAllLines(f)) if (l.Trim() != "") try { fl.Add(Js.Deserialize<Dictionary<string, object>>(l)); } catch (Exception) { } } catch (Exception) { }
        try { string f = Path.Combine(WebRoot, "concorde", "data", "history-import.json"); if (File.Exists(f)) { System.Collections.ArrayList al = Js.Deserialize<System.Collections.ArrayList>(File.ReadAllText(f)); foreach (object o in al) if (o is Dictionary<string, object>) fl.Add((Dictionary<string, object>)o); } } catch (Exception) { }
        fl = fl.OrderBy(x => DS(x, "date")).ToList();
        var apts = new HashSet<string>(); foreach (var x in fl) { if (DS(x, "orig") != "") apts.Add(DS(x, "orig")); if (DS(x, "dest") != "") apts.Add(DS(x, "dest")); }
        var totals = new Dictionary<string, object> { { "flights", fl.Count }, { "hours", Math.Round(fl.Sum(x => DD(x, "air_s")) / 3600.0, 1) }, { "nm", Math.Round(fl.Sum(x => DD(x, "dist_nm"))) },
            { "max_mach", fl.Count == 0 ? 0 : fl.Max(x => DD(x, "max_mach")) }, { "airports", apts.Count } };
        return Js.Serialize(new Dictionary<string, object> { { "flights", fl }, { "totals", totals } });
    }

    // ================= scene director =================
    static readonly string[] ConcordeNoGame = { "Concorde Pre-Show", "Concorde Briefing", "Concorde Board", "Concorde Gate", "Concorde History", "Concorde Aircraft", "Concorde Cabin", "Concorde Sign-off" };
    static string lastPhase = null; static DateTime parkedSince = DateTime.MinValue, lastCabin = DateTime.Now, cabinUntil = DateTime.MinValue; static volatile bool cabinNow; static int lastEventCount = -1; static bool signedOff;
    public static string PhaseNow = "preshow", PhaseScene = "";
    static string SceneFor(string ph) {
        switch (ph) { case "preshow": return "Concorde Pre-Show"; case "prep": return "Concorde Prep"; case "taxi": case "takeoff": case "climb": return "Concorde Departure";
            case "cruise": return "Concorde Cruise"; case "descent": case "approach": case "landed": return "Concorde Arrival"; case "parked": return "Concorde Arrival"; }
        return null;
    }
    static bool ShowScene(string s) { return s != null && (s.StartsWith("Concorde") || s == "MSFS Gameplay" || s == "MSFS Cam Off" || s == "Starting Soon"); }
    static void Go(string scene, string why) {
        string[] sc = SceneList.FirstOrDefault(x => x[1] == scene); if (sc == null || ActiveScene == scene) return;
        if (Studio) CallRaw("transitionTo", "TransitionsService", new object[] { sc[0] }); else CallRaw("makeSceneActive", "ScenesService", new object[] { sc[0] });
        DirLog("-> " + scene + " (" + why + ")"); ActiveScene = scene;
    }
    static void Direct() {
        Dictionary<string, object> f = Flight(); string ph = DS(f, "phase"); if (ph == "") ph = "preshow"; PhaseNow = ph; PhaseScene = SceneFor(ph) ?? "";
        System.Collections.ArrayList ev = Dig(f, "events") as System.Collections.ArrayList; int evn = ev == null ? 0 : ev.Count;
        bool newMach2 = lastEventCount >= 0 && evn > lastEventCount && ev.Cast<object>().Skip(lastEventCount).Any(e => DS(e, "type") == "mach2"); lastEventCount = evn;
        if (ph == "parked") { if (parkedSince == DateTime.MinValue) parkedSince = DateTime.Now; } else { parkedSince = DateTime.MinValue; signedOff = false; }
        bool first = lastPhase == null; bool changed = !first && ph != lastPhase; if (changed) DirLog("phase " + lastPhase + " -> " + ph); lastPhase = ph;
        if (!Connected || !DirectorOn || Collection != "MooseNet Live" || first) return;
        if (!ShowScene(ActiveScene)) return;   // operator is on a non-flight scene (other game, BRB, chatting): hands off
        if (ActiveScene == "Concorde Cabin" && cabinUntil != DateTime.MinValue && DateTime.Now >= cabinUntil) { cabinUntil = DateTime.MinValue; lastCabin = DateTime.Now; Go(SceneFor(ph) ?? "Concorde Cruise", "cabin interlude over"); return; }
        if (changed) { string s = SceneFor(ph); if (s != null) { cabinUntil = DateTime.MinValue; Go(s, "phase " + ph); } return; }
        if (ph == "parked" && !signedOff && (DateTime.Now - parkedSince).TotalSeconds >= CfgD("signoff_after_s", 45)) { signedOff = true; Go("Concorde Sign-off", "parked"); return; }
        bool airborneShow = ActiveScene == "Concorde Cruise" || ActiveScene == "Concorde Departure";
        if ((newMach2 && airborneShow) || cabinNow || (ph == "cruise" && ActiveScene == "Concorde Cruise" && (DateTime.Now - lastCabin).TotalMinutes >= CfgD("cabin_every_min", 12))) {
            bool manual = cabinNow; cabinNow = false; cabinUntil = DateTime.Now.AddSeconds(CfgD("cabin_secs", newMach2 ? 40 : 25)); lastCabin = DateTime.Now;
            Go("Concorde Cabin", newMach2 ? "MACH 2" : manual ? "deck" : "interlude"); }
    }

    // ================= fit game captures to the 1920x1080 canvas (ultrawide 3440x1440 -> letterbox "fit" or centre-crop "fill") =================
    public static void FitCaptures(string mode) {
        try {
            if (!Ensure()) { Note("fit: not connected"); return; }
            System.Collections.ArrayList scenes = CallRaw("getScenes", "ScenesService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            foreach (object sc in scenes) {
                System.Collections.ArrayList items = CallRaw("getItems", "Scene[\"" + S(sc, "id") + "\"]", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
                foreach (object it in items) {
                    string srcId = S(it, "sourceId"); object m = CallRaw("getModel", "Source[\"" + srcId + "\"]", null);
                    if (S(m, "type") != "game_capture") continue;
                    double w = 0, h = 0; double.TryParse(S(m, "width"), NumberStyles.Float, CultureInfo.InvariantCulture, out w); double.TryParse(S(m, "height"), NumberStyles.Float, CultureInfo.InvariantCulture, out h);
                    if (w < 100 || h < 100) { w = CfgD("game_w", 3440); h = CfgD("game_h", 1440); }   // not capturing right now: assume the ultrawide
                    double k = mode == "fill" ? Math.Max(1920 / w, 1080 / h) : Math.Min(1920 / w, 1080 / h);
                    double x = (1920 - w * k) / 2, y = (1080 - h * k) / 2;
                    string res = "SceneItem[\"" + S(it, "sceneId") + "\",\"" + S(it, "sceneItemId") + "\",\"" + srcId + "\"]";
                    CallRaw("setTransform", res, new object[] { new Dictionary<string, object> { { "position", new Dictionary<string, object> { { "x", Math.Round(x) }, { "y", Math.Round(y) } } }, { "scale", new Dictionary<string, object> { { "x", k }, { "y", k } } } } });
                    Note("fit " + mode + ": " + S(sc, "name") + " / " + S(m, "name") + " " + w + "x" + h + " -> scale " + k.ToString("0.000", CultureInfo.InvariantCulture));
                }
            }
            Note("FIT OK " + mode);
        } catch (Exception e) { Note("fit failed: " + e.Message); }
    }

    // ================= generic game scenes ("<Name> Gameplay" + "<Name> Cam Off"), trigger state\stream-game.txt = Name|exe =================
    public static void BuildGame(string name, string exe) {
        try {
            if (!Ensure()) { Note("game: not connected"); return; }
            if (S(CallRaw("activeCollection", "SceneCollectionsService", null), "name") != "MooseNet Live") { Note("game: load MooseNet Live first"); return; }
            System.Collections.ArrayList existing = CallRaw("getScenes", "ScenesService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            Func<string, string> sourceId = n => { System.Collections.ArrayList all = CallRaw("getSources", "SourcesService", null) as System.Collections.ArrayList; object so = all == null ? null : all.Cast<object>().FirstOrDefault(x => S(x, "name") == n); return so == null ? "" : S(so, "sourceId"); };
            foreach (bool cam in new[] { true, false }) {
                string sn = name + (cam ? " Gameplay" : " Cam Off"); if (existing.Cast<object>().Any(x => S(x, "name") == sn)) { Note("game: " + sn + " exists"); continue; }
                string sid = S(CallRaw("createScene", "ScenesService", new object[] { sn }), "id"); Note("scene " + sn);
                string cap = sourceId(name + " capture");
                if (cap == "") CallRaw("createAndAddSource", "Scene[\"" + sid + "\"]", new object[] { name + " capture", "game_capture", new Dictionary<string, object> { { "capture_mode", "window" }, { "window", name + ":UnrealWindow:" + exe }, { "priority", 2 } } });
                else CallRaw("addSource", "Scene[\"" + sid + "\"]", new object[] { cap });
                Note("  + " + name + " capture");
                string sb = sourceId("Session bar"); if (sb != "") CallRaw("addSource", "Scene[\"" + sid + "\"]", new object[] { sb });
                if (cam) { string c = sourceId("Camera (MSFS)"); if (c != "") { object it = CallRaw("addSource", "Scene[\"" + sid + "\"]", new object[] { c }); string res = "SceneItem[\"" + S(it, "sceneId") + "\",\"" + S(it, "sceneItemId") + "\",\"" + S(it, "sourceId") + "\"]";
                    CallRaw("setTransform", res, new object[] { new Dictionary<string, object> { { "position", new Dictionary<string, object> { { "x", 1416 }, { "y", 786 } } }, { "scale", new Dictionary<string, object> { { "x", 0.25 }, { "y", 0.25 } } } } }); Note("  + camera (shared)"); } }
                // VOD track: the game's own audio on track 2 only
                string vn = "VOD: " + name; string v = sourceId(vn); object vi = v != "" ? CallRaw("addSource", "Scene[\"" + sid + "\"]", new object[] { v }) : CallRaw("createAndAddSource", "Scene[\"" + sid + "\"]", new object[] { vn, "wasapi_process_output_capture", new Dictionary<string, object> { { "window", name + ":UnrealWindow:" + exe }, { "priority", 2 } } });
                string vsid = S(vi, "sourceId"); if (vsid != "") CallRaw("setSettings", "AudioSource[\"" + vsid + "\"]", new object[] { new Dictionary<string, object> { { "audioMixers", 2 } } });
                string d = sourceId("VOD: Discord"); if (d != "") CallRaw("addSource", "Scene[\"" + sid + "\"]", new object[] { d });
            }
            FixCameras(); Note("GAME OK " + name);
        } catch (Exception e) { Note("game failed: " + e.Message); }
    }

    // ================= Concorde scene builder (idempotent: only missing scenes are created) =================
    public static void BuildConcorde() {
        try {
            if (!Ensure()) { Note("concorde: not connected"); return; }
            if (S(CallRaw("activeCollection", "SceneCollectionsService", null), "name") != "MooseNet Live") { Note("concorde: load MooseNet Live first"); return; }
            string B = "http://127.0.0.1:4220/stream/concorde/";
            System.Collections.ArrayList existing = CallRaw("getScenes", "ScenesService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            Func<string, string> sourceId = name => { System.Collections.ArrayList all = CallRaw("getSources", "SourcesService", null) as System.Collections.ArrayList; object s = all == null ? null : all.Cast<object>().FirstOrDefault(x => S(x, "name") == name); return s == null ? "" : S(s, "sourceId"); };
            Func<string, Dictionary<string, object>> browser = url => new Dictionary<string, object> { { "url", url }, { "width", 1920 }, { "height", 1080 }, { "fps", 30 }, { "shutdown", false }, { "restart_when_active", false } };
            Action<object> camSlot = it => { string res = "SceneItem[\"" + S(it, "sceneId") + "\",\"" + S(it, "sceneItemId") + "\",\"" + S(it, "sourceId") + "\"]";
                CallRaw("setTransform", res, new object[] { new Dictionary<string, object> { { "position", new Dictionary<string, object> { { "x", 1416 }, { "y", 786 } } }, { "scale", new Dictionary<string, object> { { "x", 0.25 }, { "y", 0.25 } } } } }); };
            // reuse = existing source shared across scenes (one game hook, one camera); create = new browser overlay
            Action<string, string> reuse = (sid, name) => { string id = sourceId(name); if (id == "") { Note("  ! no source " + name); return; } object it = CallRaw("addSource", "Scene[\"" + sid + "\"]", new object[] { id }); if (name.StartsWith("Camera (")) camSlot(it); Note("  + " + name + " (shared)"); };
            Action<string, string, string> page = (sid, name, file) => { CallRaw("createAndAddSource", "Scene[\"" + sid + "\"]", new object[] { name, "browser_source", browser(B + file) }); Note("  + " + name); };
            var plan = new[] {
                new { n = "Concorde Pre-Show", game = false, pages = new[] { "CC Pre-show|preshow.html" }, cam = true },
                new { n = "Concorde Briefing", game = false, pages = new[] { "CC Briefing|briefing.html" }, cam = true },
                new { n = "Concorde Board", game = false, pages = new[] { "CC Board|board.html" }, cam = true },
                new { n = "Concorde Gate", game = false, pages = new[] { "CC Gate|gate.html" }, cam = true },
                new { n = "Concorde History", game = false, pages = new[] { "CC History|history.html" }, cam = true },
                new { n = "Concorde Aircraft", game = false, pages = new[] { "CC Aircraft|aircraft.html" }, cam = true },
                new { n = "Concorde Prep", game = true, pages = new[] { "CC Prep|prep.html" }, cam = true },
                new { n = "Concorde Departure", game = true, pages = new[] { "CC Lower third|lowerthird-flight.html" }, cam = true },
                new { n = "Concorde Cruise", game = true, pages = new[] { "CC Cruise bar|cruise.html" }, cam = true },
                new { n = "Concorde Cabin", game = false, pages = new[] { "CC Cabin|cabin.html" }, cam = false },
                new { n = "Concorde Arrival", game = true, pages = new[] { "CC Arrival|descent.html" }, cam = true },
                new { n = "Concorde Sign-off", game = false, pages = new[] { "CC Sign-off|signoff.html" }, cam = true } };
            foreach (var sc in plan) {
                if (existing.Cast<object>().Any(x => S(x, "name") == sc.n)) { Note("concorde: " + sc.n + " exists"); continue; }
                string sid = S(CallRaw("createScene", "ScenesService", new object[] { sc.n }), "id"); Note("scene " + sc.n);
                if (sc.game) { reuse(sid, "MSFS capture"); reuse(sid, "MSFS frame"); }
                foreach (string pg in sc.pages) { string[] kv = pg.Split('|'); page(sid, kv[0], kv[1]); }
                if (sc.cam) reuse(sid, "Camera (MSFS)");
            }
            FixCameras(); SetupVodTrack();
            Note("CONCORDE OK");
        } catch (Exception e) { Note("concorde failed: " + e.Message); }
    }
}
