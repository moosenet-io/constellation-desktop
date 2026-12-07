// MooseNet floating widget ("bubble"): a per-pixel-alpha layered window with soft rounded edges and dense,
// Argus-style rows grouped by category (cooling, build + door queue, Tdarr, system). C# 5 (in-box csc).
// Reads: ..\state\status.txt (fan service), ..\..\node\ops\control\.presence.json + POWER_TARGET (tray),
//        <job_server>/queue.json (door, every 15 s, background), local CPU/RAM/disk.
// Writes only ..\state\widget.ini (position + settings; restored on every start).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

static class Glyph {
    // Small vector icons (crisp at any size) - one per category, drawn in the category colour.
    // Art-lane PNG icons (assets\icons\<name>-32.png) take priority; vector shapes stay as the fallback.
    public static bool UseArt = true;
    static Dictionary<string, Bitmap> art = new Dictionary<string, Bitmap>();
    static Dictionary<string, string> artName = new Dictionary<string, string> {
        { "water", "water" }, { "cpu", "cpu" }, { "gpu", "gpu" }, { "fan", "fan-radiator" }, { "pump", "pump" }, { "build", "build" },
        { "queue", "door-queue" }, { "tdarr", "tdarr-media" }, { "power", "power-mode" }, { "sys", "system" }, { "disk", "disk" },
        { "moon", "overnight" }, { "rgb", "rgb-lighting" }, { "cooling", "cooling" }, { "node", "node-edge-inference" } };
    static Bitmap Art(string kind) {
        Bitmap b; if (art.TryGetValue(kind, out b)) return b;
        string n; b = null;
        if (artName.TryGetValue(kind, out n)) {
            try { string f = Data.PathOf(Path.Combine("assets", "icons"), n + "-32.png"); if (File.Exists(f)) using (Bitmap t = new Bitmap(f)) b = new Bitmap(t); } catch (Exception) { b = null; }
        }
        art[kind] = b; return b;
    }
    public static void Draw(Graphics g, string kind, RectangleF r, Color c) {
        if (UseArt) { Bitmap a = Art(kind); if (a != null) { InterpolationMode im = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(a, r); g.InterpolationMode = im; return; } }
        using (Pen p = new Pen(c, 1.4f)) using (SolidBrush b = new SolidBrush(c)) {
            float x = r.X, y = r.Y, w = r.Width, h = r.Height, cx = x + w / 2, cy = y + h / 2;
            p.StartCap = p.EndCap = LineCap.Round;
            switch (kind) {
                case "water": {
                    float d = w * 0.66f;
                    g.FillEllipse(b, cx - d / 2, y + h - d - 0.5f, d, d);
                    PointF[] t = { new PointF(cx, y + 0.3f), new PointF(cx - d / 2 + 0.3f, y + h - d / 2 - 0.5f), new PointF(cx + d / 2 - 0.3f, y + h - d / 2 - 0.5f) };
                    g.FillPolygon(b, t); break; }
                case "cpu":
                    g.DrawRectangle(p, x + w * 0.22f, y + h * 0.22f, w * 0.56f, h * 0.56f);
                    g.FillRectangle(b, x + w * 0.38f, y + h * 0.38f, w * 0.24f, h * 0.24f);
                    for (int i = 0; i < 3; i++) { float o = 0.32f + i * 0.18f;
                        g.DrawLine(p, x + w * o, y, x + w * o, y + h * 0.18f); g.DrawLine(p, x + w * o, y + h * 0.82f, x + w * o, y + h);
                        g.DrawLine(p, x, y + h * o, x + w * 0.18f, y + h * o); g.DrawLine(p, x + w * 0.82f, y + h * o, x + w, y + h * o); }
                    break;
                case "gpu":
                    g.DrawRectangle(p, x + 0.5f, y + h * 0.2f, w - 1, h * 0.6f);
                    g.DrawEllipse(p, x + w * 0.32f, y + h * 0.3f, w * 0.4f, h * 0.4f); break;
                case "fan":
                    for (int i = 0; i < 3; i++) {
                        GraphicsState st = g.Save(); g.TranslateTransform(cx, cy); g.RotateTransform(i * 120);
                        g.FillEllipse(b, -w * 0.12f, -h * 0.5f, w * 0.26f, h * 0.48f); g.Restore(st); }
                    break;
                case "build":   // stacked crates
                    g.DrawRectangle(p, x + 0.5f, y + h * 0.5f, w * 0.44f, h * 0.44f);
                    g.DrawRectangle(p, x + w * 0.52f, y + h * 0.5f, w * 0.44f, h * 0.44f);
                    g.DrawRectangle(p, x + w * 0.26f, y + h * 0.04f, w * 0.44f, h * 0.44f); break;
                case "queue":
                    for (int i = 0; i < 3; i++) g.DrawLine(p, x + 1 + i * 1.5f, y + h * (0.22f + i * 0.28f), x + w - 1, y + h * (0.22f + i * 0.28f)); break;
                case "tdarr": {
                    g.DrawRectangle(p, x + 0.5f, y + h * 0.15f, w - 1, h * 0.7f);
                    PointF[] t = { new PointF(x + w * 0.4f, y + h * 0.33f), new PointF(x + w * 0.68f, cy), new PointF(x + w * 0.4f, y + h * 0.67f) };
                    g.FillPolygon(b, t); break; }
                case "power": {
                    PointF[] t = { new PointF(x + w * 0.6f, y), new PointF(x + w * 0.2f, y + h * 0.58f), new PointF(x + w * 0.5f, y + h * 0.58f),
                                   new PointF(x + w * 0.4f, y + h), new PointF(x + w * 0.82f, y + h * 0.4f), new PointF(x + w * 0.52f, y + h * 0.4f) };
                    g.FillPolygon(b, t); break; }
                case "sys":
                    g.DrawRectangle(p, x + 0.5f, y + h * 0.1f, w - 1, h * 0.6f);
                    g.DrawLine(p, cx, y + h * 0.7f, cx, y + h * 0.88f); g.DrawLine(p, x + w * 0.25f, y + h * 0.92f, x + w * 0.75f, y + h * 0.92f); break;
                case "disk":
                    g.DrawEllipse(p, x + 0.5f, y + h * 0.08f, w - 1, h * 0.3f);
                    g.DrawLine(p, x + 0.5f, y + h * 0.23f, x + 0.5f, y + h * 0.78f); g.DrawLine(p, x + w - 0.5f, y + h * 0.23f, x + w - 0.5f, y + h * 0.78f);
                    g.DrawArc(p, x + 0.5f, y + h * 0.62f, w - 1, h * 0.3f, 0, 180); break;
                case "moon": {
                    Region rg = new Region(new RectangleF(x + 0.5f, y + 0.5f, w - 1, h - 1));
                    GraphicsPath cut = new GraphicsPath(); cut.AddEllipse(x + w * 0.32f, y - h * 0.1f, w * 0.85f, h * 0.85f);
                    GraphicsPath disc = new GraphicsPath(); disc.AddEllipse(x + 0.5f, y + 0.5f, w - 1, h - 1);
                    rg.Intersect(disc); rg.Exclude(cut); g.FillRegion(b, rg); rg.Dispose(); cut.Dispose(); disc.Dispose(); break; }
                case "rgb":
                    using (SolidBrush b1 = new SolidBrush(Color.FromArgb(200, 0x8A, 0x2B, 0xFF))) g.FillEllipse(b1, x, y + h * 0.3f, w * 0.6f, h * 0.6f);
                    using (SolidBrush b2 = new SolidBrush(Color.FromArgb(200, 0x00, 0xE5, 0xFF))) g.FillEllipse(b2, x + w * 0.4f, y + h * 0.3f, w * 0.6f, h * 0.6f);
                    using (SolidBrush b3 = new SolidBrush(Color.FromArgb(200, 0x00, 0xFF, 0x88))) g.FillEllipse(b3, x + w * 0.2f, y, w * 0.6f, h * 0.6f);
                    break;
                default: g.FillEllipse(b, cx - w * 0.2f, cy - h * 0.2f, w * 0.4f, h * 0.4f); break;
            }
        }
    }
}

