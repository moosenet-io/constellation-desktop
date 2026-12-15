// MooseNet streaming: (1) local overlay server on 127.0.0.1:4220 (/stream/* overlay pages, /live.json data feed,
// /streamlabs token page), (2) Streamlabs Desktop remote-control client (ws://127.0.0.1:59650/api/websocket, JSON-RPC),
// (3) the "MooseNet Live" scene collection builder. The Streamlabs token is pasted by the user into the local page and
// stored in fan\state\streamlabs.txt; it is never logged or echoed. C# 5 only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

static partial class StreamNative {
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public static string FanRoot = "";
    static JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
    static string TokenFile { get { return Path.Combine(FanRoot, "state", "streamlabs.txt"); } }
    static string WebRoot { get { return Path.Combine(FanRoot, "stream"); } }
    public static string Status = "";
    // ---------------- state (polled) ----------------
    public static bool Connected, Live, Recording, ReplayOn, Studio; public static DateTime LiveSince = DateTime.MinValue, RecSince = DateTime.MinValue;
    public static string ActiveScene = "", ActiveSceneId = "", Collection = "";
    public static List<string[]> SceneList = new List<string[]>();   // id, name
    public static Dictionary<string, bool> Muted = new Dictionary<string, bool>();   // audio source name -> muted
    public static double PerfCpu = -1, PerfDrop = -1, PerfKbps = -1, PerfFps = -1; public static long PerfDropN = -1;   // Streamlabs PerformanceService (operator 18:57 PT: game-zone stream monitor)
    static double Dn(string v) { double d; return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : -1; }

