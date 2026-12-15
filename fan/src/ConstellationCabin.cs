// Cabin Companion desktop bridge (Aperture module `cabin`, Mach & Moose Skyways).
// Forwards FlightLink's flight.json + the SimBrief summary to the Aperture backend every 2 s while the sim runs,
// plays the crew's announcements on this PC (cabin chime + Windows voice, or the crew member's recording), and serves the
// desktop cabin card. No sim UI, no hooks: SimConnect data comes from MooseNetFlight's flight.json only.
//  GET  /constellation/cabin.json              -> card state (paired?, flight, next event, crew online, airline summary)
//  POST /constellation/cabin/pair?code=        -> pair this PC as the bridge (code from the backend's bootstrap file)
//  POST /constellation/cabin/pair-local          -> one-click pairing over the LAN (cabin.lan_url), first desktop only
//  POST /constellation/cabin/crewcode          -> mint a 6-digit code for a new crew member (shown on the card)
//  The full cabin (mini-games, airline) is the Cabin web app at cabin.url, embeddable in Aperture.
// Config: constellation.ini  cabin.url=https://cabin.moosenet.online  (default), cabin.mode=on|off (default on)
// Secret: fan\state\cabin\bridge.token (written at pairing; never logged or served).
using System; using System.IO; using System.Linq; using System.Text; using System.Threading; using System.Net;
using System.Collections.Generic; using System.Globalization;

static partial class StreamNative {
    static readonly object cabinLock = new object();
    static Dictionary<string, object> cabinState; static DateTime cabinStateAt = DateTime.MinValue; static string cabinNote = "not paired";
    static DateTime cabinLastSent = DateTime.MinValue; static string cabinLastErr = "";
    static string CabinDir { get { string d = Path.Combine(FanRoot, "state", "cabin"); try { Directory.CreateDirectory(d); } catch (Exception) { } return d; } }
    static string CabinUrl { get { return ConstCfg("cabin.url", "https://cabin.moosenet.online").TrimEnd('/'); } }
    static bool CabinOn { get { return ConstCfg("cabin.mode", "on") != "off"; } }
    static string CabinToken { get { try { return File.ReadAllText(Path.Combine(CabinDir, "bridge.token")).Trim(); } catch (Exception) { return ""; } } }

