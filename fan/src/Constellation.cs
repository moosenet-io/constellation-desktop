// Constellation dashboard: data + action endpoints on the local stream server (127.0.0.1:4220).
//  GET  /constellation.json            -> <job_server>/constellation.json (Terminus aggregator), with a local fallback built from queue.json
//  POST /constellation/action?op=      -> local tray toggles (allowlist) via TRAY_CMD
//  POST /constellation/request         -> {"action","args"}: allowlisted remote action -> confirm token (nothing is sent yet)
//  POST /constellation/request/confirm?token= -> signs with the desk key (namespace "desk") and posts to the relay intake, or queues it
//  GET  /constellation/desk.json       -> local request log + relay results
using System; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading; using System.Globalization;
using System.Collections.Generic; using System.Net.Sockets; using System.Diagnostics;

static partial class StreamNative {
    // The node core (constellation-desktop --headless) publishes its menu to control\node-menu.json and takes "click <id>"
    // lines in control\NODE_CMD; Aperture takes "panel [x y]" in control\APERTURE_CMD. The dock only relays.

    const uint ApertureAdminId = 0xA6000001;
    static string DevRead(string path, int maxChars) {
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var r = new StreamReader(f, Encoding.UTF8, true)) { char[] b = new char[maxChars + 1]; int n = r.ReadBlock(b, 0, b.Length); if (n > maxChars) throw new IOException("oversized developer menu source"); return new string(b, 0, n); }
    }
    static bool DevToolsConfigured() { try { var values = DevRead(NodeCtl("aperture.ini"), 32768).Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith("#") && !l.StartsWith(";")).Select(l => l.Split(new[] {'='}, 2)).Where(p => p.Length == 2 && p[0].Trim() == "devtools").Select(p => p[1].Trim()).ToArray(); return values.Length == 1 && values[0] == "1"; } catch { return false; } }
    static Dictionary<string,object> DevItemFromJson(string raw, DateTime now) {
        try { var v = Js.DeserializeObject(raw) as Dictionary<string,object>; if (v == null || Convert.ToInt32(v["version"]) != 1 || !(v["private_build"] is bool) || !(bool)v["private_build"] || !(v["enabled"] is bool) || !(bool)v["enabled"]) return null;
            DateTimeOffset stamp; if (!DateTimeOffset.TryParse(Convert.ToString(v["updated"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp)) return null; double age = (new DateTimeOffset(now.ToUniversalTime()) - stamp).TotalSeconds; if (age < -5 || age >= 60) return null;
            var item = v["item"] as Dictionary<string,object>; if (item == null || Convert.ToUInt64(item["id"]) != ApertureAdminId || !(item["disabled"] is bool)) return null;
            string title = Convert.ToString(item["title"]), tip = Convert.ToString(item["tooltip"]); if (title == null || title.Length > 120 || tip.Length > 400) return null;
            return new Dictionary<string,object>{{"id",ApertureAdminId},{"parent",0},{"title",title},{"tooltip",tip},{"disabled",(bool)item["disabled"]},{"checkable",false},{"checked",false},{"hidden",false},{"separator",false}};
        } catch { return null; }
    }
    static Dictionary<string,object> DevItem() { if (!DevToolsConfigured()) return null; try { return DevItemFromJson(DevRead(NodeCtl("native-devtools-menu.json"), 16384), DateTime.UtcNow); } catch { return null; } }
    static string WithDevItem(string raw) { try { var dev = DevItem(); if (dev == null) return raw; var model = Js.DeserializeObject(raw) as Dictionary<string,object>; if (model == null) return raw; var items = model["items"] as object[]; if (items == null) return raw;
            if (items.OfType<Dictionary<string,object>>().Any(i => i.ContainsKey("id") && Convert.ToUInt64(i["id"]) == ApertureAdminId)) return raw;
            model["items"] = items.Concat(new object[] { dev }).ToArray(); return Js.Serialize(model);
        } catch { return raw; }
    }

    static string NodeMenuJson() {
        try { string p = NodeCtl("node-menu.json"); if (!File.Exists(p)) return "{\"ok\":false,\"error\":\"the node core is not running\"}";
            string j = File.ReadAllText(p).Trim(); j = WithDevItem(j); double age = (DateTime.UtcNow - File.GetLastWriteTimeUtc(p)).TotalSeconds;
            return "{\"ok\":true,\"age\":" + ((int)age).ToString(CultureInfo.InvariantCulture) + ",\"menu\":" + (j.StartsWith("{") ? j : "null") + "}";
        } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
    }
    static string NodeClick(string id) {
        if (id == ApertureAdminId.ToString(CultureInfo.InvariantCulture)) { var item = DevItem(); if (item == null || (bool)item["disabled"]) return "{\"ok\":false,\"error\":\"developer tool unavailable\"}";
            try { File.AppendAllText(NodeCtl("APERTURE_CMD"), "admin_runner\n"); return "{\"ok\":true,\"pending\":true}"; } catch { return "{\"ok\":false,\"error\":\"developer request unavailable\"}"; } }

        int n; if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1 || n > 1000000) return "{\"ok\":false,\"error\":\"bad id\"}";
        try { File.AppendAllText(NodeCtl("NODE_CMD"), "click " + n + "\n"); return "{\"ok\":true}"; } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
    }
    static string NodePanel(string x, string y) {
        int px, py; string line = "panel";
        if (int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out px) && int.TryParse(y, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out py)) line += " " + px + " " + py;
        try { File.AppendAllText(NodeCtl("APERTURE_CMD"), line + "\n"); return "{\"ok\":true}"; } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
    }
    static string NodeCtl(string f) { return Path.GetFullPath(Path.Combine(FanRoot, "..", "node", "ops", "control", f)); }
    static string TraySet(string key) { try { foreach (string l in File.ReadAllLines(NodeCtl("tray-settings.ini"))) if (l.StartsWith(key + "=")) return l.Substring(key.Length + 1).Trim(); } catch (Exception) { } return ""; }
    static string JobBase() { string js = TraySet("job_server"); if (js == "") js = TraySet("job_server_default"); return System.Text.RegularExpressions.Regex.Replace(js.TrimEnd('/'), "/ready$", ""); }
    static string ConstCfg(string key, string d) { try { foreach (string l in File.ReadAllLines(StatePath("constellation.ini"))) { int i = l.IndexOf('='); if (i > 0 && l.Substring(0, i).Trim() == key) return l.Substring(i + 1).Trim(); } } catch (Exception) { } return d; }
    static string constCache; static DateTime constAt = DateTime.MinValue; static volatile bool constBusy;
    static readonly string[] LocalOps = { "build", "tdarr", "full", "normal", "game", "overnight", "fanmax", "fanauto" };
    static readonly string[] DeskActions = { "relay-nudge", "planner-refill", "seat-pause", "seat-resume", "integrate-round", "alert-ack" };
    static Dictionary<string, Dictionary<string, object>> pending = new Dictionary<string, Dictionary<string, object>>();

    static string Header(string raw, string name) { foreach (string l in raw.Split('\n')) { int i = l.IndexOf(':'); if (i > 0 && string.Equals(l.Substring(0, i).Trim(), name, StringComparison.OrdinalIgnoreCase)) return l.Substring(i + 1).Trim(); if (l.Trim() == "") break; } return ""; }
    static bool ConstServe(NetworkStream ns, string method, string path, string query, string body, string raw) {
        if (!path.StartsWith("/constellation")) return false;
        if (method == "POST") {   // only our own pages may act: custom header (forces a CORS preflight we never grant) + same-origin
            if (Header(raw, "X-MooseNet") != "desk") { Reply(ns, 403, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"forbidden\"}")); return true; }
            string origin = Header(raw, "Origin"); if (origin != "" && origin != "http://127.0.0.1:4220" && origin != "null") { Reply(ns, 403, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"origin\"}")); return true; }
        }
        if (path == "/constellation/app/icon") {   // real app icons for the dock (PNG, cached; 404 until rendered)
            byte[] png = AppIcon(Q(query, "id"));
            if (png == null) Reply(ns, 404, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false,\"pending\":true}")); else Reply(ns, 200, "image/png", png);
            return true;
        }
        if (path == "/constellation/window/thumb") {   // hover peek: last drawn image of a listed window (operator 19:43 PT)
            byte[] wt = WindowThumb(Q(query, "h"));
            if (wt == null) Reply(ns, 404, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false}")); else Reply(ns, 200, "image/jpeg", wt);
            return true;
        }
        if (path == "/constellation/steam/icon") {   // Steam's cached library icon for a game (local file)
            byte[] si = SteamIcon(Q(query, "appid"));
            if (si == null) Reply(ns, 404, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false}")); else Reply(ns, 200, "image/jpeg", si);
            return true;
        }
        if (path == "/constellation/tray/icon") {   // tray icons hosted by the dock (ManagedShell)
            byte[] tp = TrayIconPng(Q(query, "id"));
            if (tp == null) Reply(ns, 404, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false}")); else Reply(ns, 200, "image/png", tp);
            return true;
        }
        if (path.StartsWith("/constellation/loading") && LoadingServe(ns, path, query)) return true;
        if (path.StartsWith("/constellation/cabin")) { string cj = CabinServe(method, path, query); if (cj != null) { Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(cj)); return true; } }
        if (path.StartsWith("/constellation/msfs")) { string mj = MsfsServe(method, path, query, body); if (mj != null) { Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(mj)); return true; } }
        string json;
        if (path == "/constellation.json") json = ConstJson();
        else if (path == "/constellation/action" && method == "POST") json = LocalAction(Q(query, "op"));
        else if (path == "/constellation/request" && method == "POST") json = NewRequest(body);
        else if (path == "/constellation/request/confirm" && method == "POST") json = ConfirmRequest(Q(query, "token"));
        else if (path == "/constellation/desk.json") json = DeskJson();
        else if (path == "/constellation/pc.json") json = PcJson();
        else if (path == "/constellation/devices.json") json = DevicesJson();
        else if (path == "/constellation/controls.json") json = ControlsJson();
        else if (path == "/constellation/audio" && method == "POST") json = AudioEndpoint(Q(query, "cmd"));
        else if (path == "/constellation/light" && method == "POST") json = LightEndpoint(Q(query, "k"), Q(query, "v"));
        else if (path == "/constellation/act" && method == "POST") json = ActEndpoint(body);
        else if (path == "/constellation/show" && method == "POST") json = ShowEndpoint(Q(query, "id"));
        else if (path == "/constellation/deck/press" && method == "POST") json = DeckPress(Q(query, "k"));
        else if (path == "/constellation/pad" && method == "POST") json = PadPin(Q(query, "profile"));
        else if (path == "/constellation/day.json") json = DayJson();
        else if (path == "/constellation/apps.json") json = AppsJson();
        else if (path == "/constellation/tray.json") json = TrayJson();
        else if (path == "/constellation/node/menu") json = NodeMenuJson();   // Aperture menu button on the dock (operator 00:45 PT)
        else if (path == "/constellation/node/click" && method == "POST") json = NodeClick(Q(query, "id"));
        else if (path == "/constellation/node/panel" && method == "POST") json = NodePanel(Q(query, "x"), Q(query, "y"));
        else if (path == "/constellation/steam.json") json = SteamJson();
        else if (path == "/constellation/steam/news") json = SteamNews(Q(query, "appids"));
        else if (path == "/constellation/zone.json") json = ZoneJson();
        else if (path == "/constellation/zone/dock" && method == "POST") json = ZoneDock(Q(query, "app"));
        else if (path == "/constellation/tray/click" && method == "POST") json = TrayClick(Q(query, "id"), Q(query, "b"), Q(query, "x"), Q(query, "y"));
        else if (path == "/constellation/app/launch" && method == "POST") json = Q(query, "toggle") == "1" ? AppToggle(Q(query, "id")) : AppLaunch(Q(query, "id"));
        else if (path == "/constellation/app/pin" && method == "POST") json = AppPin(Q(query, "id"), Q(query, "on"));
        else if (path == "/constellation/app/move" && method == "POST") json = AppMove(Q(query, "id"), Q(query, "to"));
        else if (path == "/constellation/window/focus" && method == "POST") json = Q(query, "toggle") == "1" ? WindowToggle(Q(query, "h")) : WindowFocus(Q(query, "h"));
        else if (path == "/constellation/launchers.json") json = LaunchersJson();
        else if (path == "/constellation/launcher/toggle" && method == "POST") json = LauncherToggle(Q(query, "id"));
        else if (path == "/constellation/launcher/grid" && method == "POST") json = LauncherGrid();
        else if (path == "/constellation/game/toggle" && method == "POST") json = GameToggle(Q(query, "id"), Q(query, "appid"));
        else if (path == "/constellation/links.json") json = LinksJson();
        else if (path == "/constellation/open" && method == "POST") json = OpenLink(Q(query, "k"));
        else if (path == "/constellation/deck" && method == "POST") json = DeckPage(Q(query, "page"));
        else return false;
        Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(json)); return true;
    }
    static string Q(string query, string k) { foreach (string kv in (query ?? "").Split('&')) if (kv.StartsWith(k + "=")) return Uri.UnescapeDataString(kv.Substring(k.Length + 1)); return ""; }
    static Dictionary<string, object> TrayState() {
        var d = new Dictionary<string, object>(); try { foreach (string l in File.ReadAllLines(NodeCtl("tray-state.ini"))) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        try { d["power_target"] = File.ReadAllText(NodeCtl("POWER_TARGET")).Trim(); } catch (Exception) { } return d;
    }
    static string ConstJson() {
        if ((DateTime.Now - constAt).TotalSeconds > 0.9 && !constBusy) { constBusy = true; ThreadPool.QueueUserWorkItem(delegate {
            try {
                Dictionary<string, object> agg = null; string b = JobBase();
                string sb = ConstCfg("sentinel", "").TrimEnd('/'); string src = "terminus";   // Sentinel (CT327) is the source of truth; the target5 file is the fallback
                if (sb != "") { try { agg = Js.Deserialize<Dictionary<string, object>>(Get(sb + "/v1/snapshot")); if (agg != null && !agg.ContainsKey("sections")) agg = null; else src = "sentinel"; } catch (Exception) { agg = null; } }
                if (agg == null) try { agg = Js.Deserialize<Dictionary<string, object>>(Get(b + "/constellation.json")); if (agg != null && !agg.ContainsKey("sections")) agg = null; } catch (Exception) { }
                if (agg == null) {   // aggregator not live yet: what we can see from here
                    Dictionary<string, object> q = null; try { q = Js.Deserialize<Dictionary<string, object>>(Get(b + "/queue.json")); } catch (Exception) { }
                    var secs = new Dictionary<string, object>(); if (q != null && q.ContainsKey("queued")) secs["terminus"] = new Dictionary<string, object> { { "ts", DS(q, "ts") }, { "door", q } };
                    agg = new Dictionary<string, object> { { "v", 1 }, { "ts", DateTime.UtcNow.ToString("o") }, { "source", "local-fallback" }, { "sections", secs } };
                } else agg["source"] = src;
                agg["local"] = new Dictionary<string, object> { { "tray", TrayState() }, { "host", Environment.MachineName } };
                constCache = Js.Serialize(agg); constAt = DateTime.Now;
            } catch (Exception) { constAt = DateTime.Now.AddSeconds(-3); } finally { constBusy = false; } }); }
        return constCache ?? "{\"v\":1,\"sections\":{},\"source\":\"loading\"}";
    }
    static string LocalAction(string op) {
        if (!LocalOps.Contains(op)) return "{\"ok\":false,\"error\":\"not allowed\"}";
        try { File.AppendAllText(NodeCtl("TRAY_CMD"), op + "\r\n"); } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
        constAt = DateTime.MinValue; return "{\"ok\":true,\"op\":\"" + op + "\"}";
    }
    static string NewRequest(string body) {
        Dictionary<string, object> r; try { r = Js.Deserialize<Dictionary<string, object>>(body); } catch (Exception) { r = null; }
        string action = r == null ? "" : DS(r, "action"); if (!DeskActions.Contains(action)) return "{\"ok\":false,\"error\":\"action not on the desk allowlist\"}";
        object args; Dictionary<string, object> a = r.TryGetValue("args", out args) && args is Dictionary<string, object> ? (Dictionary<string, object>)args : new Dictionary<string, object>();
        foreach (var kv in a) if (!System.Text.RegularExpressions.Regex.IsMatch(Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? "", "^[A-Za-z0-9_.:-]{0,64}$")) return "{\"ok\":false,\"error\":\"bad argument\"}";
        string token = Guid.NewGuid().ToString("N").Substring(0, 12);
        var req = new Dictionary<string, object> { { "v", 1 }, { "action", action }, { "args", a }, { "nonce", Guid.NewGuid().ToString("N") }, { "created", DateTime.UtcNow.ToString("o") }, { "state", "awaiting-confirm" } };
        lock (pending) { pending[token] = req; }
        string summary = action + (a.Count > 0 ? " " + string.Join(" ", a.Select(kv => kv.Key + "=" + kv.Value)) : "");
        return Js.Serialize(new Dictionary<string, object> { { "ok", true }, { "token", token }, { "summary", summary }, { "expires_s", 120 } });
    }
    static string ConfirmRequest(string token) {
        Dictionary<string, object> req; lock (pending) { if (!pending.TryGetValue(token, out req)) return "{\"ok\":false,\"error\":\"unknown or expired token\"}"; pending.Remove(token); }
        if ((DateTime.UtcNow - DateTime.Parse(DS(req, "created")).ToUniversalTime()).TotalSeconds > 120) return "{\"ok\":false,\"error\":\"expired - press again\"}";
        req.Remove("state"); req["ts"] = DateTime.UtcNow.ToString("o"); string body = Js.Serialize(req);
        string dir = StatePath("desk-outbox"); Directory.CreateDirectory(dir); string nonce = DS(req, "nonce"); string f = Path.Combine(dir, nonce + ".json");
        File.WriteAllText(f, body);
        string key = StatePath(Path.Combine("desk-key", "desk_ed25519"));
        try { var psi = new ProcessStartInfo("ssh-keygen", "-Y sign -n desk -f \"" + key + "\" \"" + f + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }; using (Process p = Process.Start(psi)) { p.WaitForExit(10000); } } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize("sign: " + e.Message) + "}"; }
        if (!File.Exists(f + ".sig")) return "{\"ok\":false,\"error\":\"signing failed\"}";
        string intake = ConstCfg("desk_intake", JobBase() + "/desk/request"); string state = "queued";
        try { string payload = Js.Serialize(new Dictionary<string, object> { { "request", body }, { "sig", File.ReadAllText(f + ".sig") } });
            HttpWebRequest w = (HttpWebRequest)WebRequest.Create(intake); w.Method = "POST"; w.ContentType = "application/json"; w.Timeout = 8000; byte[] pb = Encoding.UTF8.GetBytes(payload); w.ContentLength = pb.Length;
            using (Stream s = w.GetRequestStream()) s.Write(pb, 0, pb.Length); using (HttpWebResponse resp = (HttpWebResponse)w.GetResponse()) state = (int)resp.StatusCode < 300 ? "sent" : "queued"; }
        catch (Exception) { state = "queued (relay intake not live yet)"; }
        File.AppendAllText(StatePath("desk-log.jsonl"), Js.Serialize(new Dictionary<string, object> { { "nonce", nonce }, { "action", DS(req, "action") }, { "args", req["args"] }, { "ts", DS(req, "ts") }, { "state", state } }) + "\n");
        return Js.Serialize(new Dictionary<string, object> { { "ok", true }, { "nonce", nonce }, { "state", state } });
    }
    // ---- deck access ----
    public static Dictionary<string, object> Const() { try { return Js.Deserialize<Dictionary<string, object>>(ConstJson()); } catch (Exception) { return new Dictionary<string, object>(); } }
    public static object ConstPath(Dictionary<string, object> root, string path) {   // "sections.harmony.lanes.0.busy"
        object cur = root; foreach (string part in path.Split('.')) { if (cur == null || part == "") return null; int idx; System.Collections.ArrayList al = cur as System.Collections.ArrayList;
            if (al != null) { if (!int.TryParse(part, out idx) || idx < 0 || idx >= al.Count) return null; cur = al[idx]; continue; }
            Dictionary<string, object> d = cur as Dictionary<string, object>; if (d == null || !d.ContainsKey(part)) return null; cur = d[part]; } return cur;
    }
    public static string DeskPress(string action, string seat) {   // first press arms (returns "arm"), second press within 4 s signs + sends
        string key = action + "|" + seat; DateTime at;
        if (!armed.TryGetValue(key, out at) || (DateTime.Now - at).TotalSeconds > 4) { armed[key] = DateTime.Now; return "arm"; }
        armed.Remove(key);
        Dictionary<string, object> r = Js.Deserialize<Dictionary<string, object>>(NewRequest(Js.Serialize(new Dictionary<string, object> { { "action", action }, { "args", seat == "" ? new Dictionary<string, object>() : new Dictionary<string, object> { { "seat", seat } } } })));
        if (DS(r, "ok") != "True") return DS(r, "error");
        Dictionary<string, object> c = Js.Deserialize<Dictionary<string, object>>(ConfirmRequest(DS(r, "token"))); return DS(c, "ok") == "True" ? DS(c, "state") : DS(c, "error");
    }
    public static Dictionary<string, DateTime> armed = new Dictionary<string, DateTime>(); public static Dictionary<string, string> deskResult = new Dictionary<string, string>();
    public static string LocalOp(string op) { return LocalAction(op); }
    static string DeskJson() {
        List<object> log = new List<object>(); try { foreach (string l in File.ReadAllLines(StatePath("desk-log.jsonl")).Reverse().Take(20)) log.Add(Js.Deserialize<Dictionary<string, object>>(l)); } catch (Exception) { }
        object results = null; try { results = Js.Deserialize<object>(Get(JobBase() + "/desk-results.json")); } catch (Exception) { }
        return Js.Serialize(new Dictionary<string, object> { { "requests", log }, { "results", results } });
    }
}
