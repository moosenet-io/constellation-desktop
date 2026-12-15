// Constellation widget v2 data: GET /constellation/pc.json (this PC's instruments) and two safe actions:
//  POST /constellation/open?k=<key>  -> opens an allowlisted link (link.<key>=url in state\constellation.ini, plus defaults)
//  POST /constellation/deck?page=<n> -> jumps the Stream Deck to a page (state\deck-page.txt)
using System; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading; using System.Globalization;
using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Net.NetworkInformation;

static partial class StreamNative {
    static readonly CultureInfo PcIC = CultureInfo.InvariantCulture;
    static string pcCache; static DateTime pcAt = DateTime.MinValue; static volatile bool pcBusy;
    static PerformanceCounter[] coreCtr; static PerformanceCounter totCtr;
    static string gpuLine = ""; static DateTime gpuAt = DateTime.MinValue;
    static long netRx0, netTx0; static DateTime netAt = DateTime.MinValue; static double netRx, netTx;

    [StructLayout(LayoutKind.Sequential)] struct MEMSTAT { public uint len, load; public ulong total, avail, tpf, apf, tv, av, aev; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);

    static Dictionary<string, string> PcKv(string f) { var d = new Dictionary<string, string>(); try { foreach (string l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { } return d; }
    static double PcD(Dictionary<string, string> d, string k) { string v; double x; return d.TryGetValue(k, out v) && double.TryParse(v, NumberStyles.Float, PcIC, out x) ? x : 0; }
    static string PcS(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : ""; }

    static string PcJson() {
        if ((DateTime.Now - pcAt).TotalMilliseconds > 900 && !pcBusy) { pcBusy = true; ThreadPool.QueueUserWorkItem(delegate {
            try {
                var st = PcKv(Path.Combine(FanRoot, "state", "status.txt")); var lt = PcKv(Path.Combine(FanRoot, "state", "light.txt"));
                var d = new Dictionary<string, object>(); d["ts"] = DateTime.UtcNow.ToString("o"); d["host"] = Environment.MachineName;
                foreach (string k in new[] { "water_est_c", "cpu_c", "gpu_c", "cpu_w", "gpu_w", "load_w", "rad_rpm", "pump_rpm", "radiator_pct", "pump_pct", "case_pct" }) d[k] = PcD(st, k);
                d["fan_mode"] = PcS(st, "mode"); d["fan_profile"] = PcS(st, "profile"); d["scene"] = PcS(lt, "scene");
                // per-thread CPU
                try {
                    if (coreCtr == null) { var cat = new PerformanceCounterCategory("Processor Information");
                        string[] inst = cat.GetInstanceNames().Where(n => !n.Contains("_Total")).OrderBy(n => { var p = n.Split(','); int a = 0, b = 0; int.TryParse(p[0], out a); if (p.Length > 1) int.TryParse(p[1], out b); return a * 1000 + b; }).ToArray();
                        coreCtr = inst.Select(n => new PerformanceCounter("Processor Information", "% Processor Utility", n)).ToArray(); totCtr = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total");
                        foreach (var c in coreCtr) c.NextValue(); totCtr.NextValue(); Thread.Sleep(300); }
                    d["cores"] = coreCtr.Select(c => Math.Round(Math.Min(100, c.NextValue()), 1)).ToArray(); d["cpu_pct"] = Math.Round(Math.Min(100, totCtr.NextValue()), 1);
                } catch (Exception) { coreCtr = null; }
                MEMSTAT m = new MEMSTAT(); m.len = (uint)Marshal.SizeOf(typeof(MEMSTAT));
                if (GlobalMemoryStatusEx(ref m)) { d["ram_total_gb"] = Math.Round(m.total / 1073741824.0, 1); d["ram_used_gb"] = Math.Round((m.total - m.avail) / 1073741824.0, 1); }
                if ((DateTime.Now - gpuAt).TotalSeconds > 4) { gpuAt = DateTime.Now;
                    try { var psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=name,memory.used,memory.total,utilization.gpu --format=csv,noheader,nounits") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                          using (Process p = Process.Start(psi)) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000); gpuLine = o.Split('\n')[0].Trim(); } } catch (Exception) { gpuLine = ""; } }
                if (gpuLine != "") { string[] g = gpuLine.Split(','); if (g.Length >= 4) { double a, b, u; d["gpu_name"] = g[0].Trim().Replace("NVIDIA GeForce ", "");
                    if (double.TryParse(g[1].Trim(), NumberStyles.Float, PcIC, out a)) d["vram_used_gb"] = Math.Round(a / 1024, 1); if (double.TryParse(g[2].Trim(), NumberStyles.Float, PcIC, out b)) d["vram_total_gb"] = Math.Round(b / 1024, 1);
                    if (double.TryParse(g[3].Trim(), NumberStyles.Float, PcIC, out u)) d["gpu_pct"] = u; } }
                d["disks"] = DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady).Select(x => (object)new Dictionary<string, object> { { "name", x.Name.Substring(0, 1) }, { "free_gb", Math.Round(x.AvailableFreeSpace / 1073741824.0) }, { "total_gb", Math.Round(x.TotalSize / 1073741824.0) } }).ToArray();
                try { long rx = 0, tx = 0; foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) { if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue; var s = ni.GetIPv4Statistics(); rx += s.BytesReceived; tx += s.BytesSent; }
                      double dt = (DateTime.Now - netAt).TotalSeconds; if (netAt != DateTime.MinValue && dt > 0.2) { netRx = Math.Max(0, (rx - netRx0) * 8 / dt / 1e6); netTx = Math.Max(0, (tx - netTx0) * 8 / dt / 1e6); }
                      netRx0 = rx; netTx0 = tx; netAt = DateTime.Now; d["net_rx_mbps"] = Math.Round(netRx, 1); d["net_tx_mbps"] = Math.Round(netTx, 1); } catch (Exception) { }
                pcCache = Js.Serialize(d); pcAt = DateTime.Now;
            } catch (Exception) { pcAt = DateTime.Now; } finally { pcBusy = false; } }); }
        return pcCache ?? "{\"loading\":true}";
    }

    static Dictionary<string, string> Links() {
        var l = new Dictionary<string, string>(); string jb = JobBase(); if (jb != "") l["terminus"] = jb;
        try { foreach (string line in File.ReadAllLines(StatePath("constellation.ini"))) { int i = line.IndexOf('='); if (i > 5 && line.StartsWith("link.")) { string k = line.Substring(5, i - 5).Trim(), v = line.Substring(i + 1).Trim(); if (v.StartsWith("http://") || v.StartsWith("https://")) l[k] = v; else if (v == "") l.Remove(k); } } } catch (Exception) { }
        return l;
    }
    static string LinksJson() { return Js.Serialize(Links().Keys.ToArray()); }   // keys only: urls stay local
    static string OpenLink(string k) {
        string u; if (!Links().TryGetValue(k ?? "", out u)) return "{\"ok\":false,\"error\":\"no link." + (System.Text.RegularExpressions.Regex.IsMatch(k ?? "", "^[a-z0-9-]{1,32}$") ? k : "?") + " in constellation.ini\"}";
        try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
        return "{\"ok\":true}";
    }
    static string DeckPage(string page) {
        if (!System.Text.RegularExpressions.Regex.IsMatch(page ?? "", "^[a-z0-9-]{1,32}$")) return "{\"ok\":false,\"error\":\"bad page\"}";
        try { File.WriteAllText(Path.Combine(FanRoot, "state", "deck-page.txt"), page); } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
        return "{\"ok\":true}";
    }

    // ---- devices widget ----
    public static Func<Dictionary<string, object>> DeckInfo;
    public static System.Collections.Concurrent.ConcurrentQueue<int> VPress = new System.Collections.Concurrent.ConcurrentQueue<int>();
    static string DeckPress(string k) { int n; if (!int.TryParse(k ?? "", out n) || n < 0 || n > 31) return "{\"ok\":false,\"error\":\"bad key\"}"; if (VPress.Count < 8) VPress.Enqueue(n); return "{\"ok\":true}"; }
    static string PadPin(string name) {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "^[A-Za-z0-9 _.+-]{1,48}$")) return "{\"ok\":false,\"error\":\"bad profile\"}";
        try { File.WriteAllText(Path.Combine(FanRoot, "state", "pad-profile.txt"), name); } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
        return "{\"ok\":true}";
    }
    static Dictionary<string, string> PadFile(string f) {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try { foreach (string raw in File.ReadAllLines(f)) { string l = raw; int h = l.IndexOf('#'); if (h >= 0) l = l.Substring(0, h); int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        return d;
    }
    static string DevicesJson() {
        var o = new Dictionary<string, object>(); o["ts"] = DateTime.UtcNow.ToString("o");
        try { if (DeckInfo != null) o["deck"] = DeckInfo(); } catch (Exception) { }
        var st = PcKv(Path.Combine(FanRoot, "state", "pad-status.txt"));
        string pin = ""; try { pin = File.ReadAllText(Path.Combine(FanRoot, "state", "pad-profile.txt")).Trim(); } catch (Exception) { }
        string active = PcS(st, "profile"); string activeShort = System.Text.RegularExpressions.Regex.Replace(active, "^[A-Za-z0-9]+-[A-Za-z0-9]+-", "");
        var profs = new List<object>(); Dictionary<string, string> cur = null, def = null;
        foreach (string f in Directory.GetFiles(Path.Combine(FanRoot, "config", "pad"), "*.txt").OrderBy(x => x)) {
            var d = PadFile(f); string name; if (!d.TryGetValue("name", out name) || name == "") name = Path.GetFileNameWithoutExtension(f);
            string games; d.TryGetValue("games", out games);
            bool isCur = string.Equals(name, activeShort, StringComparison.OrdinalIgnoreCase) || string.Equals(name, active, StringComparison.OrdinalIgnoreCase);
            if (isCur) cur = d; if (Path.GetFileNameWithoutExtension(f).Equals("default", StringComparison.OrdinalIgnoreCase)) def = d;
            profs.Add(new Dictionary<string, object> { { "name", name }, { "games", games ?? "" }, { "active", isCur } });
        }
        if (cur == null) cur = def;
        var pad = new Dictionary<string, object> { { "model", "Tartarus Pro" }, { "status", st }, { "pin", pin == "" ? "auto" : pin }, { "profiles", profs } };
        if (cur != null) { var keys = new Dictionary<string, object>(); foreach (var kv in cur) if (kv.Key != "name" && kv.Key != "games") keys[kv.Key] = kv.Value; pad["map"] = keys; }
        if (def != null) { var dk = new Dictionary<string, object>(); foreach (var kv in def) if (kv.Key != "name" && kv.Key != "games") dk[kv.Key] = kv.Value; pad["default_map"] = dk; }
        o["pad"] = pad;
        return Js.Serialize(o);
    }

    // ---- controls widget (operator 2026-12-09 23:11): lighting, Hue rooms, mixer, music, modes, shows ----
    public static System.Collections.Concurrent.ConcurrentQueue<DAction> VAct = new System.Collections.Concurrent.ConcurrentQueue<DAction>();
    static string AudioRoot { get { return Path.Combine(Path.GetDirectoryName(FanRoot), "audio"); } }
    static string Hex(System.Drawing.Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
    static string ControlsJson() {
        var o = new Dictionary<string, object>(); o["ts"] = DateTime.UtcNow.ToString("o");
        o["light"] = PcKv(Path.Combine(FanRoot, "state", "light.txt")).Where(kv => !kv.Key.Contains("key")).ToDictionary(kv => kv.Key, kv => (object)kv.Value);
        var sc = new List<object>();
        try { foreach (string l in File.ReadAllLines(Path.Combine(FanRoot, "config", "scenes.txt"))) { if (l.StartsWith("#")) continue; string[] f = l.Split('|'); if (f.Length > 3 && f[2] != "system-event") sc.Add(new Dictionary<string, object> { { "id", f[0] }, { "name", f[1] }, { "cat", f[2] }, { "pal", f[3].Split(',') } }); } } catch (Exception) { }
        o["scenes"] = sc;
        var au = new Dictionary<string, object>(); var ch = new List<object>();
        try { foreach (string l in File.ReadAllLines(Path.Combine(AudioRoot, "state", "audio-channels.txt"))) {
                if (l.StartsWith("ch=")) { string[] f = l.Substring(3).Split('|'); if (f.Length > 4) ch.Add(new Dictionary<string, object> { { "name", f[0] }, { "color", f[1] }, { "vol", f[2] }, { "mute", f[3] == "1" }, { "peak", f[4] }, { "apps", f.Length > 5 ? f[5] : "" } }); }
                else { int i = l.IndexOf('='); if (i > 0) au[l.Substring(0, i)] = l.Substring(i + 1); } } } catch (Exception) { }
        au["channels"] = ch; o["audio"] = au;
        try {
            o["hue"] = new Dictionary<string, object> {
                { "paired", HueNative.Paired }, { "routine", HueNative.Routine }, { "sync", HueNative.Sync }, { "status", HueNative.Status ?? "" },
                { "groups", HueNative.Groups.Values.Where(g => g.Type == "Room" || g.Type == "Zone").OrderBy(g => g.Name).Select(g => (object)new Dictionary<string, object> { { "id", "g-" + g.Id }, { "name", g.Name }, { "type", g.Type }, { "on", g.AnyOn }, { "all", g.AllOn }, { "bri", g.Bri }, { "n", g.Lights.Length } }).ToArray() },
                { "lights", HueNative.Lights.Values.OrderBy(l => l.Name).Select(l => (object)new Dictionary<string, object> { { "id", "l-" + l.Id }, { "name", l.Name }, { "on", l.On }, { "reach", l.Reach }, { "bri", l.Bri }, { "col", Hex(l.Col) } }).ToArray() },
                { "scenes", HueNative.Scenes.Values.OrderBy(x => x.Name).Take(40).Select(x => (object)new Dictionary<string, object> { { "id", x.Id }, { "name", x.Name }, { "group", x.Group } }).ToArray() } };
        } catch (Exception) { }
        var tray = new Dictionary<string, object>(); try { foreach (string l in File.ReadAllLines(NodeCtl("tray-state.ini"))) { int i = l.IndexOf('='); if (i > 0) tray[l.Substring(0, i)] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        o["tray"] = tray;
        var shows = new List<object>(); try { foreach (string f in Directory.GetFiles(Path.Combine(FanRoot, "config", "shows"), "*.txt").OrderBy(x => x)) { string id = Path.GetFileNameWithoutExtension(f); if (id.StartsWith("_")) continue; shows.Add(new Dictionary<string, object> { { "id", id }, { "title", ShowRunner.Title(id) }, { "armed", ShowRunner.Armed(id) } }); } } catch (Exception) { }
        o["shows"] = shows; o["show_running"] = ShowRunner.Running;
        return Js.Serialize(o);
    }
    static readonly System.Text.RegularExpressions.Regex AudioOk = new System.Text.RegularExpressions.Regex(@"^(vol (master|[A-Za-z]{1,16}) (0(\.\d{1,3})?|1(\.0{1,3})?)|volstep [A-Za-z]{1,16} -?0?\.\d{1,3}|mute (master|[A-Za-z]{1,16})( [01])?|mix -?[01](\.\d{1,3})?|out (headset|speakers|toggle)|micmute( [01])?|eq [0-4])$");
    static string AudioEndpoint(string cmd) {
        if (!AudioOk.IsMatch(cmd ?? "")) return "{\"ok\":false,\"error\":\"audio command not allowed\"}";
        try { File.AppendAllText(Path.Combine(AudioRoot, "state", "audio-cmd"), cmd + "\r\n"); } catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
        return "{\"ok\":true}";
    }
    static string LightEndpoint(string k, string v) {
        bool ok = (k == "scene" && System.Text.RegularExpressions.Regex.IsMatch(v ?? "", "^[a-z0-9-]{1,40}$")) || (k == "brightness" && System.Text.RegularExpressions.Regex.IsMatch(v ?? "", "^([5-9]|[1-9][0-9]|100)$")) || ((k == "anim" || k == "enabled") && (v == "0" || v == "1"));
        if (!ok) return "{\"ok\":false,\"error\":\"light setting not allowed\"}";
        try { string f = Path.Combine(FanRoot, "state", "light.txt"); var lines = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>(); int i = lines.FindIndex(l => l.StartsWith(k + "=")); if (i >= 0) lines[i] = k + "=" + v; else lines.Add(k + "=" + v); File.WriteAllLines(f, lines.ToArray()); }
        catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
        return "{\"ok\":true}";
    }
    static readonly string[] ActAllow = { "net.moosenet.hue", "net.moosenet.spotify", "net.moosenet.spotify.now", "net.moosenet.mode", "net.moosenet.scene.step", "net.moosenet.bright", "net.moosenet.anim", "net.moosenet.stream" };
    static readonly string[] StreamOps = { "scene", "mute", "record", "replay", "studio", "transition", "director", "live", "launch", "title", "twitchlink" };   // operator 18:57 PT: game-zone Streamlabs controls; nothing else from that action set
    static string ActEndpoint(string body) {
        Dictionary<string, object> r; try { r = Js.Deserialize<Dictionary<string, object>>(body); } catch (Exception) { r = null; }
        string uuid = r == null ? "" : DS(r, "uuid"); if (!ActAllow.Contains(uuid)) return "{\"ok\":false,\"error\":\"action not allowed\"}";
        object so; var st = r.TryGetValue("settings", out so) && so is Dictionary<string, object> ? (Dictionary<string, object>)so : new Dictionary<string, object>();
        string vre = uuid == "net.moosenet.stream" ? "^[^\\x00-\\x1f\"\\\\<>]{0,64}$" : "^[A-Za-z0-9 _.:#,+-]{0,64}$";   // Streamlabs scene/source names ("Mic/Aux") are only compared, never executed
        foreach (var kv in st) if (!System.Text.RegularExpressions.Regex.IsMatch(Convert.ToString(kv.Value, CultureInfo.InvariantCulture) ?? "", vre)) return "{\"ok\":false,\"error\":\"bad setting\"}";
        if (uuid == "net.moosenet.stream" && !StreamOps.Contains(st.ContainsKey("op") ? Convert.ToString(st["op"], CultureInfo.InvariantCulture) : "")) return "{\"ok\":false,\"error\":\"stream op not allowed\"}";
        if (VAct.Count > 16) return "{\"ok\":false,\"error\":\"busy\"}";
        DAction a = new DAction(); a.Uuid = uuid; a.Context = "widget-" + Guid.NewGuid().ToString("N").Substring(0, 8); a.Name = "widget"; a.Settings = st; VAct.Enqueue(a);
        return "{\"ok\":true}";
    }
    static string ShowEndpoint(string id) {
        if (!System.Text.RegularExpressions.Regex.IsMatch(id ?? "", "^[a-z0-9-]{1,32}$") || !File.Exists(Path.Combine(FanRoot, "config", "shows", id + ".txt"))) return "{\"ok\":false,\"error\":\"no such show\"}";
        ShowRunner.Press(id); return Js.Serialize(new Dictionary<string, object> { { "ok", true }, { "armed", ShowRunner.Armed(id) }, { "running", ShowRunner.Running } });
    }
}
