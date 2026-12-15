// MooseNet MSFS panels: control map, live switch states, GSX menu, checklist and launch helpers for msfs.html and the deck.
// The sim side is MooseNetFlight.exe (SimConnect + MobiFlight WASM module, unelevated): it reads state\sim-watch.txt, writes
// state\sim-vars.json and runs the commands we append to state\flight-cmd.txt. Lorby AAO is not needed.
//  GET  /constellation/msfs.json                 -> flight + data readouts + control states + bridge + GSX + checklist + settings
//  GET  /constellation/msfs/controls.json        -> the control map (fan\config\msfs\concorde-controls.json)
//  POST /constellation/msfs/act?id=&op=          -> press | on | off | toggle   (commands come from the control map only)
//  POST /constellation/msfs/gsx?op=open|choose&n= -> GSX menu (FSDT_GSX_MENU_OPEN / _CHOICE); op=crew|pilots toggles
//  POST /constellation/msfs/checklist            -> body {"items":[...]} saved to state\msfs\checklist.json (GET returns it in msfs.json)
//  POST /constellation/msfs/check?i=&on=         -> tick one checklist item
//  POST /constellation/msfs/setting?k=&v=        -> dock (right|left), crashguard (0|1)
//  POST /constellation/msfs/launch?app=          -> msfs | volanta | navigraph | simbrief | beyondatc (from constellation.ini msfs.app.<id>)
using System; using System.IO; using System.Linq; using System.Text; using System.Threading; using System.Globalization; using System.Diagnostics;
using System.Collections.Generic; using System.Drawing; using System.Text.RegularExpressions;

static partial class StreamNative {
    static readonly object msfsLock = new object();
    static Dictionary<string, object> msfsMap; static DateTime msfsMapAt = DateTime.MinValue; static Dictionary<string, Dictionary<string, object>> msfsById = new Dictionary<string, Dictionary<string, object>>();
    static string MsfsCfgPath { get { return Path.Combine(FanRoot, "config", "msfs", "concorde-controls.json"); } }
    static string MsfsState(string f) { string d = Path.Combine(FanRoot, "state", "msfs"); try { Directory.CreateDirectory(d); } catch (Exception) { } return Path.Combine(d, f); }
    static string MsfsSet(string k, string d) { return ConstCfg("msfs." + k, d); }