class BubbleWidget : Form {
    // ---- palette (Terminus family; Neon = the PC's greens / purples / blues) ----
    static readonly Color Aqua = Color.FromArgb(0x2B, 0xE7, 0xDF), Violet = Color.FromArgb(0xA0, 0x6B, 0xFF), Green = Color.FromArgb(0x3D, 0xF5, 0x9C),
        Blue = Color.FromArgb(0x5A, 0x9B, 0xFF), Amber = Color.FromArgb(0xF6, 0xC7, 0x5F), Coral = Color.FromArgb(0xFF, 0x6B, 0x7B),
        Pink = Color.FromArgb(0xF0, 0x6A, 0xCF), Head = Color.FromArgb(0xF3, 0xF0, 0xFF), Body = Color.FromArgb(0xC4, 0xBF, 0xDB), Muted = Color.FromArgb(0x86, 0x80, 0xA0);

    class Item { public bool Heading; public string Icon, Label, Value, Value2; public Color IconC, ValC; }

    // ---- settings (persisted in widget.ini) ----
    string ini = Data.PathOf("state", "widget.ini");
    Dictionary<string, string> S = new Dictionary<string, string>();
    double baseOp = 0.85; bool hoverFull = true, locked, hovering;
    string fontName = "Segoe UI Variable Text"; float fontSize = 8.5f; int glass = 72, widthPx = 214;
    string theme = "neon"; bool showHead = true;
    Dictionary<string, bool> sec = new Dictionary<string, bool> { { "cooling", true }, { "build", true }, { "tdarr", true }, { "system", true } };

    // ---- live data ----
    List<Item> items = new List<Item>(); string stateText = "-"; Color stateC = Muted; string queueText = "n/a", queueSub = ""; Color queueC = Muted;
    PerformanceCounter cpuPc; Image favicon;
    System.Windows.Forms.Timer saveT = new System.Windows.Forms.Timer();

