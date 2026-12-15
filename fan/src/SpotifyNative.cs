// Spotify, native: BarRaider's Spotify keys (com.barraider.spotify*) plus MooseNet Spotify keys (net.moosenet.spotify {op})
// against the Spotify Web API, PKCE sign-in (client id only, no secret). Tokens in fan\state\spotify.txt (never logged).
// Linking: tap any Spotify key while unlinked -> browser consent -> http://127.0.0.1:4219/callback. C# 5 only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

static class SpotifyNative {
    public static string FanRoot = "", NodeRoot = "";
    const string Redirect = "http://127.0.0.1:4219/callback";
    public const string Scopes = "user-read-playback-state user-modify-playback-state user-read-currently-playing playlist-read-private playlist-read-collaborative " +
        "playlist-modify-private playlist-modify-public user-library-read user-library-modify user-read-recently-played user-top-read";
    static string Cfg { get { return Path.Combine(FanRoot, "state", "spotify.txt"); } }
    static string ArtDir { get { string d = Path.Combine(FanRoot, "state", "spotify-art"); try { Directory.CreateDirectory(d); } catch (Exception) { } return d; } }
    static JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
    static string clientId = "", refresh = "", access = "", scopes = "", userId = "", picks = ""; static DateTime accessUntil = DateTime.MinValue, loadedAt = DateTime.MinValue;
    public static string Status = ""; public static volatile bool Linking;
    // player state (polled)
    public static string Track = "", Artist = "", Album = "", TrackUri = "", ArtistUri = "", AlbumUri = "", ContextUri = "", DeviceName = "", Repeat = "off", UpNext = "", UpNextArtist = "";
    public static bool Playing, Shuffle, Liked; public static int Volume = -1, ProgressMs, DurationMs; public static DateTime ProgressAt = DateTime.Now;
    public static Bitmap Art, ArtBig; public static Color[] ArtPal = new Color[0]; static string artFor = ""; public static string ArtUrl { get { return artFor; } } static int lastVol = 50;
    public static bool AlbumLights; public static DateTime SleepAt = DateTime.MaxValue; public static bool SleepLights;
    public static List<string[]> Devices = new List<string[]>();   // id, name, type, active

    public class Item { public string Name, Uri, Owner, Image, Sub; }
    public static List<Item> Mine = new List<Item>(), Followed = new List<Item>(), TopArtists = new List<Item>(), Recent = new List<Item>();
    static Dictionary<string, List<Item>> searchCache = new Dictionary<string, List<Item>>(); static Dictionary<string, DateTime> searchAt = new Dictionary<string, DateTime>();
    public static Dictionary<string, int> Offset = new Dictionary<string, int>();

