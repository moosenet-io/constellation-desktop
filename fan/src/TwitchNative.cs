// Twitch channel info (title + category) per game, via the Twitch API with a public client + device-code login
// (no client secret anywhere). operator registers a "Public" app at dev.twitch.tv and pastes its Client ID at
// http://127.0.0.1:4220/twitch ; the deck shows the login code. Tokens live in fan\state\twitch.txt (never logged).
// Titles: fan\config\stream-titles.txt  key|title|category
using System; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading; using System.Collections.Generic; using System.Web.Script.Serialization;

static class TwitchNative {
    public static string FanRoot = "";
    static JavaScriptSerializer Js = new JavaScriptSerializer();
    static string F { get { return Path.Combine(FanRoot, "state", "twitch.txt"); } }
    public static string Status = "", UserCode = "", LastTitle = "";
    static Dictionary<string, string> Load() { var d = new Dictionary<string, string>(); try { foreach (string l in File.ReadAllLines(F)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch (Exception) { } return d; }
    static void Save(Dictionary<string, string> d) { File.WriteAllLines(F, d.Select(kv => kv.Key + "=" + kv.Value).ToArray()); }
    public static bool HasClient { get { return Load().ContainsKey("client_id"); } }
    public static bool Linked { get { return Load().ContainsKey("refresh"); } }
    public static void SetClient(string id) { var d = Load(); d["client_id"] = id.Trim(); d.Remove("refresh"); d.Remove("access"); Save(d); Status = "client saved - press Link Twitch"; }
    static string Http(string method, string url, string body, string type, string bearer, string clientId) {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = 12000;
        if (bearer != null) r.Headers["Authorization"] = "Bearer " + bearer; if (clientId != null) r.Headers["Client-Id"] = clientId;
        if (body != null) { byte[] b = Encoding.UTF8.GetBytes(body); r.ContentType = type; r.ContentLength = b.Length; using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length); }
        try { using (HttpWebResponse w = (HttpWebResponse)r.GetResponse()) using (StreamReader sr = new StreamReader(w.GetResponseStream())) return ((int)w.StatusCode) + " " + sr.ReadToEnd(); }
        catch (WebException e) { HttpWebResponse w = e.Response as HttpWebResponse; if (w == null) return "0 " + e.Message; using (StreamReader sr = new StreamReader(w.GetResponseStream())) return ((int)w.StatusCode) + " " + sr.ReadToEnd(); }
    }
    static Dictionary<string, object> J(string resp) { try { int i = resp.IndexOf(' '); return Js.Deserialize<Dictionary<string, object>>(resp.Substring(i + 1)); } catch (Exception) { return null; } }
    static int Code(string resp) { int c; int.TryParse(resp.Split(' ')[0], out c); return c; }
    // device-code login: show the code on the deck + open the activation page; poll until approved
    public static void Link() {
        var d = Load(); string cid; if (!d.TryGetValue("client_id", out cid)) { OpenSetup(); return; }
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                string resp = Http("POST", "https://id.twitch.tv/oauth2/device", "client_id=" + cid + "&scopes=" + Uri.EscapeDataString("channel:manage:broadcast"), "application/x-www-form-urlencoded", null, null);
                var o = J(resp); if (o == null || !o.ContainsKey("device_code")) { Status = "link failed (" + Code(resp) + ")"; return; }
                UserCode = Convert.ToString(o["user_code"]); string dev = Convert.ToString(o["device_code"]); int every = Convert.ToInt32(o.ContainsKey("interval") ? o["interval"] : 5);
                Status = "enter code " + UserCode; try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Convert.ToString(o["verification_uri"])) { UseShellExecute = true }); } catch (Exception) { }
                for (int i = 0; i < 120; i++) { Thread.Sleep(every * 1000);
                    string t = Http("POST", "https://id.twitch.tv/oauth2/token", "client_id=" + cid + "&scopes=" + Uri.EscapeDataString("channel:manage:broadcast") + "&device_code=" + dev + "&grant_type=" + Uri.EscapeDataString("urn:ietf:params:oauth:grant-type:device_code"), "application/x-www-form-urlencoded", null, null);
                    var to = J(t); if (Code(t) == 200 && to != null && to.ContainsKey("refresh_token")) { var dd = Load(); dd["refresh"] = Convert.ToString(to["refresh_token"]); dd["access"] = Convert.ToString(to["access_token"]); dd.Remove("user_id"); Save(dd); UserCode = ""; Status = "linked"; return; } }
                Status = "code expired - press Link again"; UserCode = "";
            } catch (Exception e) { Status = "link: " + e.Message; }
        });
    }
    public static void OpenSetup() { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://127.0.0.1:4220/twitch") { UseShellExecute = true }); } catch (Exception) { } }
    static string Access(bool force) {
        var d = Load(); string cid, rt, at; if (!d.TryGetValue("client_id", out cid) || !d.TryGetValue("refresh", out rt)) return null;
        if (!force && d.TryGetValue("access", out at) && Code(Http("GET", "https://id.twitch.tv/oauth2/validate", null, null, at, null)) == 200) return at;
        string t = Http("POST", "https://id.twitch.tv/oauth2/token", "client_id=" + cid + "&grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(rt), "application/x-www-form-urlencoded", null, null);
        var to = J(t); if (Code(t) != 200 || to == null) { Status = "re-link needed"; return null; }
        d["access"] = Convert.ToString(to["access_token"]); if (to.ContainsKey("refresh_token")) d["refresh"] = Convert.ToString(to["refresh_token"]); Save(d); return d["access"];
    }
    // operator 18:57 PT: game-zone stream monitor. Read-only: viewer count, live title and category while live, at most once a minute.
    public static int Viewers = -1; public static string LiveTitle = "", LiveGame = ""; static DateTime viewAt = DateTime.MinValue; static bool viewBusy;
    public static void PollViewers() {
        if (viewBusy || (DateTime.Now - viewAt).TotalSeconds < 60 || !Linked) return; viewAt = DateTime.Now; viewBusy = true;
        ThreadPool.QueueUserWorkItem(delegate { try {
            string at = Access(false); if (at == null) return; var d = Load(); string cid = d["client_id"], uid;
            if (!d.TryGetValue("user_id", out uid) || !d.ContainsKey("login")) { var u = J(Http("GET", "https://api.twitch.tv/helix/users", null, null, at, cid)); System.Collections.ArrayList ul = u == null ? null : u["data"] as System.Collections.ArrayList; if (ul == null || ul.Count == 0) return; var u0 = (Dictionary<string, object>)ul[0]; uid = Convert.ToString(u0["id"]); d["user_id"] = uid; d["login"] = Convert.ToString(u0["login"]); Save(d); }
            var r = J(Http("GET", "https://api.twitch.tv/helix/streams?user_id=" + uid, null, null, at, cid)); System.Collections.ArrayList sl = r == null ? null : r["data"] as System.Collections.ArrayList;
            if (sl == null) return; if (sl.Count == 0) { Viewers = 0; return; }
            var st = (Dictionary<string, object>)sl[0]; int v; int.TryParse(Convert.ToString(st["viewer_count"]), out v); Viewers = v; LiveTitle = Convert.ToString(st["title"]); LiveGame = Convert.ToString(st["game_name"]);
        } catch (Exception) { } finally { viewBusy = false; } });
    }
    // channel login for the read-only chat view: from the linked account, else fan\config\twitch-channel.txt (one word, the operator's channel)
    public static string Channel { get { string l; if (Load().TryGetValue("login", out l) && l != "") return l.ToLowerInvariant(); try { string f = Path.Combine(FanRoot, "config", "twitch-channel.txt"); if (File.Exists(f)) { string c = File.ReadAllText(f).Trim().ToLowerInvariant(); if (System.Text.RegularExpressions.Regex.IsMatch(c, "^[a-z0-9_]{3,25}$")) return c; } } catch (Exception) { } return ""; } }
    public static void ClearViewers() { Viewers = -1; LiveTitle = ""; LiveGame = ""; viewAt = DateTime.MinValue; }
    public static string[] TitleFor(string key) {
        try { foreach (string l in File.ReadAllLines(Path.Combine(FanRoot, "config", "stream-titles.txt"))) { if (l.StartsWith("#") || l.Trim() == "") continue; string[] p = l.Split('|'); if (p.Length >= 3 && p[0].Trim() == key) return new[] { p[1].Trim(), p[2].Trim() }; } } catch (Exception) { }
        return null;
    }
    // set title + category; returns "ok" or a short reason
    public static string SetChannel(string key) {
        string[] tc = TitleFor(key); if (tc == null) return "no title for " + key;
        string at = Access(false); if (at == null) return Linked ? "re-link needed" : "Twitch not linked";
        var d = Load(); string cid = d["client_id"], uid;
        if (!d.TryGetValue("user_id", out uid)) { var u = J(Http("GET", "https://api.twitch.tv/helix/users", null, null, at, cid)); System.Collections.ArrayList ul = u == null ? null : u["data"] as System.Collections.ArrayList; if (ul == null || ul.Count == 0) return "user lookup failed";
            uid = Convert.ToString(((Dictionary<string, object>)ul[0])["id"]); d["user_id"] = uid; Save(d); }
        string gameId = "";
        var g = J(Http("GET", "https://api.twitch.tv/helix/games?name=" + Uri.EscapeDataString(tc[1]), null, null, at, cid)); System.Collections.ArrayList gl = g == null ? null : g["data"] as System.Collections.ArrayList;
        if (gl != null && gl.Count > 0) gameId = Convert.ToString(((Dictionary<string, object>)gl[0])["id"]);
        if (gameId == "") { var sr = J(Http("GET", "https://api.twitch.tv/helix/search/categories?first=1&query=" + Uri.EscapeDataString(tc[1]), null, null, at, cid)); System.Collections.ArrayList sl = sr == null ? null : sr["data"] as System.Collections.ArrayList; if (sl != null && sl.Count > 0) gameId = Convert.ToString(((Dictionary<string, object>)sl[0])["id"]); }
        var body = new Dictionary<string, object> { { "title", tc[0] } }; if (gameId != "") body["game_id"] = gameId;
        string resp = Http("PATCH", "https://api.twitch.tv/helix/channels?broadcaster_id=" + uid, Js.Serialize(body), "application/json", at, cid);
        if (Code(resp) == 204 || Code(resp) == 200) { LastTitle = tc[0]; Status = "title set" + (gameId == "" ? " (category not found)" : ""); return "ok"; }
        Status = "set failed (" + Code(resp) + ")"; return Status;
    }
}