    static string CabinHttp(string method, string path, string json, int timeoutMs = 6000) {
        var req = (HttpWebRequest)WebRequest.Create(CabinUrl + "/v1/aperture" + path);
        req.Method = method; req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs; req.ContentType = "application/json";
        string tok = CabinToken; if (tok != "") req.Headers["Authorization"] = "Bearer " + tok;
        if (json != null) { byte[] b = Encoding.UTF8.GetBytes(json); req.ContentLength = b.Length; using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length); }
        try { using (var r = (HttpWebResponse)req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) return sr.ReadToEnd(); }
        catch (WebException we) {
            string detail = we.Message;
            try { if (we.Response != null) using (var sr = new StreamReader(we.Response.GetResponseStream())) { var d = Js.Deserialize<Dictionary<string, object>>(sr.ReadToEnd()); object v; if (d != null && d.TryGetValue("detail", out v)) detail = Convert.ToString(v); } } catch (Exception) { }
            throw new Exception(detail);
        }
    }

    // 2 s telemetry tick; 3 s announcement poll; 5 s card refresh.
    static System.Threading.Timer cabinTimer = new System.Threading.Timer(delegate { try { CabinTick(); } catch (Exception e) { cabinLastErr = e.Message; } }, null, 9000, 2000);
    static int cabinN;
    static void CabinTick() {
        if (!CabinOn) { cabinNote = "off (cabin.mode=off)"; return; }
        if (CabinToken == "") { cabinNote = "not paired"; return; }
        cabinN++;
        var f = Flight(); bool live = f.ContainsKey("connected") && Convert.ToBoolean(f["connected"]);
        // send while the sim is connected, and keep a slow heartbeat for 10 min after so landing/parked close cleanly
        if (live || (DateTime.UtcNow - cabinLastSent).TotalMinutes < 10 && cabinN % 5 == 0) {
            var t = new Dictionary<string, object>();
            foreach (string k in new[] { "connected", "aircraft", "phase", "phase_since", "alt_ft", "agl_ft", "ias_kt", "gs_kt", "vs_fpm", "mach", "seatbelts", "door_pct", "on_ground", "engines_running", "landing_fpm", "air_s", "block_s", "dist_flown_nm", "dist_to_go_nm", "gsx" })
                if (f.ContainsKey(k) && f[k] != null) t[k] = f[k];
            var sb = CabinPlan(); if (sb != null) t["plan"] = sb;
            try { CabinHttp("POST", "/cabin/bridge/telemetry", Js.Serialize(t), 4000); if (live) cabinLastSent = DateTime.UtcNow; cabinLastErr = ""; cabinNote = "linked"; }
            catch (Exception e) { cabinLastErr = e.Message; cabinNote = "backend unreachable"; }
        }
        if (cabinN % 2 == 0) CabinAnnouncements();
        if (cabinN % 3 == 0 || cabinState == null) {
            try { var s = Js.Deserialize<Dictionary<string, object>>(CabinHttp("GET", "/cabin/state", null, 4000)); lock (cabinLock) { cabinState = s; cabinStateAt = DateTime.UtcNow; } }
            catch (Exception e) { cabinLastErr = e.Message; }
        }
    }

    static Dictionary<string, object> CabinPlan() {
        try {
            var o = Js.Deserialize<Dictionary<string, object>>(SimBriefJson()); if (o == null || !o.ContainsKey("ok") || !(bool)o["ok"]) return null;
            return new Dictionary<string, object> { { "flight_no", DS(o, "callsign") }, { "origin", DS(o, "orig", "icao") }, { "destination", DS(o, "dest", "icao") },
                { "pax", (int)DD(o, "weights", "pax") }, { "air_time_min", (int)(DD(o, "air_s") / 60) }, { "distance_nm", (int)DD(o, "dist_nm") } };
        } catch (Exception) { return null; }
    }

    // ---- announcements: chime + Windows voice for scripts, the crew's own recording otherwise
    static readonly object annLock = new object();
    static void CabinAnnouncements() {
        string r; try { r = CabinHttp("GET", "/cabin/bridge/announcements", null, 4000); } catch (Exception) { return; }
        var d = Js.Deserialize<Dictionary<string, object>>(r); var items = d != null && d.ContainsKey("items") ? d["items"] as System.Collections.ArrayList : null;
        if (items == null || items.Count == 0) return;
        foreach (object o in items) {
            var a = o as Dictionary<string, object>; if (a == null) continue;
            string text = DS(a, "text"), audio = DS(a, "audio");
            var th = new Thread(delegate () { lock (annLock) { try { CabinChime(); if (audio != "") CabinPlayRecording(audio); else if (text != "") CabinSpeak(text); } catch (Exception e) { DirLog("cabin announce: " + e.Message); } } });
            th.IsBackground = true; th.SetApartmentState(ApartmentState.STA); th.Start();
        }
    }
    static void CabinChime() {   // original two-tone cabin chime, synthesized (no samples)
        int rate = 22050; var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        double[][] notes = { new[] { 988.0, 0.0, 0.9 }, new[] { 784.0, 0.45, 1.3 } }; int n = (int)(rate * 1.8);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
        for (int i = 0; i < n; i++) { double t = (double)i / rate, v = 0; foreach (var nt in notes) { double u = t - nt[1]; if (u >= 0 && u < nt[2]) v += Math.Sin(2 * Math.PI * nt[0] * u) * Math.Exp(-u * 3.2) * (u < 0.01 ? u / 0.01 : 1); } w.Write((short)(v * 9000)); }
        ms.Position = 0; using (var sp = new System.Media.SoundPlayer(ms)) sp.PlaySync();
    }
    static void CabinSpeak(string text) {
        using (var s = new System.Speech.Synthesis.SpeechSynthesizer()) {
            try { var v = s.GetInstalledVoices().Where(x => x.Enabled && x.VoiceInfo.Culture.Name.StartsWith("en")).Select(x => x.VoiceInfo.Name).FirstOrDefault(); if (v != null) s.SelectVoice(v); } catch (Exception) { }
            s.Rate = -1; s.Volume = 90; s.Speak("Ladies and gentlemen. " + text + ".");
        }
    }
    static void CabinPlayRecording(string path) {
        string f = Path.Combine(CabinDir, "ann-" + DateTime.UtcNow.Ticks + ".m4a");
        var req = (HttpWebRequest)WebRequest.Create(CabinUrl + path); req.Headers["Authorization"] = "Bearer " + CabinToken; req.Timeout = 10000;
        using (var r = req.GetResponse()) using (var s = r.GetResponseStream()) using (var o = File.Create(f)) s.CopyTo(o);
        var done = new ManualResetEvent(false);
        var mp = new System.Windows.Media.MediaPlayer(); mp.MediaEnded += delegate { done.Set(); }; mp.MediaFailed += delegate { done.Set(); };
        mp.Open(new Uri(f)); mp.Volume = 1.0; mp.Play();
        var until = DateTime.Now.AddSeconds(40);
        while (!done.WaitOne(50) && DateTime.Now < until) System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate { }));
        mp.Close(); try { File.Delete(f); } catch (Exception) { }
    }

    // ---- desktop endpoints
    static string CabinServe(string method, string path, string query) {
        if (path == "/constellation/cabin.json") {
            Dictionary<string, object> s; lock (cabinLock) s = cabinState;
            var r = new Dictionary<string, object> { { "on", CabinOn }, { "paired", CabinToken != "" }, { "url", CabinUrl }, { "note", cabinNote }, { "error", cabinLastErr == "" ? null : cabinLastErr } };
            if (s != null) { r["flight"] = s.ContainsKey("flight") ? s["flight"] : null; r["airline"] = s.ContainsKey("airline") ? s["airline"] : null; r["crew_online"] = s.ContainsKey("crew_online") ? s["crew_online"] : null; r["state_age_s"] = (int)(DateTime.UtcNow - cabinStateAt).TotalSeconds; }
            return Js.Serialize(r);
        }
        if (method != "POST") return null;
        if (path == "/constellation/cabin/pair") {
            string code = new string((Q(query, "code") ?? "").Where(char.IsDigit).ToArray());
            if (code.Length != 6) return "{\"ok\":false,\"error\":\"enter the 6-digit code\"}";
            try {
                var req = (HttpWebRequest)WebRequest.Create(CabinUrl + "/v1/aperture/cabin/pair"); req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 8000;
                byte[] b = Encoding.UTF8.GetBytes(Js.Serialize(new Dictionary<string, object> { { "code", code }, { "name", "Desktop" } })); req.ContentLength = b.Length; using (var st = req.GetRequestStream()) st.Write(b, 0, b.Length);
                string body; using (var resp = req.GetResponse()) using (var sr = new StreamReader(resp.GetResponseStream())) body = sr.ReadToEnd();
                var d = Js.Deserialize<Dictionary<string, object>>(body); string tok = DS(d, "token");
                if (tok.Length < 32) return "{\"ok\":false,\"error\":\"pairing failed\"}";
                File.WriteAllText(Path.Combine(CabinDir, "bridge.token"), tok);
                cabinNote = "paired as " + DS(d, "role"); return Js.Serialize(new Dictionary<string, object> { { "ok", true }, { "role", DS(d, "role") } });
            } catch (Exception e) { return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e.Message } }); }
        }
        if (path == "/constellation/cabin/pair-local") {   // one click: direct LAN call to the backend (cabin.lan_url), allowed only from this PC
            string lan = ConstCfg("cabin.lan_url", "").TrimEnd('/');
            if (lan == "") return "{\"ok\":false,\"error\":\"cabin.lan_url is not set in constellation.ini\"}";
            try {
                var req = (HttpWebRequest)WebRequest.Create(lan + "/v1/aperture/cabin/pair/local"); req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 8000;
                byte[] b = Encoding.UTF8.GetBytes(Js.Serialize(new Dictionary<string, object> { { "name", "Desktop" } })); req.ContentLength = b.Length; using (var st = req.GetRequestStream()) st.Write(b, 0, b.Length);
                string body; using (var resp = req.GetResponse()) using (var sr = new StreamReader(resp.GetResponseStream())) body = sr.ReadToEnd();
                string tok = DS(Js.Deserialize<Dictionary<string, object>>(body), "token");
                if (tok.Length < 32) return "{\"ok\":false,\"error\":\"pairing failed\"}";
                File.WriteAllText(Path.Combine(CabinDir, "bridge.token"), tok); cabinNote = "paired as bridge"; cabinLastErr = "";
                return "{\"ok\":true,\"role\":\"bridge\"}";
            } catch (WebException we) {
                string d = we.Message; try { if (we.Response != null) using (var sr = new StreamReader(we.Response.GetResponseStream())) d = DS(Js.Deserialize<Dictionary<string, object>>(sr.ReadToEnd()), "detail"); } catch (Exception) { }
                return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", d } });
            } catch (Exception e) { return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e.Message } }); }
        }
        if (path == "/constellation/cabin/crewcode") {
            try { return CabinHttp("POST", "/cabin/pair/new", "{\"role\":\"crew\"}"); } catch (Exception e) { return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e.Message } }); }
        }
        return null;
    }
}