    public static bool Handles(DAction a) { return a != null && a.Uuid != null && (a.Uuid.StartsWith("com.barraider.spotify") || a.Uuid.StartsWith("net.moosenet.spotify")); }
    public static bool Linked { get { Load(); return clientId != "" && refresh != ""; } }
    public static bool HasClient { get { Load(); return clientId != ""; } }
    public static bool NeedsRelink { get { Load(); return Linked && !scopes.Contains("user-top-read"); } }
    static void Load() {
        if ((DateTime.Now - loadedAt).TotalSeconds < 5) return; loadedAt = DateTime.Now;
        try { foreach (string l in File.ReadAllLines(Cfg)) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i), v = l.Substring(i + 1).Trim();
                if (k == "client_id") clientId = v; else if (k == "refresh") refresh = v; else if (k == "scopes") scopes = v; else if (k == "picks") picks = v; } } catch (Exception) { }
    }
    static void Save() { try { File.WriteAllLines(Cfg, new[] { "client_id=" + clientId, "refresh=" + refresh, "scopes=" + scopes, "picks=" + picks }); } catch (Exception) { } loadedAt = DateTime.MinValue; }

    static string Http(string method, string url, string body, string contentType, string bearer) {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = 8000; r.ReadWriteTimeout = 8000;
        if (bearer != null) r.Headers["Authorization"] = "Bearer " + bearer;
        byte[] b = body == null ? (method == "GET" || method == "DELETE" && body == null ? null : new byte[0]) : Encoding.UTF8.GetBytes(body);
        if (b != null) { r.ContentType = contentType ?? "application/json"; r.ContentLength = b.Length; if (b.Length > 0) using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length); }
        try { using (HttpWebResponse w = (HttpWebResponse)r.GetResponse()) using (StreamReader sr = new StreamReader(w.GetResponseStream())) return ((int)w.StatusCode) + " " + sr.ReadToEnd(); }
        catch (WebException e) { HttpWebResponse w = e.Response as HttpWebResponse; if (w == null) throw; if ((int)w.StatusCode == 429) { int ra; lastRetryAfter = int.TryParse(w.Headers["Retry-After"], out ra) ? ra : 60; } using (StreamReader sr = new StreamReader(w.GetResponseStream())) return ((int)w.StatusCode) + " " + sr.ReadToEnd(); }
    }
    static string Form(params string[] kv) { StringBuilder sb = new StringBuilder(); for (int i = 0; i + 1 < kv.Length; i += 2) { if (sb.Length > 0) sb.Append('&'); sb.Append(kv[i]).Append('=').Append(Uri.EscapeDataString(kv[i + 1])); } return sb.ToString(); }
    static bool TakeTokens(string resp) {
        int sp = resp.IndexOf(' '); if (!resp.StartsWith("200")) { Status = "token refused (" + resp.Substring(0, Math.Max(0, sp)) + ")"; return false; }
        Dictionary<string, object> d = Js.Deserialize<Dictionary<string, object>>(resp.Substring(sp + 1));
        access = Convert.ToString(d["access_token"]); accessUntil = DateTime.Now.AddSeconds(Convert.ToInt32(d["expires_in"]) - 60);
        object rt; if (d.TryGetValue("refresh_token", out rt) && rt != null) refresh = Convert.ToString(rt);
        object sc; if (d.TryGetValue("scope", out sc) && sc != null) scopes = Convert.ToString(sc);
        Save(); return true;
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
                        else if (p.ContainsKey("code") && TakeTokens(Http("POST", "https://accounts.spotify.com/api/token", Form("grant_type", "authorization_code", "code", p["code"], "redirect_uri", Redirect, "client_id", clientId, "code_verifier", verifier), "application/x-www-form-urlencoded", null))) { msg = "Spotify is linked to your MooseNet Stream Deck. You can close this tab."; Status = "linked"; libAt = DateTime.MinValue; }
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
    // ---------------- api helpers ----------------
    static DateTime blockedUntil = DateTime.MinValue; static int lastRetryAfter;
    static string Api(string method, string path, string body) {
        if (DateTime.Now < blockedUntil) return "429 backing off until " + blockedUntil.ToString("HH:mm:ss");
        string t = Token(); if (t == null) return "401 not linked";
        string r = Http(method, path.StartsWith("http") ? path : "https://api.spotify.com/v1/" + path, body, "application/json", t);
        if (r.StartsWith("429")) { int wait = Math.Max(30, Math.Min(43200, lastRetryAfter)); blockedUntil = DateTime.Now.AddSeconds(wait); Status = "Spotify rate limit: paused " + wait + " s"; SLog("429 on " + method + " " + path + ": Retry-After " + lastRetryAfter + " s, pausing " + wait + " s"); }
        return r; }
    static Dictionary<string, object> J(string resp) { int sp = resp.IndexOf(' '); return resp.StartsWith("2") && sp > 0 && resp.Length > sp + 1 ? Js.Deserialize<Dictionary<string, object>>(resp.Substring(sp + 1)) : null; }
    static object P(object o, params string[] path) { foreach (string k in path) { Dictionary<string, object> d = o as Dictionary<string, object>; if (d == null || !d.ContainsKey(k)) return null; o = d[k]; } return o; }
    static string Str(object o, params string[] path) { object v = P(o, path); return v == null ? "" : Convert.ToString(v); }
    static System.Collections.ArrayList Arr(object o, params string[] path) { return P(o, path) as System.Collections.ArrayList ?? new System.Collections.ArrayList(); }
    static string ImgOf(object o) { System.Collections.ArrayList im = Arr(o, "images"); if (im.Count == 0) im = Arr(o, "album", "images"); if (im.Count == 0) return ""; return Str(im[Math.Min(1, im.Count - 1)], "url"); }
    static string DeviceId() {
        try { Dictionary<string, object> d = J(Api("GET", "me/player/devices", null)); if (d == null) return null; string best = null;
            SLog("devices: " + string.Join(", ", Arr(d, "devices").Cast<object>().Select(o => Str(o, "name") + "/" + Str(o, "type") + (Convert.ToBoolean(P(o, "is_active")) ? "*" : "")).ToArray()) + (Arr(d, "devices").Count == 0 ? "(none)" : ""));
            foreach (object o in Arr(d, "devices")) { string id = Str(o, "id"); if (Convert.ToBoolean(P(o, "is_active"))) return id; if (Str(o, "type") == "Computer" || best == null) best = id; } return best; } catch (Exception) { return null; }
    }
    static string WithDevice(string method, string path, string body) {
        string r = Api(method, path, body);
        if (r.StartsWith("404")) { string dev = DeviceId(); if (dev != null) r = Api(method, path + (path.Contains("?") ? "&" : "?") + "device_id=" + dev, body); else SLog(method + " " + path + " -> 404 and no Spotify device found"); }
        if (!r.StartsWith("2")) { SLog(method + " " + path + " -> " + Clip(r)); Status = "Spotify: " + Clip(r, 60); }
        return r;
    }
    static string PlayContext(string uri) { return WithDevice("PUT", "me/player/play", "{\"context_uri\":\"" + uri + "\"}"); }
    static string PlayUris(IEnumerable<string> uris) { return WithDevice("PUT", "me/player/play", "{\"uris\":[" + string.Join(",", uris.Take(100).Select(u => "\"" + u + "\"").ToArray()) + "]}"); }

    // ---------------- library (every 10 min) + search ----------------
    static DateTime libAt = DateTime.MinValue; static volatile bool libBusy;
    // ---- API budget (2026-12-09: Spotify locked the app ~8 h for QUOTA_EXCEEDED) ----
    // Library 6 h, searches 7 days, both persisted to state\spotify-cache.json so restarts cost nothing.
    // Poll: 8 s on a Spotify page while playing, 20 s on a Spotify page, 60 s off-page while playing, 5 min idle. Any key press polls at once.
    const double LibraryHours = 6, SearchHours = 168;
    public static volatile bool Visible;
    static double PollEvery() { return Visible ? (Playing ? 8 : 20) : (Playing ? 60 : 300); }
    static string CacheFile { get { return Path.Combine(FanRoot, "state", "spotify-cache.json"); } }
    static bool cacheLoaded; static readonly object cacheLock = new object();
    public class CacheDoc { public List<Item> Mine, Followed, TopArtists, Recent; public string UserId; public DateTime LibAt; public Dictionary<string, List<Item>> Search; public Dictionary<string, DateTime> SearchAt; }
    static void LoadCache() {
        if (cacheLoaded) return; cacheLoaded = true;
        try { if (!File.Exists(CacheFile)) return; CacheDoc c = Js.Deserialize<CacheDoc>(File.ReadAllText(CacheFile));
            if (c == null) return; if (c.Mine != null) Mine = c.Mine; if (c.Followed != null) Followed = c.Followed; if (c.TopArtists != null) TopArtists = c.TopArtists; if (c.Recent != null) Recent = c.Recent;
            if (!string.IsNullOrEmpty(c.UserId)) userId = c.UserId; libAt = c.LibAt.ToLocalTime();
            if (c.Search != null && c.SearchAt != null) foreach (var kv in c.Search) { DateTime t; if (c.SearchAt.TryGetValue(kv.Key, out t)) { searchCache[kv.Key] = kv.Value; searchAt[kv.Key] = t.ToLocalTime(); } }
            SLog("cache loaded: " + Mine.Count + " mine, " + searchCache.Count + " searches, library age " + Math.Round((DateTime.Now - libAt).TotalHours, 1) + " h");
        } catch (Exception e) { SLog("cache load failed: " + e.Message); }
    }
    static void SaveCache() {
        try { lock (cacheLock) { CacheDoc c = new CacheDoc { Mine = Mine, Followed = Followed, TopArtists = TopArtists, Recent = Recent, UserId = userId, LibAt = libAt.ToUniversalTime(),
                Search = new Dictionary<string, List<Item>>(searchCache), SearchAt = searchAt.Where(kv => searchCache.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value.ToUniversalTime()) };
            string tmp = CacheFile + ".tmp"; File.WriteAllText(tmp, Js.Serialize(c)); if (File.Exists(CacheFile)) File.Delete(CacheFile); File.Move(tmp, CacheFile); } }
        catch (Exception e) { SLog("cache save failed: " + e.Message); }
    }
    static void LoadLibrary() {
        LoadCache();
        if (libBusy || (DateTime.Now - libAt).TotalHours < LibraryHours) return; libBusy = true; libAt = DateTime.Now;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                Dictionary<string, object> me = J(Api("GET", "me", null)); if (me != null) userId = Str(me, "id");
                List<Item> mine = new List<Item>(), fol = new List<Item>(); string next = "me/playlists?limit=50";
                for (int guard = 0; next != "" && guard < 20; guard++) { Dictionary<string, object> d = J(Api("GET", next, null)); if (d == null) break;
                    foreach (object o in Arr(d, "items")) { if (o == null) continue; Item it = new Item { Name = Str(o, "name"), Uri = Str(o, "uri"), Owner = Str(o, "owner", "id"), Image = ImgOf(o), Sub = Str(o, "tracks", "total") + " tracks" };
                        if (it.Owner == userId) mine.Add(it); else fol.Add(it); }
                    next = Str(d, "next"); }
                if (mine.Count == 0 && fol.Count == 0) { libAt = DateTime.Now.AddHours(-LibraryHours).AddMinutes(15); Status = "library: Spotify unavailable, keeping cached lists"; return; }   // blocked/offline: keep what we have, retry in 15 min
                Mine = mine; Followed = fol;
                Dictionary<string, object> ta = J(Api("GET", "me/top/artists?limit=24&time_range=medium_term", null));
                if (ta != null) TopArtists = Arr(ta, "items").Cast<object>().Select(o => new Item { Name = Str(o, "name"), Uri = Str(o, "uri"), Image = ImgOf(o), Sub = "artist radio" }).ToList();
                Dictionary<string, object> rp = J(Api("GET", "me/player/recently-played?limit=50", null));
                if (rp != null) { List<Item> rec = new List<Item>(); HashSet<string> seen = new HashSet<string>();
                    foreach (object o in Arr(rp, "items")) { string cu = Str(o, "context", "uri"); string key = cu != "" ? cu : Str(o, "track", "album", "uri"); if (key == "" || !seen.Add(key)) continue;
                        Item it = Mine.Concat(Followed).FirstOrDefault(x => x.Uri == key); if (it == null) it = new Item { Name = cu.Contains(":playlist:") ? "Playlist" : Str(o, "track", "album", "name"), Uri = key, Image = ImgOf(P(o, "track")), Sub = Str(Arr(o, "track", "artists").Cast<object>().FirstOrDefault(), "name") };
                        rec.Add(it); }
                    Recent = rec; }
                Status = "library: " + Mine.Count + " mine, " + Followed.Count + " followed"; SaveCache(); SLog("library refreshed (" + Mine.Count + " mine, " + Followed.Count + " followed); next in " + LibraryHours + " h");
            } catch (Exception e) { Status = "library: " + e.Message; } finally { libBusy = false; }
        });
    }
    static void SLog(string m) { try { File.AppendAllText(Path.Combine(FanRoot, "logs", "spotify.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch (Exception) { } }
    public static List<Item> Search(string q) {
        LoadCache();
        List<Item> l; DateTime at; if (searchCache.TryGetValue(q, out l) && searchAt.TryGetValue(q, out at) && (DateTime.Now - at).TotalHours < SearchHours) return l;
        if (searchAt.TryGetValue(q, out at) && (DateTime.Now - at).TotalSeconds < 60) return l ?? new List<Item>(); searchAt[q] = DateTime.Now;
        ThreadPool.QueueUserWorkItem(delegate {
            try { string raw = Api("GET", "search?type=playlist&limit=10&q=" + Uri.EscapeDataString(q), null); Dictionary<string, object> d = J(raw); if (d == null) { SLog("search \"" + q + "\" -> " + (raw == null ? "null" : raw.Length > 160 ? raw.Substring(0, 160) : raw)); return; }
                searchCache[q] = Arr(d, "playlists", "items").Cast<object>().Where(o => o != null).Select(o => new Item { Name = Str(o, "name"), Uri = Str(o, "uri"), Owner = Str(o, "owner", "display_name"), Image = ImgOf(o), Sub = Str(o, "owner", "display_name") }).ToList(); searchAt[q] = DateTime.Now; SaveCache(); SLog("search \"" + q + "\" -> " + searchCache[q].Count); } catch (Exception e) { SLog("search \"" + q + "\" error " + e.Message); }
        });
        return l ?? new List<Item>();
    }
    public static List<Item> ListOf(string list) {
        if (list == "mine") return Mine; if (list == "followed") return Followed; if (list == "artists") return TopArtists; if (list == "recent") return Recent;
        if (list.StartsWith("search:")) return Search(list.Substring(7)); return new List<Item>();
    }
    public static Item Slot(string list, int index) { int off; Offset.TryGetValue(list, out off); List<Item> l = ListOf(list); int i = off + index; return i >= 0 && i < l.Count ? l[i] : null; }
    // cover art: downloaded once to state\spotify-art, decoded once
    static Dictionary<string, Bitmap> imgs = new Dictionary<string, Bitmap>(); static HashSet<string> fetching = new HashSet<string>();
    public static Bitmap Image(string url) {
        if (string.IsNullOrEmpty(url)) return null; Bitmap b; lock (imgs) if (imgs.TryGetValue(url, out b)) return b;
        string f = Path.Combine(ArtDir, ((uint)url.GetHashCode()).ToString("X8") + ".jpg");
        if (File.Exists(f)) { try { using (Bitmap t = new Bitmap(f)) b = new Bitmap(t, 144, 144); lock (imgs) imgs[url] = b; return b; } catch (Exception) { } }
        lock (fetching) { if (fetching.Contains(url)) return null; fetching.Add(url); }
        ThreadPool.QueueUserWorkItem(delegate { try { using (WebClient wc = new WebClient()) wc.DownloadFile(url, f); } catch (Exception) { } });
        return null;
    }

    // ---------------- run ----------------
    static string Set(DAction a, string k, string d) { object v; return a.Settings != null && a.Settings.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : d; }
    // Fallback when the Web API refuses (rate limit / no device): Windows media keys drive the Spotify desktop app directly.
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    static void MediaKey(byte vk) { try { keybd_event(vk, 0, 1, UIntPtr.Zero); keybd_event(vk, 0, 3, UIntPtr.Zero); SLog("media key 0x" + vk.ToString("X2") + " (API unavailable)"); } catch (Exception) { } }
    public static void Run(DAction a) {
        if (!Linked || (NeedsRelink && a.Uuid == "net.moosenet.spotify" && Set(a, "op", "") == "relink")) { StartLink(); return; }
        string op = a.Uuid == "net.moosenet.spotify" ? Set(a, "op", "now") : a.Uuid == "net.moosenet.spotify.now" ? "now" : a.Uuid.Replace("com.barraider.spotify", "br-");
        string r = "";
        try {
            switch (op) {
                case "now": case "play": case "br-playpause": r = WithDevice("PUT", Playing ? "me/player/pause" : "me/player/play", null); if (!r.StartsWith("2")) MediaKey(0xB3); Playing = !Playing; break;
                case "next": case "br-next": r = WithDevice("POST", "me/player/next", null); if (!r.StartsWith("2")) MediaKey(0xB0); break;
                case "prev": case "br-previous": case "br-prev": r = WithDevice("POST", "me/player/previous", null); if (!r.StartsWith("2")) MediaKey(0xB1); break;
                case "seekback": case "seekfwd": { int pos = Math.Max(0, Pos() + (op == "seekfwd" ? 15000 : -15000)); r = WithDevice("PUT", "me/player/seek?position_ms=" + pos, null); ProgressMs = pos; ProgressAt = DateTime.Now; break; }
                case "volup": case "voldown": case "br-volup": case "br-voldown": {
                    int step = int.Parse(Set(a, "volumeStep", Set(a, "step", "8"))); int vol = Math.Max(0, Math.Min(100, (Volume < 0 ? 50 : Volume) + (op.EndsWith("up") ? step : -step)));
                    r = WithDevice("PUT", "me/player/volume?volume_percent=" + vol, null); Volume = vol; break; }
                case "mute": case "br-voltoggle": { int vol = Volume > 0 ? 0 : (lastVol > 0 ? lastVol : 50); if (Volume > 0) lastVol = Volume; r = WithDevice("PUT", "me/player/volume?volume_percent=" + vol, null); Volume = vol; break; }
                case "shuffle": r = WithDevice("PUT", "me/player/shuffle?state=" + (!Shuffle).ToString().ToLowerInvariant(), null); Shuffle = !Shuffle; break;
                case "repeat": { string nx = Repeat == "off" ? "context" : Repeat == "context" ? "track" : "off"; r = WithDevice("PUT", "me/player/repeat?state=" + nx, null); Repeat = nx; break; }
                case "like": { string id = TrackUri.Replace("spotify:track:", ""); if (id == "") break; r = Api(Liked ? "DELETE" : "PUT", "me/tracks?ids=" + id, null); Liked = !Liked; break; }
                case "bookmark": r = Bookmark(); break;
                case "device": { RefreshDevices(); if (Devices.Count == 0) { Status = "no Spotify devices online"; break; } int i = Devices.FindIndex(d => d[3] == "1"); string[] nx = Devices[(i + 1) % Devices.Count];
                    r = Api("PUT", "me/player", "{\"device_ids\":[\"" + nx[0] + "\"],\"play\":" + (Playing ? "true" : "false") + "}"); DeviceName = nx[1]; break; }
                case "artist": if (ArtistUri != "") r = PlayContext(ArtistUri); break;
                case "album": if (AlbumUri != "") r = PlayContext(AlbumUri); break;
                case "slot": { Item it = Slot(Set(a, "list", "mine"), int.Parse(Set(a, "index", "0"))); if (it != null) { r = PlayContext(it.Uri); Playing = true; } break; }
                case "page": { string l = Set(a, "list", "mine"); int d = int.Parse(Set(a, "dir", "1")), per = int.Parse(Set(a, "per", "24")), n = ListOf(l).Count, off; Offset.TryGetValue(l, out off);
                    off += d * per; if (off >= n) off = 0; if (off < 0) off = Math.Max(0, (n - 1) / per * per); Offset[l] = off; r = "200"; break; }
                case "top": { Dictionary<string, object> d = J(Api("GET", "me/top/tracks?limit=50&time_range=" + Set(a, "range", "short_term"), null));
                    if (d != null) { List<string> u = Arr(d, "items").Cast<object>().Select(o => Str(o, "uri")).ToList(); Random rn = new Random(); if (Set(a, "shuffle", "1") == "1") u = u.OrderBy(x => rn.Next()).ToList(); r = PlayUris(u); } break; }
                case "liked": { List<string> u = new List<string>(); for (int off = 0; off < 200; off += 50) { Dictionary<string, object> d = J(Api("GET", "me/tracks?limit=50&offset=" + off, null)); if (d == null) break; u.AddRange(Arr(d, "items").Cast<object>().Select(o => Str(o, "track", "uri"))); }
                    Random rn = new Random(); r = PlayUris(u.OrderBy(x => rn.Next())); break; }
                case "vibe": { List<Item> l = ListOf("search:" + Set(a, "q", "chill")); if (l.Count == 0) { Thread.Sleep(1500); l = ListOf("search:" + Set(a, "q", "chill")); }
                    if (l.Count > 0) { int pick = int.Parse(Set(a, "pick", "0")); r = PlayContext(l[Math.Min(pick, l.Count - 1)].Uri); Playing = true; }
                    string sc = Set(a, "scene", ""); if (sc != "") SetLight("scene", sc); string hue = Set(a, "hue", ""); if (hue != "") HueNative.Mood(Set(a, "huetarget", "all"), hue); break; }
                case "albumlights": AlbumLights = !AlbumLights; if (AlbumLights) { WritePalette(); SetLight("scene", "album-art"); } else SetLight("scene", Set(a, "restore", "violet-waterline")); r = "200"; break;
                case "sleep": { int min = int.Parse(Set(a, "min", "30")); if (min <= 0 || SleepAt != DateTime.MaxValue && Set(a, "toggle", "1") == "1" && Math.Abs((SleepAt - DateTime.Now).TotalMinutes - min) < 1) { SleepAt = DateTime.MaxValue; Status = "sleep timer off"; }
                    else { SleepAt = DateTime.Now.AddMinutes(min); SleepLights = Set(a, "lights", "0") == "1"; if (SleepLights) HueNative.RunRoutine("winddown"); Status = "sleep in " + min + " min"; } r = "200"; break; }
                case "relink": StartLink(); return;
                case "safe": SafeMode = !SafeMode; r = "200"; break;
                case "mypick": {   // random pick from the user's own playlists by name (names "A|B|C", optional uris "spotify:playlist:x|...")
                    Func<string, string> norm = x => new string((x ?? "").ToLowerInvariant().Where(ch => char.IsLetterOrDigit(ch)).ToArray());
                    HashSet<string> want = new HashSet<string>(Set(a, "names", "").Split('|').Select(norm).Where(x => x != ""));
                    List<string> uris = Set(a, "uris", "").Split('|').Where(x => x.StartsWith("spotify:")).ToList();
                    foreach (Item it in ListOf("mine").Concat(ListOf("followed"))) if (want.Contains(norm(it.Name)) && !uris.Contains(it.Uri)) uris.Add(it.Uri);
                    if (uris.Count == 0) { Status = "none of those playlists found"; r = "404"; break; }
                    string pickU = uris[new Random().Next(uris.Count)]; r = PlayContext(pickU);
                    if (r.StartsWith("2")) { Playing = true; Api("PUT", "me/player/shuffle?state=true", null); }
                    else { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(pickU) { UseShellExecute = true }); } catch (Exception) { } Status = "Spotify API paused - opened the playlist, press play"; }
                    SLog("mypick -> " + pickU + " (" + r + ")");
                    string sc = Set(a, "scene", ""); if (sc != "") SetLight("scene", sc); string hue = Set(a, "hue", ""); if (hue != "") HueNative.Mood(Set(a, "huetarget", "all"), hue); break; }
                case "safeplay": { List<Item> l = ListOf("search:" + Set(a, "q", "StreamBeats lofi")); if (l.Count == 0) { Thread.Sleep(1500); l = ListOf("search:" + Set(a, "q", "StreamBeats lofi")); }
                    Item pick = l.FirstOrDefault(x => (x.Name + " " + x.Owner).ToLowerInvariant().Contains("streambeats")) ?? l.FirstOrDefault(); if (pick != null) { r = PlayContext(pick.Uri); Playing = true; }
                    string sc = Set(a, "scene", ""); if (sc != "") SetLight("scene", sc); break; }
                case "br-playplaylist": { string uri = Set(a, "playlistsSelected", ""); if (uri != "") { r = PlayContext(uri); Playing = true; } break; }
                default: Status = "unsupported: " + op; break;
            }
            a.Flash = DateTime.Now; a.FlashOk = r.StartsWith("2") || r == ""; if (!r.StartsWith("2") && r.Length > 0) Status = r.Substring(0, Math.Min(90, r.Length));
        } catch (Exception e) { Status = e.Message; a.Flash = DateTime.Now; a.FlashOk = false; }
        pollAt = DateTime.MinValue;
    }
    static string Bookmark() {   // save the current track to the "Deck Picks" playlist (created on first use)
        if (TrackUri == "") return "";
        if (picks == "") { Dictionary<string, object> me = J(Api("GET", "me", null)); string uid = Str(me, "id");
            Dictionary<string, object> pl = J(Api("POST", "users/" + uid + "/playlists", "{\"name\":\"Deck Picks\",\"description\":\"Tracks bookmarked from the MooseNet Stream Deck\",\"public\":false}"));
            picks = Str(pl, "id"); Save(); }
        return picks == "" ? "500 could not create Deck Picks" : Api("POST", "playlists/" + picks + "/tracks", "{\"uris\":[\"" + TrackUri + "\"]}");
    }
    static void RefreshDevices() { try { Dictionary<string, object> d = J(Api("GET", "me/player/devices", null)); if (d != null) Devices = Arr(d, "devices").Cast<object>().Select(o => new[] { Str(o, "id"), Str(o, "name"), Str(o, "type"), Convert.ToBoolean(P(o, "is_active")) ? "1" : "0" }).ToList(); } catch (Exception) { } }
    public static int Pos() { return Playing ? Math.Min(DurationMs, ProgressMs + (int)(DateTime.Now - ProgressAt).TotalMilliseconds) : ProgressMs; }
    static void SetLight(string k, string v) {
        string f = Path.Combine(FanRoot, "state", "light.txt");
        try { List<string> o = new List<string>(); bool done = false; foreach (string l in File.ReadAllLines(f)) { if (l.StartsWith(k + "=")) { o.Add(k + "=" + v); done = true; } else o.Add(l); } if (!done) o.Add(k + "=" + v); File.WriteAllLines(f, o.ToArray()); } catch (Exception) { }
    }
    // album palette -> state\album-palette.txt (the lighting engine's runtime-album scene source)
    static void WritePalette() { try { if (ArtPal.Length >= 3) File.WriteAllText(Path.Combine(FanRoot, "state", "album-palette.txt"), string.Join(",", ArtPal.Take(3).Select(c => string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B)).ToArray())); } catch (Exception) { } }
    static Color[] Palette(Bitmap b) {
        List<Color> px = new List<Color>(); using (Bitmap s = new Bitmap(b, 12, 12)) for (int y = 0; y < 12; y++) for (int x = 0; x < 12; x++) px.Add(s.GetPixel(x, y));
        // score by saturation x brightness, then greedily pick distinct hues
        List<Color> pick = new List<Color>();
        foreach (Color c in px.OrderByDescending(c => c.GetSaturation() * (0.35 + c.GetBrightness()))) {
            if (pick.All(p => Math.Abs(p.GetHue() - c.GetHue()) > 28 && Math.Abs(p.GetHue() - c.GetHue()) < 332 || Math.Abs(p.GetBrightness() - c.GetBrightness()) > 0.35)) pick.Add(c);
            if (pick.Count == 3) break; }
        while (pick.Count < 3) pick.Add(px[pick.Count * 37 % px.Count]);
        return pick.Select(c => { double s = Math.Max(1, 255.0 / Math.Max(1, Math.Max((int)c.R, Math.Max((int)c.G, (int)c.B)))) ; s = Math.Min(s, 1.6); return Color.FromArgb(Math.Min(255, (int)(c.R * s)), Math.Min(255, (int)(c.G * s)), Math.Min(255, (int)(c.B * s))); }).ToArray();
    }

    // ---------------- poll (from the deck loop; network on a worker, every 2.5 s) ----------------
    static DateTime pollAt = DateTime.MinValue, pollErrAt = DateTime.MinValue; static volatile bool polling;
    static string Clip(string r, int n = 200) { if (r == null) return "(null)"; r = r.Replace("\r", " ").Replace("\n", " "); return r.Length > n ? r.Substring(0, n) : r; }
    public static void Poll() {
        if (!Linked) return;
        if (SleepAt != DateTime.MaxValue && DateTime.Now >= SleepAt) { SleepAt = DateTime.MaxValue; ThreadPool.QueueUserWorkItem(delegate { try { WithDevice("PUT", "me/player/pause", null); } catch (Exception) { } }); Playing = false; }
        LoadLibrary();
        if (polling || (DateTime.Now - pollAt).TotalSeconds < PollEvery()) return; pollAt = DateTime.Now; polling = true;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                string resp = Api("GET", "me/player?additional_types=episode", null);
                if (resp.StartsWith("204")) { Playing = false; Track = ""; DeviceName = ""; return; }
                if (!resp.StartsWith("2") && (DateTime.Now - pollErrAt).TotalSeconds > 60) { pollErrAt = DateTime.Now; SLog("poll me/player -> " + Clip(resp)); }
                Dictionary<string, object> d = J(resp); if (d == null) return;
                Playing = Convert.ToBoolean(P(d, "is_playing")); Shuffle = Convert.ToBoolean(P(d, "shuffle_state") ?? false); Repeat = Str(d, "repeat_state"); if (Repeat == "") Repeat = "off";
                DeviceName = Str(d, "device", "name"); object vp = P(d, "device", "volume_percent"); Volume = vp == null ? -1 : Convert.ToInt32(vp);
                ContextUri = Str(d, "context", "uri"); ProgressMs = Convert.ToInt32(P(d, "progress_ms") ?? 0); ProgressAt = DateTime.Now;
                object it = P(d, "item");
                if (it != null) {
                    string tu = Str(it, "uri"); bool changed = tu != TrackUri; TrackUri = tu; Track = Str(it, "name"); DurationMs = Convert.ToInt32(P(it, "duration_ms") ?? 1);
                    object ar0 = Arr(it, "artists").Cast<object>().FirstOrDefault(); Artist = string.Join(", ", Arr(it, "artists").Cast<object>().Select(o => Str(o, "name")).ToArray()); ArtistUri = Str(ar0, "uri");
                    Album = Str(it, "album", "name"); AlbumUri = Str(it, "album", "uri");
                    System.Collections.ArrayList im = Arr(it, "album", "images"); string url = im.Count > 0 ? Str(im[0], "url") : "";
                    if (url != "" && url != artFor) { artFor = url; using (WebClient wc = new WebClient()) using (MemoryStream ms = new MemoryStream(wc.DownloadData(url))) using (Bitmap b = new Bitmap(ms)) {
                            Bitmap ob = ArtBig, os = Art; ArtBig = new Bitmap(b, 384, 384); Art = new Bitmap(b, 144, 144); ArtPal = Palette(Art); if (ob != null) ob.Dispose(); if (os != null) os.Dispose();
                            if (AlbumLights) WritePalette(); } }
                    if (changed && Visible && TrackUri.StartsWith("spotify:track:")) {
                        Dictionary<string, object> lk = null; string lr = Api("GET", "me/tracks/contains?ids=" + TrackUri.Substring(14), null);
                        if (lr.StartsWith("200")) Liked = lr.Substring(4).Trim().StartsWith("[true");
                        Dictionary<string, object> q = J(Api("GET", "me/player/queue", null)); object nx = Arr(q, "queue").Cast<object>().FirstOrDefault();
                        UpNext = Str(nx, "name"); UpNextArtist = Str(Arr(nx, "artists").Cast<object>().FirstOrDefault(), "name"); if (lk != null) { }
                    }
                }
            } catch (Exception) { } finally { polling = false; }
        });
    }
    // ---------------- stream-safe music (StreamBeats: free, cleared for Twitch) ----------------
    static string SafeFile { get { return Path.Combine(FanRoot, "state", "stream-safe.txt"); } }
    public static bool SafeMode { get { try { return !File.Exists(SafeFile) || File.ReadAllText(SafeFile).Trim() != "0"; } catch (Exception) { return true; } } set { try { File.WriteAllText(SafeFile, value ? "1" : "0"); } catch (Exception) { } } }
    public static bool IsSafeNow { get { string a = (Artist ?? "").ToLowerInvariant(); return a.Contains("streambeats") || a.Contains("harris heller"); } }
    public static void PlaySafe(string q) {
        if (!Linked) return; if (Playing && IsSafeNow) return;
        ThreadPool.QueueUserWorkItem(delegate { try { List<Item> l = ListOf("search:" + q); for (int i = 0; i < 10 && l.Count == 0; i++) { Thread.Sleep(500); l = ListOf("search:" + q); }
            Item pick = l.FirstOrDefault(x => (x.Name + " " + x.Owner).ToLowerInvariant().Contains("streambeats")) ?? l.FirstOrDefault(); if (pick != null) { PlayContext(pick.Uri); Playing = true; Status = "stream-safe: " + pick.Name; } } catch (Exception) { } });
    }
    public static void SetClient(string id) { Load(); clientId = id.Trim(); Save(); }
}