    public BubbleWidget() {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true;
        Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - 240, 40); Size = new Size(widthPx, 120);
        try { favicon = new Icon(Data.PathOf("assets", "fan-cool.ico"), 32, 32).ToBitmap(); } catch (Exception) { }
        try { cpuPc = new PerformanceCounter("Processor", "% Processor Time", "_Total"); cpuPc.NextValue(); } catch (Exception) { cpuPc = null; }
        LoadSettings(); ClampToScreen(); SaveVisible(true);
        BuildMenu();
        MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left && !locked) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } };
        saveT.Interval = 800; saveT.Tick += delegate { saveT.Stop(); SaveSettings(); };
        LocationChanged += delegate { saveT.Stop(); saveT.Start(); };
        FormClosing += delegate { SaveSettings(); };
        System.Windows.Forms.Timer data = new System.Windows.Forms.Timer(); data.Interval = 1500; data.Tick += delegate { Refresh2(); string rs = Data.PathOf("state", "widget-restart"); if (File.Exists(rs)) { try { File.Delete(rs); } catch (Exception) { } SaveSettings(); Process.Start(Application.ExecutablePath, "--widget --wait"); Close(); } }; data.Start();
        System.Windows.Forms.Timer hv = new System.Windows.Forms.Timer(); hv.Interval = 40; hv.Tick += delegate { HoverTick(); }; hv.Start();
        ThreadPool.QueueUserWorkItem(delegate { QueueLoop(); });
        Refresh2();
    }

    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80; return cp; } } // WS_EX_LAYERED | WS_EX_TOOLWINDOW

    // ================= data =================
    void Refresh2() {
        List<Item> L = new List<Item>();
        Dictionary<string, string> d = Data.Status(); bool fresh = Data.Fresh(d);
        Dictionary<string, string> pr = Presence(); bool prFresh = pr.ContainsKey("_fresh");
        bool overnight = File.Exists(CtlPath("OVERNIGHT")) || File.Exists(Data.PathOf("state", "override.txt.pre-overnight"));
        // header state pill
        if (overnight) { stateText = "Overnight"; stateC = Blue; }
        else if (!prFresh) { stateText = "Tray offline"; stateC = Muted; }
        else if (G(pr, "game_mode") == "true") { stateText = "Gaming"; stateC = Pink; }
        else if (G(pr, "state") == "building") { stateText = "Building"; stateC = Green; }
        else { stateText = Cap(G(pr, "state")); stateC = Aqua; }
        if (fresh && Data.G(d, "mode") == "EMERGENCY") { stateText = "FAN EMERGENCY"; stateC = Coral; }

        if (sec["cooling"]) {
            H(L, "Cooling");
            if (!fresh) Add(L, "fan", Muted, "Fan service", "no data", Coral);
            else {
                double w = Num(Data.G(d, "water_est_c")), c = Num(Data.G(d, "cpu_c")), gp = Num(Data.G(d, "gpu_c"));
                Add(L, "water", Aqua, "Water (est.)", F1(w) + "°", Grade(w, 36, 40));
                Add(L, "cpu", Violet, "CPU", F0(c) + "°", Grade(c, 90, 96), Data.G(d, "cpu_w") + " W");
                Add(L, "gpu", Green, "GPU", F0(gp) + "°", Grade(gp, 60, 68), Data.G(d, "gpu_w") + " W");
                Add(L, "fan", Blue, "Rad / Pump", Data.G(d, "radiator_pct") + "% · " + Data.G(d, "pump_pct") + "%", Body, "case " + Data.G(d, "case_pct") + "%");
                string rpm = Data.G(d, "rad_rpm"); if (rpm != "-") Add(L, "fan", Muted, "Rad RPM", rpm, Body, Data.G(d, "mode").ToLowerInvariant());
            }
        }
        if (sec["build"]) {
            H(L, "Build");
            string job = prFresh ? G(pr, "job") : "";
            Add(L, "build", Green, prFresh ? (G(pr, "builder_on") == "true" ? "Builder on" : "Builder off") : "Builder", job.Length > 0 && job != "-" ? job : (prFresh ? "idle" : "n/a"), job.Length > 0 && job != "-" ? Green : Body);
            Add(L, "queue", Blue, "Door queue", queueText, queueC, queueSub);
            string pt = ReadCtl("POWER_TARGET"); string pm = pt == "99" ? "quiet" : pt == "100" ? "full" : "-";
            Add(L, "power", Amber, "Power", pm, pm == "quiet" ? Aqua : Body, overnight ? "overnight" : (prFresh && G(pr, "full_power") == "true" ? "full mode" : ""));
        }
        if (sec["tdarr"]) {
            H(L, "Media");
            bool tr = prFresh && G(pr, "tdarr_running") == "true"; bool ton = File.Exists(CtlPath("TDARR_ON"));
            Add(L, "tdarr", Pink, "Tdarr", tr ? "transcoding" : (ton ? "idle" : "off"), tr ? Green : Body);
        }
        if (sec["system"]) {
            H(L, "System");
            float cpu = 0; try { if (cpuPc != null) cpu = cpuPc.NextValue(); } catch (Exception) { }
            MEMORYSTATUSEX m = new MEMORYSTATUSEX(); m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); GlobalMemoryStatusEx(ref m);
            double usedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0, totGb = m.ullTotalPhys / 1073741824.0;
            Add(L, "sys", Violet, "CPU load", F0(cpu) + "%", Grade(cpu, 85, 97), "RAM " + F0(usedGb) + "/" + F0(totGb) + " G");
            Dictionary<string, string> ls = new Dictionary<string, string>();
            try { foreach (string l in File.ReadAllLines(Data.PathOf("state", "light-status.txt"))) { int i = l.IndexOf('='); if (i > 0) ls[l.Substring(0, i)] = l.Substring(i + 1); } } catch (Exception) { }
            if (ls.Count > 0) Add(L, "rgb", Pink, "Lighting", G(ls, "scene"), G(ls, "scene") == "off" ? Muted : Green, G(ls, "mode") == "scene" ? "" : G(ls, "mode"));
            try { DriveInfo di = new DriveInfo("B"); if (di.IsReady) Add(L, "disk", Blue, "B: free", F0(di.AvailableFreeSpace / 1073741824.0) + " G", di.AvailableFreeSpace < 50L * 1073741824 ? Amber : Body); } catch (Exception) { }
        }
        items = L; Render();
    }
    void QueueLoop() {
        while (true) {
            string t = "n/a", sub = ""; Color c = Muted;
            try {
                string js = TraySetting("job_server"); if (js == "") js = TraySetting("job_server_default");
                if (js != "") {
                    string u = Regex.Replace(js.TrimEnd('/'), "/ready$", "") + "/queue.json";
                    HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(u); rq.Timeout = 4000; rq.ReadWriteTimeout = 4000; rq.Proxy = null;
                    using (WebResponse rs = rq.GetResponse()) using (StreamReader sr = new StreamReader(rs.GetResponseStream())) {
                        string body = sr.ReadToEnd();
                        int q = JInt(body, "queued"), o = JInt(body, "offloadable"), on = JInt(body, "pressure_on");
                        if (q >= 0 || o >= 0) {
                            t = (q >= 0 ? q.ToString() : "?") + " queued"; sub = o >= 0 ? o + " offload" : "";
                            c = (on > 0 && o >= on) ? Amber : (q > 0 ? Green : Body);
                        }
                    }
                }
            } catch (WebException we) {
                HttpWebResponse hr = we.Response as HttpWebResponse; t = hr != null && hr.StatusCode == HttpStatusCode.NotFound ? "not published" : "unreachable"; c = Muted;
            } catch (Exception) { t = "unreachable"; c = Muted; }
            queueText = t; queueSub = sub; queueC = c;
            Thread.Sleep(15000);
        }
    }
    static int JInt(string j, string k) { Match m = Regex.Match(j, "\"" + k + "\"\\s*:\\s*(-?\\d+)"); return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1; }
    static string NodeRoot { get { return Path.Combine(Path.GetDirectoryName(Data.Root), "node"); } }
    static string CtlPath(string f) { return Path.Combine(NodeRoot, "ops", "control", f); }
    static string ReadCtl(string f) { try { return File.ReadAllText(CtlPath(f)).Trim(); } catch (Exception) { return ""; } }
    static string TraySetting(string k) {
        try { foreach (string l in File.ReadAllLines(CtlPath("tray-settings.ini"))) if (l.StartsWith(k + "=")) return l.Substring(k.Length + 1).Trim(); } catch (Exception) { }
        return "";
    }
    static Dictionary<string, string> Presence() {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try {
            string j = File.ReadAllText(CtlPath(".presence.json"));
            foreach (Match m in Regex.Matches(j, "\"(\\w+)\"\\s*:\\s*(\"((?:[^\"\\\\]|\\\\.)*)\"|true|false|-?[\\d.]+)"))
                d[m.Groups[1].Value] = m.Groups[3].Success && m.Groups[2].Value.StartsWith("\"") ? m.Groups[3].Value : m.Groups[2].Value;
            DateTime t; string sa;
            if (d.TryGetValue("sent_at", out sa) && DateTime.TryParse(sa, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out t) && (DateTime.UtcNow - t).TotalSeconds < 120) d["_fresh"] = "1";
        } catch (Exception) { }
        return d;
    }
    static string G(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : "-"; }
    static string Cap(string s) { return s.Length == 0 || s == "-" ? "Idle" : char.ToUpperInvariant(s[0]) + s.Substring(1); }
    static double Num(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN; }
    static string F0(double v) { return double.IsNaN(v) ? "-" : v.ToString("0", CultureInfo.InvariantCulture); }
    static string F1(double v) { return double.IsNaN(v) ? "-" : v.ToString("0.0", CultureInfo.InvariantCulture); }
    static Color Grade(double v, double warn, double hot) { return double.IsNaN(v) ? Muted : v >= hot ? Coral : v >= warn ? Amber : Head; }
    void H(List<Item> L, string t) { if (showHead) L.Add(new Item { Heading = true, Label = t.ToUpperInvariant() }); }
    void Add(List<Item> L, string icon, Color ic, string label, string val, Color vc) { Add(L, icon, ic, label, val, vc, ""); }
    void Add(List<Item> L, string icon, Color ic, string label, string val, Color vc, string v2) {
        L.Add(new Item { Icon = icon, IconC = ThemeTint(ic), Label = label, Value = val, ValC = vc, Value2 = v2 });
    }
    Color ThemeTint(Color c) {
        if (theme == "mono") return Body;
        if (theme == "deep") return Color.FromArgb((int)(c.R * 0.75), (int)(c.G * 0.75), Math.Min(255, (int)(c.B * 0.9 + 25)));
        return c;
    }

    // ================= rendering =================
    void Render() {
        if (!IsHandleCreated) return;
        Font fRow = MakeFont(fontSize, FontStyle.Regular), fVal = MakeFont(fontSize, FontStyle.Bold), fSub = MakeFont(fontSize - 1f, FontStyle.Regular),
             fHead = MakeFont(fontSize - 1.5f, FontStyle.Bold), fTitle = MakeFont(fontSize + 0.5f, FontStyle.Bold);
        int pad = 12, rowH = (int)Math.Ceiling(fRow.GetHeight() + 3), headH = (int)Math.Ceiling(fHead.GetHeight() + 5), titleH = 26;
        int h = pad + titleH; foreach (Item it in items) h += it.Heading ? headH : rowH; h += pad - 2;
        int w = widthPx;
        using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb)) {
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.Clear(Color.Transparent);
                // soft feathered edge: a few expanding outlines with falling alpha, then the glass body
                for (int i = 4; i >= 1; i--) using (GraphicsPath gp = Round(new RectangleF(4 - i, 4 - i, w - 8 + 2 * i, h - 8 + 2 * i), 16 + i))
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(10 + (4 - i) * 6, 8, 6, 20))) g.FillPath(sb, gp);
                RectangleF body = new RectangleF(4, 4, w - 8, h - 8);
                using (GraphicsPath gp = Round(body, 16)) {
                    int a = (int)(glass * 2.55);
                    Color top = theme == "deep" ? Color.FromArgb(a, 10, 12, 30) : Color.FromArgb(a, 20, 14, 40), bot = theme == "deep" ? Color.FromArgb(a, 6, 16, 26) : Color.FromArgb(a, 10, 18, 34);
                    using (LinearGradientBrush lb = new LinearGradientBrush(body, top, bot, 90f)) g.FillPath(lb, gp);
                    using (LinearGradientBrush lp = new LinearGradientBrush(body, Color.FromArgb(150, ThemeTint(Violet)), Color.FromArgb(110, ThemeTint(Aqua)), 45f))
                    using (Pen pen = new Pen(lp, 1.1f)) g.DrawPath(pen, gp);
                }
                // title row: favicon, node name, state pill
                float y = pad - 1;
                using (Pen rp = new Pen(ThemeTint(Aqua), 1.3f)) g.DrawEllipse(rp, pad + 0.5f, y + 2.5f, 15, 15);
                Glyph.Draw(g, "fan", new RectangleF(pad + 3.5f, y + 5.5f, 9, 9), ThemeTint(Violet));
                using (SolidBrush hb = new SolidBrush(Head)) g.DrawString(Environment.MachineName.ToLowerInvariant(), fTitle, hb, pad + 20, y + 1);
                SizeF ps = g.MeasureString(stateText, fSub);
                RectangleF pill = new RectangleF(w - pad - ps.Width - 10, y + 2, ps.Width + 10, ps.Height + 2);
                using (GraphicsPath pp = Round(pill, pill.Height / 2)) using (SolidBrush pb = new SolidBrush(Color.FromArgb(50, stateC))) using (Pen pn = new Pen(Color.FromArgb(170, stateC), 1f)) { g.FillPath(pb, pp); g.DrawPath(pn, pp); }
                using (SolidBrush sb = new SolidBrush(stateC)) g.DrawString(stateText, fSub, sb, pill.X + 5, pill.Y + 1);
                y = pad + titleH;
                using (SolidBrush lb = new SolidBrush(Body), mb = new SolidBrush(Muted)) {
                    foreach (Item it in items) {
                        if (it.Heading) {
                            g.DrawString(it.Label, fHead, mb, pad, y + 2);
                            float tw = g.MeasureString(it.Label, fHead).Width;
                            using (Pen ln = new Pen(Color.FromArgb(55, Muted), 1f)) g.DrawLine(ln, pad + tw + 2, y + headH / 2f + 1, w - pad, y + headH / 2f + 1);
                            y += headH; continue;
                        }
                        float ih = Math.Min(11f, rowH - 4);
                        Glyph.Draw(g, it.Icon, new RectangleF(pad, y + (rowH - ih) / 2f, ih, ih), it.IconC);
                        g.DrawString(it.Label, fRow, lb, pad + ih + 6, y + 1);
                        float right = w - pad;
                        if (!string.IsNullOrEmpty(it.Value2)) {
                            SizeF s2 = g.MeasureString(it.Value2, fSub); g.DrawString(it.Value2, fSub, mb, right - s2.Width, y + 2); right -= s2.Width + 4;
                        }
                        SizeF sv = g.MeasureString(it.Value, fVal);
                        using (SolidBrush vb = new SolidBrush(it.ValC)) g.DrawString(it.Value, fVal, vb, right - sv.Width, y + 1);
                        y += rowH;
                    }
                }
            }
            Push(bmp);
        }
        fRow.Dispose(); fVal.Dispose(); fSub.Dispose(); fHead.Dispose(); fTitle.Dispose();
    }
    Font MakeFont(float size, FontStyle st) {
        try { Font f = new Font(fontName, size, st); if (f.Name == fontName) return f; f.Dispose(); } catch (Exception) { }
        return new Font("Segoe UI", size, st);
    }
    static GraphicsPath Round(RectangleF r, float rad) {
        GraphicsPath p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    Bitmap last;
    void Push(Bitmap bmp) {
        if (last != null) last.Dispose(); last = (Bitmap)bmp.Clone();
        Apply();
    }
    void Apply() {
        if (last == null) return;
        byte alpha = (byte)Math.Round(255 * curOp);
        IntPtr screenDc = GetDC(IntPtr.Zero), memDc = CreateCompatibleDC(screenDc), hBmp = IntPtr.Zero, old = IntPtr.Zero;
        try {
            // Copy premultiplied pixels into a top-down 32-bpp DIB (UpdateLayeredWindow needs premultiplied alpha).
            BITMAPINFOHEADER bi = new BITMAPINFOHEADER(); bi.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)); bi.biWidth = last.Width; bi.biHeight = -last.Height; bi.biPlanes = 1; bi.biBitCount = 32;
            IntPtr bits; hBmp = CreateDIBSection(screenDc, ref bi, 0, out bits, IntPtr.Zero, 0);
            BitmapData bd = last.LockBits(new Rectangle(0, 0, last.Width, last.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { byte[] buf = new byte[bd.Stride * last.Height]; Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                  for (int i = 0; i < buf.Length; i += 4) { byte al = buf[i + 3]; if (buf[i] > al) buf[i] = al; if (buf[i + 1] > al) buf[i + 1] = al; if (buf[i + 2] > al) buf[i + 2] = al; } // GDI+ AA can exceed alpha -> white specks
                  Marshal.Copy(buf, 0, bits, buf.Length); } finally { last.UnlockBits(bd); }
            old = SelectObject(memDc, hBmp);
            SIZE sz = new SIZE { cx = last.Width, cy = last.Height }; POINT src = new POINT(), pos = new POINT { x = Left, y = Top };
            BLENDFUNCTION bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screenDc, ref pos, ref sz, memDc, ref src, 0, ref bf, 2);
            if (Width != last.Width || Height != last.Height) Size = new Size(last.Width, last.Height);
        } finally {
            ReleaseDC(IntPtr.Zero, screenDc);
            if (hBmp != IntPtr.Zero) { SelectObject(memDc, old); DeleteObject(hBmp); }
            DeleteDC(memDc);
        }
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Refresh2(); }
    // Hover + fade. When the Constellation strip is docked, both windows share one "hot" state (cursor on either) and the
    // same hold (constellation.ini hold_s) and easing, so they fade together; otherwise the classic instant hover.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECTW r);
    [StructLayout(LayoutKind.Sequential)] struct RECTW { public int L, T, R, B; }
    double curOp = -1; DateTime lastHot = DateTime.MinValue, lastTick = DateTime.Now, holdAt = DateTime.MinValue; double holdS = 4;
    void HoverTick() {
        DateTime now = DateTime.Now; double dt = Math.Min(0.5, (now - lastTick).TotalSeconds); lastTick = now;
        bool inside = Bounds.Contains(Control.MousePosition) || (ContextMenuStrip != null && ContextMenuStrip.Visible);
        IntPtr strip = FindWindow(null, "MooseNet Constellation"); RECTW r; bool docked = strip != IntPtr.Zero && GetWindowRect(strip, out r) && Math.Abs(r.L - Right) < 40 && Math.Abs(r.T - Top) < 40;
        if (docked && GetWindowRect(strip, out r) && Rectangle.FromLTRB(r.L, r.T, r.R, r.B).Contains(Control.MousePosition) && (now - lastHot).TotalSeconds < holdS + 200) inside = true;
        if ((now - holdAt).TotalSeconds > 10) { holdAt = now; try { foreach (string l in File.ReadAllLines(Data.PathOf("state", "constellation.ini"))) if (l.StartsWith("hold_s=")) double.TryParse(l.Substring(7), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out holdS); } catch (Exception) { } }
        if (inside) lastHot = now; hovering = inside;
        double target = !hoverFull ? baseOp : docked ? ((now - lastHot).TotalSeconds < holdS ? 1.0 : baseOp) : (inside ? 1.0 : baseOp);
        if (curOp < 0) curOp = target;
        double k = target > curOp ? 1 - Math.Exp(-dt / 0.14) : 1 - Math.Exp(-dt / 1.0);   // same easing as the strip (quick in, slow out)
        double next = curOp + (target - curOp) * k; if (Math.Abs(target - next) < 0.01) next = target;
        if ((int)Math.Round(next * 255) != (int)Math.Round(curOp * 255)) { curOp = next; Apply(); } else curOp = next;
    }

    // ================= menu + settings =================
    void BuildMenu() {
        ContextMenuStrip m = new ContextMenuStrip();
        ToolStripMenuItem om = Sub(m, "Opacity"); foreach (int o in new int[] { 15, 25, 40, 55, 70, 85, 100 }) { int oo = o; Opt(om, o + "%", delegate { return (int)Math.Round(baseOp * 100) == oo; }, delegate { baseOp = oo / 100.0; }); }
        Toggle(m, "Full opacity on mouse-over", delegate { return hoverFull; }, delegate { hoverFull = !hoverFull; });
        ToolStripMenuItem gm = Sub(m, "Glass (background)"); foreach (int o in new int[] { 30, 50, 72, 90 }) { int oo = o; Opt(gm, o == 30 ? "Clear" : o == 50 ? "Light" : o == 72 ? "Medium" : "Solid", delegate { return glass == oo; }, delegate { glass = oo; }); }
        m.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem fm = Sub(m, "Font");
        HashSet<string> have = new HashSet<string>(); using (InstalledFontCollection ifc = new InstalledFontCollection()) foreach (FontFamily ff in ifc.Families) have.Add(ff.Name);
        foreach (string fn in new string[] { "Segoe UI Variable Text", "Segoe UI", "Aptos", "Bahnschrift Light", "Bahnschrift SemiLight", "Bahnschrift", "Calibri", "Cascadia Code", "Consolas" })
            if (have.Contains(fn)) { string ff2 = fn; Opt(fm, fn, delegate { return fontName == ff2; }, delegate { fontName = ff2; }); }
        ToolStripMenuItem zm = Sub(m, "Text size"); foreach (float z in new float[] { 7.5f, 8f, 8.5f, 9f, 10f }) { float zz = z; Opt(zm, z.ToString("0.0", CultureInfo.InvariantCulture) + " pt", delegate { return Math.Abs(fontSize - zz) < 0.01; }, delegate { fontSize = zz; }); }
        ToolStripMenuItem wm = Sub(m, "Width"); foreach (int x in new int[] { 184, 200, 214, 240, 280 }) { int xx = x; Opt(wm, x + " px", delegate { return widthPx == xx; }, delegate { widthPx = xx; }); }
        Toggle(m, "Art icons (off = simple vector icons)", delegate { return Glyph.UseArt; }, delegate { Glyph.UseArt = !Glyph.UseArt; });
        ToolStripMenuItem tm = Sub(m, "Colours"); foreach (string t in new string[] { "neon", "deep", "mono" }) { string tt = t; Opt(tm, t == "neon" ? "Neon (green / purple / blue)" : t == "deep" ? "Deep (darker shades)" : "Mono", delegate { return theme == tt; }, delegate { theme = tt; }); }
        ToolStripMenuItem sm = Sub(m, "Sections");
        foreach (string k in new List<string>(sec.Keys)) { string kk = k; Toggle(sm, k == "build" ? "Build + door queue" : k == "tdarr" ? "Tdarr" : char.ToUpperInvariant(k[0]) + k.Substring(1), delegate { return sec[kk]; }, delegate { sec[kk] = !sec[kk]; }); }
        Toggle(sm, "Section headings", delegate { return showHead; }, delegate { showHead = !showHead; });
        ToolStripMenuItem lm = Sub(m, "Lighting (RGB)");
        ToolStripMenuItem lq = Sub(lm, "Quick");
        foreach (string sc in new string[] { "neon", "deep", "emerald", "ocean", "violet", "rain", "plasma", "scanner", "stars", "fire-violet", "aquarium", "hyperspace", "fireworks", "bubbles", "neural", "lava", "radar", "aurora", "off" }) { string ss = sc; Opt(lq, sc, delegate { return LightGet("scene") == ss; }, delegate { LightSet("scene", ss); }); }
        Dictionary<string, ToolStripMenuItem> cats = new Dictionary<string, ToolStripMenuItem>();
        try {
            foreach (string l in File.ReadAllLines(Data.PathOf("config", "scenes.txt"))) {
                string[] f = l.Split('|'); if (f.Length < 3 || l.StartsWith("#")) continue;
                string cat = f[2] == "ambient" ? "Ambient" : f[2] == "wallpaper-match" ? "Match wallpaper" : f[2] == "game" ? "Game moods" : f[2] == "system-event" ? "System events (preview)" : null;
                if (cat == null) continue;
                ToolStripMenuItem cm; if (!cats.TryGetValue(cat, out cm)) { cm = Sub(lm, cat); cats[cat] = cm; }
                string id = f[0]; Opt(cm, f[1], delegate { return LightGet("scene") == id; }, delegate { LightSet("scene", id); });
            }
        } catch (Exception) { }
        Toggle(lm, "React to events (build done, game launch)", delegate { return LightGet("events") != "0"; }, delegate { LightSet("events", LightGet("events") == "0" ? "1" : "0"); });
        Toggle(lm, "Game scenes follow the running game", delegate { return LightGet("game_scene") != "keep"; }, delegate { LightSet("game_scene", LightGet("game_scene") == "keep" ? "auto" : "keep"); });
        ToolStripMenuItem lb = Sub(lm, "Brightness"); foreach (int b in new int[] { 20, 40, 60, 80, 100 }) { int bb = b; Opt(lb, b + "%", delegate { return LightGet("brightness") == bb.ToString(); }, delegate { LightSet("brightness", bb.ToString()); }); }
        Toggle(lm, "Animate", delegate { return LightGet("anim") != "0"; }, delegate { LightSet("anim", LightGet("anim") == "0" ? "1" : "0"); });
        Toggle(lm, "Lighting engine on (off = Razer/SteelSeries apps take over)", delegate { return LightGet("enabled") != "0"; }, delegate { LightSet("enabled", LightGet("enabled") == "0" ? "1" : "0"); });
        m.Items.Add(new ToolStripSeparator());
        Toggle(m, "Lock position", delegate { return locked; }, delegate { locked = !locked; });
        Toggle(m, "Always on top", delegate { return TopMost; }, delegate { TopMost = !TopMost; });
        m.Items.Add("Open fan dashboard", null, delegate { try { Process.Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FanApp.exe")); } catch (Exception) { } });
        m.Items.Add("Close widget", null, delegate { SaveSettings(); SaveVisible(false); Close(); });
        m.Opening += delegate { Refresh3(m.Items); };
        ContextMenuStrip = m;
    }
    ToolStripMenuItem Sub(ToolStrip parent, string t) { ToolStripMenuItem i = new ToolStripMenuItem(t); parent.Items.Add(i); return i; }
    ToolStripMenuItem Sub(ToolStripMenuItem parent, string t) { ToolStripMenuItem i = new ToolStripMenuItem(t); parent.DropDownItems.Add(i); return i; }
    void Opt(ToolStripMenuItem parent, string t, Func<bool> isOn, Action set) {
        ToolStripMenuItem i = new ToolStripMenuItem(t); i.Tag = isOn; i.Click += delegate { set(); SaveSettings(); Refresh2(); }; parent.DropDownItems.Add(i);
    }
    void Toggle(ToolStrip parent, string t, Func<bool> isOn, Action flip) {
        ToolStripMenuItem i = new ToolStripMenuItem(t); i.Tag = isOn; i.Click += delegate { flip(); SaveSettings(); Refresh2(); }; parent.Items.Add(i);
    }
    void Toggle(ToolStripMenuItem parent, string t, Func<bool> isOn, Action flip) {
        ToolStripMenuItem i = new ToolStripMenuItem(t); i.Tag = isOn; i.Click += delegate { flip(); SaveSettings(); Refresh2(); }; parent.DropDownItems.Add(i);
    }
    void Refresh3(ToolStripItemCollection c) {
        foreach (ToolStripItem x in c) { ToolStripMenuItem i = x as ToolStripMenuItem; if (i == null) continue;
            Func<bool> f = i.Tag as Func<bool>; if (f != null) i.Checked = f(); Refresh3(i.DropDownItems); }
    }
    static string LightFile { get { return Data.PathOf("state", "light.txt"); } }
    static string LightGet(string k) { try { foreach (string l in File.ReadAllLines(LightFile)) if (l.StartsWith(k + "=")) return l.Substring(k.Length + 1).Trim(); } catch (Exception) { } return ""; }
    static void LightSet(string k, string v) {
        try { List<string> o = new List<string>(); bool done = false; if (File.Exists(LightFile)) foreach (string l in File.ReadAllLines(LightFile)) { if (l.StartsWith(k + "=")) { o.Add(k + "=" + v); done = true; } else o.Add(l); }
              if (!done) o.Add(k + "=" + v); File.WriteAllLines(LightFile, o.ToArray()); } catch (Exception) { }
    }
    void LoadSettings() {
        try { foreach (string l in File.ReadAllLines(ini)) { int i = l.IndexOf('='); if (i > 0) S[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        int v; double dv;
        if (I("x", out v)) Left = v; if (I("y", out v)) Top = v;
        if (I("opacity", out v)) baseOp = Math.Max(15, Math.Min(100, v)) / 100.0;
        if (S.ContainsKey("locked")) locked = S["locked"] == "1"; if (S.ContainsKey("topmost")) TopMost = S["topmost"] == "1";
        if (S.ContainsKey("hover_full")) hoverFull = S["hover_full"] == "1";
        if (S.ContainsKey("font")) fontName = S["font"];
        if (S.ContainsKey("font_size") && double.TryParse(S["font_size"], NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) fontSize = (float)Math.Max(7, Math.Min(12, dv));
        if (I("glass", out v)) glass = Math.Max(10, Math.Min(100, v)); if (I("width", out v)) widthPx = Math.Max(170, Math.Min(360, v));
        if (S.ContainsKey("theme")) theme = S["theme"]; if (S.ContainsKey("icons")) Glyph.UseArt = S["icons"] != "vector"; if (S.ContainsKey("headings")) showHead = S["headings"] == "1";
        foreach (string k in new List<string>(sec.Keys)) if (S.ContainsKey("sec_" + k)) sec[k] = S["sec_" + k] == "1";
    }
    bool I(string k, out int v) { v = 0; return S.ContainsKey(k) && int.TryParse(S[k], out v); }
    void SaveSettings() {
        S["x"] = Left.ToString(); S["y"] = Top.ToString(); S["opacity"] = ((int)Math.Round(baseOp * 100)).ToString();
        S["locked"] = locked ? "1" : "0"; S["topmost"] = TopMost ? "1" : "0"; S["hover_full"] = hoverFull ? "1" : "0";
        S["font"] = fontName; S["font_size"] = fontSize.ToString("0.0", CultureInfo.InvariantCulture); S["glass"] = glass.ToString(); S["width"] = widthPx.ToString();
        S["theme"] = theme; S["icons"] = Glyph.UseArt ? "art" : "vector"; S["headings"] = showHead ? "1" : "0"; foreach (KeyValuePair<string, bool> kv in sec) S["sec_" + kv.Key] = kv.Value ? "1" : "0";
        if (!S.ContainsKey("visible")) S["visible"] = "1";
        Write();
    }
    void SaveVisible(bool v) { S["visible"] = v ? "1" : "0"; Write(); }
    void Write() {
        try { Directory.CreateDirectory(Path.GetDirectoryName(ini)); List<string> o = new List<string>(); foreach (KeyValuePair<string, string> kv in S) o.Add(kv.Key + "=" + kv.Value); File.WriteAllLines(ini, o.ToArray()); } catch (Exception) { }
    }
    void ClampToScreen() {
        Rectangle r = new Rectangle(Left, Top, widthPx, 120); bool ok = false;
        foreach (Screen sc in Screen.AllScreens) { Rectangle i = Rectangle.Intersect(sc.WorkingArea, r); if (i.Width >= 60 && i.Height >= 40) { ok = true; break; } }
        if (!ok) Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - widthPx - 20, 40);
    }

    // ================= Win32 =================
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}
