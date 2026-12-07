// Constellation dashboard: data + action endpoints on the local stream server (127.0.0.1:4220).
//  GET  /constellation.json            -> <job_server>/constellation.json (Terminus aggregator), with a local fallback built from queue.json
//  POST /constellation/action?op=      -> local tray toggles (allowlist) via TRAY_CMD
//  POST /constellation/request         -> {"action","args"}: allowlisted remote action -> confirm token (nothing is sent yet)
//  POST /constellation/request/confirm?token= -> signs with the desk key (namespace "desk") and posts to the relay intake, or queues it
//  GET  /constellation/desk.json       -> local request log + relay results
using System; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading; using System.Globalization;
using System.Collections.Generic; using System.Net.Sockets; using System.Diagnostics;

static partial class StreamNative {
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
        string json;
        if (path == "/constellation.json") json = ConstJson();
        else if (path == "/constellation/action" && method == "POST") json = LocalAction(Q(query, "op"));
        else if (path == "/constellation/request" && method == "POST") json = NewRequest(body);
        else if (path == "/constellation/request/confirm" && method == "POST") json = ConfirmRequest(Q(query, "token"));
        else if (path == "/constellation/desk.json") json = DeskJson();
        else return false;
        Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(json)); return true;
    }
    static string Q(string query, string k) { foreach (string kv in (query ?? "").Split('&')) if (kv.StartsWith(k + "=")) return Uri.UnescapeDataString(kv.Substring(k.Length + 1)); return ""; }
    static Dictionary<string, object> TrayState() {
        var d = new Dictionary<string, object>(); try { foreach (string l in File.ReadAllLines(NodeCtl("tray-state.ini"))) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        try { d["power_target"] = File.ReadAllText(NodeCtl("POWER_TARGET")).Trim(); } catch (Exception) { } return d;
    }
    static string ConstJson() {
        if ((DateTime.Now - constAt).TotalSeconds > 5 && !constBusy) { constBusy = true; ThreadPool.QueueUserWorkItem(delegate {
            try {
                Dictionary<string, object> agg = null; string b = JobBase();
                try { agg = Js.Deserialize<Dictionary<string, object>>(Get(b + "/constellation.json")); if (agg != null && !agg.ContainsKey("sections")) agg = null; } catch (Exception) { }
                if (agg == null) {   // aggregator not live yet: what we can see from here
                    Dictionary<string, object> q = null; try { q = Js.Deserialize<Dictionary<string, object>>(Get(b + "/queue.json")); } catch (Exception) { }
                    var secs = new Dictionary<string, object>(); if (q != null && q.ContainsKey("queued")) secs["terminus"] = new Dictionary<string, object> { { "ts", DS(q, "ts") }, { "door", q } };
                    agg = new Dictionary<string, object> { { "v", 1 }, { "ts", DateTime.UtcNow.ToString("o") }, { "source", "local-fallback" }, { "sections", secs } };
                } else agg["source"] = "terminus";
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