    // ================= overlay / data server =================
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetHandleInformation(IntPtr h, int mask, int flags);
    static void NoInherit(IntPtr h) { try { SetHandleInformation(h, 1, 0); } catch (Exception) { } }   // child processes (widgets, plugins) must never inherit the listening socket: a child kept 4220 open after a host swap
    static Thread srv;
    public static void StartServer() {
        if (srv != null) return;
        srv = new Thread(delegate () {
            TcpListener l = null;
            for (int tries = 0; ; tries++) { try { l = new TcpListener(IPAddress.Loopback, 4220); l.Start(); NoInherit(l.Server.Handle); break; } catch (Exception e) { Status = "server: " + e.Message; Thread.Sleep(tries < 60 ? 1000 : 3000); } }   // the previous host may still hold the port for a few seconds after a swap
            int wmin, iomin; ThreadPool.GetMinThreads(out wmin, out iomin); ThreadPool.SetMinThreads(Math.Max(wmin, 64), Math.Max(iomin, 64));   // six widget windows poll at once; never starve
            while (true) { try { TcpClient c = l.AcceptTcpClient(); new Thread(delegate () { Serve(c); }) { IsBackground = true, Name = "stream-req" }.Start(); } catch (Exception) { Thread.Sleep(200); } }
        }) { IsBackground = true, Name = "stream-server" };
        srv.Start();
    }
    public static Func<byte[]> DeckSheet;
    public static Func<byte[]> DeckFace;    // widget key faces without the lighting canvas (DeckHost.FaceSheetNow)   // live Stream Deck mirror for stream overlays (set by DeckHost)
    static void Serve(TcpClient c) {
        try {
            using (c) using (NetworkStream ns = c.GetStream()) {
                ns.ReadTimeout = 4000; byte[] buf = new byte[65536]; int n = ns.Read(buf, 0, buf.Length); if (n <= 0) return;
                string req = Encoding.UTF8.GetString(buf, 0, n); string line = req.Split('\n')[0]; string[] p = line.Split(' '); if (p.Length < 2) return;
                string method = p[0], path = Uri.UnescapeDataString(p[1].Split('?')[0]);
                { int bi0 = req.IndexOf("\r\n\r\n"); if (ConstServe(ns, method, path, p[1].Contains("?") ? p[1].Substring(p[1].IndexOf('?') + 1) : "", bi0 >= 0 ? req.Substring(bi0 + 4) : "", req)) return; }
                if (FlightServe(ns, path, p[1].Contains("?") ? p[1].Substring(p[1].IndexOf('?') + 1) : "")) return;
                if (path == "/deck-face.png") { byte[] png = DeckFace == null ? null : DeckFace(); if (png == null) { Reply(ns, 404, "text/plain", Encoding.UTF8.GetBytes("no deck")); return; } Reply(ns, 200, "image/png", png); return; }
                if (path == "/deck.png") { byte[] png = DeckSheet == null ? null : DeckSheet(); if (png == null) { Reply(ns, 404, "text/plain", Encoding.UTF8.GetBytes("no deck")); return; } Reply(ns, 200, "image/png", png); return; }
                if (path == "/live.json") { Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(LiveJson())); return; }
                if (path == "/twitch") {
                    if (method == "POST") { int bi2 = req.IndexOf("\r\n\r\n"); string body2 = bi2 >= 0 ? req.Substring(bi2 + 4) : ""; string cid = "";
                        foreach (string kv in body2.Split('&')) { int i = kv.IndexOf('='); if (i > 0 && kv.Substring(0, i) == "client_id") cid = Uri.UnescapeDataString(kv.Substring(i + 1).Replace('+', ' ')).Trim(); }
                        bool okc = System.Text.RegularExpressions.Regex.IsMatch(cid, "^[a-z0-9]{20,40}$"); if (okc) { TwitchNative.SetClient(cid); TwitchNative.Link(); }
                        Reply(ns, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(TwitchPage(okc ? "Saved. A Twitch page is opening - enter the code shown on the deck (and here: " + WebUtility.HtmlEncode(TwitchNative.UserCode) + ")." : "That does not look like a Client ID - nothing saved."))); return; }
                    Reply(ns, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(TwitchPage(null))); return; }
                if (path == "/streamlabs") {
                    if (method == "POST") {
                        int bi = req.IndexOf("\r\n\r\n"); string body = bi >= 0 ? req.Substring(bi + 4) : "";
                        string tok = ""; foreach (string kv in body.Split('&')) { int i = kv.IndexOf('='); if (i > 0 && kv.Substring(0, i) == "token") tok = Uri.UnescapeDataString(kv.Substring(i + 1).Replace('+', ' ')).Trim(); }
                        if (tok.Length >= 8) { File.WriteAllText(TokenFile, "token=" + tok); token = ""; tokenAt = DateTime.MinValue; Disconnect(); }
                        Reply(ns, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page(tok.Length >= 8 ? "Saved. The deck is connecting to Streamlabs." : "That doesn't look like a token - nothing saved."))); return; }
                    Reply(ns, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page(null))); return; }
                if (path.StartsWith("/stream/")) {
                    string rel = path.Substring(8).Replace('/', '\\'); if (rel.Contains("..")) { Reply(ns, 403, "text/plain", Encoding.UTF8.GetBytes("no")); return; }
                    string f = Path.Combine(WebRoot, rel); if (Directory.Exists(f)) f = Path.Combine(f, "index.html");
                    if (!File.Exists(f)) { Reply(ns, 404, "text/plain", Encoding.UTF8.GetBytes("not found")); return; }
                    Reply(ns, 200, Mime(f), File.ReadAllBytes(f)); return; }
                Reply(ns, 404, "text/plain", Encoding.UTF8.GetBytes("MooseNet stream server"));
            }
        } catch (Exception) { }
    }
    static string TwitchPage(string msg) {
        return "<!doctype html><meta charset=utf-8><title>MooseNet - Twitch</title><body style='background:#0B0918;color:#F5F3FF;font:16px Segoe UI;padding:40px;max-width:680px'>" +
            "<h2 style='color:#9146FF;margin-top:0'>Connect the deck to Twitch (stream titles)</h2>" + (msg != null ? "<p style='color:#F6C75F'>" + msg + "</p>" : "") +
            "<ol style='line-height:1.7'><li>Open <b>dev.twitch.tv/console/apps</b> &rarr; <b>Register Your Application</b>.</li><li>Name: <b>MooseNet Deck</b> &middot; OAuth Redirect URL: <b>http://localhost</b> &middot; Category: <b>Application Integration</b> &middot; Client Type: <b>Public</b>.</li>" +
            "<li>Copy the <b>Client ID</b> (no secret is needed) and paste it below.</li><li>The deck then shows a short code; Twitch opens a page where you enter it and approve <i>Manage broadcast settings</i>.</li></ol>" +
            "<form method=post><input name=client_id autocomplete=off style='width:100%;padding:10px;font:16px Consolas;background:#17142E;color:#F5F3FF;border:1px solid #432566;border-radius:8px'>" +
            "<p><button style='padding:10px 22px;font:600 15px Segoe UI;background:#9146FF;color:#fff;border:0;border-radius:18px'>Save</button></p></form><p style='color:#8A84A6'>Status: " + WebUtility.HtmlEncode(TwitchNative.Status == "" ? (TwitchNative.Linked ? "linked" : "not linked") : TwitchNative.Status) + "</p>";
    }
    static string Page(string msg) {
        return "<!doctype html><meta charset=utf-8><title>MooseNet - Streamlabs</title><body style='background:#0B0918;color:#F5F3FF;font:16px Segoe UI;padding:40px;max-width:640px'>" +
            "<h2 style='color:#2BE7DF;margin-top:0'>Connect the deck to Streamlabs</h2>" + (msg != null ? "<p style='color:#F6C75F'>" + msg + "</p>" : "") +
            "<ol style='line-height:1.7'><li>In Streamlabs Desktop open <b>Settings &rarr; Remote Control</b>.</li><li>Click the QR code area / <b>Show details</b> and copy the <b>API Token</b>.</li><li>Paste it below and press Save. It is stored only on this PC.</li></ol>" +
            "<form method=post><input name=token type=password autocomplete=off style='width:100%;padding:10px;font:16px Consolas;background:#17142E;color:#F5F3FF;border:1px solid #432566;border-radius:8px'>" +
            "<p><button style='padding:10px 22px;font:600 15px Segoe UI;background:#934BFF;color:#fff;border:0;border-radius:18px'>Save</button></p></form>" +
            "<p style='color:#8A84A6'>Status: " + (Connected ? "connected to Streamlabs (" + WebUtility.HtmlEncode(Collection) + ")" : WebUtility.HtmlEncode(Status == "" ? "not connected" : Status)) + "</p>";
    }
    static string Mime(string f) { switch (Path.GetExtension(f).ToLowerInvariant()) { case ".html": case ".htm": return "text/html; charset=utf-8"; case ".css": return "text/css"; case ".js": return "application/javascript"; case ".json": return "application/json";
            case ".png": return "image/png"; case ".jpg": case ".jpeg": return "image/jpeg"; case ".webm": return "video/webm"; case ".webp": return "image/webp"; case ".svg": return "image/svg+xml"; case ".woff2": return "font/woff2"; case ".mp4": return "video/mp4"; } return "application/octet-stream"; }
    static void Reply(NetworkStream ns, int code, string type, byte[] body) {
        byte[] h = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " OK\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length + "\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n");
        ns.Write(h, 0, h.Length); ns.Write(body, 0, body.Length);
    }
    public static Func<Dictionary<string, object>> PcStats = delegate { return new Dictionary<string, object>(); };
    static string LiveJson() {
        Dictionary<string, object> d = new Dictionary<string, object>();
        string[] pal = (DeckCanvas.Pal ?? "").Split(','); d["palette"] = pal.Length >= 3 && pal[0].Length == 6 ? pal.Take(3).Select(x => "#" + x).ToArray() : new[] { "#934BFF", "#2BE7DF", "#F06ACF" };
        d["scene"] = DeckCanvas.Scene;
        d["music"] = new Dictionary<string, object> { { "playing", SpotifyNative.Playing }, { "track", SpotifyNative.Track }, { "artist", SpotifyNative.Artist }, { "album", SpotifyNative.Album },
            { "art", SpotifyNative.ArtUrl }, { "progress_ms", SpotifyNative.Pos() }, { "duration_ms", SpotifyNative.DurationMs } };
        d["pc"] = PcStats(); d["clock"] = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
        d["session"] = new Dictionary<string, object> { { "connected", Connected }, { "live", Live }, { "recording", Recording }, { "uptime_s", Live ? (int)(DateTime.Now - LiveSince).TotalSeconds : 0 }, { "scene", ActiveScene },
            { "rec_s", Recording ? (int)(DateTime.Now - RecSince).TotalSeconds : 0 }, { "replay", ReplayOn }, { "studio", Studio }, { "director", DirectorOn }, { "collection", Collection }, { "show", ShowRunner.Running }, { "show_step", ShowRunner.StepText },
            { "scenes", SceneList.Select(x => x[1]).ToArray() }, { "muted", Muted.ToDictionary(kv => kv.Key, kv => (object)kv.Value) },
            { "perf", new Dictionary<string, object> { { "cpu", PerfCpu }, { "drop_pct", PerfDrop }, { "drop_n", PerfDropN }, { "kbps", PerfKbps }, { "fps", PerfFps } } },
            { "twitch", new Dictionary<string, object> { { "linked", TwitchNative.Linked }, { "channel", TwitchNative.Channel }, { "viewers", TwitchNative.Viewers }, { "title", TwitchNative.LiveTitle }, { "game", TwitchNative.LiveGame } } } };   // operator 18:57 PT: game-zone stream monitor + controls
        return Js.Serialize(d);
    }

    // ================= Streamlabs client =================
    static string token = ""; static DateTime tokenAt = DateTime.MinValue;
    static string Token() { if (token != "" && (DateTime.Now - tokenAt).TotalSeconds < 30) return token; tokenAt = DateTime.Now;
        try { foreach (string l in File.ReadAllLines(TokenFile)) if (l.StartsWith("token=")) token = l.Substring(6).Trim(); } catch (Exception) { token = ""; } return token; }
    public static bool HasToken { get { return Token() != ""; } }
    static ClientWebSocket ws; static int rid; static readonly object wsLock = new object();
    static void Disconnect() { try { if (ws != null) ws.Abort(); } catch (Exception) { } ws = null; Connected = false; }
    static bool Ensure() {
        if (ws != null && ws.State == WebSocketState.Open) return true;
        if (Token() == "") { Status = "no token"; return false; }
        if (System.Diagnostics.Process.GetProcessesByName("Streamlabs OBS").Length == 0) { Status = "Streamlabs not running"; Connected = false; return false; }
        try {
            ws = new ClientWebSocket(); ws.ConnectAsync(new Uri("ws://127.0.0.1:59650/api/websocket"), CancellationToken.None).Wait(3000);
            if (ws.State != WebSocketState.Open) { Status = "remote control not reachable (enable it in Streamlabs settings)"; Disconnect(); return false; }
            object r = CallRaw("auth", "TcpServerService", new object[] { Token() });
            if (r is bool && (bool)r) { Connected = true; Status = "connected"; return true; }
            Status = "token rejected"; Disconnect(); return false;
        } catch (Exception e) { Status = "connect: " + (e.InnerException ?? e).Message; Disconnect(); return false; }
    }
    static object CallRaw(string method, string resource, object[] args) {
        lock (wsLock) {
            int id = ++rid; string msg = Js.Serialize(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", id }, { "method", method }, { "params", new Dictionary<string, object> { { "resource", resource }, { "args", args ?? new object[0] } } } });
            byte[] b = Encoding.UTF8.GetBytes(msg); ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None).Wait(3000);
            DateTime until = DateTime.Now.AddSeconds(6); byte[] rb = new byte[1 << 20];
            while (DateTime.Now < until) {
                MemoryStream ms = new MemoryStream(); WebSocketReceiveResult res;
                do { var t = ws.ReceiveAsync(new ArraySegment<byte>(rb), CancellationToken.None); if (!t.Wait(6000)) throw new TimeoutException("no reply"); res = t.Result; ms.Write(rb, 0, res.Count); } while (!res.EndOfMessage);
                Dictionary<string, object> d = Js.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(ms.ToArray()));
                if (!d.ContainsKey("id") || Convert.ToInt32(d["id"]) != id) continue;   // events / other replies
                if (d.ContainsKey("error")) throw new Exception("streamlabs: " + Js.Serialize(d["error"]));
                return d.ContainsKey("result") ? d["result"] : null;
            }
            throw new TimeoutException("no reply");
        }
    }
    public static object Call(string method, string resource, params object[] args) { if (!Ensure()) return null; try { return CallRaw(method, resource, args); } catch (Exception e) { Status = e.Message; Disconnect(); return null; } }
    static string S(object o, string k) { Dictionary<string, object> d = o as Dictionary<string, object>; return d != null && d.ContainsKey(k) && d[k] != null ? Convert.ToString(d[k], CultureInfo.InvariantCulture) : ""; }

    static DateTime pollAt = DateTime.MinValue; static volatile bool polling;
    public static void Poll() {
        StartServer();
        if (polling || (DateTime.Now - pollAt).TotalSeconds < 1.5 || Token() == "") return; pollAt = DateTime.Now; polling = true;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                if (!Ensure()) return;
                object st = CallRaw("getModel", "StreamingService", null);
                string ss = S(st, "streamingStatus"), rs = S(st, "recordingStatus"), rb = S(st, "replayBufferStatus");
                bool live = ss == "live" || ss == "starting" || ss == "reconnecting"; if (live && !Live && SpotifyNative.SafeMode) SpotifyNative.PlaySafe("StreamBeats lofi"); if (live && !Live) { DateTime t; LiveSince = DateTime.TryParse(S(st, "streamingStatusTime"), out t) ? t.ToLocalTime() : DateTime.Now; } Live = live;
                bool rec = rs == "recording"; if (rec && !Recording) RecSince = DateTime.Now; Recording = rec; ReplayOn = rb == "running";
                object sc = CallRaw("getScenes", "ScenesService", null); System.Collections.ArrayList al = sc as System.Collections.ArrayList;
                if (al != null) SceneList = al.Cast<object>().Select(o => new[] { S(o, "id"), S(o, "name") }).ToList();
                object act = CallRaw("activeScene", "ScenesService", null); ActiveScene = S(act, "name"); ActiveSceneId = S(act, "id");
                object coll = CallRaw("activeCollection", "SceneCollectionsService", null); Collection = S(coll, "name");
                try { object tr = CallRaw("getModel", "TransitionsService", null); Studio = S(tr, "studioMode") == "True"; } catch (Exception) { }
                try { object au = CallRaw("getSourcesForCurrentScene", "AudioService", null); System.Collections.ArrayList aa = au as System.Collections.ArrayList;
                    if (aa != null) { Dictionary<string, bool> m = new Dictionary<string, bool>(); foreach (object o in aa) { object model = CallRaw("getModel", "AudioSource[\"" + S(o, "sourceId") + "\"]", null); m[S(model, "name")] = S(model, "muted") == "True"; } Muted = m; } } catch (Exception) { }
                try { object pf = CallRaw("getModel", "PerformanceService", null); PerfCpu = Dn(S(pf, "CPU")); PerfDrop = Dn(S(pf, "percentageDroppedFrames")); PerfKbps = Dn(S(pf, "streamingBandwidth")); PerfFps = Dn(S(pf, "frameRate")); PerfDropN = (long)Dn(S(pf, "numberDroppedFrames")); } catch (Exception) { }
                if (Live) TwitchNative.PollViewers(); else TwitchNative.ClearViewers();
            } catch (Exception e) { Status = e.Message; Disconnect(); } finally { polling = false; }
            try { Direct(); } catch (Exception e) { DirLog("director: " + e.Message); }
        });
    }

    // ================= deck actions =================
    public static bool Handles(DAction a) { return a != null && a.Uuid == "net.moosenet.stream"; }
    static string Set(DAction a, string k, string d) { object v; return a.Settings != null && a.Settings.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : d; }
    public static void Run(DAction a) {
        string op = Set(a, "op", "status"); object r = null; bool ok = true;
        try {
            switch (op) {
                case "connect": OpenTokenPage(); return;
                case "launch": try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(@"C:\Program Files\Streamlabs OBS\Streamlabs OBS.exe") { UseShellExecute = true, WorkingDirectory = @"C:\Program Files\Streamlabs OBS" }); } catch (Exception) { } return;
                case "live": r = Call("toggleStreaming", "StreamingService"); break;
                case "record": r = Call("toggleRecording", "StreamingService"); break;
                case "replay": r = ReplayOn ? Call("saveReplay", "StreamingService") : Call("startReplayBuffer", "StreamingService"); break;
                case "replaystop": r = Call("stopReplayBuffer", "StreamingService"); break;
                case "scene": { string name = Set(a, "scene", ""); string[] sc = SceneList.FirstOrDefault(x => string.Equals(x[1], name, StringComparison.OrdinalIgnoreCase));
                    if (sc == null) { Status = "no scene '" + name + "'"; ok = false; break; }
                    if (Studio) { Call("transitionTo", "TransitionsService", sc[0]); } else Call("makeSceneActive", "ScenesService", sc[0]); ActiveScene = name; break; }
                case "studio": r = Call(Studio ? "disableStudioMode" : "enableStudioMode", "TransitionsService"); Studio = !Studio; break;
                case "transition": r = Call("executeStudioModeTransition", "TransitionsService"); break;
                case "mute": { string name = Set(a, "source", ""); object au = Call("getSourcesForCurrentScene", "AudioService"); System.Collections.ArrayList aa = au as System.Collections.ArrayList; if (aa == null) { ok = false; break; }
                    foreach (object o in aa) { string id = S(o, "sourceId"); object model = Call("getModel", "AudioSource[\"" + id + "\"]"); if (string.Equals(S(model, "name"), name, StringComparison.OrdinalIgnoreCase)) { bool m = S(model, "muted") != "True"; Call("setMuted", "AudioSource[\"" + id + "\"]", m); Muted[name] = m; } } break; }
                case "visible": { string src = Set(a, "source", ""); object items = Call("getItems", "Scene[\"" + ActiveSceneId + "\"]"); System.Collections.ArrayList ia = items as System.Collections.ArrayList; if (ia == null) { ok = false; break; }
                    foreach (object o in ia) if (string.Equals(S(o, "name"), src, StringComparison.OrdinalIgnoreCase)) { string res = "SceneItem[\"" + S(o, "sceneId") + "\",\"" + S(o, "sceneItemId") + "\",\"" + S(o, "sourceId") + "\"]"; Call("setVisibility", res, S(o, "visible") != "True"); } break; }
                case "collection": { string name = Set(a, "name", "MooseNet Live"); System.Collections.ArrayList ca = Call("collections", "SceneCollectionsService") as System.Collections.ArrayList;
                    object c = ca == null ? null : ca.Cast<object>().FirstOrDefault(x => S(x, "name") == name); if (c != null) Call("load", "SceneCollectionsService", S(c, "id")); else { Status = "no collection " + name; ok = false; } break; }
                case "build": ThreadPool.QueueUserWorkItem(delegate { Build(); }); return;
                case "ctl": MsfsDeck(a); return;
                case "sim": { string cmd = Set(a, "lvar", "") != "" ? "lvar " + Set(a, "lvar", "") + " " + Set(a, "value", "1") : "event " + Set(a, "ev", "") + " " + Set(a, "value", "0");
                    if (Set(a, "lvar2", "") != "") cmd += "\n" + "lvar " + Set(a, "lvar2", "") + " " + Set(a, "value2", "0");
                    try { File.AppendAllText(Path.Combine(FanRoot, "state", "flight-cmd.txt"), cmd + "\n"); } catch (Exception) { ok = false; } a.Flash = DateTime.Now; a.FlashOk = ok; return; }
                case "desk": { string act = Set(a, "action", ""), seat = Set(a, "seat", ""); string res = DeskPress(act, seat); deskResult[act + "|" + seat] = res; ok = res != "" && !res.Contains("not") && !res.Contains("fail") && !res.Contains("error"); a.Flash = DateTime.Now; a.FlashOk = ok; return; }
                case "local": { LocalOp(Set(a, "op2", "")); a.Flash = DateTime.Now; a.FlashOk = true; return; }
                case "peek": OpenConstPeek(); return;
                case "fit": { string m = Set(a, "mode", "fit"); ThreadPool.QueueUserWorkItem(delegate { FitCaptures(m); }); a.Flash = DateTime.Now; a.FlashOk = true; return; }
                case "hdr": { keybd_event(0x5B, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x42, 0, 0, UIntPtr.Zero); keybd_event(0x42, 0, 2, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); keybd_event(0x5B, 0, 2, UIntPtr.Zero); a.Flash = DateTime.Now; a.FlashOk = true; return; }   // Win+Alt+B: Windows HDR on/off
                case "show": ShowRunner.Press(Set(a, "show", "")); a.Flash = DateTime.Now; a.FlashOk = true; return;
                case "title": { string k = Set(a, "key", ""); if (!TwitchNative.HasClient) { TwitchNative.OpenSetup(); return; } if (!TwitchNative.Linked) { TwitchNative.Link(); return; }
                    ThreadPool.QueueUserWorkItem(delegate { string res = TwitchNative.SetChannel(k); a.Flash = DateTime.Now; a.FlashOk = res == "ok"; }); return; }
                case "twitchlink": if (!TwitchNative.HasClient) TwitchNative.OpenSetup(); else TwitchNative.Link(); return;
                case "director": DirectorOn = !DirectorOn; break;
                case "concorde": ThreadPool.QueueUserWorkItem(delegate { BuildConcorde(); }); return;
                case "simbrief": simbriefAt = DateTime.MinValue; FetchSimBrief(); break;
                case "cabin": cabinNow = true; break;
                case "overlay": try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://127.0.0.1:4220/stream/" + Set(a, "page", "")) { UseShellExecute = true }); } catch (Exception) { } return;
            }
            if (r == null && op != "scene" && op != "mute" && op != "visible" && op != "collection" && op != "director" && op != "simbrief" && op != "cabin" && op != "peek" && op != "show" && op != "title" && op != "twitchlink") ok = Connected;
        } catch (Exception e) { Status = e.Message; ok = false; }
        a.Flash = DateTime.Now; a.FlashOk = ok; pollAt = DateTime.MinValue;
    }
    static void OpenConstPeek() { try { File.WriteAllText(Path.Combine(FanRoot, "state", "constellation-peek"), "1"); } catch (Exception) { } }
    public static void OpenTokenPage() { StartServer(); try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://127.0.0.1:4220/streamlabs") { UseShellExecute = true }); } catch (Exception) { } }

    // ================= "MooseNet Live" collection builder =================
    // Scenes + sources via the API. Overlays are browser sources on the local server, so restyling never needs a rebuild.
    public static string BuildLog = "";
    // game-friendly source settings (operator 2026-12-09: games struggle while Streamlabs runs; HDR capture looks washed out):
    //  browser sources shut down while not visible; game capture: no overlay hooking, capture rate limited to the output fps,
    //  10-bit (HDR) swapchains read as Rec.2100 PQ so HDR games are tone-mapped instead of washed out; cameras sleep when hidden.
    public static string Optimize() {
        try {
            if (!Ensure()) return "streamlabs not connected";
            System.Collections.ArrayList src = CallRaw("getSources", "SourcesService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            int n = 0;
            foreach (object o in src) {
                string type = S(o, "type"), id = S(o, "sourceId"), name = S(o, "name"); string res = S(o, "resourceId"); if (res == "") res = "Source[\"" + id + "\"]";
                Dictionary<string, object> p = new Dictionary<string, object>();
                if (type == "browser_source") { p["shutdown"] = true; p["restart_when_active"] = true; }
                else if (type == "game_capture") { p["capture_overlays"] = false; p["limit_framerate"] = true; p["rgb10a2_space"] = "2100pq"; }
                else if (type == "dshow_input") { p["deactivate_when_not_showing"] = true; }
                if (p.Count == 0) continue;
                try { CallRaw("updateSettings", res, new object[] { p }); n++; Note("optimize " + type + " '" + name + "'"); } catch (Exception e) { Note("optimize ! " + name + ": " + e.Message); }
            }
            return "optimized " + n + " source(s)";
        } catch (Exception e) { return "optimize failed: " + e.Message; }
    }
    // per-game scenes for an existing collection: "<Game> Gameplay" (capture + frame + facecam) and "<Game> Cam Off". Never touches existing scenes.
    public static string EnsureGameScenes(string game, string slug) {
        try {
            if (!Ensure()) return "streamlabs not connected";
            System.Collections.ArrayList ex = CallRaw("getScenes", "ScenesService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            if (ex.Cast<object>().Any(x => S(x, "name") == game + " Gameplay")) return game + " scenes already exist";
            string B = "http://127.0.0.1:4220/stream/"; if (CamDevice == "") CamDevice = FindCamera();
            Func<string, Dictionary<string, object>> browser = url => new Dictionary<string, object> { { "url", url }, { "width", 1920 }, { "height", 1080 }, { "fps", 30 }, { "shutdown", true }, { "restart_when_active", true } };
            Action<string, string, string, object> add = (sid, name, type, settings) => {
                try { object it = CallRaw("createAndAddSource", "Scene[\"" + sid + "\"]", new object[] { name, type, settings ?? new Dictionary<string, object>() }); Note("  + " + name + " (" + type + ")");
                    if (type == "dshow_input") { string res = "SceneItem[\"" + S(it, "sceneId") + "\",\"" + S(it, "sceneItemId") + "\",\"" + S(it, "sourceId") + "\"]";
                        CallRaw("setTransform", res, new object[] { new Dictionary<string, object> { { "position", new Dictionary<string, object> { { "x", 1416 }, { "y", 786 } } }, { "scale", new Dictionary<string, object> { { "x", 0.25 }, { "y", 0.25 } } } } }); } }
                catch (Exception e) { Note("  ! " + name + ": " + e.Message); } };
            string id = S(CallRaw("createScene", "ScenesService", new object[] { game + " Gameplay" }), "id"); Note("scene " + game + " Gameplay");
            add(id, game + " capture", "game_capture", new Dictionary<string, object> { { "capture_mode", "any_fullscreen" }, { "capture_overlays", false }, { "limit_framerate", true }, { "rgb10a2_space", "2100pq" } });
            add(id, game + " frame", "browser_source", browser(B + "frame-" + slug + ".html"));
            add(id, "Camera (" + game + ")", "dshow_input", string.IsNullOrEmpty(CamDevice) ? new Dictionary<string, object>() : new Dictionary<string, object> { { "video_device_id", CamDevice } });
            string id2 = S(CallRaw("createScene", "ScenesService", new object[] { game + " Cam Off" }), "id"); Note("scene " + game + " Cam Off");
            add(id2, game + " capture (no cam)", "game_capture", new Dictionary<string, object> { { "capture_mode", "any_fullscreen" }, { "capture_overlays", false }, { "limit_framerate", true }, { "rgb10a2_space", "2100pq" } });
            add(id2, game + " frame (no cam)", "browser_source", browser(B + "frame-" + slug + "-nocam.html"));
            return game + " scenes created";
        } catch (Exception e) { return "game scenes failed: " + e.Message; }
    }
    static void Note(string s) { BuildLog += DateTime.Now.ToString("HH:mm:ss ") + s + "\r\n"; try { File.AppendAllText(Path.Combine(FanRoot, "logs", "stream-build.log"), DateTime.Now.ToString("s") + " " + s + "\r\n"); } catch (Exception) { } }
    public static string CamDevice = "";   // dshow video_device_id copied from the user's existing collection (not a secret)
    static string FindCamera() {   // the user's camera device from the existing "MSFS + Rimworld" collection (device path only)
        try { string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "slobs-client", "SceneCollections", "a865c0a6-7132-4e7d-9e4a-af3e7f010c8e.json");
            Dictionary<string, object> d = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
            foreach (object o in (System.Collections.ArrayList)((Dictionary<string, object>)d["sources"])["items"]) if (S(o, "type") == "dshow_input") { object st = ((Dictionary<string, object>)o)["settings"]; string id = S(st, "video_device_id"); if (id != "") { Note("camera: " + S(o, "name")); return id; } }
        } catch (Exception e) { Note("camera lookup: " + e.Message); }
        return "";
    }
    public static void FixCameras() {   // one webcam, several sources: each releases the device when its scene is not showing
        try { if (!Ensure()) return; System.Collections.ArrayList src = CallRaw("getSources", "SourcesService", null) as System.Collections.ArrayList; if (src == null) return;
            string camId = ""; try { camId = File.ReadAllText(Path.Combine(FanRoot, "state", "camera-id.txt")).Trim(); } catch (Exception) { }   // current device path (USB instance changes when the camera moves port)
            foreach (object o in src) if (S(o, "type") == "dshow_input") { var st = new Dictionary<string, object> { { "deactivate_when_not_showing", true } }; if (camId != "") st["video_device_id"] = camId;
                CallRaw("updateSettings", "Source[\"" + S(o, "sourceId") + "\"]", new object[] { st }); Note("camera released when hidden: " + S(o, "name")); }
        } catch (Exception e) { Note("fixcam: " + e.Message); }
    }
    // Twitch VOD track (track 2) without Spotify: Desktop Audio -> track 1 only (live mix), mic -> tracks 1+2,
    // per-app captures of the games + Discord -> track 2 only. Spotify reaches viewers live but never the VOD.
    static readonly string[][] VodApps = { new[] { "VOD: Discord", "Discord.exe", "" }, new[] { "VOD: MSFS 2024", "FlightSimulator2024.exe", "MSFS" }, new[] { "VOD: MSFS 2020", "FlightSimulator.exe", "MSFS" },
        new[] { "VOD: Factorio", "factorio.exe", "Factorio" }, new[] { "VOD: RimWorld", "RimWorldWin64.exe", "RimWorld" } };
    public static void SetupVodTrack() {
        try {
            if (!Ensure()) { Note("vod: not connected"); return; }
            System.Collections.ArrayList au = CallRaw("getSources", "AudioService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            foreach (object o in au) { string id = S(o, "sourceId"); object m = CallRaw("getModel", "AudioSource[\"" + id + "\"]", null); string name = S(m, "name");
                bool mic = name.IndexOf("mic", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("aux", StringComparison.OrdinalIgnoreCase) >= 0;
                bool desk = name.IndexOf("desktop", StringComparison.OrdinalIgnoreCase) >= 0;
                if (mic || desk) { CallRaw("setSettings", "AudioSource[\"" + id + "\"]", new object[] { new Dictionary<string, object> { { "audioMixers", mic ? 3 : 1 } } }); Note("vod: " + name + " -> " + (mic ? "tracks 1+2" : "track 1 only")); } }
            System.Collections.ArrayList scenes = CallRaw("getScenes", "ScenesService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            foreach (object sc in scenes) {
                string sid = S(sc, "id"), sname = S(sc, "name");
                System.Collections.ArrayList items = CallRaw("getItems", "Scene[\"" + sid + "\"]", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
                foreach (string[] app in VodApps) {
                    if (app[2] != "" && !sname.StartsWith(app[2]) && !(app[2] == "MSFS" && sname.StartsWith("Concorde") && !ConcordeNoGame.Contains(sname))) continue;
                    if (items.Cast<object>().Any(x => S(x, "name") == app[0])) continue;
                    object src = null; System.Collections.ArrayList all = CallRaw("getSources", "SourcesService", null) as System.Collections.ArrayList;
                    if (all != null) src = all.Cast<object>().FirstOrDefault(x => S(x, "name") == app[0]);
                    object it;
                    if (src != null) it = CallRaw("addSource", "Scene[\"" + sid + "\"]", new object[] { S(src, "sourceId") });
                    else it = CallRaw("createAndAddSource", "Scene[\"" + sid + "\"]", new object[] { app[0], "wasapi_process_output_capture", new Dictionary<string, object> { { "window", app[0].Replace("VOD: ", "") + ":" + ":" + app[1] }, { "priority", 2 } } });
                    string srcId = S(it, "sourceId"); if (srcId != "") CallRaw("setSettings", "AudioSource[\"" + srcId + "\"]", new object[] { new Dictionary<string, object> { { "audioMixers", 2 } } });
                    Note("vod: " + sname + " + " + app[0] + " (track 2 only)");
                }
            }
            Note("VOD TRACK OK");
        } catch (Exception e) { Note("vod failed: " + e.Message); }
    }
    public static void Build() {
        try {
            if (!Ensure()) { Note("not connected: " + Status); return; }
            System.Collections.ArrayList ca = CallRaw("collections", "SceneCollectionsService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            object have = ca.Cast<object>().FirstOrDefault(x => S(x, "name") == "MooseNet Live");
            object active = CallRaw("activeCollection", "SceneCollectionsService", null);
            if (have == null) { try { CallRaw("create", "SceneCollectionsService", new object[] { new Dictionary<string, object> { { "name", "MooseNet Live" } } }); } catch (Exception) { } Note("created collection MooseNet Live"); }
            else if (S(active, "name") != "MooseNet Live") { try { CallRaw("load", "SceneCollectionsService", new object[] { S(have, "id") }); } catch (Exception) { } Note("loading MooseNet Live"); }
            // switching collections resets the API connection: reconnect and wait until the new collection is active
            for (int i = 0; i < 20; i++) { Thread.Sleep(1500); Disconnect(); if (!Ensure()) continue; try { if (S(CallRaw("activeCollection", "SceneCollectionsService", null), "name") == "MooseNet Live") break; } catch (Exception) { } }
            System.Collections.ArrayList existing = CallRaw("getScenes", "ScenesService", null) as System.Collections.ArrayList ?? new System.Collections.ArrayList();
            if (existing.Cast<object>().Any(x => S(x, "name") == "MSFS Gameplay")) { Note("MooseNet Live already built - nothing to do"); return; }
            string B = "http://127.0.0.1:4220/stream/";
            var games = new[] { new[] { "MSFS", "msfs" }, new[] { "Factorio", "factorio" }, new[] { "RimWorld", "rimworld" } };
            Func<string, string> scene = delegate (string name) { object s = CallRaw("createScene", "ScenesService", new object[] { name }); Note("scene " + name); return S(s, "id"); };
            if (CamDevice == "") CamDevice = FindCamera();
            Action<string, string, string, object> add = delegate (string sceneId, string name, string type, object settings) {
                try { object it = CallRaw("createAndAddSource", "Scene[\"" + sceneId + "\"]", new object[] { name, type, settings ?? new Dictionary<string, object>() }); Note("  + " + name + " (" + type + ")");
                    if (type == "dshow_input" && name.StartsWith("Camera (") && name != "Camera (full)") {   // facecam slot bottom-right (480x270 at 1416,786)
                        string res = "SceneItem[\"" + S(it, "sceneId") + "\",\"" + S(it, "sceneItemId") + "\",\"" + S(it, "sourceId") + "\"]";
                        CallRaw("setTransform", res, new object[] { new Dictionary<string, object> { { "position", new Dictionary<string, object> { { "x", 1416 }, { "y", 786 } } }, { "scale", new Dictionary<string, object> { { "x", 0.25 }, { "y", 0.25 } } } } }); } }
                catch (Exception e) { Note("  ! " + name + ": " + e.Message); } };
            Func<string, Dictionary<string, object>> browser = delegate (string url) { return new Dictionary<string, object> { { "url", url }, { "width", 1920 }, { "height", 1080 }, { "fps", 30 }, { "shutdown", false }, { "restart_when_active", false } }; };
            Func<string, Dictionary<string, object>> cam = delegate (string id) { return string.IsNullOrEmpty(id) ? new Dictionary<string, object>() : new Dictionary<string, object> { { "video_device_id", id } }; };
            string first = "";
            // holding screens
            foreach (var hs in new[] { new[] { "Starting Soon", "starting.html?theme=moosenet&min=5" }, new[] { "Be Right Back", "brb.html?theme=moosenet" }, new[] { "Ending", "ending.html?theme=moosenet" } }) {
                string id = scene(hs[0]); if (first == "") first = id; add(id, hs[0] + " screen", "browser_source", browser(B + hs[1])); }
            foreach (var gm in games) {
                string id = scene(gm[0] + " Gameplay");
                add(id, gm[0] + " capture", "game_capture", new Dictionary<string, object> { { "capture_mode", "any_fullscreen" } });
                add(id, gm[0] + " frame", "browser_source", browser(B + "frame-" + gm[1] + ".html"));
                add(id, "Camera (" + gm[0] + ")", "dshow_input", cam(CamDevice));
                string id2 = scene(gm[0] + " Cam Off");
                add(id2, gm[0] + " capture (no cam)", "game_capture", new Dictionary<string, object> { { "capture_mode", "any_fullscreen" } });
                add(id2, gm[0] + " frame (no cam)", "browser_source", browser(B + "frame-" + gm[1] + "-nocam.html"));
            }
            string chat = scene("Just Chatting"); add(chat, "Camera (full)", "dshow_input", cam(CamDevice)); add(chat, "Session bar", "browser_source", browser(B + "sessionbar.html"));
            Note("scenes done. Widgets (alert box / chat) are added from Streamlabs' widget gallery - see README.");
            if (first != "") CallRaw("makeSceneActive", "ScenesService", new object[] { first });
            foreach (object o in existing) if (S(o, "name") == "Scene") { try { CallRaw("removeScene", "ScenesService", new object[] { S(o, "id") }); Note("removed empty default scene"); } catch (Exception) { } }
            FixCameras();
            Note("BUILD OK");
        } catch (Exception e) { Note("build failed: " + e.Message); }
    }
}