    static Dictionary<string, object> MsfsMap() {
        lock (msfsLock) {
            try { DateTime t = File.GetLastWriteTimeUtc(MsfsCfgPath); if (msfsMap == null || t != msfsMapAt) { msfsMap = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(MsfsCfgPath)); msfsMapAt = t;
                    msfsById.Clear(); System.Collections.ArrayList cl = msfsMap["controls"] as System.Collections.ArrayList; if (cl != null) foreach (object o in cl) { var c = o as Dictionary<string, object>; if (c != null) msfsById[DS(c, "id")] = c; } } }
            catch (Exception e) { DirLog("msfs map: " + e.Message); if (msfsMap == null) msfsMap = new Dictionary<string, object>(); }
            return msfsMap;
        }
    }
    static List<string> Strs(object o) { var r = new List<string>(); var al = o as System.Collections.ArrayList; if (al != null) foreach (object x in al) if (x != null) r.Add(Convert.ToString(x, CultureInfo.InvariantCulture)); return r; }

    // ---- watch list for the sim bridge: every control read + every data readout (written only when it changes) ----
    static string lastWatch = "";
    static void MsfsWatch() {
        var m = MsfsMap(); var all = new List<string>();
        foreach (var c in msfsById.Values) { string r = DS(c, "read"); if (r != "") all.Add(r); }
        var data = m.ContainsKey("data") ? m["data"] as Dictionary<string, object> : null; if (data != null) foreach (var kv in data) all.Add(Convert.ToString(kv.Value, CultureInfo.InvariantCulture));
        string txt = string.Join("\n", all.Distinct().ToArray());
        if (txt == lastWatch) return; lastWatch = txt;
        try { string f = Path.Combine(FanRoot, "state", "sim-watch.txt"); if (!File.Exists(f) || File.ReadAllText(f) != txt) File.WriteAllText(f, txt); } catch (Exception) { }
    }
    static Dictionary<string, object> SimVars() {
        try { string f = Path.Combine(FanRoot, "state", "sim-vars.json"); if (File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalSeconds < 10) return Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); } catch (Exception) { }
        return new Dictionary<string, object> { { "connected", false }, { "wasm", false }, { "values", new Dictionary<string, object>() } };
    }
    static object Val(Dictionary<string, object> vals, string expr) { object v; return expr != null && vals != null && vals.TryGetValue(expr, out v) ? v : null; }
    static bool? CtlOn(Dictionary<string, object> c, Dictionary<string, object> vals) {
        object v = Val(vals, DS(c, "read")); if (v == null) return null; double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
        double on = c.ContainsKey("on_value") && c["on_value"] != null ? Convert.ToDouble(c["on_value"], CultureInfo.InvariantCulture) : 1;
        return on == 1 ? d >= 0.5 : Math.Abs(d - on) < 0.01;
    }

    static string MsfsJson() {
        FetchSimBrief(); DispatchWatch(); PlanFile(false); MsfsWatch(); var sv = SimVars(); var vals = sv.ContainsKey("values") ? sv["values"] as Dictionary<string, object> : null; var m = MsfsMap();
        var data = new Dictionary<string, object>(); var dm = m.ContainsKey("data") ? m["data"] as Dictionary<string, object> : null;
        if (dm != null) foreach (var kv in dm) data[kv.Key] = Val(vals, Convert.ToString(kv.Value, CultureInfo.InvariantCulture));
        var states = new Dictionary<string, object>();
        foreach (var c in msfsById.Values) { string r = DS(c, "read"); if (r == "") continue; object v = Val(vals, r); states[DS(c, "id")] = v == null ? null : new Dictionary<string, object> { { "v", v }, { "on", CtlOn(c, vals) } }; }
        bool simUp = System.Diagnostics.Process.GetProcessesByName("FlightSimulator").Length > 0;
        var o = new Dictionary<string, object> {
            { "updated", DateTime.UtcNow.ToString("o") }, { "sim_running", simUp },
            { "bridge", new Dictionary<string, object> { { "connected", DS(sv, "connected") == "True" }, { "wasm", DS(sv, "wasm") == "True" }, { "wasm_seen", DS(sv, "wasm_seen") == "True" }, { "wasm_version", DS(sv, "wasm_version") },
                { "native", sv.ContainsKey("native") ? sv["native"] : 0 }, { "code", sv.ContainsKey("code") ? sv["code"] : 0 }, { "link_running", System.Diagnostics.Process.GetProcessesByName("MooseNetFlight").Length > 0 } } },
            { "flight", Flight() }, { "data", data }, { "states", states }, { "gsx", GsxMenu() }, { "ground", GroundState() }, { "checklist", Checklist() },
            { "settings", new Dictionary<string, object> { { "dock", MsfsSet("dock", "right") }, { "crashguard", MsfsSet("crashguard", "0") == "1" }, { "director", MsfsSet("cam.director", "off") }, { "life", MsfsSet("life.mode", "off") } } }, { "camera", camNow }, { "life", LifeStatus() },
            { "crash", crashNote }, { "plan", Plan() }, { "governor", Governor() }, { "plan_file", planFile }, { "concorde", concorde }, { "dispatch", dispatchStatus }, { "route", RouteStatus() }, { "descent", DescentSafe() }, { "fuel", FuelStatus() } };
        CrashGuard(simUp);
        return Js.Serialize(o);
    }

    // ---- commands ----
    static readonly object cmdLock = new object();
    static bool SimCmd(IEnumerable<string> lines) {
        var ok = lines.Where(l => l.StartsWith("event ") || l.StartsWith("lvar ") || l.StartsWith("code ") || l.StartsWith("planload ") || l.StartsWith("facility ") || l.StartsWith("vnav ") || l == "lvarlist" || l.StartsWith("lnav ") || l.StartsWith("ground ")).Select(l => l.Replace("\r", " ").Replace("\n", " ")).ToList(); if (ok.Count == 0) return false;
        lock (cmdLock) for (int i = 0; i < 5; i++) { try { File.AppendAllText(Path.Combine(FanRoot, "state", "flight-cmd.txt"), string.Join("\n", ok.ToArray()) + "\n"); return true; } catch (IOException) { Thread.Sleep(40); } }
        return false;
    }
    public static string MsfsAct(string id, string op) { if ((id ?? "").StartsWith("camera_")) camManual = DateTime.Now; return MsfsActInner(id, op); }
    static string MsfsActInner(string id, string op) {
        MsfsMap(); Dictionary<string, object> c; if (!msfsById.TryGetValue(id ?? "", out c)) return "{\"ok\":false,\"error\":\"unknown control\"}";
        var vals = SimVars()["values"] as Dictionary<string, object>; bool? on = CtlOn(c, vals); string kind = DS(c, "kind"); List<string> cmds;
        if (kind == "switch") { bool wantOn = op == "on" || (op != "off" && !(on ?? false)); cmds = Strs(c.ContainsKey(wantOn ? "on_cmds" : "off_cmds") ? c[wantOn ? "on_cmds" : "off_cmds"] : null); if (cmds.Count == 0) cmds = Strs(c.ContainsKey("on_cmds") ? c["on_cmds"] : null); }
        else if (kind == "toggle") { if ((op == "on" && on == true) || (op == "off" && on == false)) return "{\"ok\":true,\"noop\":true}"; cmds = Strs(c.ContainsKey("press_cmds") ? c["press_cmds"] : null); }
        else cmds = Strs(c.ContainsKey("press_cmds") ? c["press_cmds"] : null);
        bool needsCode = cmds.Any(l => l.StartsWith("code ")); var sv = SimVars();
        if (needsCode && DS(sv, "wasm") != "True") return "{\"ok\":false,\"error\":\"needs the MobiFlight WASM module (sim not connected or module not answering)\"}";
        bool sent = SimCmd(cmds); return Js.Serialize(new Dictionary<string, object> { { "ok", sent }, { "id", id }, { "sent", cmds.Count } });
    }

    // ---- GSX ----
    static string GsxMenuPath() { string p = MsfsSet("gsx_menu", ""); if (p != "") return p;
        foreach (string b in new[] { @"C:\Program Files (x86)\Addon Manager", @"D:\FSDreamteam\Addon Manager", @"J:\FSDT Addon Manager", @"C:\FSDreamteam\Addon Manager", @"D:\Addon Manager" }) { string f = Path.Combine(b, @"MSFS\fsdreamteam-gsx-pro\html_ui\InGamePanels\FSDT_GSX_Panel\menu"); if (File.Exists(f)) return f; }
        return ""; }
    static object GroundState() { try { string f = MsfsState("ground.json"); if (File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalSeconds < 15) return Js.DeserializeObject(File.ReadAllText(f)); } catch (Exception) { } return null; }
    static Dictionary<string, object> GsxMenu() {
        string f = GsxMenuPath(); var r = new Dictionary<string, object> { { "found", f != "" } };
        if (f == "") return r;
        try { string[] l = File.ReadAllLines(f); r["title"] = l.Length > 0 ? l[0] : ""; r["items"] = l.Skip(1).Take(10).Select(x => (object)x).ToArray(); r["updated"] = File.GetLastWriteTimeUtc(f).ToString("o"); } catch (Exception) { r["items"] = new object[0]; }
        return r;
    }
    static string MsfsGsx(string op, string n) {
        int i; List<string> c = new List<string>();
        if (op == "open") { c.Add("lvar FSDT_GSX_MENU_OPEN 1"); c.Add("lvar FSDT_GSX_MENU_CHOICE -2"); }
        else if (op == "choose" && int.TryParse(n, out i) && i >= 0 && i < 10) c.Add("lvar FSDT_GSX_MENU_CHOICE " + i);
        else if (op == "crew") c.Add("code (L:FSDT_GSX_CREW_NOT_BOARDING, Number) ! (>L:FSDT_GSX_CREW_NOT_BOARDING, Number) (L:FSDT_GSX_CREW_NOT_DEBOARDING, Number) ! (>L:FSDT_GSX_CREW_NOT_DEBOARDING, Number)");
        else if (op == "pilots") c.Add("code (L:FSDT_GSX_PILOTS_NOT_BOARDING, Number) ! (>L:FSDT_GSX_PILOTS_NOT_BOARDING, Number) (L:FSDT_GSX_PILOTS_NOT_DEBOARDING, Number) ! (>L:FSDT_GSX_PILOTS_NOT_DEBOARDING, Number)");
        else if (op == "ground" && System.Text.RegularExpressions.Regex.IsMatch(n ?? "", "^[a-z]+( [a-z0-9:.]+){0,2}$")) c.Add("ground " + n);   // Mach & Moose ground services (FlightGround)
        else if (op == "pause") c.Add("event PAUSE_TOGGLE 1"); else if (op == "simrate+") c.Add("event SIM_RATE_INCR 1"); else if (op == "simrate-") c.Add("event SIM_RATE_DECR 1");
        else return "{\"ok\":false,\"error\":\"bad op\"}";
        return Js.Serialize(new Dictionary<string, object> { { "ok", SimCmd(c) } });
    }

    // ---- checklist (editable on the fly; seeded from config\msfs\concorde-checklist.json) ----
    static object Checklist() {
        foreach (string f in new[] { MsfsState("checklist.json"), Path.Combine(FanRoot, "config", "msfs", "concorde-checklist.json") })
            try { if (File.Exists(f)) return Js.DeserializeObject(File.ReadAllText(f)); } catch (Exception) { }
        return null;
    }
    static void ChecklistReset() {   // new flight plan -> every checklist item unticked (prep routine)
        try { var c = Checklist() as Dictionary<string, object>; if (c == null) return; var ph = c["phases"] as System.Collections.ArrayList; if (ph == null) return;
            foreach (object p in ph) { var items = (p as Dictionary<string, object>)["items"] as System.Collections.ArrayList; if (items != null) foreach (object it in items) { var d = it as Dictionary<string, object>; if (d != null) d.Remove("done"); } }
            File.WriteAllText(MsfsState("checklist.json"), Js.Serialize(c)); DirLog("checklist reset for new plan"); } catch (Exception e) { DirLog("checklist reset: " + e.Message); }
    }
    static string ChecklistSave(string body) {
        try { var o = Js.Deserialize<Dictionary<string, object>>(body); if (o == null || !(o.ContainsKey("phases"))) return "{\"ok\":false,\"error\":\"phases missing\"}";
            if (body.Length > 400000) return "{\"ok\":false,\"error\":\"too large\"}";
            string f = MsfsState("checklist.json"); if (File.Exists(f)) File.Copy(f, MsfsState("checklist.prev.json"), true); File.WriteAllText(f, Js.Serialize(o)); return "{\"ok\":true}"; }
        catch (Exception e) { return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e.Message } }); }
    }

    // ---- settings + launches ----
    static object Governor() { try { string f = Path.Combine(FanRoot, "state", "governor.json"); if (File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalSeconds < 15) return Js.DeserializeObject(File.ReadAllText(f)); } catch (Exception) { } return null; }
    static string MsfsSetting(string k, string v) {
        if (!((k == "dock" && (v == "right" || v == "left")) || (k == "crashguard" && (v == "0" || v == "1")) || (k == "gov.mode" && (v == "auto" || v == "on" || v == "shadow" || v == "off")) || (k == "cam.director" && (v == "on" || v == "off" || v == "live")) || (k == "life.mode" && (v == "on" || v == "off")) || ((k == "route.planload" || k == "route.lvars" || k == "route.lnav" || k == "route.vnav" || k == "route.apset") && (v == "on" || v == "off")) || (k == "fuel.mode" && (v == "off" || v == "advise" || v == "auto")) || ((k == "ground" || k == "ground.stock_vehicles") && (v == "on" || v == "off")))) return "{\"ok\":false,\"error\":\"bad setting\"}";
        try { string f = StatePath("constellation.ini"); var ls = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>(); string key = "msfs." + k;
            int i = ls.FindIndex(l => l.Split('=')[0].Trim() == key); if (i >= 0) ls[i] = key + "=" + v; else ls.Add(key + "=" + v); File.WriteAllLines(f, ls.ToArray()); return "{\"ok\":true}"; }
        catch (Exception e) { return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e.Message } }); }
    }
    static string MsfsLaunch(string app) {
        string target = "";
        if (app == "msfs") { if (System.Diagnostics.Process.GetProcessesByName("FlightSimulator").Length > 0) return "{\"ok\":false,\"error\":\"MSFS is already running\"}"; target = MsfsSet("app.msfs", "steam://rungameid/1250410"); }
        else if (app == "simbrief") target = MsfsSet("app.simbrief", "https://dispatch.simbrief.com/briefing/latest");
        else if (app == "navigraph") target = MsfsSet("app.navigraph", "https://charts.navigraph.com/");
        else if (app == "volanta" || app == "beyondatc" || app == "gsx" || app == "couatl") { target = MsfsSet("app." + app, ""); if (target == "") target = FindApp(app); }
        else return "{\"ok\":false,\"error\":\"unknown app\"}";
        if (target == "") return "{\"ok\":false,\"error\":\"set msfs.app." + app + " in state\\\\constellation.ini\"}";
        try { string t2 = Environment.ExpandEnvironmentVariables(target); ThreadPool.QueueUserWorkItem(delegate { try { Process.Start(new ProcessStartInfo(t2) { UseShellExecute = true }); DirLog("launch " + app + ": " + t2); } catch (Exception e2) { DirLog("launch " + app + " failed: " + e2.Message); } }); return Js.Serialize(new Dictionary<string, object> { { "ok", true }, { "started", app }, { "async", true } }); }
        catch (Exception e) { return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e.Message } }); }
    }

    static string FindApp(string app) {   // common install locations; msfs.app.<id> in constellation.ini overrides
        string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var c = new List<string>();
        if (app == "volanta") { c.Add(Path.Combine(la, "Programs", "Volanta", "Volanta.exe")); c.Add(Path.Combine(pf, "Volanta", "Volanta.exe")); }
        if (app == "beyondatc") { c.Add(Path.Combine(la, "Programs", "BeyondATC", "BeyondATC.exe")); c.Add(Path.Combine(pf, "BeyondATC", "BeyondATC.exe")); c.Add(Path.Combine(pf, "Beyond ATC", "BeyondATC.exe")); }
        if (app == "couatl" || app == "gsx") foreach (string b in new[] { pf86 + @"\Addon Manager", @"D:\FSDreamteam\Addon Manager", @"J:\FSDT Addon Manager" }) c.Add(Path.Combine(b, @"couatl64\Couatl64_MSFS.exe"));
        foreach (string f in c) if (File.Exists(f)) return f;
        return "";
    }
    // ---- dock an app window into a panel of the grid (operator 21:00 PT: Volanta in a fixed pane via a button) ----
    static string MsfsDockApp(string app, string xs, string ys, string ws, string hs) {
        if (app != "volanta") return "{\"ok\":false,\"error\":\"only volanta\"}";
        int x, y, w, h; if (!int.TryParse(xs, out x) || !int.TryParse(ys, out y) || !int.TryParse(ws, out w) || !int.TryParse(hs, out h) || w < 200 || h < 150) return "{\"ok\":false,\"error\":\"bad rect\"}";
        var r = new System.Drawing.Rectangle(x, y, w, h); if (!System.Windows.Forms.Screen.AllScreens.Any(s => s.Bounds.Contains(r))) return "{\"ok\":false,\"error\":\"rect off screen\"}";
        IntPtr hw = IntPtr.Zero; foreach (var pr in System.Diagnostics.Process.GetProcessesByName("Volanta")) { try { if (pr.MainWindowHandle != IntPtr.Zero) { hw = pr.MainWindowHandle; break; } } catch (Exception) { } }
        if (hw == IntPtr.Zero) { string l = MsfsLaunch("volanta"); return l.Contains("\"ok\":true") ? "{\"ok\":false,\"starting\":true,\"error\":\"Volanta is starting; press again in a few seconds\"}" : l; }
        ZW.ShowWindow(hw, 9); ZW.SetWindowPos(hw, IntPtr.Zero, x, y, w, h, 0x0040 | 0x0004); return "{\"ok\":true}";
    }
    // ---- SimBrief Downloader replacement (operator 22:46 PT): the newest OFP's MSFS flight plan (.pln) is saved where the Downloader
    // saved it (Routes\SimBrief Routes), named <ORIG><DEST>.pln, overwritten on a new OFP. Checked every 5 min while the panels are open,
    // or at once with POST /constellation/msfs/plan. msfs.pln_dir in constellation.ini overrides the folder. No account token is used:
    // the public OFP fetcher by pilot id is enough.
    static Dictionary<string, object> planFile = new Dictionary<string, object> { { "state", "not fetched yet" } }; static DateTime planAt = DateTime.MinValue; static string planOfp = ""; static volatile bool planBusy;
    static void PlanFile(bool force) {
        if (planBusy || (!force && (DateTime.Now - planAt).TotalMinutes < 5)) return; planAt = DateTime.Now; planBusy = true;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                string id = Cfg("simbrief_id", "610152"); var o = Js.Deserialize<Dictionary<string, object>>(Get("https://www.simbrief.com/api/xml.fetcher.php?json=1&userid=" + Uri.EscapeDataString(id)));
                string orig = DS(o, "origin", "icao_code"), dest = DS(o, "destination", "icao_code"), ofp = DS(o, "params", "request_id") + "/" + DS(o, "params", "time_generated");
                if (orig == "") { planFile = new Dictionary<string, object> { { "state", "no OFP: " + DS(o, "fetch", "status") }, { "checked", DateTime.UtcNow.ToString("o") } }; return; }
                try { NavRouteFromOfp(o); } catch (Exception e) { DirLog("nav route: " + e.Message); }
                try { concorde = ConcordeAnalyze(o); File.WriteAllText(MsfsState("concorde-analysis.json"), Js.Serialize(concorde)); } catch (Exception e) { concorde = new Dictionary<string, object> { { "error", e.Message } }; }
                string dir = DS(o, "fms_downloads", "directory"), link = DS(o, "fms_downloads", "mfs", "link");
                if (dir == "" || link == "") { planFile = new Dictionary<string, object> { { "state", "OFP has no MSFS plan link" }, { "route", orig + "-" + dest } }; return; }
                string folder = MsfsSet("pln_dir", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft Flight Simulator", "Routes", "SimBrief Routes"));
                Directory.CreateDirectory(folder); string target = Path.Combine(folder, orig + dest + ".pln");
                if (ofp != planOfp || !File.Exists(target)) {
                    string pln = Get(dir + link); if (!pln.Contains("<FlightPlan.FlightPlan")) { planFile = new Dictionary<string, object> { { "state", "download was not a flight plan" }, { "route", orig + "-" + dest } }; return; }
                    File.WriteAllText(target, pln); bool fresh = planOfp != "" || !File.Exists(MsfsState("last-ofp.txt")) || File.ReadAllText(MsfsState("last-ofp.txt")) != ofp; planOfp = ofp; DirLog("simbrief plan saved " + target);
                    if (fresh) { File.WriteAllText(MsfsState("last-ofp.txt"), ofp); ChecklistReset(); }
                }
                planFile = new Dictionary<string, object> { { "state", "saved" }, { "route", orig + "-" + dest }, { "file", Path.GetFileName(target) }, { "path", target }, { "folder", "Routes\\SimBrief Routes" }, { "ofp", ofp }, { "checked", DateTime.UtcNow.ToString("o") } };
                simbriefAt = DateTime.MinValue;   // refresh the panels' parsed plan too
            } catch (Exception e) { planFile = new Dictionary<string, object> { { "state", "error: " + e.Message } }; } finally { planBusy = false; }
        });
    }
    // ---- SimBrief prefilled dispatch (no API key needed): build the documented dispatch.simbrief.com/options/custom link from a
    // flight request and open it in your logged-in browser; you press Generate, then ⇩ PLAN / the 5-min check picks the OFP up.
    // Body: {"orig","dest","type","date","deph","depm","pax","cargo","route","fl","airline","fltnum","callsign","altn","units"} (all optional but orig/dest).
    static readonly string[] DispatchKeys = { "orig", "dest", "type", "date", "deph", "depm", "steh", "stem", "pax", "cargo", "route", "fl", "airline", "fltnum", "callsign", "altn", "units", "reg", "civalue", "planformat", "origrwy", "destrwy", "fuelfactor", "stepclimbs", "cruise", "climb", "descent" };
    static string MsfsDispatch(string body) {
        Dictionary<string, object> r; try { r = Js.Deserialize<Dictionary<string, object>>(body ?? "{}"); } catch (Exception) { r = null; }
        if (r == null || DS(r, "orig").Length < 3 || DS(r, "dest").Length < 3) return "{\"ok\":false,\"error\":\"orig and dest are required\"}";
        if (DS(r, "type") == "") r["type"] = MsfsSet("simbrief_type", "CONC");
        var q = new List<string>();
        foreach (string k in DispatchKeys) { string v = DS(r, k).Trim(); if (v == "") continue; if (v.Length > 400 || v.IndexOfAny(new[] { '\r', '\n' }) >= 0) return "{\"ok\":false,\"error\":\"bad " + k + "\"}"; q.Add(k + "=" + Uri.EscapeDataString(k == "orig" || k == "dest" || k == "altn" ? v.ToUpperInvariant() : v)); }
        string url = "https://dispatch.simbrief.com/options/custom?" + string.Join("&", q.ToArray());
        bool auto = Process.GetProcessesByName("MooseNetConstellation").Length > 0 && MsfsSet("simbrief_auto", "1") == "1";
        if (auto) { string jid = DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + DS(r, "orig") + DS(r, "dest");
            try { File.WriteAllText(Path.Combine(FanRoot, "state", "simbrief-dispatch.json"), Js.Serialize(new Dictionary<string, object> { { "id", jid }, { "url", url } })); } catch (Exception e) { auto = false; DirLog("dispatch job: " + e.Message); } }
        if (!auto) try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception e) { return Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e.Message }, { "url", url } }); }
        planAt = DateTime.MinValue; DirLog("simbrief dispatch " + (auto ? "automated " : "opened ") + DS(r, "orig") + "-" + DS(r, "dest"));
        return Js.Serialize(new Dictionary<string, object> { { "ok", true }, { "url", url }, { "auto", auto }, { "next", auto ? "the MooseNet dispatcher presses Generate; sign in once if it asks" : "press Generate in SimBrief" } });
    }
    // ================= Concorde planning rules + performance model (operator 23:06 PT) =================
    // SimBrief plans the Concorde with a custom airframe on a subsonic type's performance, so its block time (Mach 2.00 cruise) and
    // arrival fuel are wrong. We keep SimBrief for route, navlog and weather, and check / correct the plan with Concorde rules:
    //  1. cruise waypoints at least 60 nm apart (operator 23:38 PT; was 200) (FL400+); oceanic legs as whole-degree lat/lon points every 10° of longitude
    //  2. SID/STAR rules (fan\config\msfs\concorde-rules.json: per-airport allow / deny lists)
    //  3. runway minimum lengths (take-off / landing) from the OFP's TLR or fan\config\msfs\runways.csv (OurAirports format)
    //  4. our own block time / fuel from a Concorde profile, calibrated by your logged flights (flight-log.jsonl)
    static Dictionary<string, object> concorde;
    static double Nm2(double a, double b, double c, double d) { return NmD(a, b, c, d); }
    static Dictionary<string, object> Rules() { try { return Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(FanRoot, "config", "msfs", "concorde-rules.json"))); } catch (Exception) { return new Dictionary<string, object>(); } }
    static double RD(Dictionary<string, object> r, string k, double d) { double v; return double.TryParse(DS(r, k), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : d; }
    static string LatLonFix(double lat, double lon) {   // ICAO 11-character lat/lon (DDMMNDDDMMW)
        int la = (int)Math.Round(Math.Abs(lat) * 60), lo = (int)Math.Round(Math.Abs(lon) * 60);
        return string.Format(CultureInfo.InvariantCulture, "{0:00}{1:00}{2}{3:000}{4:00}{5}", la / 60, la % 60, lat >= 0 ? "N" : "S", lo / 60, lo % 60, lon >= 0 ? "E" : "W");
    }
    static double[] GcAt(double la1, double lo1, double la2, double lo2, double lonTarget) {   // latitude where the great circle crosses a meridian
        double r = Math.PI / 180, p1 = la1 * r, p2 = la2 * r, l1 = lo1 * r, l2 = lo2 * r, l = lonTarget * r;
        double num = Math.Tan(p1) * Math.Sin(l2 - l) - Math.Tan(p2) * Math.Sin(l1 - l), den = Math.Sin(l2 - l1);
        return new[] { Math.Atan(num / den) / r, lonTarget };
    }
    static double RunwayLenFt(Dictionary<string, object> o, string icao, string rwy, string side) {
        // 1. SimBrief TLR, when the OFP carries one
        var list = Dig(o, "tlr", side, "runway") as System.Collections.ArrayList;
        if (list != null) foreach (object x in list) if (DS(x, "identifier") == rwy) { double v = DD(x, "length"); if (v > 0) return v; }
        // 2. OurAirports runways.csv (le_ident / he_ident / length_ft) if you dropped it in config\msfs
        try { string f = Path.Combine(FanRoot, "config", "msfs", "runways.csv"); if (!File.Exists(f) || rwy == "") return -1;
            foreach (string line in File.ReadLines(f)) { if (line.IndexOf("\"" + icao + "\"", StringComparison.Ordinal) < 0) continue; string[] c = line.Split(',');
                if (c.Length > 9 && c[2].Trim('"') == icao && (c[8].Trim('"') == rwy || (c.Length > 14 && c[14].Trim('"') == rwy))) { double v; if (double.TryParse(c[3].Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v; } } } catch (Exception) { }
        return -1;
    }
    static Dictionary<string, object> ConcordeAnalyze(Dictionary<string, object> o) {
        var R = Rules(); var issues = new List<object>(); string orig = DS(o, "origin", "icao_code"), dest = DS(o, "destination", "icao_code");
        double minSp = RD(R, "min_cruise_spacing_nm", 60), cruiseFt = RD(R, "cruise_min_ft", 40000), oceanStep = RD(R, "oceanic_lon_step_deg", 10);
        var fl = Dig(o, "navlog", "fix") as System.Collections.ArrayList ?? new System.Collections.ArrayList();
        var fx = fl.Cast<object>().Select(x => new { id = DS(x, "ident"), type = DS(x, "type"), lat = DD(x, "pos_lat"), lon = DD(x, "pos_long"), alt = DD(x, "altitude_feet"), stage = DS(x, "stage"), ss = DS(x, "is_sid_star") == "1", via = DS(x, "via_airway") }).Where(x => x.type != "apt").ToList();
        int first = fx.FindIndex(x => x.alt >= cruiseFt), last = fx.FindLastIndex(x => x.alt >= cruiseFt);
        // 1. spacing at cruise
        int tooClose = 0; var keep = new List<int>();
        if (first >= 0) { keep.Add(first); for (int i = first + 1; i <= last; i++) { var a = fx[keep[keep.Count - 1]]; double dd = Nm2(a.lat, a.lon, fx[i].lat, fx[i].lon); if (dd < minSp) { tooClose++; if (i == last) keep[keep.Count - 1] = i; } else keep.Add(i); } }
        if (tooClose > 0) issues.Add(new Dictionary<string, object> { { "rule", "spacing" }, { "text", tooClose + " cruise waypoint(s) closer than " + minSp + " nm" } });
        // oceanic: whole-degree points every 10° of longitude between kept cruise points that are far apart
        var cruise = new List<string>();
        for (int k = 0; k < keep.Count; k++) {
            var a = fx[keep[k]]; cruise.Add(a.id.Length >= 2 && a.type != "ltlg" ? a.id : LatLonFix(a.lat, a.lon));
            if (k + 1 < keep.Count) { var b = fx[keep[k + 1]]; if (Math.Abs(b.lon - a.lon) > oceanStep * 1.5 && Nm2(a.lat, a.lon, b.lat, b.lon) > 600) {
                    double s = Math.Sign(b.lon - a.lon); for (double L = (s > 0 ? Math.Ceiling(a.lon / oceanStep) : Math.Floor(a.lon / oceanStep)) * oceanStep; s > 0 ? L < b.lon - 1 : L > b.lon + 1; L += s * oceanStep) { if (Math.Abs(L - a.lon) < 2) continue; var p = GcAt(a.lat, a.lon, b.lat, b.lon, L); cruise.Add(LatLonFix(Math.Round(p[0]), p[1])); } } }
        }
        // corrected route: SimBrief's route before the first cruise fix + our cruise points + its route after the last cruise fix
        string[] tok = DS(o, "general", "route").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); string corrected = "";
        if (first >= 0 && tok.Length > 0) { int ti = Array.IndexOf(tok, fx[first].id), tj = Array.LastIndexOf(tok, fx[last].id);
            var outTok = new List<string>(); if (ti > 0) outTok.AddRange(tok.Take(ti)); outTok.AddRange(cruise); if (tj >= 0 && tj + 1 < tok.Length) outTok.AddRange(tok.Skip(tj + 1));
            corrected = string.Join(" ", outTok.ToArray()); }
        // 2. SID / STAR rules
        var sidFix = fx.FirstOrDefault(x => x.ss && x.stage == "CLB"); var starFix = fx.LastOrDefault(x => x.ss && x.stage == "DSC");
        string sid = sidFix == null ? "" : sidFix.via, star = starFix == null ? "" : starFix.via;
        foreach (var pair in new[] { new[] { "sid", orig, sid }, new[] { "star", dest, star } }) {
            var ap = Dig(R, pair[0], pair[1]) as Dictionary<string, object>; if (ap == null || pair[2] == "") continue;
            var allow = ap.ContainsKey("allow") ? Strs(ap["allow"]) : null; var deny = ap.ContainsKey("deny") ? Strs(ap["deny"]) : null;
            if ((allow != null && allow.Count > 0 && !allow.Any(a => pair[2].StartsWith(a, StringComparison.OrdinalIgnoreCase))) || (deny != null && deny.Any(d => pair[2].StartsWith(d, StringComparison.OrdinalIgnoreCase))))
                issues.Add(new Dictionary<string, object> { { "rule", pair[0] }, { "text", pair[0].ToUpperInvariant() + " " + pair[2] + " not allowed at " + pair[1] + (allow != null && allow.Count > 0 ? " (use " + string.Join("/", allow.ToArray()) + ")" : "") } });
        }
        // 3. runway lengths
        string ortw = DS(o, "origin", "plan_rwy"), drw = DS(o, "destination", "plan_rwy");
        double toLen = RunwayLenFt(o, orig, ortw, "takeoff"), ldLen = RunwayLenFt(o, dest, drw, "landing"), toMin = RD(R, "takeoff_min_ft", 11000), ldMin = RD(R, "landing_min_ft", 8000);
        // operator 23:38 PT: full fuel needs 11 000 ft; at half fuel or less 8 000 ft, or 10 000 ft at high-altitude airports
        double ramp = DD(o, "fuel", "plan_ramp"); if (DS(o, "params", "units").ToLowerInvariant().StartsWith("lb")) ramp *= 0.45359237;
        double maxFuel = RD(R, "max_fuel_kg", 95680), elev = DD(o, "origin", "elevation"); string toWhy = "full fuel";
        if (ramp > 0 && ramp <= maxFuel * RD(R, "half_fuel_frac", 0.5)) { bool high = elev >= RD(R, "high_alt_ft", 5000); toMin = high ? RD(R, "takeoff_min_half_high_ft", 10000) : RD(R, "takeoff_min_half_ft", 8000); toWhy = "half fuel" + (high ? ", high altitude " + Math.Round(elev) + " ft" : ""); }
        var rw = new Dictionary<string, object> { { "takeoff", orig + " " + ortw }, { "takeoff_ft", toLen < 0 ? null : (object)Math.Round(toLen) }, { "takeoff_min_ft", toMin }, { "takeoff_min_why", toWhy }, { "ramp_fuel_kg", Math.Round(ramp) }, { "landing", dest + " " + drw }, { "landing_ft", ldLen < 0 ? null : (object)Math.Round(ldLen) }, { "landing_min_ft", ldMin } };
        if (toLen > 0 && toLen < toMin) issues.Add(new Dictionary<string, object> { { "rule", "runway" }, { "text", "take-off runway " + ortw + " is " + Math.Round(toLen) + " ft (min " + toMin + ", " + toWhy + ")" } });
        if (ldLen > 0 && ldLen < ldMin) issues.Add(new Dictionary<string, object> { { "rule", "runway" }, { "text", "landing runway " + drw + " is " + Math.Round(ldLen) + " ft (min " + ldMin + ")" } });
        if (toLen < 0 || ldLen < 0) issues.Add(new Dictionary<string, object> { { "rule", "runway" }, { "text", "runway length unknown (no TLR in OFP; add config\\msfs\\runways.csv)" }, { "soft", true } });
        // 4. Concorde profile: subsonic over land, acceleration, Mach 2.00 cruise, deceleration + descent
        double dist = DD(o, "general", "route_distance"); if (dist <= 0) dist = Nm2(DD(o, "origin", "pos_lat"), DD(o, "origin", "pos_long"), DD(o, "destination", "pos_lat"), DD(o, "destination", "pos_long"));
        double subNm = RD(R, "subsonic_nm", 150), accNm = RD(R, "accel_nm", 250), desNm = RD(R, "decel_descent_nm", 200);
        double cruiseNm = Math.Max(0, dist - subNm - accNm - desNm), sc = cruiseNm > 0 ? 1 : dist / Math.Max(1, subNm + accNm + desNm);
        double hSub = subNm * sc / RD(R, "subsonic_kt", 520), hAcc = accNm * sc / RD(R, "accel_avg_kt", 850), hCru = cruiseNm / RD(R, "cruise_tas_kt", 1150), hDes = desNm * sc / RD(R, "descent_avg_kt", 550);
        double taxiOut = RD(R, "taxi_out_min", 15), taxiIn = RD(R, "taxi_in_min", 8), air = hSub + hAcc + hCru + hDes;
        double ff = Calib(); double trip = (RD(R, "fuel_subsonic_t", 7) + RD(R, "fuel_accel_t", 14)) * sc + hCru * RD(R, "cruise_burn_tph", 21.5) + RD(R, "fuel_descent_t", 4) * sc;
        trip *= ff; double taxiF = RD(R, "taxi_fuel_t", 1.5), reserve = RD(R, "reserve_t", 12), plannedRamp = DD(o, "fuel", "plan_ramp");
        bool lbs = DS(o, "params", "units").StartsWith("lb"); double toT = lbs ? 0.00045359237 : 0.001;
        var model = new Dictionary<string, object> { { "air_min", Math.Round(air * 60) }, { "block_min", Math.Round(air * 60 + taxiOut + taxiIn) }, { "cruise_nm", Math.Round(cruiseNm) }, { "trip_t", Math.Round(trip, 1) },
            { "ramp_t", Math.Round(trip + taxiF + reserve, 1) }, { "fod_t", plannedRamp > 0 ? (object)Math.Round(plannedRamp * toT - taxiF - trip, 1) : null }, { "fuel_factor", Math.Round(ff, 3) },
            { "simbrief_block_min", Math.Round(DD(o, "times", "est_block") / 60) }, { "simbrief_trip_t", Math.Round(DD(o, "fuel", "enroute_burn") * toT, 1) }, { "simbrief_fod_t", Math.Round(DD(o, "fuel", "plan_landing") * toT, 1) } };
        // fuel factor for SimBrief so its arrival fuel lands on our model (P = percent more burn, M = less)
        double sbTrip = DD(o, "fuel", "enroute_burn") * toT; string fuelfactor = "";
        if (sbTrip > 1) { double pct = Math.Round((trip / sbTrip - 1) * 100); if (Math.Abs(pct) >= 2) fuelfactor = (pct > 0 ? "P" : "M") + Math.Min(99, Math.Abs(pct)).ToString("00", CultureInfo.InvariantCulture); }
        return new Dictionary<string, object> { { "orig", orig }, { "dest", dest }, { "ok", issues.Count(i => !(i is Dictionary<string, object> && ((Dictionary<string, object>)i).ContainsKey("soft"))) == 0 }, { "issues", issues },
            { "cruise_points", cruise }, { "corrected_route", corrected }, { "sid", sid }, { "star", star }, { "runways", rw }, { "model", model }, { "fuelfactor", fuelfactor }, { "analysed", DateTime.UtcNow.ToString("o") } };
    }
    static double Calib() {   // learned from your logged Concorde flights: actual fuel used / modelled trip (clamped 0.8 .. 1.3)
        try { string f = Path.Combine(FanRoot, "state", "flight-log.jsonl"); if (!File.Exists(f)) return 1; var R = Rules(); var ratios = new List<double>();
            foreach (string l in File.ReadAllLines(f)) { var x = Js.Deserialize<Dictionary<string, object>>(l); if (DS(x, "aircraft").IndexOf("oncorde", StringComparison.OrdinalIgnoreCase) < 0) continue;
                double used = DD(x, "fuel_used_kg") / 1000, h = DD(x, "air_s") / 3600; if (used < 5 || h < 0.5) continue;
                double model = RD(R, "fuel_subsonic_t", 7) + RD(R, "fuel_accel_t", 14) + RD(R, "fuel_descent_t", 4) + Math.Max(0, h - 1.0) * RD(R, "cruise_burn_tph", 21.5); ratios.Add(used / model); }
            if (ratios.Count == 0) return 1; ratios.Sort(); return Math.Max(0.8, Math.Min(1.3, ratios[ratios.Count / 2])); } catch (Exception) { return 1; }
    }
    static object dispatchStatus; static string dispatchSeen = "";
    static void DispatchWatch() {   // the dispatcher window reports here; a fresh "generated" fetches the OFP at once
        try { string f = Path.Combine(FanRoot, "state", "simbrief-dispatch-status.json"); if (!File.Exists(f)) return; string t = File.ReadAllText(f); var d = Js.Deserialize<Dictionary<string, object>>(t); dispatchStatus = d;
            string key = DS(d, "id") + "|" + DS(d, "state"); if (DS(d, "state") == "generated" && key != dispatchSeen) { dispatchSeen = key; simbriefAt = DateTime.MinValue; PlanFile(true); } } catch (Exception) { }
    }
    // ================= automatic camera director (operator 23:06 PT) =================
    // msfs.cam.director: off | on (always) | live (only while the stream is live). Cuts between the camera-group shots by flight phase
    // every msfs.cam.hold_s seconds (default 25, +/- 30 %); touchdown and lift-off cut at once. Any camera key you press (panel or Deck)
    // pauses the director for msfs.cam.manual_hold_s (default 90). Only cuts while the sim reports an exterior/fixed/chase view or the
    // director's own last shot - it never yanks you out of the cockpit mid-procedure (cam.cockpit_ok=1 to allow).
    static readonly Dictionary<string, string[]> CamShots = new Dictionary<string, string[]> {
        { "prep", new[] { "camera_terminal_window", "camera_pax_window_l", "camera_visor", "camera_terminal_gate", "camera_tail", "camera_drone" } },
        { "taxi", new[] { "camera_nose_gear", "camera_main_gear_l", "camera_chase", "camera_wing_left" } },
        { "takeoff", new[] { "camera_main_gear_l", "camera_reheat_nozzles", "camera_chase", "camera_wing_right" } },
        { "climb", new[] { "camera_wing_left", "camera_reheat_nozzles", "camera_tail", "camera_chase" } },
        { "cruise", new[] { "camera_tail", "camera_wing_right", "camera_pax_window_r", "camera_ailerons", "camera_tail_low", "camera_drone" } },
        { "descent", new[] { "camera_wing_left", "camera_visor", "camera_tail", "camera_chase" } },
        { "approach", new[] { "camera_under_nose", "camera_visor", "camera_main_gear_l", "camera_chase" } },
        { "landed", new[] { "camera_main_gear_l", "camera_wing_left", "camera_chase" } },
        { "parked", new[] { "camera_terminal_window", "camera_pax_window_l", "camera_visor", "camera_terminal_gate", "camera_drone" } } };
    static DateTime camManual = DateTime.MinValue, camNext = DateTime.MinValue; static string camPhase = "", camLast = ""; static int camIdx, camEvents = -1; static Random camRnd = new Random();
    static Dictionary<string, object> camNow = new Dictionary<string, object> { { "state", "off" } };
    static System.Threading.Timer camTimer = new System.Threading.Timer(delegate { try { CamTick(); } catch (Exception e) { DirLog("camera director: " + e.Message); } }, null, 8000, 2000);
    static void CamTick() {
        string mode = MsfsSet("cam.director", "off"); if (mode == "off") { camNow = new Dictionary<string, object> { { "state", "off" } }; return; }
        if (mode == "live" && !Live) { camNow = new Dictionary<string, object> { { "state", "waiting for live" } }; return; }
        var sv = SimVars(); if (DS(sv, "connected") != "True" || DS(sv, "wasm") != "True") { camNow = new Dictionary<string, object> { { "state", "no sim" } }; return; }
        var f = Flight(); string ph = DS(f, "phase"); string[] shots; if (!CamShots.TryGetValue(ph, out shots)) { camNow = new Dictionary<string, object> { { "state", "idle (" + ph + ")" } }; return; }
        DateTime now = DateTime.Now; double mh; if (!double.TryParse(MsfsSet("cam.manual_hold_s", "90"), NumberStyles.Float, CultureInfo.InvariantCulture, out mh)) mh = 90;
        if ((now - camManual).TotalSeconds < mh) { camNow = new Dictionary<string, object> { { "state", "paused (you picked a camera)" }, { "resumes_s", Math.Round(mh - (now - camManual).TotalSeconds) } }; return; }
        var vals = sv["values"] as Dictionary<string, object>; object cs = Val(vals, "(A:CAMERA STATE, Enum)"); int camState = cs == null ? -1 : (int)Convert.ToDouble(cs, CultureInfo.InvariantCulture);
        if (camState == 2 && camLast == "" && MsfsSet("cam.cockpit_ok", "0") != "1") { camNow = new Dictionary<string, object> { { "state", "standing by (you are in the cockpit)" } }; return; }
        // events: lift-off / touchdown cut immediately
        var ev = Dig(f, "events") as System.Collections.IList; int ec = ev == null ? 0 : ev.Count; string evShot = null;
        if (camEvents >= 0 && ec > camEvents) { string t = DS(ev[ec - 1], "type"); evShot = t == "touchdown" ? "camera_main_gear_l" : t == "takeoff" ? "camera_reheat_nozzles" : t == "mach2" ? "camera_tail" : t == "topofclimb" ? "camera_tail_low" : t == "topofdescent" ? "camera_wing_left" : null; }
        camEvents = ec;
        if (ph != camPhase) { camPhase = ph; camIdx = 0; camNext = now; }
        string pick = evShot; if (pick == null && now >= camNext) { pick = shots[camIdx % shots.Length]; camIdx++;
            // terminal views only make sense at a gate (operator 23:49 "in terminal views of the Concorde when possible")
            if (pick.StartsWith("camera_terminal") && !AtGate()) { pick = shots[camIdx % shots.Length]; camIdx++; if (pick.StartsWith("camera_terminal")) pick = "camera_drone"; } }
        if (pick == null) { camNow["next_s"] = Math.Round((camNext - now).TotalSeconds); return; }
        double hold; if (!double.TryParse(MsfsSet("cam.hold_s", "25"), NumberStyles.Float, CultureInfo.InvariantCulture, out hold)) hold = 25;
        camNext = now.AddSeconds(hold * (0.7 + camRnd.NextDouble() * 0.6)); camLast = pick;
        string r = MsfsActInner(pick, "press"); camNow = new Dictionary<string, object> { { "state", "directing" }, { "phase", ph }, { "shot", pick.Replace("camera_", "").Replace("_", " ") }, { "ok", r.Contains("\"ok\":true") }, { "next_s", Math.Round((camNext - now).TotalSeconds) } };
    }
    static bool AtGate() { try { string t = File.ReadAllText(StatePath("msfs\\ground.json")); var m = System.Text.RegularExpressions.Regex.Match(t, "\"stand\"\\s*:\\s*\"([^\"]*)\""); return m.Success && m.Groups[1].Value.StartsWith("Gate"); } catch (Exception) { return false; } }
    static object LifeStatus() { try { string f = StatePath("cockpit-life.json"); if (File.Exists(f) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds < 10) return Js.DeserializeObject(File.ReadAllText(f)); } catch (Exception) { } return null; }
    // ================= in-flight route change (operator 23:38 PT 2026-12-10): three options, each shipped OFF behind its own toggle =================
    //  A route.planload: push a .pln into the running sim (SimConnect FlightPlanLoad). The Concorde's INS mode flies the sim's GPS plan
    //    (Deck: INS = AP_NAV1_HOLD with GPS DRIVES NAV1), so a new plan should become the new INS route without leaving the sim. UNTESTED.
    //  B route.lvars: ask the MobiFlight WASM module for every L:var the loaded aircraft exposes -> state\msfs\lvars.txt, to find whether
    //    the DC Designs CIVA INS waypoints can be written directly. Read-only discovery. UNTESTED.
    //  C route.lnav: our own lateral navigation. FlightLink steers the autopilot HEADING bug along our route (great-circle legs, cross-track
    //    correction, wind drift, turn lead), with DIRECT-TO / INSERT / DELETE / ATC heading vectors. Works whatever the aircraft's FMS does;
    //    the aircraft must be in HDG mode. Route comes from the SimBrief OFP (state\msfs\nav-route.json). UNTESTED.
    static void NavRouteFromOfp(Dictionary<string, object> o) {
        var fl = Dig(o, "navlog", "fix") as System.Collections.IList; if (fl == null) return; var pts = new List<object>();
        foreach (object x in fl) { string t = DS(x, "type"); if (t == "apt") continue; pts.Add(new Dictionary<string, object> { { "id", DS(x, "ident") }, { "lat", DD(x, "pos_lat") }, { "lon", DD(x, "pos_long") }, { "alt", DD(x, "altitude_feet") } }); }
        pts.Add(new Dictionary<string, object> { { "id", DS(o, "destination", "icao_code") }, { "lat", DD(o, "destination", "pos_lat") }, { "lon", DD(o, "destination", "pos_long") }, { "alt", DD(o, "destination", "elevation") } });
        File.WriteAllText(MsfsState("nav-route.json"), Js.Serialize(new Dictionary<string, object> { { "source", "simbrief " + DS(o, "origin", "icao_code") + "-" + DS(o, "destination", "icao_code") }, { "ofp", DS(o, "params", "request_id") }, { "at", DateTime.UtcNow.ToString("o") }, { "points", pts } }));
    }
    static object RouteStatus() {
        var r = new Dictionary<string, object> { { "planload", MsfsSet("route.planload", "off") }, { "lvars", MsfsSet("route.lvars", "off") }, { "lnav", MsfsSet("route.lnav", "off") }, { "vnav", MsfsSet("route.vnav", "off") }, { "apset", MsfsSet("route.apset", "off") } };
        try { string f = Path.Combine(FanRoot, "state", "lnav.json"); if (File.Exists(f) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds < 15) r["nav"] = Js.DeserializeObject(File.ReadAllText(f)); } catch (Exception) { }
        try { string f = MsfsState("nav-route.json"); if (File.Exists(f)) { var nr = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); r["route_source"] = DS(nr, "source"); var pts = nr["points"] as System.Collections.IList; r["route_points"] = pts == null ? 0 : pts.Count; } } catch (Exception) { }
        try { string f = Path.Combine(FanRoot, "state", "vnav.json"); if (File.Exists(f) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds < 15) r["vnav_state"] = Js.DeserializeObject(File.ReadAllText(f)); } catch (Exception) { }
        try { string f = MsfsState("lvars.txt"); if (File.Exists(f)) { r["lvars_count"] = File.ReadAllLines(f).Length; r["lvars_at"] = File.GetLastWriteTimeUtc(f).ToString("o"); } } catch (Exception) { }
        r["plan_path"] = planFile == null ? null : (planFile.ContainsKey("path") ? planFile["path"] : null);
        return r;
    }
    static string Sc(string[] l) { bool ok = SimCmd(l); return Js.Serialize(new Dictionary<string, object> { { "ok", ok }, { "error", ok ? null : "flight link not connected" } }); }
    static string MsfsRoute(string query) {
        string op = Q(query, "op"); Func<string, string> err = e => Js.Serialize(new Dictionary<string, object> { { "ok", false }, { "error", e } });
        Func<double, string> F = x => x.ToString("0.######", CultureInfo.InvariantCulture);
        if (op == "lvars") { if (MsfsSet("route.lvars", "off") != "on") return err("option B is switched off"); return Sc(new[] { "lvarlist" }); }
        if (op == "planload") { if (MsfsSet("route.planload", "off") != "on") return err("option A is switched off");
            string f = Q(query, "file"); if (f == "") f = planFile != null && planFile.ContainsKey("path") ? planFile["path"] as string : "";
            if (string.IsNullOrEmpty(f) || !f.EndsWith(".pln", StringComparison.OrdinalIgnoreCase) || !File.Exists(f)) return err("no plan file (download the SimBrief plan first)");
            return Sc(new[] { "planload " + f.Substring(0, f.Length - 4) }); }
        if (op == "vnav_arm" || op == "vnav_now" || op == "vnav_off") { if (MsfsSet("route.vnav", "off") != "on") return err("auto descent is switched off"); return Sc(new[] { "vnav " + op.Substring(5) }); }
        // FMS/AFCS workbench selectors (operator 01:00 PT "build out all the MSFS menus and panels"; Codex R3 AFCS console).
        // Same Concorde writes the auto-descent uses; OFF by default behind its own toggle until tested in the sim.
        if (op == "apset") { if (MsfsSet("route.apset", "off") != "on") return err("AFCS selectors are switched off");
            string k = Q(query, "k"); double sv; if (!double.TryParse(Q(query, "v"), NumberStyles.Float, CultureInfo.InvariantCulture, out sv)) return err("v");
            var svars = SimVars(); if (DS(svars, "wasm") != "True") return err("needs the MobiFlight WASM module (sim not connected or module not answering)");
            switch (k) {
                case "hdg": if (sv < 0 || sv > 360) return err("heading 0-360"); { int h = ((int)Math.Round(sv) % 360 + 360) % 360; return Sc(new[] { "code " + h + " (>L:HDG_AP_VALUE) " + h + " (>K:HEADING_BUG_SET)" }); }
                case "alt": if (sv < 0 || sv > 60000) return err("altitude 0-60000 ft"); { int a = (int)(Math.Round(sv / 100) * 100); return Sc(new[] { "code " + a + " (>L:ALT_AP_VALUE, feet) " + a + " (>K:AP_ALT_VAR_SET_ENGLISH)" }); }
                case "ias": if (sv < 100 || sv > 530) return err("IAS 100-530 kt"); { int a = (int)Math.Round(sv); return Sc(new[] { "code " + a + " (>L:IAS_AP_VALUE) " + a + " (>K:AP_SPD_VAR_SET)" }); }
                case "vs": if (sv < -6000 || sv > 6000) return err("V/S -6000..6000 fpm"); { int a = (int)(Math.Round(sv / 100) * 100); return Sc(new[] { "code " + a + " (>K:AP_VS_VAR_SET_ENGLISH)" }); }
                case "mach": if (sv < 0.3 || sv > 2.05) return err("Mach 0.30-2.05"); { int a = (int)Math.Round(sv * 100); return Sc(new[] { "code " + a + " (>K:AP_MACH_VAR_SET)" }); }
            }
            return err("k must be hdg, alt, ias, vs or mach"); }
        if (op == "fromofp") { simbriefAt = DateTime.MinValue; PlanFile(true); return Js.Serialize(new Dictionary<string, object> { { "ok", true } }); }
        if (MsfsSet("route.lnav", "off") != "on") return err("option C is switched off");
        int i; double v, lat, lon; string name = Q(query, "name");
        switch (op) {
            case "engage": return Sc(new[] { "lnav engage" });
            case "disengage": return Sc(new[] { "lnav off" });
            case "reload": return Sc(new[] { "lnav reload" });
            case "resume": return Sc(new[] { "lnav resume" });
            case "direct": if (!int.TryParse(Q(query, "i"), out i)) return err("i"); return Sc(new[] { "lnav direct " + i });
            case "delete": if (!int.TryParse(Q(query, "i"), out i)) return err("i"); return Sc(new[] { "lnav delete " + i });
            case "hdg": if (!double.TryParse(Q(query, "v"), NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v < 0 || v > 360) return err("v"); return Sc(new[] { "lnav hdg " + F(v) });
            case "insert": if (!int.TryParse(Q(query, "i"), out i) || !double.TryParse(Q(query, "lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out lat) || !double.TryParse(Q(query, "lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180) return err("i/lat/lon");
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9]{1,11}$")) name = "USR"; return Sc(new[] { "lnav insert " + i + " " + F(lat) + " " + F(lon) + " " + name });
        }
        return err("unknown op");
    }

    // ================= Concorde auto fuel / CG manager (operator 2026-12-11 01:28 PT) =================
    // DC Designs Concorde model facts (from its own behaviour XML + our control map, 2026-12-11):
    //   sim tank index -> real tank: 9->1 10->2 1..8 -> 3..10 (tanks 1-8), 11->5A 12->7A 13->11. Collectors 1-4 feed engines 1-4.
    //   Left wing 5, 6, 5A; right wing 7, 8, 7A (tank 5 feeds collectors 1+2, tank 7 feeds 3+4; then 6/8).
    //   Feed pumps: 5L 13, 5R 14, 6L 15, 6R 16, 7L 17, 7R 18, 8L 19, 8R 20, 5A 21+22, 7A 23+24 (FUELSYSTEM_PUMP_ON/OFF n).
    //   Valves: engine keys 1-4, 6|8 interconnect 11, 5|7 interconnect 12, 5A xfer 13, 7A xfer 14 (FUELSYSTEM_VALVE_OPEN/CLOSE n).
    //   Trim panel is L:var driven: pumps 9 L/R = L:Pump_Switch_Tank9/9B, 10 L/R = Tank10/10B, 11 L/R = L:DE_AIR_SWITCH/B,
    //   inlets L:Inlet_Valve_9L/9R/11L/11R/5/7, auto trim transfer L:Fuel_Transfer_Switch. Position values are NOT verified:
    //   config\msfs\concorde-fuel.json holds them, and the manager learns them from fuel flow (no flow -> try the other value).
    // Real-aircraft practice (PPRuNe Concorde crews, Heritage Concorde): take-off CG <= 53.5-54 %, aft through Mach 1 to
    //   ~58.5-59 % at Mach 2 (aft limit 59 %, gong 59.2), forward again in deceleration (57.5 % fwd limit at M2.0);
    //   ground > 57 % risks a tail-sit; tank 11 fills to ~10 t, overspill to 5/7; lateral trim by pumping ONE side of 9 or 10.
    // Modes (msfs.fuel.mode): off | advise (default: shows what it would do) | auto (sets the switches itself).
    static readonly object fuelLock = new object();
    static Dictionary<string, object> fuelState = new Dictionary<string, object> { { "state", "idle" } };
    static DateTime fuelActAt = DateTime.MinValue; static string fuelPhase = "idle"; static Dictionary<string, double> fuelSnap = null; static DateTime fuelSnapAt = DateTime.MinValue;
    static bool fuelLatOpen = false; static int fuelNoFlow = 0; static Dictionary<string, object> fuelLearn = null;
    static Dictionary<string, object> FuelCfg() { try { return Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(FanRoot, "config", "msfs", "concorde-fuel.json"))); } catch (Exception) { return new Dictionary<string, object>(); } }
    static object FuelStatus() { lock (fuelLock) return fuelState; }
    static double TargetCg(double mach, bool ground, Dictionary<string, object> cfg) {
        var sch = cfg.ContainsKey("cg_schedule") ? cfg["cg_schedule"] as System.Collections.ArrayList : null; double[,] t;
        if (sch != null && sch.Count >= 2) { t = new double[sch.Count, 2]; for (int i = 0; i < sch.Count; i++) { var r = sch[i] as System.Collections.ArrayList; t[i, 0] = Convert.ToDouble(r[0], CultureInfo.InvariantCulture); t[i, 1] = Convert.ToDouble(r[1], CultureInfo.InvariantCulture); } }
        else t = new double[,] { { 0, 53.5 }, { 0.7, 54 }, { 0.95, 55 }, { 1.3, 56.5 }, { 1.7, 58 }, { 2.0, 58.7 } };
        double v = t[0, 1]; int n = t.GetLength(0);
        if (mach >= t[n - 1, 0]) v = t[n - 1, 1]; else for (int i = 1; i < n; i++) if (mach < t[i, 0]) { double f = (mach - t[i - 1, 0]) / (t[i, 0] - t[i - 1, 0]); v = t[i - 1, 1] + f * (t[i, 1] - t[i - 1, 1]); break; }
        if (ground) v = Math.Min(v, RD(cfg, "ground_cg_max", 54));
        return Math.Min(v, RD(cfg, "cg_aft_limit", 59));
    }
    static System.Threading.Timer fuelTimer = new System.Threading.Timer(delegate { try { FuelTick(); } catch (Exception e) { lock (fuelLock) fuelState = new Dictionary<string, object> { { "state", "error" }, { "note", e.Message } }; } }, null, 5000, 2000);
    // ---- Concorde fuel ORDER (operator 2026-12-11 21:17 PT: "we already built our own fuel system for the concorde, that should be the
    // authoritative engine for all our mods"). SimBrief plans the airframe as an A306, so its fuel is ignored; the order is computed here from
    // the route distance and Concorde-scale burn, then the ground services and every other tool read state\msfs\fuel.json order.block_kg.
    // planner config (config\msfs\concorde-fuel.json "planner"): taxi_kg 1500, trip_base_kg 8000 + trip_kg_per_nm 23.5 (LHR-JFK 3,000 nm ~ 78 t burn,
    // the real-aircraft figure), contingency_pct 5, alternate_kg 6000 (+ 22 kg/nm if the plan has an alternate distance), final_reserve_kg 6500,
    // capped at max_fuel_kg 95680 (tanks 1-11).
    static Dictionary<string, object> FuelOrder(Dictionary<string, object> cfg) {
        var pl = Plan() as Dictionary<string, object>; if (pl == null) return null; double nm; if (!double.TryParse(DS(pl, "dist_nm"), NumberStyles.Float, CultureInfo.InvariantCulture, out nm) || nm <= 0) return null;
        var pc = cfg.ContainsKey("planner") ? cfg["planner"] as Dictionary<string, object> : new Dictionary<string, object>();
        Func<string, double, double> P = (k, d) => { double v; return pc != null && pc.ContainsKey(k) && double.TryParse(Convert.ToString(pc[k], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : d; };
        double taxi = P("taxi_kg", 1500), trip = P("trip_base_kg", 8000) + nm * P("trip_kg_per_nm", 23.5), cont = trip * P("contingency_pct", 5) / 100.0;
        double altn = P("alternate_kg", 6000); var a = pl.ContainsKey("altn") ? pl["altn"] as Dictionary<string, object> : null; double an; if (a != null && double.TryParse(DS(a, "dist_nm"), NumberStyles.Float, CultureInfo.InvariantCulture, out an) && an > 0) altn = Math.Max(altn, an * P("alternate_kg_per_nm", 22));
        double fin = P("final_reserve_kg", 6500), max = P("max_fuel_kg", 95680), block = Math.Min(max, taxi + trip + cont + altn + fin);
        return new Dictionary<string, object> { { "source", "moosenet-concorde" }, { "route_nm", Math.Round(nm) }, { "taxi_kg", Math.Round(taxi) }, { "trip_kg", Math.Round(trip) }, { "contingency_kg", Math.Round(cont) },
            { "alternate_kg", Math.Round(altn) }, { "final_reserve_kg", Math.Round(fin) }, { "block_kg", Math.Round(block) }, { "capped", block >= max }, { "simbrief_ramp_ignored", pl.ContainsKey("fuel") ? (pl["fuel"] as Dictionary<string, object>)["ramp"] : null } };
    }
    static void FuelTick() {
        string mode = MsfsSet("fuel.mode", "advise"); var cfg = FuelCfg(); MsfsWatch();
        var sv = SimVars(); var vals = sv.ContainsKey("values") ? sv["values"] as Dictionary<string, object> : null; var m = MsfsMap();
        var dm = m.ContainsKey("data") ? m["data"] as Dictionary<string, object> : null;
        Func<string, double?> D = k => { if (dm == null || !dm.ContainsKey(k)) return null; object v = Val(vals, Convert.ToString(dm[k], CultureInfo.InvariantCulture)); if (v == null) return null; double d; return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (double?)d : null; };
        var st = new Dictionary<string, object> { { "mode", mode }, { "updated", DateTime.UtcNow.ToString("o") } };
        try { var ord = FuelOrder(cfg); if (ord != null) st["order"] = ord; } catch (Exception) { }
        if (mode == "off") { st["state"] = "off"; lock (fuelLock) fuelState = st; return; }
        if (DS(sv, "connected") != "True") { st["state"] = "no sim"; lock (fuelLock) fuelState = st; return; }
        string[] names = { "1", "2", "3", "4", "5", "6", "7", "8", "5A", "7A", "9", "10", "11" };
        var tk = new Dictionary<string, double>(); foreach (string n in names) { double? v = D("fuel_t" + n); if (v != null) tk[n] = v.Value; }
        double? cg = D("cg_pct"), mach = D("mach"), gnd = D("on_ground");
        st["tanks_kg"] = tk.ToDictionary(kv => kv.Key, kv => (object)Math.Round(kv.Value));
        if (tk.Count < 13 || cg == null || mach == null) { st["state"] = "no data"; st["note"] = "tank weights / CG / Mach not read yet (" + tk.Count + "/13 tanks)"; lock (fuelLock) fuelState = st; return; }
        bool ground = gnd != null && gnd.Value > 0.5; double tgt = TargetCg(mach.Value, ground, cfg), err = cg.Value - tgt, band = RD(cfg, "cg_band", 0.3);
        double left = tk["1"] + tk["2"] + tk["5"] + tk["6"] + tk["5A"], right = tk["3"] + tk["4"] + tk["7"] + tk["8"] + tk["7A"], imb = left - right;
        st["cg"] = Math.Round(cg.Value, 2); st["cg_target"] = Math.Round(tgt, 2); st["cg_error"] = Math.Round(err, 2); st["lateral_kg"] = Math.Round(imb);
        // ---- decide ----
        var acts = new List<string[]>();   // {label, command}
        Func<string, string, string> pos = (sw, p) => { var pm = cfg.ContainsKey("positions") ? cfg["positions"] as Dictionary<string, object> : null; var learned = fuelLearn != null && fuelLearn.ContainsKey(sw) ? fuelLearn[sw] as Dictionary<string, object> : null;
            if (learned != null && learned.ContainsKey(p)) return Convert.ToString(learned[p], CultureInfo.InvariantCulture); var sp = pm != null && pm.ContainsKey(sw) ? pm[sw] as Dictionary<string, object> : null; return sp != null && sp.ContainsKey(p) ? Convert.ToString(sp[p], CultureInfo.InvariantCulture) : (p == "on" ? "1" : p == "off" ? "0" : "2"); };
        Action<string, string, string> L = (label, lv, p) => acts.Add(new[] { label, "lvar " + lv + " " + pos(lv.StartsWith("Inlet") ? "inlet" : lv.StartsWith("Fuel_Transfer") ? "transfer" : "pump", p) });
        double t11max = RD(cfg, "tank11_limit_kg", 10000), lowFeed = RD(cfg, "collector_low_kg", 1500);
        string phase;
        if (err < -band && (tk["9"] + tk["10"]) > 200) {
            phase = "aft";   // CG too far forward: 9/10 -> 11 (or 5/7 once 11 is at its limit), ONE side of 9 or 10 at a time for lateral trim
            bool to11 = tk["11"] < t11max; string src = tk["9"] >= tk["10"] ? "9" : "10"; bool useLeft = imb > 0;   // draw from the side that is heavier overall
            string pumpL = src == "9" ? "Pump_Switch_Tank9" : "Pump_Switch_Tank10", pumpR = pumpL + "B";
            L("transfer AFT", "Fuel_Transfer_Switch", "aft"); L("tank 11 pumps off (L)", "DE_AIR_SWITCH", "off"); L("tank 11 pumps off (R)", "DE_AIR_SWITCHB", "off");
            L("tank " + src + " " + (useLeft ? "left" : "right") + " pump on", useLeft ? pumpL : pumpR, "on"); L("tank " + src + " " + (useLeft ? "right" : "left") + " pump off", useLeft ? pumpR : pumpL, "off");
            string other = src == "9" ? "Pump_Switch_Tank10" : "Pump_Switch_Tank9"; L("tank " + (src == "9" ? "10" : "9") + " pumps off", other, "off"); L("", other + "B", "off");
            if (to11) { L("tank 11 inlet L open", "Inlet_Valve_11L", "on"); L("tank 11 inlet R open", "Inlet_Valve_11R", "on"); L("tank 5 inlet closed", "Inlet_Valve_5", "auto"); L("tank 7 inlet closed", "Inlet_Valve_7", "auto"); }
            else { L("tank 11 full: inlets closed", "Inlet_Valve_11L", "off"); L("", "Inlet_Valve_11R", "off"); L("overspill to tank 5", "Inlet_Valve_5", "on"); L("overspill to tank 7", "Inlet_Valve_7", "on"); }
            st["source"] = src; st["dest"] = to11 ? "11" : "5/7";
        } else if (err > band && tk["11"] > 200) {
            phase = "fwd";   // CG too far aft: 11 -> 9 (and 5/7)
            L("transfer FWD", "Fuel_Transfer_Switch", "fwd"); L("tank 9 L pump off", "Pump_Switch_Tank9", "off"); L("tank 9 R pump off", "Pump_Switch_Tank9B", "off"); L("tank 10 L pump off", "Pump_Switch_Tank10", "off"); L("tank 10 R pump off", "Pump_Switch_Tank10B", "off");
            L("tank 9 inlet L open", "Inlet_Valve_9L", "on"); L("tank 9 inlet R open", "Inlet_Valve_9R", "on"); L("tank 11 inlet L closed", "Inlet_Valve_11L", "off"); L("tank 11 inlet R closed", "Inlet_Valve_11R", "off");
            L("tank 11 pump L on", "DE_AIR_SWITCH", "on"); L("tank 11 pump R on", "DE_AIR_SWITCHB", "on");
            st["source"] = "11"; st["dest"] = "9";
        } else {
            phase = "hold";
            if (fuelPhase != "hold") { L("transfer OFF", "Fuel_Transfer_Switch", "off"); foreach (string lv in new[] { "Pump_Switch_Tank9", "Pump_Switch_Tank9B", "Pump_Switch_Tank10", "Pump_Switch_Tank10B", "DE_AIR_SWITCH", "DE_AIR_SWITCHB" }) L(lv + " auto", lv, "auto"); foreach (string lv in new[] { "Inlet_Valve_9L", "Inlet_Valve_9R", "Inlet_Valve_11L", "Inlet_Valve_11R", "Inlet_Valve_5", "Inlet_Valve_7" }) L(lv + " auto", lv, "auto"); }
        }
        // 5A / 7A empty into 5 / 7 once 5 / 7 have room (A: events, verified indices)
        double cap5 = D("fuel_cap5") ?? RD(cfg, "tank5_cap_kg", 0), cap7 = D("fuel_cap7") ?? RD(cfg, "tank7_cap_kg", 0);
        if (cap5 > 0 && tk["5A"] > 50 && tk["5"] < cap5 - tk["5A"]) { acts.Add(new[] { "5A -> 5 xfer valve open", "event FUELSYSTEM_VALVE_OPEN 13" }); acts.Add(new[] { "5A pumps on", "event FUELSYSTEM_PUMP_ON 21" }); acts.Add(new[] { "", "event FUELSYSTEM_PUMP_ON 22" }); }
        if (cap7 > 0 && tk["7A"] > 50 && tk["7"] < cap7 - tk["7A"]) { acts.Add(new[] { "7A -> 7 xfer valve open", "event FUELSYSTEM_VALVE_OPEN 14" }); acts.Add(new[] { "7A pumps on", "event FUELSYSTEM_PUMP_ON 23" }); acts.Add(new[] { "", "event FUELSYSTEM_PUMP_ON 24" }); }
        // lateral balance by the gravity interconnects (5|7 = valve 12, 6|8 = valve 11)
        double latOpen = RD(cfg, "lateral_open_kg", 1500), latClose = RD(cfg, "lateral_close_kg", 300);
        if (Math.Abs(imb) > latOpen) { acts.Add(new[] { "lateral " + Math.Round(imb) + " kg: 5|7 interconnect open", "event FUELSYSTEM_VALVE_OPEN 12" }); acts.Add(new[] { "6|8 interconnect open", "event FUELSYSTEM_VALVE_OPEN 11" }); }
        else if (Math.Abs(imb) < latClose && fuelLatOpen) { acts.Add(new[] { "lateral balanced: interconnects closed", "event FUELSYSTEM_VALVE_CLOSE 12" }); acts.Add(new[] { "", "event FUELSYSTEM_VALVE_CLOSE 11" }); }
        // collectors low -> advise (feeds are the aircraft's own; we never cut engine feed)
        var warn = new List<string>(); foreach (string c in new[] { "1", "2", "3", "4" }) if (tk[c] < lowFeed && !ground) warn.Add("collector " + c + " low: " + Math.Round(tk[c]) + " kg");
        if (ground && cg.Value > RD(cfg, "ground_cg_tailsit", 57)) warn.Add("CG " + cg.Value.ToString("0.0") + " % on the ground: tail-sit risk above 57 %");
        if (cg.Value > 59.2) warn.Add("CG beyond 59.2 % (aft warning)");
        st["phase"] = phase; st["actions"] = acts.Where(a => a[0] != "").Select(a => (object)a[0]).ToArray(); st["warnings"] = warn.ToArray();
        // ---- flow check (did the last transfer actually move fuel?) ----
        if (fuelSnap != null && (DateTime.Now - fuelSnapAt).TotalSeconds > 45 && (fuelPhase == "aft" || fuelPhase == "fwd")) {
            string src = fuelPhase == "aft" ? (fuelSnap["9"] >= fuelSnap["10"] ? "9" : "10") : "11"; double moved = fuelSnap[src] - tk[src];
            if (moved < 40) { fuelNoFlow++; st["flow"] = "no flow from tank " + src + " in 45 s (" + fuelNoFlow + ")";
                if (fuelNoFlow == 1) { fuelLearn = new Dictionary<string, object>(); foreach (string sw in new[] { "pump", "inlet", "transfer" }) fuelLearn[sw] = new Dictionary<string, object> { { "on", pos(sw, "off") }, { "off", pos(sw, "on") }, { "auto", pos(sw, "auto") }, { "aft", pos(sw, "fwd") }, { "fwd", pos(sw, "aft") } }; st["flow"] += ": trying the other switch values"; }
                else if (fuelNoFlow >= 2 && mode == "auto") { MsfsSetWrite("fuel.mode", "advise"); st["flow"] += ": AUTO stood down to ADVISE"; } }
            else { fuelNoFlow = 0; st["flow"] = "moving " + Math.Round(moved / (DateTime.Now - fuelSnapAt).TotalMinutes) + " kg/min from tank " + src; try { File.WriteAllText(StatePath("msfs\\fuel-learned.json"), Js.Serialize(fuelLearn ?? new Dictionary<string, object>())); } catch (Exception) { } }
            fuelSnap = null; }
        // ---- act (auto only; at most every 15 s, and again on a phase change) ----
        if (mode == "auto" && acts.Count > 0 && (phase != fuelPhase || (DateTime.Now - fuelActAt).TotalSeconds > 60)) {
            bool ok = SimCmd(acts.Select(a => a[1]).ToList()); fuelActAt = DateTime.Now; st["sent"] = ok;
            if (phase == "aft" || phase == "fwd") { fuelSnap = new Dictionary<string, double>(tk); fuelSnapAt = DateTime.Now; }
        }
        if (mode == "auto") { if (Math.Abs(imb) > latOpen) fuelLatOpen = true; else if (Math.Abs(imb) < latClose) fuelLatOpen = false; fuelPhase = phase; }
        st["state"] = mode == "auto" ? "auto · " + phase : "advise · " + phase;
        lock (fuelLock) fuelState = st;
        try { File.WriteAllText(StatePath("msfs\\fuel.json"), Js.Serialize(st)); } catch (Exception) { }
    }
    static void MsfsSetWrite(string k, string v) { try { MsfsSetting(k, v); } catch (Exception) { } }
    // ================= Concorde descent / energy computer v1 (operator 2026-12-11 00:38 PT) =================
    // The Concorde coasts down from Mach 2 like a glider, so the question is energy, not just height: specific energy
    // E = altitude + TAS^2/2g (feet). From cruise we must lose E_now - E_gate by each gate:
    //   gate A = STAR entry (first route fix that belongs to a STAR in the sim's procedure cache; its altitude constraint), else
    //            rules default 10 000 ft / 250 kt at star_gate_nm from the destination;
    //   gate B = ILS entry (the planned runway's approach IF/FAF altitude from the cache), else field elevation + 3 000 ft / 190 kt at ils_gate_nm.
    // Energy loss per air nautical mile at idle (seed, rules desc_loss_super_ft_nm / desc_loss_sub_ft_nm) is converted to ground
    // distance with the current GS/TAS ratio (wind). Output: distance and time to start the descent/deceleration, HIGH/LOW versus the
    // profile, the idle vertical speed now, and fuel / landing weight at the destination against MLW and reserve.
    // Every flight is now recorded (FlightLink recorder, fan\data\msfs\flights); the seed losses get replaced by measured ones
    // (desc-calib.json) once descents are logged. Advice only: nothing is sent to the aircraft.
    static Dictionary<string, object> lastDescent; static DateTime descentAt = DateTime.MinValue;
    // the auto-descent loop in the flight link reads this file, so keep it fresh whether or not a panel is open
    static System.Threading.Timer descTimer = new System.Threading.Timer(delegate { try { if (File.Exists(StatePath("flight-extra.json")) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(StatePath("flight-extra.json"))).TotalSeconds < 10) { var d = DescentSafe(); File.WriteAllText(MsfsState("descent.json"), Js.Serialize(d)); } } catch (Exception) { } }, null, 10000, 2000);
    static object DescentSafe() { try { if ((DateTime.Now - descentAt).TotalSeconds >= 2) { descentAt = DateTime.Now; lastDescent = Descent(); } } catch (Exception e) { lastDescent = new Dictionary<string, object> { { "state", "error" }, { "detail", e.Message } }; } return lastDescent; }
    static double Energy(double alt, double tasKt) { double v = tasKt * 1.68781; return alt + v * v / (2 * 32.174); }
    static double GcNm(double a, double b, double c, double d) { return NmD(a, b, c, d); }
    static Dictionary<string, object> Descent() {
        var R = Rules(); var p = Plan(); if (p == null) return new Dictionary<string, object> { { "state", "no plan" } };
        Dictionary<string, object> x = null; try { string f = StatePath("flight-extra.json"); if (File.Exists(f) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds < 10) x = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); } catch (Exception) { }
        if (x == null) return new Dictionary<string, object> { { "state", "no sim" } };
        double lat = DD(x, "lat"), lon = DD(x, "lon"), alt = DD(x, "alt"), tas = DD(x, "tas"), gs = DD(x, "gs"), mach = DD(x, "mach"), wt = DD(x, "wt_kg"), fuel = DD(x, "fuel_kg"), ff = DD(x, "ff_kgh"), vs = DD(x, "vs");
        string ph = DS(x, "ph"); if (DS(x, "gnd") == "1") return new Dictionary<string, object> { { "state", "on ground" } };
        // remaining route: best of (distance to fix i + legs i..dest) over fixes ahead
        var fx = (Dig(p, "fixes") as System.Collections.IList ?? new System.Collections.ArrayList()).Cast<object>().Where(q => DS(q, "type") != "apt").Select(q => new { id = DS(q, "ident"), la = DD(q, "lat"), lo = DD(q, "lon") }).ToList();
        double dla = DD(p, "dest", "lat"), dlo = DD(p, "dest", "lon"), elev = DD(p, "dest", "elev_ft"); string dest = DS(p, "dest", "icao"), rwy = DS(p, "dest", "runway");
        var tail = new double[fx.Count + 1]; tail[fx.Count] = 0; for (int i = fx.Count - 1; i >= 0; i--) tail[i] = tail[i + 1] + GcNm(fx[i].la, fx[i].lo, i + 1 < fx.Count ? fx[i + 1].la : dla, i + 1 < fx.Count ? fx[i + 1].lo : dlo);
        double dtg = fx.Count == 0 ? GcNm(lat, lon, dla, dlo) : 1e9; int next = fx.Count;
        for (int i = 0; i < fx.Count; i++) { double c = GcNm(lat, lon, fx[i].la, fx[i].lo) + tail[i]; if (c < dtg) { dtg = c; next = i; } } if (dtg > 1e8) dtg = GcNm(lat, lon, dla, dlo);   // passed fixes add the way back, so the minimum is the next fix
        // gates from the sim's procedure cache when we have it
        Dictionary<string, object> proc = null; try { string f = Path.Combine(FanRoot, "data", "nav", "proc", dest + ".json"); if (File.Exists(f)) proc = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); } catch (Exception) { }
        double gAalt = RD(R, "star_gate_alt_ft", 10000), gAspd = RD(R, "star_gate_kias", 250), gAd = RD(R, "star_gate_nm", 40); string gAname = "STAR entry (default)";
        double gBalt = elev + RD(R, "ils_gate_aal_ft", 3000), gBspd = RD(R, "ils_gate_kias", 190), gBd = RD(R, "ils_gate_nm", 12); string gBname = "ILS entry (default)";
        if (proc != null) {
            var stars = Dig(proc, "stars") as System.Collections.IList;
            if (stars != null) for (int i = Math.Max(0, next); i < fx.Count && gAname.EndsWith("(default)"); i++) foreach (object st in stars) {
                var legs = new List<object>(); foreach (string k in new[] { "legs" }) { var l = Dig(st, k) as System.Collections.IList; if (l != null) legs.AddRange(l.Cast<object>()); }
                foreach (object tr in (Dig(st, "transitions") as System.Collections.IList ?? new System.Collections.ArrayList())) { var l = Dig(tr, "legs") as System.Collections.IList; if (l != null) legs.AddRange(l.Cast<object>()); }
                var hit = legs.FirstOrDefault(g => DS(g, "fix") == fx[i].id); if (hit == null) continue;
                gAname = DS(st, "name") + " entry " + fx[i].id; gAd = tail[i]; double a1 = DD(hit, "a1"); if (a1 > 0) gAalt = a1; break; }
            var apps = Dig(proc, "approaches") as System.Collections.IList;
            if (apps != null && rwy != "") { object best = null; foreach (object ap in apps) if (DS(ap, "rwy") == rwy && (best == null || DS(ap, "type") == "ILS")) best = ap;
                if (best != null) { var fin = (Dig(best, "final") as System.Collections.IList ?? new System.Collections.ArrayList()).Cast<object>().ToList(); var first = fin.FirstOrDefault(g => DD(g, "a1") > 0);
                    if (first != null) { gBalt = DD(first, "a1"); gBname = DS(best, "name") + " at " + DS(first, "fix"); if (DD(first, "lat") != 0) gBd = GcNm(DD(first, "lat"), DD(first, "lon"), dla, dlo) + 1; } } }
        }
        double tasA = gAspd * (1 + gAalt / 1000 * 0.02), tasB = gBspd * (1 + gBalt / 1000 * 0.02);   // TAS ~ IAS + 2 %/1000 ft
        double eNow = Energy(alt, tas), eA = Energy(gAalt, tasA), eB = Energy(gBalt, tasB);
        double eM1 = Energy(RD(R, "subsonic_alt_ft", 35000), 575), lSup = RD(R, "desc_loss_super_ft_nm", 800), lSub = RD(R, "desc_loss_sub_ft_nm", 420);
        Func<double, double, double> airNm = (e0, e1) => { if (e0 <= e1) return 0; double sup = Math.Max(0, e0 - Math.Max(e1, eM1)), sub = Math.Max(0, Math.Min(e0, eM1) - e1); return sup / lSup + sub / lSub; };
        double wf = tas > 100 && gs > 50 ? Math.Max(0.6, Math.Min(1.4, gs / tas)) : 1.0;
        double needA = airNm(eNow, eA) * wf, needAB = airNm(Math.Max(eA, Math.Min(eNow, eA)), eB) * wf;   // gate A -> gate B at subsonic losses
        double startA = dtg - gAd - needA;   // distance from here to the top of descent for gate A
        double startB = dtg - gBd - airNm(eNow, eB) * wf;
        double start = Math.Min(startA, startB); string limiting = startA <= startB ? gAname : gBname;
        // profile deviation: energy we should have at this distance vs energy we have
        double eTarget = eA + Math.Max(0, (dtg - gAd)) / wf * (mach > 1 ? lSup : lSub); double dev = eNow - eTarget;
        double gsMin = Math.Max(60, gs) / 60.0, vsIdle = -(mach > 1 ? lSup : lSub) * gsMin * (alt / Math.Max(1, eNow));
        // fuel and landing weight
        double minToTod = start > 0 ? start / Math.Max(60, gs) * 60 : 0, burnCruise = ff * minToTod / 60, burnDesc = RD(R, "fuel_descent_t", 4) * 1000, burnApp = RD(R, "fuel_approach_kg", 1500);
        double fuelLand = fuel - burnCruise - burnDesc - burnApp, wtLand = wt - (fuel - fuelLand), mlw = RD(R, "mlw_kg", 111130), reserve = RD(R, "reserve_t", 12) * 1000;
        string state = start > 5 ? "cruise" : start > -5 ? "descend now" : dev > 2500 ? "high" : dev < -2500 ? "low" : "on profile";
        var notes = new List<string>();
        if (wtLand > mlw) notes.Add("landing weight " + Math.Round(wtLand / 1000.0, 1) + " t over MLW " + Math.Round(mlw / 1000.0, 1) + " t");
        if (fuelLand < reserve) notes.Add("arrival fuel " + Math.Round(fuelLand / 1000.0, 1) + " t below reserve " + Math.Round(reserve / 1000.0, 1) + " t");
        double subBy = RD(R, "subsonic_by_nm", 100); if (mach > 1 && dtg - subBy < 60) notes.Add("decelerate below Mach 1 within " + Math.Round(Math.Max(0, dtg - subBy)) + " nm (subsonic by " + subBy + " nm out)");
        return new Dictionary<string, object> { { "state", state }, { "dest", dest }, { "dtg_nm", Math.Round(dtg) }, { "tod_in_nm", Math.Round(start) }, { "tod_in_min", Math.Round(start / Math.Max(60, gs) * 60, 1) },
            { "tod_dtg_nm", Math.Round(dtg - start) }, { "limiting_gate", limiting }, { "dev_ft", Math.Round(dev) }, { "idle_vs_fpm", Math.Round(vsIdle) }, { "vs_fpm", Math.Round(vs) },
            { "energy_ft", Math.Round(eNow) }, { "gate_a", new Dictionary<string, object> { { "name", gAname }, { "alt_ft", Math.Round(gAalt) }, { "kias", gAspd }, { "dtg_nm", Math.Round(gAd) } } },
            { "gate_b", new Dictionary<string, object> { { "name", gBname }, { "alt_ft", Math.Round(gBalt) }, { "kias", gBspd }, { "dtg_nm", Math.Round(gBd, 1) } } },
            { "wind_factor", Math.Round(wf, 2) }, { "fuel_land_kg", Math.Round(fuelLand) }, { "wt_land_kg", Math.Round(wtLand) }, { "mlw_kg", mlw }, { "notes", notes },
            { "model", File.Exists(MsfsState("desc-calib.json")) ? "calibrated" : "seed (uncalibrated: losses " + lSup + "/" + lSub + " ft per nm)" }, { "procs", proc != null } };
    }
    // ---- crash guard: MSFS vanished without a normal exit -> note it; relaunch only when the operator turned the guard on ----
    static bool msfsWasUp; static string crashNote = null; static DateTime crashCheck = DateTime.MinValue;
    static void CrashGuard(bool up) {
        if (up) { msfsWasUp = true; return; }
        if (!msfsWasUp || (DateTime.Now - crashCheck).TotalSeconds < 5) return; crashCheck = DateTime.Now; msfsWasUp = false;
        bool crashed = false;
        try { using (var log = new EventLog("Application")) { var since = DateTime.Now.AddMinutes(-2);
                for (int i = log.Entries.Count - 1, n = 0; i >= 0 && n < 200; i--, n++) { var e = log.Entries[i]; if (e.TimeGenerated < since) break;
                    if ((e.InstanceId == 1000 || e.InstanceId == 1002 || e.Source == "Windows Error Reporting") && (e.Message ?? "").IndexOf("FlightSimulator.exe", StringComparison.OrdinalIgnoreCase) >= 0) { crashed = true; break; } } } } catch (Exception) { }
        if (!crashed) return;
        crashNote = DateTime.UtcNow.ToString("o"); DirLog("msfs crash detected");
        if (MsfsSet("crashguard", "0") == "1") { DirLog("msfs crash guard: relaunching"); MsfsLaunch("msfs"); }
    }

    // airport procedures (SID/STAR/approaches) for the plotter: cached from the sim's own navdata by FlightLink ("facility ICAO")
    static Dictionary<string, DateTime> procAsked = new Dictionary<string, DateTime>();
    static string MsfsProc(string icao, bool refresh) {
        if (!System.Text.RegularExpressions.Regex.IsMatch(icao, "^[A-Z0-9]{3,5}$")) return "{\"ok\":false,\"error\":\"bad icao\"}";
        string f = Path.Combine(FanRoot, "data", "nav", "proc", icao + ".json");
        if (File.Exists(f) && !refresh) { try { return File.ReadAllText(f); } catch (Exception) { } }
        var sv = SimVars(); bool sim = DS(sv, "connected") == "True";
        if (!sim) return Js.Serialize(new Dictionary<string, object> { { "icao", icao }, { "pending", false }, { "error", "no cached procedures and the sim is not running - they are fetched from the sim the first time it is up" } });
        DateTime t; if (!procAsked.TryGetValue(icao, out t) || (DateTime.Now - t).TotalSeconds > 20) { procAsked[icao] = DateTime.Now; SimCmd(new[] { "facility " + icao }); }
        return Js.Serialize(new Dictionary<string, object> { { "icao", icao }, { "pending", true } });
    }
    // ---- routes (called from ConstServe) ----
    static string MsfsServe(string method, string path, string query, string body) {
        if (path == "/constellation/msfs.json") return MsfsJson();
        if (path == "/constellation/msfs/controls.json") { MsfsMap(); try { return File.ReadAllText(MsfsCfgPath); } catch (Exception) { return "{\"controls\":[],\"error\":\"no control map\"}"; } }
        if (path == "/constellation/msfs/proc") return MsfsProc(Q(query, "icao").ToUpperInvariant(), Q(query, "refresh") == "1");
        if (method != "POST") return null;
        if (path == "/constellation/msfs/act") return MsfsAct(Q(query, "id"), Q(query, "op"));
        if (path == "/constellation/msfs/gsx") return MsfsGsx(Q(query, "op"), Q(query, "n"));
        if (path == "/constellation/msfs/checklist") return ChecklistSave(body);
        if (path == "/constellation/msfs/setting") return MsfsSetting(Q(query, "k"), Q(query, "v"));
        if (path == "/constellation/msfs/launch") return MsfsLaunch(Q(query, "app"));
        if (path == "/constellation/msfs/dispatch") return MsfsDispatch(body);
        if (path == "/constellation/msfs/reroute") { if (concorde == null || DS(concorde, "corrected_route") == "") return "{\"ok\":false,\"error\":\"no corrected route (no OFP analysed yet)\"}";
            var b = new Dictionary<string, object> { { "orig", DS(concorde, "orig") }, { "dest", DS(concorde, "dest") }, { "route", DS(concorde, "corrected_route") } };
            if (DS(concorde, "fuelfactor") != "") b["fuelfactor"] = DS(concorde, "fuelfactor");
            return MsfsDispatch(Js.Serialize(b)); }
        if (path == "/constellation/msfs/route") return MsfsRoute(query);
        if (path == "/constellation/msfs/plan") { PlanFile(true); return Js.Serialize(new Dictionary<string, object> { { "ok", true }, { "plan_file", planFile } }); }
        if (path == "/constellation/msfs/dock") return MsfsDockApp(Q(query, "app"), Q(query, "x"), Q(query, "y"), Q(query, "w"), Q(query, "h"));
        return null;
    }

    // ---- deck key: net.moosenet.stream {op: ctl, id: <control id>} (painted in DeckMedia, pressed here) ----
    public static void MsfsDeck(DAction a) { string id = Set(a, "id", ""); string r = MsfsAct(id, "toggle"); a.Flash = DateTime.Now; a.FlashOk = r.Contains("\"ok\":true"); }
    public static string[] MsfsDeckState(string id) {   // label, state text, on (1/0/-)
        MsfsMap(); Dictionary<string, object> c; if (!msfsById.TryGetValue(id ?? "", out c)) return new[] { id, "no map", "-" };
        var sv = SimVars(); var vals = sv["values"] as Dictionary<string, object>; bool? on = CtlOn(c, vals); object v = Val(vals, DS(c, "read")); string kind = DS(c, "kind");
        string st = DS(sv, "connected") != "True" ? "no sim" : v == null ? (DS(c, "read") == "" ? "" : "…") : kind == "gauge" ? GaugeText(c, v) : on == true ? "ON" : "off";
        return new[] { DS(c, "label"), st, on == null ? "-" : on.Value ? "1" : "0" };
    }
    static string GaugeText(Dictionary<string, object> c, object v) {
        double d = Convert.ToDouble(v, CultureInfo.InvariantCulture); var sl = c.ContainsKey("states") ? Strs(c["states"]) : null; int i = (int)Math.Round(d);
        if (sl != null && i >= 0 && i < sl.Count) return sl[i];
        return Math.Abs(d) >= 100 ? Math.Round(d).ToString(CultureInfo.InvariantCulture) : d.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
