// Spotify, native: runs BarRaider's Spotify keys (com.barraider.spotify*) and MooseNet's now-playing key against the Spotify
// Web API with the PKCE sign-in (client id only, no client secret). Tokens live in fan\state\spotify.txt (never logged).
// Linking: tap the Now Playing key while unlinked -> browser consent -> http://127.0.0.1:4219/callback. C# 5 only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

static class SpotifyNative {
    public static string FanRoot = "";
    const string Redirect = "http://127.0.0.1:4219/callback";
    const string Scopes = "user-read-playback-state user-modify-playback-state user-read-currently-playing playlist-read-private";
    static string Cfg { get { return Path.Combine(FanRoot, "state", "spotify.txt"); } }
    static JavaScriptSerializer Js = new JavaScriptSerializer();
    static string clientId = "", refresh = "", access = ""; static DateTime accessUntil = DateTime.MinValue, loadedAt = DateTime.MinValue;
    public static string Status = ""; public static volatile bool Linking;
    // now playing (polled)
    public static string Track = "", Artist = "", ArtUrl = "", DeviceName = ""; public static bool Playing; public static int Volume = -1; public static Bitmap Art;
    static string artFor = ""; static int lastVol = 50;

    public static bool Handles(DAction a) { return a != null && a.Uuid != null && (a.Uuid.StartsWith("com.barraider.spotify") || a.Uuid == "net.moosenet.spotify.now"); }
    public static bool Linked { get { Load(); return clientId != "" && refresh != ""; } }
    public static bool HasClient { get { Load(); return clientId != ""; } }
    static void Load() {
        if ((DateTime.Now - loadedAt).TotalSeconds < 5) return; loadedAt = DateTime.Now;
        try { foreach (string l in File.ReadAllLines(Cfg)) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i), v = l.Substring(i + 1).Trim();
                if (k == "client_id") clientId = v; else if (k == "refresh") refresh = v; } } catch (Exception) { }
    }
    static void Save() { try { File.WriteAllLines(Cfg, new[] { "client_id=" + clientId, "refresh=" + refresh }); } catch (Exception) { } loadedAt = DateTime.MinValue; }

    static string Http(string method, string url, string body, string contentType, string bearer) {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = 6000; r.ReadWriteTimeout = 6000;
        if (bearer != null) r.Headers["Authorization"] = "Bearer " + bearer;
        byte[] b = body == null ? (method == "GET" ? null : new byte[0]) : Encoding.UTF8.GetBytes(body);
        if (b != null) { r.ContentType = contentType ?? "application/json"; r.ContentLength = b.Length; if (b.Length > 0) using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length); }
        try { using (HttpWebResponse w = (HttpWebResponse)r.GetResponse()) using (StreamReader sr = new StreamReader(w.GetResponseStream())) return ((int)w.StatusCode) + " " + sr.ReadToEnd(); }
        catch (WebException e) { HttpWebResponse w = e.Response as HttpWebResponse; if (w == null) throw; using (StreamReader sr = new StreamReader(w.GetResponseStream())) return ((int)w.StatusCode) + " " + sr.ReadToEnd(); }
    }
    static string Form(params string[] kv) { StringBuilder sb = new StringBuilder(); for (int i = 0; i + 1 < kv.Length; i += 2) { if (sb.Length > 0) sb.Append('&'); sb.Append(kv[i]).Append('=').Append(Uri.EscapeDataString(kv[i + 1])); } return sb.ToString(); }
    static bool TakeTokens(string resp) {
        int sp = resp.IndexOf(' '); if (!resp.StartsWith("200")) { Status = "token refused (" + resp.Substring(0, Math.Max(0, sp)) + ")"; return false; }
        Dictionary<string, object> d = Js.Deserialize<Dictionary<string, object>>(resp.Substring(sp + 1));
        access = Convert.ToString(d["access_token"]); accessUntil = DateTime.Now.AddSeconds(Convert.ToInt32(d["expires_in"]) - 60);
        object rt; if (d.TryGetValue("refresh_token", out rt) && rt != null) { refresh = Convert.ToString(rt); Save(); }
        return true;
    }
    static string Token() {
        Load(); if (access != "" && DateTime.Now < accessUntil) return access; if (refresh == "") return null;
        try { if (TakeTokens(Http("POST", "https://accounts.spotify.com/api/token", Form("grant_type", "refresh_token", "refresh_token", refresh, "client_id", clientId), "application/x-www-form-urlencoded", null))) return access; }
        catch (Exception e) { Status = "refresh: " + e.Message; }
        return null;
    }
    // ---------------- PKCE link ----------------
    static string B64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    public static void StartLink() {
        Load(); if (clientId == "") { Status = "no client id"; return; } if (Linking) return; Linking = true; Status = "waiting for Spotify consent";
        byte[] rnd = new byte[48]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(rnd);
        string verifier = B64Url(rnd), challenge; using (SHA256 sh = SHA256.Create()) challenge = B64Url(sh.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        string state = B64Url(Guid.NewGuid().ToByteArray());
        new Thread(delegate () {
            TcpListener l = null;
            try {
                l = new TcpListener(IPAddress.Loopback, 4219); l.Start();
                string url = "https://accounts.spotify.com/authorize?" + Form("client_id", clientId, "response_type", "code", "redirect_uri", Redirect, "code_challenge_method", "S256", "code_challenge", challenge, "scope", Scopes, "state", state);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                DateTime until = DateTime.Now.AddMinutes(5);
                while (DateTime.Now < until) {
                    if (!l.Pending()) { Thread.Sleep(200); continue; }
                    using (TcpClient c = l.AcceptTcpClient()) using (NetworkStream ns = c.GetStream()) {
                        byte[] buf = new byte[8192]; int n = ns.Read(buf, 0, buf.Length); string req = Encoding.ASCII.GetString(buf, 0, n);
                        string line = req.Split('\n')[0]; int q = line.IndexOf('?'), e2 = line.IndexOf(' ', Math.Max(0, q));
                        Dictionary<string, string> p = new Dictionary<string, string>();
                        if (q > 0) foreach (string kv in line.Substring(q + 1, e2 - q - 1).Split('&')) { int i = kv.IndexOf('='); if (i > 0) p[kv.Substring(0, i)] = Uri.UnescapeDataString(kv.Substring(i + 1)); }
                        string msg;
                        if (!line.Contains("/callback")) msg = null;
                        else if (!p.ContainsKey("state") || p["state"] != state) msg = "State mismatch - link not completed.";
                        else if (p.ContainsKey("error")) msg = "Spotify said: " + p["error"];
                        else if (p.ContainsKey("code") && TakeTokens(Http("POST", "https://accounts.spotify.com/api/token", Form("grant_type", "authorization_code", "code", p["code"], "redirect_uri", Redirect, "client_id", clientId, "code_verifier", verifier), "application/x-www-form-urlencoded", null))) { msg = "Spotify is linked to your MooseNet Stream Deck. You can close this tab."; Status = "linked"; }
                        else msg = "Token exchange failed: " + Status;
                        string html = "<!doctype html><meta charset=utf-8><body style='background:#0B0918;color:#F5F3FF;font:18px Segoe UI;padding:40px'><h2 style='color:#2BE7DF'>MooseNet Deck</h2><p>" + (msg ?? "") + "</p>";
                        byte[] hb = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nConnection: close\r\nContent-Length: " + Encoding.UTF8.GetByteCount(html) + "\r\n\r\n" + html);
                        ns.Write(hb, 0, hb.Length);
                        if (msg != null) break;
                    }
                }
                if (Status == "waiting for Spotify consent") Status = "link timed out";
            } catch (Exception e) { Status = "link: " + e.Message; }
            finally { try { if (l != null) l.Stop(); } catch (Exception) { } Linking = false; }
        }) { IsBackground = true }.Start();
    }
    // ---------------- player ----------------
    static string Api(string method, string path, string body) { string t = Token(); if (t == null) return "401 not linked"; return Http(method, "https://api.spotify.com/v1/" + path, body, "application/json", t); }
    static string DeviceId() {
        try { string r = Api("GET", "me/player/devices", null); if (!r.StartsWith("200")) return null;
            Dictionary<string, object> d = Js.Deserialize<Dictionary<string, object>>(r.Substring(4)); System.Collections.ArrayList list = d["devices"] as System.Collections.ArrayList;
            string best = null; foreach (object o in list) { Dictionary<string, object> dv = (Dictionary<string, object>)o; string id = Convert.ToString(dv["id"]);
                if (Convert.ToBoolean(dv["is_active"])) return id; if (Convert.ToString(dv["type"]) == "Computer" || best == null) best = id; }
            return best; } catch (Exception) { return null; }
    }
    static string WithDevice(string path, string body, string method) {
        string r = Api(method, path, body);
        if (r.StartsWith("404")) { string dev = DeviceId(); if (dev != null) r = Api(method, path + (path.Contains("?") ? "&" : "?") + "device_id=" + dev, body); }
        return r;
    }
    public static void Run(DAction a) {
        if (!Linked) { StartLink(); return; }
        string r = "";
        try {
            switch (a.Uuid) {
                case "net.moosenet.spotify.now": case "com.barraider.spotifyplaypause": r = WithDevice(Playing ? "me/player/pause" : "me/player/play", null, "PUT"); Playing = !Playing; break;
                case "com.barraider.spotifynext": r = WithDevice("me/player/next", null, "POST"); break;
                case "com.barraider.spotifyprevious": case "com.barraider.spotifyprev": r = WithDevice("me/player/previous", null, "POST"); break;
                case "com.barraider.spotifyvolup": case "com.barraider.spotifyvoldown": {
                    int step = 10; object v; if (a.Settings != null && a.Settings.TryGetValue("volumeStep", out v)) int.TryParse(Convert.ToString(v), out step);
                    int vol = Math.Max(0, Math.Min(100, (Volume < 0 ? 50 : Volume) + (a.Uuid.EndsWith("up") ? step : -step))); r = WithDevice("me/player/volume?volume_percent=" + vol, null, "PUT"); Volume = vol; break; }
                case "com.barraider.spotifyvoltoggle": { int vol = Volume > 0 ? 0 : (lastVol > 0 ? lastVol : 50); if (Volume > 0) lastVol = Volume; r = WithDevice("me/player/volume?volume_percent=" + vol, null, "PUT"); Volume = vol; break; }
                case "com.barraider.spotifyplayplaylist": {
                    object v; string uri = a.Settings != null && a.Settings.TryGetValue("playlistsSelected", out v) ? Convert.ToString(v) : "";
                    if (uri == "") { Status = "no playlist set"; break; }
                    r = WithDevice("me/player/play", "{\"context_uri\":\"" + uri + "\"}", "PUT"); Playing = true; break; }
                default: Status = "unsupported: " + a.Uuid; break;
            }
            a.Flash = DateTime.Now; a.FlashOk = r.StartsWith("2"); if (!a.FlashOk && r.Length > 0) Status = r.Substring(0, Math.Min(80, r.Length));
        } catch (Exception e) { Status = e.Message; a.Flash = DateTime.Now; a.FlashOk = false; }
        pollAt = DateTime.MinValue;
    }
    static DateTime pollAt = DateTime.MinValue;
    public static void Poll() {   // called from the deck loop; does network on a worker thread at most every 3 s
        if (!Linked || (DateTime.Now - pollAt).TotalSeconds < 3 || polling) return; pollAt = DateTime.Now; polling = true;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                string r = Api("GET", "me/player", null);
                if (r.StartsWith("204")) { Playing = false; Track = ""; DeviceName = ""; return; }
                if (!r.StartsWith("200")) return;
                Dictionary<string, object> d = Js.Deserialize<Dictionary<string, object>>(r.Substring(4));
                Playing = Convert.ToBoolean(d["is_playing"]);
                Dictionary<string, object> dev = d["device"] as Dictionary<string, object>; if (dev != null) { DeviceName = Convert.ToString(dev["name"]); object vp = dev["volume_percent"]; Volume = vp == null ? -1 : Convert.ToInt32(vp); }
                Dictionary<string, object> it = d["item"] as Dictionary<string, object>;
                if (it != null) {
                    Track = Convert.ToString(it["name"]); System.Collections.ArrayList ar = it["artists"] as System.Collections.ArrayList;
                    Artist = ar != null && ar.Count > 0 ? Convert.ToString(((Dictionary<string, object>)ar[0])["name"]) : "";
                    Dictionary<string, object> al = it["album"] as Dictionary<string, object>; System.Collections.ArrayList im = al == null ? null : al["images"] as System.Collections.ArrayList;
                    string url = im != null && im.Count > 0 ? Convert.ToString(((Dictionary<string, object>)im[Math.Min(1, im.Count - 1)])["url"]) : "";
                    if (url != "" && url != artFor) { artFor = url; using (WebClient wc = new WebClient()) using (MemoryStream ms = new MemoryStream(wc.DownloadData(url))) using (Bitmap b = new Bitmap(ms)) { Bitmap old = Art; Art = new Bitmap(b, 144, 144); if (old != null) old.Dispose(); } }
                }
            } catch (Exception) { } finally { polling = false; }
        });
    }
    static volatile bool polling;
    public static void SetClient(string id) { Load(); clientId = id.Trim(); Save(); }
}
