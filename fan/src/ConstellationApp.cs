// MooseNet Constellation strip: a borderless WebView2 window docked to the right of the system widget
// (top of the portrait monitor). Hidden (fully transparent, click-through) until the cursor touches the
// system widget; stays while the cursor is over either; then fades to semi-transparent, and after a few
// minutes back to invisible. Page: http://127.0.0.1:4220/stream/constellation/strip.html?w=&h=
// Settings: fan\state\constellation.ini (re-read every 10 s).
using System; using System.Diagnostics; using System.Drawing; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Threading; using System.Threading.Tasks; using System.Windows.Forms;
using Microsoft.Web.WebView2.Core; using Microsoft.Web.WebView2.WinForms;

partial class ConstellationApp : Form {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int a, int b, int c, int d, int e, int f);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x80000;
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_BOTTOM = new IntPtr(1);

    static string Root = @"B:\MooseNet\fan";
    readonly DateTime dispatchSessionStarted=DateTime.UtcNow;
    WebView2 wv; System.Windows.Forms.Timer tick; double op = 0, target = 0; DateTime lastHot = DateTime.MinValue; bool clickThrough;
    Rectangle lastBounds = Rectangle.Empty; DateTime cfgAt = DateTime.MinValue, peekAt = DateTime.MinValue;
    int H = 260, Gap = 8; double SemiSet = -1; double Semi { get { return SemiSet > 0 ? SemiSet : wiOpacity; } } double HoldS = 4, SemiS = 180; bool Topmost = false;   // operator 00:50 PT: never above normal windows

    [STAThread] static void Main() {
        bool mine; using (Mutex mx = new Mutex(true, @"Local\MooseNetConstellation", out mine)) { if (!mine) return;
            SetProcessDPIAware();
            for (DirectoryInfo d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent) if (Directory.Exists(Path.Combine(d.FullName, "state")) && Directory.Exists(Path.Combine(d.FullName, "src"))) { Root = d.FullName; break; }
            Application.EnableVisualStyles(); ConstellationApp strip = new ConstellationApp(0), dev = new ConstellationApp(1), clu = new ConstellationApp(2), plx = new ConstellationApp(3), ctl = new ConstellationApp(4), core = new ConstellationApp(5), lan = new ConstellationApp(6), cen = new ConstellationApp(7), gb = new ConstellationApp(8), msfs = new ConstellationApp(9), sbd = new ConstellationApp(10), whl = new ConstellationApp(11), col = new ConstellationApp(12);
            strip.FormClosed += delegate { Application.Exit(); }; dev.Show(); clu.Show(); plx.Show(); ctl.Show(); core.Show(); lan.Show(); cen.Show(); gb.Show(); msfs.Show(); sbd.Show(); whl.Show(); col.Show();
            var master = new System.Windows.Forms.Timer { Interval = 33 }; Master = master;   // ~30 fps; one clock for all six windows (operator 00:45 PT: fade was uneven)
            master.Tick += delegate { try { QuietScan(); } catch (Exception e) { Log("quiet: " + e.Message); } foreach (var f in All.ToArray()) { try { f.Step(); } catch (Exception e) { Log("tick: " + e.Message); } } foreach (var f in All.ToArray()) f.Apply(); UpdateIdleCadence(); };
            master.Start(); Application.Run(strip); }
    }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);
    static bool DesktopUnder(Point c) { POINT p; p.X = c.X; p.Y = c.Y; IntPtr h = GetAncestor(WindowFromPoint(p), 2); var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64); string k = sb.ToString(); return k == "Progman" || k == "WorkerW"; }
    static bool OverUs(Point c) { POINT p; p.X = c.X; p.Y = c.Y; IntPtr h = GetAncestor(WindowFromPoint(p), 2); foreach (var f in All) if (f.IsHandleCreated && f.Handle == h) return true; return false; }
    static readonly System.Collections.Generic.List<ConstellationApp> All = new System.Collections.Generic.List<ConstellationApp>();
    // Chromium pauses pages it thinks are hidden (a fully transparent layered window counts), so each page woke up and repainted at a
    // different moment on fade-in. Keep every page rendering while transparent.
    static readonly string WvArgs = "--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-background-timer-throttling" + DebugPortArgs();
    // ce 2026-12-15: same opt-in as the Rust shell: control\WIDGET_DEBUG_PORT (a port number) adds a localhost-only DevTools
    // port so the PC UI self-test can read page state (dock pads, central, gamebar). Absent/invalid file = no port.
    static string DebugPortArgs() { try { int n; string t = File.ReadAllText(@"B:\MooseNet\node\ops\control\WIDGET_DEBUG_PORT").Trim(); if (int.TryParse(t, out n) && n > 1024 && n < 65536) return " --remote-debugging-port=" + n + " --remote-debugging-address=127.0.0.1"; } catch (Exception) { } return ""; }
    static void Log(string m) { try { File.AppendAllText(Path.Combine(Root, "logs", "constellation.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch (Exception) { } }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | (Satin ? 0x00200000 : WS_EX_LAYERED); return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }

    // second window (operator 2026-12-09 22:49): devices widget (Stream Deck + Tartarus) docked under the strip, same show/hide
    // third window (22:51): cluster panels below the devices widget, filling the rest of the portrait screen
    readonly int Role; bool Dev { get { return Role > 0; } } int DevH = 440, DevW = 0, CluH = 0; bool DevOn = true, CluOn = true;
    // 23:10-23:11: plex set (role 3) + controls (role 4) share the lower band; role 5 = the Core (+ Now card) that replaces the system widget
    bool LowOn = true, CoreOn = false, LanesOn = true; int CtlPct = 50, LanesPct = 62, CoreW = 232, CoreH = 392; double CoreIdle = 0.05;
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd); IntPtr hiddenH = IntPtr.Zero; DateTime peekW = DateTime.MinValue;
    ConstellationApp(int role) { Role = role; Satin = SatinWanted(role); /* operator 15:59 PT: the legacy widget stays disabled; no longer re-shown on exit
        if (role == 5) Application.ApplicationExit += delegate { if (hiddenH != IntPtr.Zero) ShowWindow(hiddenH, 8); };   // never leave the old widget hidden */
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Color.FromArgb(8, 10, 24); Opacity = 0; TopMost = false; Text = "MooseNet Constellation";
        Bounds = new Rectangle(-1200, -740, 1200, 260);
        if (role == 10) FormClosing += (o, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; SbdOffscreen(); if (!sbdDone) { sbdDone = true; SbdStatus("dismissed", "closed by the operator"); } } };
        if (!Satin) { wv = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Transparent }; Controls.Add(wv); } InitFrame(); if (Satin) SizeChanged += delegate { SatinBounds(); };
        Load += async delegate {
            try {
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Root, "state", Satin ? "webview2-constellation-satin" : "webview2-constellation"), new CoreWebView2EnvironmentOptions(WvArgs));
                if (Satin) await SatinInit(env); else await wv.EnsureCoreWebView2Async(env);
                CW.NavigationCompleted += (o, e) => { if(e.IsSuccess)idleSurfaceVisible=null; if (!e.IsSuccess) { Log("load failed (" + e.WebErrorStatus + "), retrying"); var t = new System.Windows.Forms.Timer { Interval = 5000 }; t.Tick += delegate { t.Stop(); t.Dispose(); Navigate(); }; t.Start(); } };   // the deck host may still be starting
                if (wv != null) wv.DefaultBackgroundColor = Color.Transparent;
                CW.Settings.AreDefaultContextMenusEnabled = false; CW.Settings.AreDevToolsEnabled = false; CW.Settings.IsZoomControlEnabled = false; CW.Settings.IsStatusBarEnabled = false;
                CW.WebMessageReceived += (o, e) => { try { string message=e.TryGetWebMessageAsString(); if(!OnFrameMessage(message,e.Source))OnPageMsg(message); } catch (Exception ex) { Log("msg: " + ex.Message); } };
                if (Role == 11 && WheelOn()) { try { RegisterHotKey(Handle, 0x4D57, 0x0002 | 0x0004 | 0x4000, 0x20); } catch (Exception ex) { Log("wheel hotkey: " + ex.Message); } }   // Ctrl+Shift+Space, no repeat
                if (Role == 10) { CW.NavigationCompleted += (o, e) => { try { SbdNavigated(); } catch (Exception ex) { Log("sbd: " + ex.Message); } }; CW.Settings.AreDefaultContextMenusEnabled = true; Log("ready (simbrief dispatcher)"); return; }
                Navigate(); Log("ready");
            } catch (Exception e) { Log("webview2: " + e.Message); }
        };
        All.Add(this);   // stepped by the one master clock in Main, so every window fades on the same frame
        SetClickThrough(true);
    }
    void Navigate() { if (CW != null) CW.Navigate(PrepareFrameNavigation("http://127.0.0.1:4220/stream/constellation/" + (Role == 12 ? "column" : Role == 11 ? "wheel" : Role == 9 ? "msfs" : Role == 8 ? "gamebar" : Role == 7 ? "central" : Role == 6 ? Slot6 : Role == 5 ? "core" : Role == 4 ? (Slot4 == "off" ? "forge" : Slot4) : Role == 3 ? "plex" : Role == 2 ? "cluster" : Role == 1 ? "devices" : "strip") + ".html?w=" + Width + "&h=" + Height + (Role == 5 && ArmPx > 0 ? "&arm=" + ArmPx + "&port=" + PortPx + (CoreCol ? "&col=1" : "") : "") + (Role == 1 && NotchW > 0 ? "&notch=" + NotchW + "x" + NotchH : "") + (Role == 8 ? "&py=" + GbPy : ""))); }
    void ReadCfg() {
        cfgAt = DateTime.Now; string f = Path.Combine(Root, "state", "constellation.ini"); if (!File.Exists(f)) File.WriteAllText(f, "height=0\r\ngap=8\r\nhold_s=4\r\nsemi_s=180\r\ntopmost=1\r\n");
        foreach (string l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim(); if (k == "slot6") { if (System.Text.RegularExpressions.Regex.IsMatch(v, "^[a-z0-9-]{1,32}$")) Slot6 = v; continue; } if (k == "slot4") { if (System.Text.RegularExpressions.Regex.IsMatch(v, "^[a-z0-9-]{1,32}$")) Slot4 = v; continue; } double d; if (!double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) continue;
            if (k == "gamebar") GbOn = d > 0; else if (k == "central") CenOn = d > 0; else if (k == "central_idle") CenIdle = d; else if (k == "gamebar_idle") GbIdle = d; else if (k == "central_hold_s") CenHold = d; else if (k == "left_invert") Invert = d > 0; else if (k == "core_column") CoreCol = d > 0; else if (k == "arm_lift") ArmLift = (int)d; else if (k == "lanes") LanesOn = d > 0; else if (k == "lanes_pct") LanesPct = (int)d; else if (k == "lower") LowOn = d > 0; else if (k == "core") CoreOn = d > 0; else if (k == "controls_pct") CtlPct = (int)d; else if (k == "core_w") CoreW = (int)d; else if (k == "core_h") CoreH = (int)d; else if (k == "core_idle") CoreIdle = d; else if (k == "cluster_height") CluH = (int)d; else if (k == "cluster") CluOn = d > 0; else if (k == "dev_height") DevH = (int)d; else if (k == "dev_width") DevW = (int)d; else if (k == "devices") DevOn = d > 0; else if (k == "stack") StackOff = d <= 0; else if (k == "height") H = (int)d; else if (k == "gap") Gap = (int)d; else if (k == "semi_opacity") SemiSet = d; else if (k == "hold_s") HoldS = d; else if (k == "semi_s") SemiS = d; else if (k == "topmost") Topmost = d > 0; }
        if (File.Exists(Path.Combine(Root, "state", "constellation-quit"))) { try { File.Delete(Path.Combine(Root, "state", "constellation-quit")); } catch (Exception) { } Log("quit"); Application.Exit(); }
    }
    // the system widget = FanApp's layered window sitting at the position saved in widget.ini (its pop-up menus are
    // also FanApp layered windows, so match by position, cache the handle, and never follow a menu)
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    IntPtr widgetH = IntPtr.Zero; Rectangle lastWidget = Rectangle.Empty; DateTime wiAt = DateTime.MinValue; int wiX = int.MinValue, wiY = int.MinValue; double wiOpacity = 0.15;
    void ReadWidgetIni() {
        wiAt = DateTime.Now; try { foreach (string l in File.ReadAllLines(Path.Combine(Root, "state", "widget.ini"))) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i), v = l.Substring(i + 1).Trim(); int n;
            if (!int.TryParse(v, out n)) continue; if (k == "x") wiX = n; else if (k == "y") wiY = n; else if (k == "opacity") wiOpacity = Math.Max(0.05, Math.Min(1, n / 100.0)); } } catch (Exception) { }
    }
    DateTime enumAt = DateTime.MinValue;
    Rectangle FindWidget() {
        if ((DateTime.Now - wiAt).TotalSeconds > 5) ReadWidgetIni();
        RECT r;
        if (widgetH != IntPtr.Zero && IsWindow(widgetH) && IsWindowVisible(widgetH) && GetWindowRect(widgetH, out r)) {
            Rectangle cur = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            if (wiX == int.MinValue || (Math.Abs(cur.Left - wiX) <= 8 && Math.Abs(cur.Top - wiY) <= 8)) { lastWidget = cur; return cur; }
        }
        if ((DateTime.Now - enumAt).TotalSeconds < 2) return lastWidget;   // process/window enumeration is expensive: at most every 2 s (the Core hides the widget, so this path ran 30x/s per window)
        enumAt = DateTime.Now;
        widgetH = IntPtr.Zero; uint[] pids = Process.GetProcessesByName("FanApp").Select(p => (uint)p.Id).ToArray();
        if (pids.Length > 0) EnumWindows(delegate (IntPtr h, IntPtr l) { uint pid; GetWindowThreadProcessId(h, out pid); if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            if ((GetWindowLong(h, GWL_EXSTYLE) & WS_EX_LAYERED) == 0) return true; RECT rr; GetWindowRect(h, out rr);
            bool atPos = wiX != int.MinValue && Math.Abs(rr.L - wiX) <= 8 && Math.Abs(rr.T - wiY) <= 8;
            if (atPos) { widgetH = h; lastWidget = Rectangle.FromLTRB(rr.L, rr.T, rr.R, rr.B); return false; } return true; }, IntPtr.Zero);
        return lastWidget;   // menu open / widget briefly gone: stay where we were
    }
    // One clock for the whole stack: every stack window (strip, devices, cluster, plex, controls) shows the
    // same opacity at the same moment. Hovering the Core or any stack window keeps the stack open; after
    // hold_s at full, it drops to semi, and at hold_s + semi_s (60 s by default) it is fully transparent.
    static DateTime SharedHot = DateTime.MinValue, SharedAt = DateTime.MinValue, SharedWakeAt = DateTime.MinValue; static double SharedOp = 0, SharedTgt = 0;
    // Fade model (operator 01:15 PT): the Core is first in and last out, and slow; the stack reaches full strength and stays
    // there until it fades out, fully transparent by hold_s + semi_s (60 s). FULL stays just under 1.0 because WinForms drops the
    // layered style at exactly 1.0, which forces a window repaint (the "loading in" flash) every time it crosses that line.
    const double FULL = 0.996, STACK_OUT_S = 8, CORE_IN = 2.5, CORE_OUT = 0.08;   // stack out over ~8 s; core in ~0.4 s, out ~12 s
    static double CoreOp = 0;
    static double Ramp(double cur, double tgt, double dt, double up, double down) { double d = (tgt > cur ? up : down) * dt; return Math.Abs(tgt - cur) <= d ? tgt : cur + Math.Sign(tgt - cur) * d; }
    static double Toward(double cur, double tgt, double dt) { double sp = tgt > cur ? 5.0 : 1.4; double d = sp * dt; return Math.Abs(tgt - cur) <= d ? tgt : cur + Math.Sign(tgt - cur) * d; }   // time-based: in ~0.2 s, out ~0.7 s, same for every window
    DateTime myAt = DateTime.MinValue;
    // ---- Game quiet mode (operator 22:33 PT): while a heavy game runs, every widget except the MSFS panels is hidden AND its page is
    // suspended (WebView2 TrySuspend: no script, timers or compositing), and the shared clock drops from 30 Hz to 4 Hz.
    // Baseline 2026-12-11: the widget host used ~12.7 % CPU and ~17.6 % GPU idle on the desktop. Settings in state\constellation.ini:
    // game_quiet=1|0 (default 1), game_quiet_games=msfs,racer,starwright (ids from GAMES). state\constellation-quiet forces it (testing).
    static bool Quiet; static DateTime quietAt = DateTime.MinValue; static System.Windows.Forms.Timer Master; bool suspended;
    static void QuietScan() {
        if ((DateTime.Now - quietAt).TotalSeconds < 2) return; quietAt = DateTime.Now;
        bool on = true; string list = "msfs,racer,starwright";
        try { foreach (string l in File.ReadAllLines(Path.Combine(Root, "state", "constellation.ini"))) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim(); if (k == "game_quiet") on = v != "0"; else if (k == "game_quiet_games") list = v; } } catch (Exception) { }
        bool q = File.Exists(Path.Combine(Root, "state", "constellation-quiet"));
        if (on && !q) { var ids = list.Split(',').Select(x => x.Trim()).ToList(); foreach (var g in GAMES) if (ids.Contains(g[0])) foreach (string n in g[1].Split(',')) if (System.Diagnostics.Process.GetProcessesByName(n).Length > 0) { q = true; break; } }
        if (q == Quiet) return; Quiet = q; Log("game quiet " + (q ? "ON" : "off"));
        try { string fq = Path.Combine(Root, "state", "game-quiet.flag"); if (q) File.WriteAllText(fq, DateTime.Now.ToString("s")); else if (File.Exists(fq)) File.Delete(fq); } catch (Exception) { }   // DeckHost (static keys) and other engines read this
        if (Master != null) Master.Interval = q ? 250 : 33;
        foreach (var f in All.ToArray()) { try { f.SetQuiet(q && f.Role != 9 && f.Role != 10 && f.Role != 11); } catch (Exception e) { Log("quiet " + f.Role + ": " + e.Message); } }
    }
    void SetQuiet(bool q) {
        if (CW == null || q == suspended) return; suspended = q;
        if (q) { wantOp = 0; Opacity = 0; if (wv != null) wv.Visible = false; if (satinBase != null) satinBase.IsVisible = false; var t = CW.TrySuspendAsync(); }
        else { if (wv != null) wv.Visible = true; if (satinBase != null) satinBase.IsVisible = true; try { CW.Resume(); } catch (Exception) { } }
    }
    void Step() {
        if ((DateTime.Now - cfgAt).TotalSeconds > 10) ReadCfg();
        if (Quiet && Role != 9 && Role != 10 && Role != 11) { wantOp = 0; op = 0; return; }
        if (Role == 11) { StepWheel(); return; }
        if (Role == 7) { StepCentral(); return; }
        if (Role == 8) { StepGames(); return; }
        if (Role == 9) { StepMsfs(); return; }
        if (Role == 10) { StepSbd(); return; }
        Rectangle w = FindWidget();
        if (CoreOn) { if (Role == 5 && widgetH != IntPtr.Zero && (hiddenH == IntPtr.Zero || IsWindowVisible(widgetH))) { hiddenH = widgetH; ShowWindow(hiddenH, 0); }   // 15:59 PT: hide it again whenever it reappears   // the Core takes the old widget's place (SW_HIDE; core=0 shows it again)
                      if (wiX != int.MinValue) w = new Rectangle(wiX, wiY, CoreW, CoreH); }
        else if (Role == 5 && hiddenH != IntPtr.Zero) { ShowWindow(hiddenH, 8); hiddenH = IntPtr.Zero; }
        Rectangle scr = w.IsEmpty ? Screen.AllScreens.OrderBy(s => s.Bounds.Width).First().Bounds : Screen.FromRectangle(w).Bounds;   // portrait = the narrow screen
        if (Invert && CoreOn) w = new Rectangle(scr.Left + Gap, scr.Top + Gap, CoreW, CoreH);   // lay out as usual from the top-left, then turn it 180 degrees
        int x = w.IsEmpty ? scr.Left + Gap : w.Right + Gap, y = w.IsEmpty ? scr.Top + Gap : w.Top;
        int hh = H > 0 ? H : (w.IsEmpty ? 260 : Math.Max(200, w.Height));   // height 0 = match the system widget
        Rectangle stripR = new Rectangle(x, y, Math.Max(400, scr.Right - x - Gap), hh), want = stripR;
        Rectangle devR = new Rectangle(scr.Left + Gap, stripR.Bottom + Gap, DevW > 0 ? Math.Min(DevW, scr.Width - 2 * Gap) : scr.Width - 2 * Gap, DevH);   // full width: uses the space under the Core
        if (Role == 1) want = devR;
        Rectangle cluR = Rectangle.Empty; { int cy = (DevOn ? devR.Bottom : stripR.Bottom) + Gap; int ch = CluH > 0 ? CluH : scr.Bottom - Gap - cy; cluR = new Rectangle(scr.Left + Gap, cy, scr.Width - 2 * Gap, Math.Max(200, ch)); }
        if (Role == 2) want = cluR;
        int ly = (CluOn ? cluR.Bottom : devR.Bottom) + Gap, lh = Math.Max(200, scr.Bottom - Gap - ly), cw = (scr.Width - 3 * Gap) * CtlPct / 100;
        Rectangle ctlR = new Rectangle(scr.Left + Gap, ly, cw, lh), plxR = new Rectangle(ctlR.Right + Gap, ly, scr.Right - Gap - ctlR.Right - Gap, lh);
        Rectangle lanR = Rectangle.Empty;
        if (LanesOn && Slot4 == "off") { lanR = new Rectangle(ctlR.X, ly, cw, lh); ctlR = Rectangle.Empty; }   // 15:38 PT: Lanes + Forge are one multi-page widget (slot6)
        else if (LanesOn) { int lnh = Math.Max(240, (lh - Gap) * LanesPct / 100); lanR = new Rectangle(ctlR.X, ly, cw, lnh); ctlR = new Rectangle(ctlR.X, lanR.Bottom + Gap, cw, Math.Max(160, ly + lh - lanR.Bottom - Gap)); }
        if (Role == 3) want = plxR; if (Role == 4) want = ctlR.IsEmpty ? new Rectangle(-1200, -740, 400, 300) : ctlR; if (Role == 6) want = lanR.IsEmpty ? new Rectangle(-1200, -740, 400, 300) : lanR; if (Role == 5) want = w.IsEmpty ? new Rectangle(scr.Left + Gap, scr.Top + Gap, CoreW, CoreH) : w;
        if (Invert) { Rectangle S = scr; Func<Rectangle, Rectangle> F = r => r.IsEmpty || (r.X == -1200 && r.Y == -740) ? r : new Rectangle(S.Left + S.Right - r.Right, S.Top + S.Bottom - r.Bottom, r.Width, r.Height);
            stripR = F(stripR); devR = F(devR); cluR = F(cluR); ctlR = F(ctlR); plxR = F(plxR); lanR = F(lanR); w = F(w); want = F(want);
            if (CoreOn && !w.IsEmpty) {   // the Core hugs the bezel; its arm climbs to the dock's top edge on the main monitor
                Rectangle pri = Screen.PrimaryScreen.Bounds; int armTop = Math.Max(scr.Top, pri.Bottom - 48 - ArmLift), cardX = scr.Right - CoreW;
                Rectangle core = new Rectangle(cardX, w.Y, CoreW, w.Height); bool arm = scr.Right == pri.Left && armTop < core.Y;
                // 15:50 PT: the alerts column starts ~3 mm (13 px) above the dock port; above it the devices widget keeps its full width
                int top = arm ? armTop : core.Y;   // operator 16:34 PT: the column starts exactly at the dock's top edge (arm_lift 8 = bar height 56 - 48)
                NotchW = CoreCol && arm && top < devR.Bottom ? CoreW + Gap : 0; NotchH = NotchW > 0 ? devR.Bottom - (top - Gap) : 0;
                Rectangle coreArm = arm ? new Rectangle(cardX, top, CoreW, core.Bottom - top) : core;
                if (Role == 5) { ArmPx = arm ? core.Y - top : 0; PortPx = arm ? armTop - top : 0; want = coreArm; }
                stripR = new Rectangle(stripR.X, stripR.Y, Math.Max(400, cardX - Gap - stripR.X), stripR.Height); if (Role == 0) want = stripR;   // ce 2026-12-15 operator 15:00 PT: one 8 px gap to the Core (was 16)
                w = coreArm; } }
        if (Role == 12) { want = scr; ColumnNecks(scr, stripR, devR, cluR, ctlR, plxR, lanR, w); }
        if (want != lastBounds) { lastBounds = want; SetWindowPos(Handle, Topmost ? HWND_TOPMOST : HWND_BOTTOM, want.X, want.Y, want.Width, want.Height, 0x0010); Region = Satin ? SatinRect(want) : Region.FromHrgn(CreateRoundRectRgn(0, 0, want.Width + 1, want.Height + 1, 28, 28)); if (Role == 12) { neckKey = null; Region = new Region(Rectangle.Empty); }
            if (Role == 1 && NotchW > 0 && NotchH > 0) { var rg = Satin ? new Region(new Rectangle(0, 0, want.Width, want.Height)) : Region.FromHrgn(CreateRoundRectRgn(0, 0, want.Width + 1, want.Height + 1, 28, 28)); rg.Exclude(new Rectangle(want.Width - NotchW, want.Height - NotchH, NotchW + 1, NotchH + 1)); Region = rg; }
            if (Role == 5 && ArmPx > 0 && !CoreCol) { var rg = Region.FromHrgn(CreateRoundRectRgn(0, ArmPx, want.Width + 1, want.Height + 1, 28, 28)); rg.Union(Region.FromHrgn(CreateRoundRectRgn(want.Width - 44, 0, want.Width + 28, ArmPx + 30, 28, 28))); Region = rg; }
            Navigate(); }
        POINT p; GetCursorPos(out p); Point c = new Point(p.X, p.Y);
        bool over = OverUs(c);   // the window actually under the cursor is one of ours (a normal window on top does not reveal anything)
        bool onWidget = over && !w.IsEmpty && w.Contains(c), onMe = over && op > 0.02 && Bounds.Contains(c);
        if (!onWidget) onWidget = over && SharedOp > 0.02 && (stripR.Contains(c) || devR.Contains(c) || cluR.Contains(c) || ctlR.Contains(c) || plxR.Contains(c) || lanR.Contains(c));   // once the stack is fully transparent only the Core (primary) reveals it   // the dashboard stack shows and hides together
        if ((Role == 1 && !DevOn) || (Role == 2 && !CluOn) || ((Role == 3 || Role == 4 || Role == 6) && !LowOn) || (Role == 6 && !LanesOn) || (Role == 5 && !CoreOn)) { onWidget = onMe = false; }
        DateTime now = DateTime.Now;
        if ((onWidget || onMe || (Role == 5 && CoreOn && Bounds.Contains(c))) && (SharedOp > 0.5 || CoreOp > 0.5)) SharedHot = now;   // operator 16:46 PT: hovering only keeps it open; it appears when the dock's bridge connects (B:1)
        if ((now - peekAt).TotalMilliseconds > 500) { peekAt = now; string pk = Path.Combine(Root, "state", "constellation-peek"); try { if (File.Exists(pk) && (now - File.GetLastWriteTime(pk)).TotalSeconds < 6) SharedHot = now; } catch (Exception) { } }   // deck / tooling: show it now (expires, never deleted)
        double sdt = Math.Min(0.25, (now - SharedAt).TotalSeconds);
        if (sdt >= 0.02) { SharedAt = now; double idle = (now - SharedHot).TotalSeconds;   // whichever window ticks first advances the shared fade
            double full = Math.Max(1, HoldS + SemiS - STACK_OUT_S);   // full strength, then an 8 s fade that ends at hold_s + semi_s
            double st = SharedHot == DateTime.MinValue ? 0 : idle < full ? FULL : 0;
            if (CoreOn && st > 0 && SharedOp < 0.01 && CoreOp < 0.6) st = 0;   // the Core leads: the stack starts once the Core is mostly in
            if (st > 0 && SharedTgt == 0) SharedWakeAt = SharedOp < 0.05 ? now : DateTime.MinValue;   // staggered section open only from rest
            SharedTgt = st;
            SharedOp = Ramp(SharedOp, st, sdt, 4.0, FULL / STACK_OUT_S); }
        double dt = Math.Min(0.25, myAt == DateTime.MinValue ? 0.04 : (now - myAt).TotalSeconds); myAt = now;
        bool off = (MsfsLeft && Role != 5) || (StackOff && Role != 5) || (Role == 4 && Slot4 == "off") || (Role == 1 && !DevOn) || (Role == 2 && !CluOn) || ((Role == 3 || Role == 4 || Role == 6) && !LowOn) || (Role == 6 && !LanesOn) || (Role == 5 && !CoreOn);
        if (Role == 5 && BumpAt > bumpSeen) { bumpSeen = BumpAt; SharedHot = now; try { if (CW != null) CW.PostWebMessageAsString("bump"); } catch (Exception) { } }
        if (Role == 5) { bool stackUp = SharedOp > 0.005 || (SharedHot != DateTime.MinValue && (now - SharedHot).TotalSeconds < Math.Max(1, HoldS + SemiS - STACK_OUT_S));
            target = CoreOn ? (((onMe || onWidget) && op > 0.5) || stackUp ? FULL : CoreIdle) : 0;   // last out: holds full until the whole stack has gone
            op = Ramp(op, target, dt, CORE_IN, CORE_OUT); CoreOp = op; }
        else if (off) op = 0;
        else if (SharedTgt > 0 && SharedWakeAt != DateTime.MinValue) {   // Codex portrait choreography: sections open in order, 40 ms stagger, 350 ms ease-out
            int idx = Role == 0 ? 0 : Role == 1 ? 1 : Role == 2 ? 2 : Role == 6 ? 4 : Role == 3 ? 5 : Role == 12 ? 8 : 6;
            // 15:50 PT: the sections deploy out of the Core's corner (70 ms stagger, 420 ms ease-out, sliding 48 px) instead of just appearing
            double k = Math.Max(0, Math.Min(1, ((now - SharedWakeAt).TotalMilliseconds - idx * 60) / 480.0)); wakeE = 1 - Math.Pow(1 - k, 4); double kf = Math.Min(1, k * 1.5); op = FULL * (1 - (1 - kf) * (1 - kf)); }   // ce 2026-12-15 operator 15:17 PT: 60 ms stagger, 480 ms quartic landing; fade done in the first two thirds
        else { op = SharedOp; wakeE = 1; }
        // operator 17:45 PT: a visible link between the Core and its stack. Core and Devices (the section it rises through) draw the seam.
        if (Role == 5 && CW != null) { string cm = ColumnMode(); if (cm != colSent || (now - colSentAt).TotalSeconds > 5) { colSent = cm; colSentAt = now; try { CW.PostWebMessageAsString("colmode:" + cm); } catch (Exception) { } } }
        if ((Role == 1 || Role == 5) && CW != null) { int sk = SharedOp > 0.5 ? 1 : 0; if (sk != stackSent || (now - stackSentAt).TotalSeconds > 5) { stackSent = sk; stackSentAt = now; try { CW.PostWebMessageAsString("stack:" + sk); } catch (Exception) { } } }
        wantOp = op;
        if (Role != 5 && Role != 12 && !lastBounds.IsEmpty) { int slide = (int)Math.Round((1 - wakeE) * (Role == 2 || Role == 3 || Role == 6 ? 28 : 40)); if (slide != slideOff) { slideOff = slide; int sg = Invert ? 1 : -1;
            SetWindowPos(Handle, IntPtr.Zero, lastBounds.X + sg * slide, lastBounds.Y + sg * slide, 0, 0, 0x0001 | 0x0004 | 0x0010); } }
        if (Role == 5 && CoreOn && op > 0.5 && Bounds.Contains(c) && (DateTime.Now - peekW).TotalMilliseconds > 1000) { peekW = DateTime.Now; try { File.WriteAllText(Path.Combine(Root, "state", "constellation-peek"), "core"); } catch (Exception) { } }   // hovering the Core opens the stack
    }
    double wantOp; int stackSent = -1; DateTime stackSentAt = DateTime.MinValue;
    // ---- ce 2026-12-15 operator 15:17 PT: satin hosting. The portrait (services) windows host WebView2 through a DirectComposition
    // visual (CoreWebView2CompositionController) in a WS_EX_NOREDIRECTIONBITMAP window, so the page's own antialiased satin edge
    // reaches the desktop with real per-pixel alpha. The window region becomes a plain rectangle (no stair-stepped corners), the
    // fade travels to the page as "APOP:<opacity>", input is forwarded with SendMouseInput. Off switch: satin=0 in constellation.ini.
    // (SDK 1.0.2210: the composition wrapper does not derive from CoreWebView2Controller; both wrap the same native object.)
    readonly bool Satin; CoreWebView2CompositionController satinCtl; CoreWebView2Controller satinBase; object satinDev, satinTarget, satinVisual; IntPtr satinCursor = IntPtr.Zero; bool satinTracking; double satinOp = 0; Region satinKeep;
    CoreWebView2 CW { get { return satinBase != null ? satinBase.CoreWebView2 : (wv != null ? wv.CoreWebView2 : null); } }
    static bool SatinWanted(int role) { if (!(role <= 6 || role == 12)) return false; try { string f = Path.Combine(Root, "state", "constellation.ini"); if (File.Exists(f)) foreach (string l in File.ReadAllLines(f)) if (l.Trim() == "satin=0") return false; } catch (Exception) { } return true; }
    public new double Opacity { get { return Satin ? satinOp : base.Opacity; } set { if (!Satin) { base.Opacity = value; return; } double v = Math.Max(0, Math.Min(1, value)); if (Math.Abs(v - satinOp) < 0.002 && v != 0 && v != 1) return; satinOp = v; try { if (CW != null) CW.PostWebMessageAsString("APOP:" + v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)); } catch (Exception) { } } }
    Region SatinRect(Rectangle want) { return new Region(new Rectangle(0, 0, want.Width, want.Height)); }
    [ComImport, Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDCompDevice { void Commit(); void WaitForCommitCompletion(); void GetFrameStatistics(IntPtr s); void CreateTargetForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, [MarshalAs(UnmanagedType.IUnknown)] out object target); void CreateVisual([MarshalAs(UnmanagedType.IUnknown)] out object visual); }
    [ComImport, Guid("eacdd04c-117e-4e17-88f4-d1b12b0e3d89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDCompTarget { void SetRoot([MarshalAs(UnmanagedType.IUnknown)] object visual); }
    [DllImport("dcomp.dll")] static extern int DCompositionCreateDevice2(IntPtr renderingDevice, [In] ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object device);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr h); [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr h); [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [StructLayout(LayoutKind.Sequential)] struct TRACKME { public int cbSize; public int dwFlags; public IntPtr hwnd; public int hover; } [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACKME t);
    async Task SatinInit(CoreWebView2Environment env) {
        Guid iid = typeof(IDCompDevice).GUID; object dev; int hr = DCompositionCreateDevice2(IntPtr.Zero, ref iid, out dev); if (hr != 0) throw new Exception("DCompositionCreateDevice2 0x" + hr.ToString("X"));
        satinDev = dev; var d = (IDCompDevice)dev; object target, visual; d.CreateTargetForHwnd(Handle, true, out target); d.CreateVisual(out visual); ((IDCompTarget)target).SetRoot(visual); satinTarget = target; satinVisual = visual;
        var cc = await env.CreateCoreWebView2CompositionControllerAsync(Handle);
        var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        object raw = typeof(CoreWebView2CompositionController).GetField("_rawNative", bf).GetValue(cc);
        satinBase = (CoreWebView2Controller)Activator.CreateInstance(typeof(CoreWebView2Controller), bf | System.Reflection.BindingFlags.Public, null, new object[] { raw }, null);
        cc.RootVisualTarget = visual; satinBase.DefaultBackgroundColor = Color.FromArgb(0, 0, 0, 0); satinBase.ShouldDetectMonitorScaleChanges = false; satinBase.RasterizationScale = DeviceDpi / 96.0;
        satinCtl = cc; SatinBounds(); satinBase.IsVisible = true; d.Commit();
        cc.CursorChanged += delegate { try { satinCursor = cc.Cursor; } catch (Exception) { } };
        string css = Role == 12 ? "" : "html:not(#__satin_x),html:not(#__satin_x) body:not(#__satin_x){background:transparent!important}#__satinbg{position:fixed;inset:1px;border-radius:21px;z-index:-2147483647;pointer-events:none}.axis-widget-material{background:transparent!important}";
        await CW.AddScriptToExecuteOnDocumentCreatedAsync("(()=>{if(window!==window.top)return;let v='0';const ap=()=>{const r=document.documentElement;if(r)r.style.opacity=v};ap();try{chrome.webview.addEventListener('message',e=>{if(typeof e.data==='string'&&e.data.startsWith('APOP:')){v=e.data.slice(5);ap()}})}catch(_){}" +
            (css == "" ? "" : "const go=()=>{if(document.getElementById('__satin'))return;const b=document.body,h=document.documentElement;if(!b)return;const pick=el=>{const c=getComputedStyle(el);return(c.backgroundImage&&c.backgroundImage!=='none')||(c.backgroundColor&&c.backgroundColor!=='rgba(0, 0, 0, 0)'&&c.backgroundColor!=='transparent')?c:null};const c=pick(b)||pick(h);const bg=document.createElement('div');bg.id='__satinbg';bg.style.backgroundColor='rgba(18, 14, 34, 0.96)';if(c){if(c.backgroundColor!=='rgba(0, 0, 0, 0)')bg.style.backgroundColor=c.backgroundColor;bg.style.backgroundImage=c.backgroundImage;bg.style.backgroundSize=c.backgroundSize;bg.style.backgroundPosition=c.backgroundPosition;bg.style.backgroundRepeat=c.backgroundRepeat}b.prepend(bg);const st=document.createElement('style');st.id='__satin';st.textContent=" + Js(css) + ";(document.head||h).appendChild(st)};if(document.readyState!=='loading')go();else document.addEventListener('DOMContentLoaded',go);") +
            "document.addEventListener('DOMContentLoaded',ap)})();");
        Log("satin hosting on"); }
    void SatinBounds() { if (satinBase == null) return; try { satinBase.Bounds = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height); } catch (Exception) { } }
    bool SatinMouse(ref Message m) { int msg = m.Msg;
        if (msg == 0x20 && ((int)(long)m.LParam & 0xFFFF) == 1 && satinCursor != IntPtr.Zero) { SetCursor(satinCursor); m.Result = (IntPtr)1; return true; }
        if (!((msg >= 0x200 && msg <= 0x20E) || msg == 0x2A3)) return false;
        long wp = (long)m.WParam, lp = (long)m.LParam; uint data = 0; Point pt = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
        if (msg == 0x20A || msg == 0x20E) { data = unchecked((uint)(int)(short)((wp >> 16) & 0xFFFF)); pt = PointToClient(pt); } else if (msg >= 0x20B && msg <= 0x20D) data = (uint)((wp >> 16) & 0xFFFF);
        var vk = (CoreWebView2MouseEventVirtualKeys)(int)(wp & 0xFFFF);
        if (msg == 0x2A3) { satinTracking = false; pt = Point.Empty; vk = CoreWebView2MouseEventVirtualKeys.None; }
        else if (msg == 0x200 && !satinTracking) { var t = new TRACKME { cbSize = Marshal.SizeOf(typeof(TRACKME)), dwFlags = 0x2, hwnd = Handle }; TrackMouseEvent(ref t); satinTracking = true; }
        if (msg == 0x201 || msg == 0x204 || msg == 0x207 || msg == 0x20B) SetCapture(Handle); else if (msg == 0x202 || msg == 0x205 || msg == 0x208 || msg == 0x20C) ReleaseCapture();
        try { satinCtl.SendMouseInput((CoreWebView2MouseEventKind)msg, vk, data, pt); } catch (Exception e) { Log("satin input: " + e.Message); }
        m.Result = IntPtr.Zero; return true; }
    // ---- ce 2026-12-15 operator 15:00 PT: the services column as one connected piece, with modes like the game bar ----
    // DEPLOYED = every section; COMPACT = strip + Core (devices, cluster and the top band tucked away); HIDDEN = the Core alone.
    // The choice lives in constellation.ini (devices / cluster / lower / stack) so it survives restarts.
    static bool StackOff = false; string colSent = null; DateTime colSentAt = DateTime.MinValue; string neckKey = null;
    string ColumnMode() { if (StackOff) return "hide"; if (DevOn && CluOn && LowOn) return "deploy"; if (!DevOn && !CluOn && !LowOn) return "compact"; return "custom"; }
    void SetColumnMode(string m) {
        string[] keys = { "devices", "cluster", "lower", "stack" }; string[] vals;
        if (m == "deploy") vals = new[] { "1", "1", "1", "1" }; else if (m == "compact") vals = new[] { "0", "0", "0", "1" }; else if (m == "hide") vals = new[] { "0", "0", "0", "0" }; else return;
        try { string f = Path.Combine(Root, "state", "constellation.ini"); var lines = File.Exists(f) ? File.ReadAllLines(f).ToList() : new System.Collections.Generic.List<string>();
            if (File.Exists(f)) File.Copy(f, f + ".prev-colmode", true);
            for (int i = 0; i < keys.Length; i++) { int at = lines.FindIndex(l => l.Trim().StartsWith(keys[i] + "=")); if (at >= 0) lines[at] = keys[i] + "=" + vals[i]; else lines.Add(keys[i] + "=" + vals[i]); }
            File.WriteAllLines(f, lines.ToArray()); } catch (Exception e) { Log("colmode: " + e.Message); return; }
        foreach (var w in All) w.cfgAt = DateTime.MinValue; SharedHot = DateTime.Now; Log("column mode " + m); }
    // Glass necks across the 8 px gaps between neighbouring sections (the game zone's bridge language). The frame window sits beneath
    // the sections and its region is exactly the necks, so nothing else on the screen is covered and clicks pass through.
    void ColumnNecks(Rectangle scr, Rectangle stripR, Rectangle devR, Rectangle cluR, Rectangle ctlR, Rectangle plxR, Rectangle lanR, Rectangle core) {
        var parts = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, Rectangle>>();
        Action<string, Rectangle, bool> add = (id, r, on) => { if (on && !r.IsEmpty && r.Width > 0 && r.Height > 0 && scr.Contains(r.Location)) parts.Add(new System.Collections.Generic.KeyValuePair<string, Rectangle>(id, r)); };
        add("strip", stripR, true);
        if (DevOn) { if (NotchW > 0 && NotchH > 0) { add("dev", new Rectangle(devR.X, devR.Y, devR.Width - NotchW, devR.Height), true); add("dev", new Rectangle(devR.X, devR.Y, devR.Width, devR.Height - NotchH), true); } else add("dev", devR, true); }
        add("clu", cluR, CluOn); add("ctl", ctlR, LowOn && Slot4 != "off"); add("plx", plxR, LowOn); add("lan", lanR, LowOn && LanesOn); add("core", core, CoreOn);
        var necks = new System.Collections.Generic.List<Rectangle>(); const int T = 26;
        for (int i = 0; i < parts.Count; i++) for (int j = 0; j < parts.Count; j++) { if (i == j || parts[i].Key == parts[j].Key) continue; Rectangle a = parts[i].Value, b = parts[j].Value;
            int gy = b.Top - a.Bottom, gx = b.Left - a.Right;
            if (gy > 0 && gy <= Gap + 2) { int l = Math.Max(a.Left, b.Left), r = Math.Min(a.Right, b.Right); if (r - l >= 60) { foreach (double f in (r - l >= 900 ? new[] { .25, .75 } : new[] { .5 })) { int cx = l + (int)((r - l) * f); necks.Add(new Rectangle(cx - T / 2, a.Bottom - 1, T, gy + 2)); } } }
            if (gx > 0 && gx <= Gap + 2) { int t = Math.Max(a.Top, b.Top), bt = Math.Min(a.Bottom, b.Bottom); if (bt - t >= 60) { int cy = t + (bt - t) / 2; necks.Add(new Rectangle(a.Right - 1, cy - T / 2, gx + 2, T)); } } }
        var dedup = necks.Distinct().ToList(); string key = string.Join(";", dedup.Select(n => (n.X - scr.X) + "," + (n.Y - scr.Y) + "," + n.Width + "," + n.Height)) + "|" + (Opacity > 0 ? 1 : 0);
        if (key == neckKey || !IsHandleCreated) return; neckKey = key;
        var rg = new Region(Rectangle.Empty); foreach (var n in dedup) rg.Union(new Rectangle(n.X - scr.X, n.Y - scr.Y, n.Width, n.Height)); Region = rg;
        try { if (CW != null) CW.PostWebMessageAsString("necks:[" + string.Join(",", dedup.Select(n => "[" + (n.X - scr.X) + "," + (n.Y - scr.Y) + "," + n.Width + "," + n.Height + "]")) + "]"); } catch (Exception) { } }
    // ---- Role 7: central monitor (Sunburst clock + wedges + cards). Own primary: the clock rests at CenIdle, wakes on hover.
    // The page tells us exactly what it draws ("R:" polygons in 3440x1440 logical px); the window region follows it, so the
    // desktop shows through everywhere else (gutters included). "H:1" = hide (Game Space / overnight).
    // operator 15:21 PT: the dock fades too (central_idle, after central_hold_s), separately from the game bar (gamebar_idle);
    // left_invert=1 puts the Core in the bottom corner next to the main monitor with an arm up to the dock ("B:1" = the dock bumped it).
    double GbIdle = 0.05, CenHold = 8; static bool Invert = false, CoreCol = false; int ArmPx = 0, PortPx = 0, ArmLift = 20; static int NotchW = 0, NotchH = 0; int slideOff = 0; double wakeE = 1; string Slot6 = "lanes"; static DateTime BumpAt = DateTime.MinValue, GbBumpAt = DateTime.MinValue; DateTime bumpSeen = DateTime.MinValue;   // 15:38 PT: core_column = the Core's column rises through the devices row (alerts + notifications live there); arm_lift = px above the dock top
    bool cenPin = false; bool CenOn = true, cenHide = false, cenAwake = true; double CenIdle = 0.05; DateTime cenHot = DateTime.MinValue; System.Drawing.Drawing2D.GraphicsPath cenPath; string cenPending; Rectangle cenScr = Rectangle.Empty;
    void OnPageMsg(string m) {
        if (m == null) return;
        if (Role == 8 && (m == "GQ" || m == "GF" || m.StartsWith("GP:") || m.StartsWith("GR:"))) { GamePinMsg(m); return; }   // ce 2026-12-15 operator 13:17 PT: game shelf pins
        if (Role == 12 && m == "NQ") { neckKey = null; return; }   // the column page asks for its necks after it loads
        if (Role == 5 && m.StartsWith("SM:")) { SetColumnMode(m.Substring(3)); return; }   // ce 2026-12-15 operator 15:00 PT: services column modes
        if (m == "Q:0" && Role == 11) { WheelShow(false); return; }
        if (m.StartsWith("H:")) { cenHide = m == "H:1"; return; }
        if (m == "W:1" || m == "W:0") { cenPin = m == "W:1"; return; }
        if (m == "P:1" || m == "P:0") { gbPin = m == "P:1"; return; }   // operator 19:31 PT: a game-zone flyout / stream panel / menu / drag keeps the game dock deployed   // operator 17:09 PT: an open workspace keeps the main display awake (you read it without moving the mouse)
        // operator 15:30 PT: dock pads. "B:1" = left pad (left monitor Core + stack), "G:1" = right pad (game bar), "A:1" = the pad under the clock (all).
        if (m == "G:1" || m == "A:1") GbBumpAt = DateTime.Now;
        if (m == "G:1") return;
        if (m == "B:1" || m == "A:1") { BumpAt = DateTime.Now; try { File.WriteAllText(Path.Combine(Root, "state", "constellation-peek"), "dock"); } catch (Exception) { } return; }
        if (m.StartsWith("R:")) { cenPending = m.Substring(2); if (Role == 7) ApplyRegion(); else if (Role == 8) ApplyRegionW(2560); return; }
        // operator 14:15 PT dock launcher: the app search box needs keyboard focus. "K:1" lets this window activate while the
        // search box is focused; "K:0" restores no-activate so the widgets never steal focus otherwise.
        if (m == "K:1" || m == "K:0") { try { int ex = GetWindowLong(Handle, GWL_EXSTYLE); SetWindowLong(Handle, GWL_EXSTYLE, m == "K:1" ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE); if (m == "K:1") { Activate(); if (wv != null) wv.Focus(); } } catch (Exception ex2) { Log("K: " + ex2.Message); } }
    }
    // ---- game shelf pins (ce 2026-12-15, operator 13:17 PT). The game bar page sends "GQ" (list), "GP:<appid>:1|0" (pin/unpin) and
    // "GR:<appid>" (play). Only games installed in Steam can be pinned or started; the list lives in fan\state\pinned-games.txt
    // (user order, at most 24). The reply is "APGP1:{"pins":[...],"error":...}". DeckHost owns /constellation/* but cannot be rebuilt
    // here (see DECK-RUST-1), so this rides the widget host's page channel.
    static readonly object gpLock = new object();
    static string GpFile { get { return Path.Combine(Root, "state", "pinned-games.txt"); } }
    static System.Collections.Generic.List<string> GpRead() { try { return File.ReadAllLines(GpFile).Select(l => l.Trim()).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^\d{1,10}$")).Distinct().ToList(); } catch (Exception) { return new System.Collections.Generic.List<string>(); } }
    static bool SteamGameInstalled(string id) {
        try { string root = null; using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) root = k == null ? null : k.GetValue("SteamPath") as string;
            if (string.IsNullOrEmpty(root)) return false; root = root.Replace('/', '\\'); var libs = new System.Collections.Generic.List<string> { root };
            string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf)) foreach (System.Text.RegularExpressions.Match mm in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(mm.Groups[1].Value.Replace("\\\\", "\\"));
            foreach (string l in libs) if (File.Exists(Path.Combine(l, "steamapps", "appmanifest_" + id + ".acf"))) return true; } catch (Exception) { }
        return false; }
    void GamePinMsg(string m) { ThreadPool.QueueUserWorkItem(_ => { string err = null;
        try {
            if (m.StartsWith("GP:")) { string[] p = m.Substring(3).Split(':'); string id = p[0]; bool on = p.Length > 1 && p[1] == "1";
                if (!System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d{1,10}$")) err = "bad appid";
                else if (on && !SteamGameInstalled(id)) err = "not an installed Steam game";
                else lock (gpLock) { var l = GpRead(); l.Remove(id); if (on) { if (l.Count >= 24) err = "the shelf holds 24 games"; else l.Add(id); }
                    if (err == null) { Directory.CreateDirectory(Path.GetDirectoryName(GpFile)); File.WriteAllLines(GpFile, l.ToArray()); } } }
            else if (m.StartsWith("GR:")) { string id = m.Substring(3);
                if (!System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d{1,10}$") || !SteamGameInstalled(id)) err = "not an installed Steam game";
                else Process.Start(new ProcessStartInfo("steam://rungameid/" + id) { UseShellExecute = true }); }
            else if (m == "GF") Process.Start(new ProcessStartInfo("steam://open/friends") { UseShellExecute = true });   // ce 2026-12-15 operator 13:36 PT: party up opens the Steam friends list to invite
        } catch (Exception ex) { err = ex.Message; }
        string reply = "APGP1:{\"pins\":[" + string.Join(",", GpRead().Select(x => "\"" + x + "\"")) + "]" + (err != null ? ",\"error\":" + Js(err) : "") + "}";
        try { BeginInvoke((Action)(() => { try { if (CW != null) CW.PostWebMessageAsString(reply); } catch (Exception) { } })); } catch (Exception) { } }); }
    void ApplyRegion() { string message=cenPending;cenPending=null;if(message!=null)ApplyPolygonRegion(message,3440); }
    // ce 2026-12-15 (operator 02:22 tooltip tearing): ack every applied cut-out so the page shows an overhanging tooltip only after its cut-out exists.
    // The ack carries a fingerprint of the applied polygons (sum of floored coordinates + 7919*count, mod 1e9+7) so the page knows WHICH cut-out landed.
    void RegionAck(double[][] polygons) { try { long t = 0; foreach (var v in polygons) foreach (double d in v) t += (long)Math.Floor(d); t += 7919L * polygons.Length; const long M = 1000000007L; long fp = ((t % M) + M) % M; if (CW != null) CW.PostWebMessageAsString("APRG1:" + fp.ToString(System.Globalization.CultureInfo.InvariantCulture)); } catch (Exception) { } }
    // ---- Role 8: right-monitor game bar (Split Deck). Bar = its own primary (rests at 5%); a game's flyout only while its process runs.
    // We read process presence + local save/mod files and post them to the page; nothing is hooked or injected into any game.
    string Slot4 = "controls";   // operator 13:48 PT: controls moved to central; slot4=forge fills the left lower slot
    int GbPy = 1137; bool GbOn = true; DateTime gbHot = DateTime.MinValue, gbScanAt = DateTime.MinValue, gbFileAt = DateTime.MinValue, gbTick = DateTime.MinValue; bool gbAwake = true; bool gbPin = false, gbApp = false;
    System.Collections.Generic.Dictionary<string, double> gbToday = new System.Collections.Generic.Dictionary<string, double>(); string gbDay = ""; string gbFiles = "{}";
    // operator 18:57 PT (game zone B): today's play sessions for the timeline rail, and 7 days of per-game time for the week chart. Local files only.
    System.Collections.Generic.Dictionary<string, long> gbStart = new System.Collections.Generic.Dictionary<string, long>(); System.Collections.Generic.List<string> gbSess = new System.Collections.Generic.List<string>(); string gbWeek = "{}"; DateTime gbWeekAt = DateTime.MinValue;
    // ce 2026-12-15 operator 13:36 PT: the week widget's stat modes need the last 6 days of sessions (time of day, streaks), and the friends
    // overlay reads state\steam-friends.json (written by tools\steam-friends; validated + re-serialized here so a bad file can't break the page).
    string gbWsess = "[]", gbFriends = "null";
    string GbWsessJson() { var l = new System.Collections.Generic.List<string>(); for (int i = 6; i >= 1; i--) { string d = DateTime.Now.Date.AddDays(-i).ToString("yyyy-MM-dd");
            try { string f = Path.Combine(Root, "state", "gamesessions-" + d + ".txt"); if (File.Exists(f)) foreach (string ln in File.ReadAllLines(f)) if (System.Text.RegularExpressions.Regex.IsMatch(ln, "^[a-z0-9]+,[0-9]+,[0-9]+$")) { string[] q = ln.Split(','); l.Add("[\"" + q[0] + "\"," + q[1] + "," + q[2] + "]"); } } catch (Exception) { } }
        return "[" + string.Join(",", l.ToArray()) + "]"; }
    string GbFriendsJson() { try { string f = Path.Combine(Root, "state", "steam-friends.json"); if (!File.Exists(f) || new FileInfo(f).Length > 1500000) return "null";
            var js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 4000000 }; object o = js.DeserializeObject(File.ReadAllText(f)); return o is System.Collections.Generic.Dictionary<string, object> ? js.Serialize(o) : "null"; } catch (Exception) { return "null"; } }
    string GbWeekJson() { var sb = new System.Text.StringBuilder("{"); bool f1 = true; for (int i = 6; i >= 0; i--) { string d = DateTime.Now.Date.AddDays(-i).ToString("yyyy-MM-dd"); sb.Append((f1 ? "" : ",") + "\"" + d + "\":{"); f1 = false; bool f2 = true;
            try { string f = Path.Combine(Root, "state", "gametime-" + d + ".txt"); if (File.Exists(f)) foreach (string l in File.ReadAllLines(f)) { int k = l.IndexOf('='); double v; if (k > 0 && double.TryParse(l.Substring(k + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && System.Text.RegularExpressions.Regex.IsMatch(l.Substring(0, k), "^[a-z0-9]+$")) { sb.Append((f2 ? "" : ",") + "\"" + l.Substring(0, k) + "\":" + (int)v); f2 = false; } } } catch (Exception) { }
            sb.Append("}"); } return sb.Append("}").ToString(); }
    static readonly string[][] GAMES = { new[] { "factorio", "factorio" }, new[] { "rimworld", "RimWorldWin64" }, new[] { "starwright", "Starwright" }, new[] { "msfs", "FlightSimulator2024,FlightSimulator" }, new[] { "racer", "GalacticRacer,StarWarsGalacticRacer" } };
    static string Js(string v) { return v == null ? "null" : "\"" + v.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }
    static string Newest(string dir, string pat, string re, out DateTime at, out int n) { at = DateTime.MinValue; n = 0; string best = null; try { if (!Directory.Exists(dir)) return null;
        foreach (var f in new DirectoryInfo(dir).GetFiles(pat)) { if (re != null && !System.Text.RegularExpressions.Regex.IsMatch(f.Name, re, System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue; n++; if (f.LastWriteTime > at) { at = f.LastWriteTime; best = f.Name; } } } catch (Exception) { } return best; }
    string FileFacts() {
        string ad = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); DateTime a; int n; var sb = new System.Text.StringBuilder("{");
        Func<DateTime, string> age = t => t == DateTime.MinValue ? "null" : ((int)(DateTime.Now - t).TotalSeconds).ToString();
        string fs = Newest(Path.Combine(ad, "Factorio", "saves"), "*.zip", null, out a, out n); sb.Append("\"factorio\":{\"save\":" + Js(fs) + ",\"save_age_s\":" + age(a) + ",\"saves_n\":" + n);
        string fm = Newest(Path.Combine(ad, "Factorio", "mods"), "*.zip", "civic|arcology", out a, out n); int mn; DateTime b; Newest(Path.Combine(ad, "Factorio", "mods"), "*.zip", null, out b, out mn);
        sb.Append(",\"mod\":" + Js(fm) + ",\"mod_age_s\":" + age(a) + ",\"mods_n\":" + mn + "}");
        string rs = Newest(Path.Combine(up, "AppData", "LocalLow", "Ludeon Studios", "RimWorld by Ludeon Studios", "Saves"), "*.rws", null, out a, out n); sb.Append(",\"rimworld\":{\"save\":" + Js(rs) + ",\"save_age_s\":" + age(a) + ",\"saves_n\":" + n + "}");
        sb.Append("}"); return sb.ToString();
    }
    void StepGames() {
        var scrs = Screen.AllScreens.OrderBy(q => q.Bounds.Width).ToArray(); if (scrs.Length < 3) { wantOp = 0; return; }
        Rectangle scr = scrs.First(q => q.Bounds.Width > q.Bounds.Height && q.Bounds.Width < scrs.Last().Bounds.Width).Bounds;   // right = landscape, not the widest
        GbPy = scrs.Last().Bounds.Bottom - 56 - scr.Y;   // the main dock's top edge in this monitor's px: where the GAMES bridge arrives
        if (scr != cenScr || lastBounds != scr) { cenScr = scr; lastBounds = scr; SetWindowPos(Handle, Topmost ? HWND_TOPMOST : HWND_BOTTOM, scr.X, scr.Y, scr.Width, scr.Height, 0x0010);
            var gp0 = new System.Drawing.Drawing2D.GraphicsPath(); gp0.AddRectangle(new Rectangle(scr.Width - 180, 0, 180, scr.Height)); cenPath = gp0; Region = new Region(gp0); Navigate(); }
        ApplyRegionW(2560.0);
        DateTime now = DateTime.Now;
        if ((now - gbScanAt).TotalSeconds >= 2) { double dt2 = gbScanAt == DateTime.MinValue ? 0 : Math.Min(10, (now - gbScanAt).TotalSeconds); gbScanAt = now;
            string day = now.ToString("yyyy-MM-dd"); if (day != gbDay) { gbDay = day; gbToday.Clear(); gbSess.Clear(); try { string sf = Path.Combine(Root, "state", "gamesessions-" + day + ".txt"); if (File.Exists(sf)) gbSess.AddRange(File.ReadAllLines(sf).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, "^[a-z0-9]+,[0-9]+,[0-9]+$"))); } catch (Exception) { } try { string f = Path.Combine(Root, "state", "gametime-" + day + ".txt"); if (File.Exists(f)) foreach (string l in File.ReadAllLines(f)) { int i = l.IndexOf('='); double v; if (i > 0 && double.TryParse(l.Substring(i + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) gbToday[l.Substring(0, i)] = v; } } catch (Exception) { } }
            var sb = new System.Text.StringBuilder("{\"gb\":{\"games\":{"); bool first = true, anyRun = false;
            foreach (var g in GAMES) { string names = g[1]; try { string f = Path.Combine(Root, "state", "constellation.ini"); } catch (Exception) { }
                Process pr = null; foreach (string nm in names.Split(',')) { var ps = Process.GetProcessesByName(nm); if (ps.Length > 0) { pr = ps[0]; break; } }
                double sec; gbToday.TryGetValue(g[0], out sec); if (pr != null) { sec += dt2; gbToday[g[0]] = sec; anyRun = true; }
                long since = 0; if (pr != null) { try { since = (long)(pr.StartTime.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalSeconds; } catch (Exception) { } }
                long nowU = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
                if (pr != null && !gbStart.ContainsKey(g[0])) gbStart[g[0]] = since > 0 ? since : nowU;
                else if (pr == null && gbStart.ContainsKey(g[0])) { string ln = g[0] + "," + gbStart[g[0]] + "," + nowU; gbStart.Remove(g[0]); gbSess.Add(ln); try { File.AppendAllLines(Path.Combine(Root, "state", "gamesessions-" + gbDay + ".txt"), new[] { ln }); } catch (Exception) { } }
                sb.Append((first ? "" : ",") + "\"" + g[0] + "\":{\"running\":" + (pr != null ? "true" : "false") + ",\"since\":" + since + ",\"today_s\":" + ((int)sec) + "}"); first = false; }
            // operator 19:31 PT: a game or Steam window living on this monitor keeps the game dock deployed
            { bool zApp = false; foreach (string zNm in GAMES.SelectMany(q => q[1].Split(',')).Concat(new[] { "steam", "steamwebhelper" })) { foreach (Process zPs in Process.GetProcessesByName(zNm)) { try { IntPtr zH = zPs.MainWindowHandle; RECT zR; if (zH != IntPtr.Zero && IsWindowVisible(zH) && GetWindowRect(zH, out zR)) { int zX = (zR.L + zR.R) / 2, zY = (zR.T + zR.B) / 2; if (scr.Contains(zX, zY) && zR.R - zR.L > 200) zApp = true; } } catch (Exception) { } finally { zPs.Dispose(); } } if (zApp) break; } gbApp = zApp; }
            if (anyRun) { try { File.WriteAllLines(Path.Combine(Root, "state", "gametime-" + gbDay + ".txt"), gbToday.Select(kv => kv.Key + "=" + kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()); } catch (Exception) { } }
            if ((now - gbFileAt).TotalSeconds >= 30) { gbFileAt = now; gbFiles = FileFacts(); }
            if ((now - gbWeekAt).TotalSeconds >= 60) { gbWeekAt = now; gbWeek = GbWeekJson(); gbWsess = GbWsessJson(); gbFriends = GbFriendsJson(); }
            sb.Append("},\"sessions\":[" + string.Join(",", gbSess.Select(l => { string[] q = l.Split(','); return "[\"" + q[0] + "\"," + q[1] + "," + q[2] + "]"; }).Concat(gbStart.Select(kv => "[\"" + kv.Key + "\"," + kv.Value + ",0]")).ToArray()) + "],\"week\":" + gbWeek + ",\"wsess\":" + gbWsess + ",\"friends\":" + gbFriends + ",\"files\":" + gbFiles + ",\"day_s\":" + (int)(now.Date.AddDays(1) - now.Date).TotalSeconds + "},\"awake\":" + (gbAwake ? "true" : "false") + "}");   // awake repeated every scan so a reloaded page catches up
            try { if (CW != null) CW.PostWebMessageAsString(sb.ToString()); } catch (Exception) { } }
        POINT p; GetCursorPos(out p); Point c = new Point(p.X - scr.X, p.Y - scr.Y);
        bool over = (OverUs(new Point(p.X, p.Y)) || DesktopUnder(new Point(p.X, p.Y))) && cenPath != null && cenPath.IsVisible(c);
        if (GbBumpAt > bumpSeen) { bumpSeen = GbBumpAt; gbHot = now; }
        if (over && op > 0.5) gbHot = now;
        if (gbAwake && (scr.Contains(p.X, p.Y) || gbPin || gbApp)) gbHot = now;   // operator 19:31 PT: stays deployed while the mouse is anywhere on the game monitor, a game/Steam window is in the app space, or a flyout is open   // operator 16:46 PT: hover keeps it open; it appears only when the GAMES bridge connects (G:1)
        double idle = (now - gbHot).TotalSeconds, full = Math.Max(1, HoldS + SemiS - STACK_OUT_S); bool awake = gbHot != DateTime.MinValue && idle < full;
        if (awake != gbAwake) { gbAwake = awake; try { if (CW != null) CW.PostWebMessageAsString(awake ? "{\"awake\":true}" : "{\"awake\":false}"); } catch (Exception) { } }
        double tgt = !GbOn || cenHide ? 0 : awake ? FULL : GbIdle;
        double dt = Math.Min(0.25, myAt == DateTime.MinValue ? 0.04 : (now - myAt).TotalSeconds); myAt = now;
        op = Ramp(op, tgt, dt, 7.0, tgt == 0 ? 2.0 : CORE_OUT); wantOp = op;   // wake 140 ms (Codex game bar timing)
    }
    void ApplyRegionW(double lw) { string message=cenPending;cenPending=null;if(message!=null)ApplyPolygonRegion(message,lw); }
    void StepCentral() {
        StepSearchKey();
        Rectangle scr = Screen.AllScreens.OrderByDescending(s => s.Bounds.Width).First().Bounds;   // central = the widest screen
        if (scr != cenScr || lastBounds != scr) { cenScr = scr; lastBounds = scr; SetWindowPos(Handle, Topmost ? HWND_TOPMOST : HWND_BOTTOM, scr.X, scr.Y, scr.Width, scr.Height, 0x0010);
            double sx = scr.Width / 3440.0, sy = scr.Height / 1440.0; var gp = new System.Drawing.Drawing2D.GraphicsPath(); gp.AddEllipse((float)((1720 - 380) * sx), (float)((970 - 380) * sy), (float)(760 * sx), (float)(760 * sy)); var oldPath = cenPath; var oldRegion = Region; var nextRegion = new Region(gp); cenPath = gp; Region = nextRegion; if (oldPath != null) oldPath.Dispose(); if (oldRegion != null) oldRegion.Dispose(); Navigate(); }
        ApplyRegion();
        POINT p; GetCursorPos(out p); Point c = new Point(p.X - scr.X, p.Y - scr.Y); DateTime now = DateTime.Now;
        bool over = (OverUs(new Point(p.X, p.Y)) || DesktopUnder(new Point(p.X, p.Y))) && cenPath != null && cenPath.IsVisible(c);   // click-through at rest: then the desktop is what WindowFromPoint sees
        if (over || cenPin) cenHot = now;
        double idle = (now - cenHot).TotalSeconds, full = Math.Max(1, CenHold);
        bool awake = cenHot != DateTime.MinValue && idle < full;
        if (awake != cenAwake) { cenAwake = awake; try { if (CW != null) CW.PostWebMessageAsString(awake ? "{\"awake\":true}" : "{\"awake\":false}"); } catch (Exception) { } }
        double tgt = !CenOn || cenHide ? 0 : awake ? FULL : CenIdle;
        double dt = Math.Min(0.25, myAt == DateTime.MinValue ? 0.04 : (now - myAt).TotalSeconds); myAt = now;
        op = Ramp(op, tgt, dt, CORE_IN, tgt == 0 ? 2.0 : CORE_OUT); wantOp = op;
    }
    // ---- Role 9: MSFS flight panels (operator 20:53 PT). Shown while MSFS runs (msfs.panels=auto, default) or always (on) / never (off).
    // msfs.dock=right: right monitor minus the 180 px game bar. msfs.dock=left: the left portrait monitor; the service stack folds
    // down to the Core only (MsfsLeft) and the panels take the rest of that screen. Clicks never steal focus from the sim
    // (no-activate); the checklist editor asks for keyboard with "K:1" while it is open.
    static bool MsfsLeft = false; DateTime msfsScan = DateTime.MinValue; bool msfsSim = false; string msfsDock = "right", msfsMode = "auto";
    void StepMsfs() {
        DateTime now = DateTime.Now;
        if ((now - msfsScan).TotalSeconds >= 2) { msfsScan = now; msfsSim = System.Diagnostics.Process.GetProcessesByName("FlightSimulator").Length > 0 || System.Diagnostics.Process.GetProcessesByName("FlightSimulator2024").Length > 0;
            msfsDock = "right"; msfsMode = "auto";
            try { foreach (string l in File.ReadAllLines(Path.Combine(Root, "state", "constellation.ini"))) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim().ToLowerInvariant();
                    if (k == "msfs.dock" && (v == "left" || v == "right")) msfsDock = v; if (k == "msfs.panels" && (v == "on" || v == "off" || v == "auto")) msfsMode = v; } } catch (Exception) { } }
        bool show = msfsMode == "on" || (msfsMode == "auto" && msfsSim);
        var scrs = Screen.AllScreens; if (scrs.Length < 2) show = false;
        MsfsLeft = show && msfsDock == "left";
        double dt = Math.Min(0.25, myAt == DateTime.MinValue ? 0.04 : (now - myAt).TotalSeconds); myAt = now;
        op = Ramp(op, show ? FULL : 0, dt, 3.0, 2.0); wantOp = op;
        if (!show) return;
        Rectangle scr;
        if (msfsDock == "left") { var por = scrs.Where(q => q.Bounds.Height > q.Bounds.Width).OrderBy(q => q.Bounds.X).FirstOrDefault(); scr = por != null ? por.Bounds : scrs.OrderBy(q => q.Bounds.X).First().Bounds; }
        else { var byW = scrs.OrderBy(q => q.Bounds.Width).ToArray(); var land = byW.FirstOrDefault(q => q.Bounds.Width > q.Bounds.Height && q.Bounds.Width < byW.Last().Bounds.Width); scr = land != null ? land.Bounds : byW.Last().Bounds;
            if (land != null && GbOn) scr = new Rectangle(scr.X, scr.Y, scr.Width - 180, scr.Height); }
        Rectangle want = scr; Rectangle hole = Rectangle.Empty;
        if (msfsDock == "left") { var core = All.FirstOrDefault(f => f.Role == 5); if (core != null && core.CoreOn && core.IsHandleCreated && scr.IntersectsWith(core.Bounds)) { hole = core.Bounds; hole.Offset(-scr.X, -scr.Y); hole.Inflate(8, 8); } }
        string sig = want + "|" + hole;
        if (sig != msfsSig) { msfsSig = sig; lastBounds = want; SetWindowPos(Handle, Topmost ? HWND_TOPMOST : HWND_BOTTOM, want.X, want.Y, want.Width, want.Height, 0x0010);
            var rg = new Region(new Rectangle(0, 0, want.Width, want.Height)); if (!hole.IsEmpty) rg.Exclude(hole); Region = rg; Navigate(); }
    }
    string msfsSig = "";
    // ---- Role 10: SimBrief dispatcher (operator 23:06 PT: automate pressing Generate). DeckHost writes state\simbrief-dispatch.json
    // {id,url}; this window opens the pre-filled dispatch page in its own persistent WebView2 profile, clicks "Generate Flight" and
    // reports to state\simbrief-dispatch-status.json. If SimBrief/Navigraph asks you to sign in, the window stays up for YOU to sign in
    // (we never type credentials); after that it carries on by itself. It hides itself when the OFP page appears.
    string sbdId = ""; DateTime sbdStart = DateTime.MinValue, sbdScan = DateTime.MinValue, sbdTry = DateTime.MinValue; int sbdClicks; bool sbdShow, sbdDone; string sbdState = "idle";
    string sbdLast = ""; DateTime sbdSeenWrite=DateTime.MinValue; long sbdSeenLength=-1;
    // in front of every other window, including our own MSFS panel windows (operator 20:44 PT: it was hidden behind the panel)
    bool sbdInteractive;
    // off-screen, frameless, no focus: SimBrief keeps working (the page stays rendered) without being in the way
    void SbdOffscreen() { try { sbdInteractive = false; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = false;
        int minX = Screen.AllScreens.Min(q => q.Bounds.Left), minY = Screen.AllScreens.Min(q => q.Bounds.Top);
        int ex = GetWindowLong(Handle, GWL_EXSTYLE); SetWindowLong(Handle, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE); SetWindowPos(Handle, HWND_BOTTOM, minX - 1300, minY, 1180, 860, 0x0010); } catch (Exception e) { Log("sbd offscreen: " + e.Message); } }
    // needs the operator: a normal window on the primary display - title bar, movable, resizable, closable (closing puts it away)
    void SbdInteractive() { try { sbdInteractive = true; sbdShow = true; FormBorderStyle = FormBorderStyle.Sizable; ShowInTaskbar = true; Text = "SimBrief dispatcher (MooseNet) - close when done"; Region = null;
        int ex = GetWindowLong(Handle, GWL_EXSTYLE); SetWindowLong(Handle, GWL_EXSTYLE, ex & ~WS_EX_NOACTIVATE);
        var b = Screen.PrimaryScreen.WorkingArea; SetWindowPos(Handle, IntPtr.Zero, b.X + (b.Width - 1180) / 2, b.Y + (b.Height - 860) / 2, 1180, 860, 0x0010 | 0x0040); BringWindowToTop(Handle); SetForegroundWindow(Handle); Activate(); } catch (Exception e) { Log("sbd interactive: " + e.Message); } }
    void SbdFront() { try { SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040); BringWindowToTop(Handle); SetForegroundWindow(Handle); Activate(); } catch (Exception e) { Log("sbd front: " + e.Message); } }
    void SbdStatus(string st, string detail) { sbdState = st; try { File.WriteAllText(Path.Combine(Root, "state", "simbrief-dispatch-status.json"), "{\"id\":" + Js(sbdId) + ",\"state\":" + Js(st) + ",\"detail\":" + Js(detail) + ",\"at\":" + Js(DateTime.UtcNow.ToString("o")) + "}"); } catch (Exception) { } Log("sbd " + st + " " + detail); }
    // ---- MooseNet wheel (role 11; replaces Flow Pro's wheel, operator 2026-12-10 23:06 PT): a round, topmost window centred on the screen the
    // sim (or whatever has focus) is on. Ctrl+Shift+Space toggles it; state\wheel-toggle (Stream Deck / scripts) does the same. While open it
    // takes keyboard focus so number keys work; on close, focus goes straight back to the window that had it (the sim).
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    // operator 2026-12-11 01:00 PT: a Win key tap (Aperture swallows it) opens our app search instead of Start. Aperture writes
    // state\central-search; we take the foreground (attach to the current foreground thread's input, the documented way a
    // background window may activate) and the page focuses the search box.
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    DateTime srchScan = DateTime.MinValue;
    void StepSearchKey() {
        DateTime now = DateTime.Now; if ((now - srchScan).TotalMilliseconds < 120) return; srchScan = now;
        string f = Path.Combine(Root, "state", "central-search"); if (!File.Exists(f)) return;
        double ageS = 0; try { ageS = (DateTime.Now - File.GetLastWriteTime(f)).TotalSeconds; } catch (Exception) { }
        try { File.Delete(f); } catch (Exception) { return; }
        // ce 2026-12-15 (operator 01:30: deploy only on a click): the flag is only read while this window is awake, so an old
        // Win tap used to deploy the panel on the next clock hover. A real tap is consumed within ~120 ms; ignore stale ones.
        if (ageS > 2) { Log("win key search: stale flag ignored (" + ageS.ToString("0.0") + " s old)"); return; }
        try { int ex = GetWindowLong(Handle, GWL_EXSTYLE); SetWindowLong(Handle, GWL_EXSTYLE, ex & ~WS_EX_NOACTIVATE);
            IntPtr fg = GetForegroundWindow(); uint fpid; uint ft = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out fpid) : 0, me = GetCurrentThreadId();
            if (ft != 0 && ft != me) AttachThreadInput(me, ft, true);
            BringWindowToTop(Handle); SetForegroundWindow(Handle); Activate(); if (wv != null) wv.Focus();
            if (ft != 0 && ft != me) AttachThreadInput(me, ft, false);
            if (CW != null) CW.PostWebMessageAsString("{\"search\":true}");
            Log("win key: search (foreground " + (GetForegroundWindow() == Handle) + ")");
        } catch (Exception e) { Log("win key search: " + e.Message); }
    }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("gdi32.dll")] static extern IntPtr CreateEllipticRgn(int l, int t, int r, int b);
    protected override void WndProc(ref Message m) { if (satinCtl != null && SatinMouse(ref m)) return; if (m.Msg == 0x0312 && Role == 11 && (int)m.WParam == 0x4D57) { try { WheelShow(!whlShow); } catch (Exception e) { Log("wheel: " + e.Message); } return; } base.WndProc(ref m); }
    bool whlShow, whlHad; IntPtr whlPrev = IntPtr.Zero; DateTime whlScan = DateTime.MinValue, whlOpened = DateTime.MinValue;
    static bool WheelOn() { try { foreach (string l in File.ReadAllLines(Path.Combine(Root, "state", "constellation.ini"))) if (l.Trim() == "msfs.wheel=on") return true; } catch (Exception) { } return false; }   // operator 23:52 PT: off unless msfs.wheel=on (hotkey registers at start)
    void WheelShow(bool on) {
        if (on && !WheelOn()) return;
        if (on == whlShow) return; whlShow = on; int ex = GetWindowLong(Handle, GWL_EXSTYLE);
        if (on) { whlPrev = GetForegroundWindow(); whlOpened = DateTime.Now; whlHad = false;
            Rectangle b = (whlPrev != IntPtr.Zero ? Screen.FromHandle(whlPrev) : Screen.PrimaryScreen).Bounds; int d = Math.Min(640, Math.Min(b.Width, b.Height) - 80);
            SetWindowPos(Handle, HWND_TOPMOST, b.X + (b.Width - d) / 2, b.Y + (b.Height - d) / 2, d, d, 0x0010); Region = Region.FromHrgn(CreateEllipticRgn(0, 0, d + 1, d + 1));
            SetWindowLong(Handle, GWL_EXSTYLE, ex & ~WS_EX_NOACTIVATE); op = FULL; wantOp = FULL; Apply(); Activate(); SetForegroundWindow(Handle); if (wv != null) wv.Focus();
            try { if (CW != null) CW.PostWebMessageAsString("open"); } catch (Exception) { } Log("wheel open"); }
        else { op = 0; wantOp = 0; Apply(); SetWindowLong(Handle, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE); SetWindowPos(Handle, HWND_BOTTOM, -2000, -2000, 400, 400, 0x0010);
            if (whlPrev != IntPtr.Zero) SetForegroundWindow(whlPrev); whlPrev = IntPtr.Zero; }
    }
    void StepWheel() {
        DateTime now = DateTime.Now; if ((now - whlScan).TotalMilliseconds < 200) return; whlScan = now;
        string f = Path.Combine(Root, "state", "wheel-toggle"); if (File.Exists(f)) { try { File.Delete(f); } catch (Exception) { } WheelShow(!whlShow); }
        bool fg = GetForegroundWindow() == Handle || ContainsFocus; if (whlShow && fg) whlHad = true;
        if (whlShow && whlHad && !fg && (now - whlOpened).TotalSeconds > 1) WheelShow(false);   // clicked away: close
        if (!whlShow) wantOp = 0;
    }
    void StepSbd() {
        DateTime now = DateTime.Now; double dt = Math.Min(0.25, myAt == DateTime.MinValue ? 0.04 : (now - myAt).TotalSeconds); myAt = now;
        op = Ramp(op, sbdShow ? FULL : 0, dt, 4.0, 2.0); wantOp = op;
        if ((now - sbdScan).TotalSeconds >= 1) { sbdScan = now;
            try {
                string f=Path.Combine(Root,"state","simbrief-dispatch.json");
                var jobFile=new FileInfo(f);
                if(jobFile.Exists && wv!=null && CW!=null && (jobFile.LastWriteTimeUtc!=sbdSeenWrite || jobFile.Length!=sbdSeenLength)) {
                    sbdSeenWrite=jobFile.LastWriteTimeUtc;sbdSeenLength=jobFile.Length;
                    SimBriefRequest request;
                    if(SimBriefDispatchPolicy.TryRead(File.ReadAllText(f),out request) && request.Id!=sbdId && wv!=null && CW!=null) {
                        string statusFile=Path.Combine(Root,"state","simbrief-dispatch-status.json");
                        string status=File.Exists(statusFile)?File.ReadAllText(statusFile):null;
                        string reject=SimBriefDispatchPolicy.Reject(request,status,File.GetLastWriteTimeUtc(f),dispatchSessionStarted,DateTime.UtcNow,TimeZoneInfo.Local);
                        if(reject==null && !SimBriefDispatchPolicy.TryReserve(Path.Combine(Root,"state","simbrief-dispatch-handled"),request,DateTime.UtcNow,out reject)) { }
                        if(reject!=null) { Log("sbd skip "+reject+" "+request.Id); }
                        else {
                            sbdId=request.Id;sbdStart=now;sbdClicks=0;sbdDone=false;
                            // Receipt is flushed BEFORE any browser side effect; every later status remains handled.
                            SbdOffscreen();sbdShow=true;SbdStatus("opening","");CW.Navigate(request.Url);
                        }
                    }
                }
            } catch(Exception e) { Log("sbd scan: "+e.Message); }
            if (sbdId != "" && !sbdDone && !sbdInteractive && (now - sbdStart).TotalMinutes > 4) { sbdDone = true; SbdStatus("timeout", "no OFP after 4 min - dispatcher put away"); SbdOffscreen(); }
            // done when SimBrief has a new OFP for us (the deck refetches it into state\msfs\last-ofp.txt), whatever page the window shows
            if (sbdId != "" && !sbdDone) { try { string of = Path.Combine(Root, "state", "msfs", "last-ofp.txt"); if (File.Exists(of) && File.GetLastWriteTime(of) > sbdStart.AddSeconds(5) && sbdClicks > 0) { sbdDone = true; SbdStatus("generated", "new OFP fetched"); SbdOffscreen(); } } catch (Exception) { } }
        }
    }
    async void SbdNavigated() {
        if (sbdId == "" || sbdDone) return; string u = wv.Source == null ? "" : wv.Source.ToString();
        if (u.IndexOf("navigraph.com", StringComparison.OrdinalIgnoreCase) >= 0 || u.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0) { SbdInteractive(); SbdStatus("login", "sign in to SimBrief in the window; it continues by itself"); return; }
        if (u.IndexOf("/options", StringComparison.OrdinalIgnoreCase) >= 0) {
            for (int i = 0; i < 8 && !sbdDone && sbdClicks < 3; i++) {
                await System.Threading.Tasks.Task.Delay(1500); if (wv.Source == null || wv.Source.ToString() != u) return;
                string r = await CW.ExecuteScriptAsync("(function(){function txt(e){return ((e.innerText||e.value||'')+'').replace(/\\s+/g,' ').trim().toLowerCase();}function want(t){return t==='generate flight'||t.indexOf('generate flight')===0||t==='generate ofp';}var all=[].slice.call(document.querySelectorAll('button,input[type=submit],input[type=button],a,[role=button],div,span,li'));var hits=all.filter(function(e){return e.offsetParent!==null&&want(txt(e))&&txt(e).length<40;});if(hits.length){var e=hits[hits.length-1];var c=e.closest('button,a,[role=button],[onclick]')||e;if(c.disabled||(c.className+'').indexOf('disabled')>=0)return 'disabled';c.scrollIntoView({block:'center'});c.click();return 'clicked '+c.tagName;}var seen=all.filter(function(e){return e.offsetParent!==null&&(e.tagName==='BUTTON'||e.tagName==='A')&&txt(e).length>0&&txt(e).length<30;}).slice(0,25).map(txt).join(' | ');return 'nobutton: '+seen;})()");
                sbdLast = r.Trim('"'); if (sbdLast.Length > 600) sbdLast = sbdLast.Substring(0, 600);
                if (r.Contains("clicked")) { sbdClicks++; SbdStatus("generating", r.Trim('"')); await System.Threading.Tasks.Task.Delay(4000); }
            }
            if (!sbdDone && sbdClicks == 0) { SbdInteractive(); SbdStatus("needs_you", "Generate button not found or disabled - press it in the window. Seen: " + sbdLast); }
            return;
        }
        if (u.IndexOf("/briefing", StringComparison.OrdinalIgnoreCase) >= 0 || u.IndexOf("ofp", StringComparison.OrdinalIgnoreCase) >= 0 || u.IndexOf("/flight", StringComparison.OrdinalIgnoreCase) >= 0) {
            sbdDone = true; SbdStatus("generated", u.Length > 120 ? u.Substring(0, 120) : u); await System.Threading.Tasks.Task.Delay(1500); SbdOffscreen();
        }
    }
    void Apply() { double visibleOp=FrameOpacity(wantOp); PublishIdleSurface(visibleOp>0 || wantOp>0 || frameGate.Closing); bool appearing = Opacity < 0.01 && visibleOp >= 0.01; if (Math.Abs(Opacity - visibleOp) > 0.004 || (visibleOp == 0 && Opacity != 0)) Opacity = visibleOp; SetClickThrough(Role == 12 ? true : Role >= 7 ? visibleOp < 0.3 : visibleOp < 0.05 && Role != 5);
        if (appearing && !Topmost) SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, 0x0013); }   // reappear beneath normal windows (NOSIZE|NOMOVE|NOACTIVATE)
    bool? idleSurfaceVisible; string idleSurfaceToken;
    void PublishIdleSurface(bool visible) { if(wv==null||CW==null||frameGate.Token==null)return;
        if(idleSurfaceVisible==visible&&idleSurfaceToken==frameGate.Token)return;
        try { CW.PostWebMessageAsString("APIDLE1:{\"visible\":"+(visible?"true":"false")+"}"); idleSurfaceVisible=visible;idleSurfaceToken=frameGate.Token; } catch(Exception) { }
    }
    static POINT idleCursor; static bool idleCursorSeen; static DateTime idleFastUntil=DateTime.MinValue;
    static void UpdateIdleCadence() { if(Master==null)return;POINT p;bool read=GetCursorPos(out p);DateTime now=DateTime.UtcNow;
        bool input=read&&(!idleCursorSeen||p.X!=idleCursor.X||p.Y!=idleCursor.Y);if(read){idleCursor=p;idleCursorSeen=true;}
        bool moving=All.Any(f=>Math.Abs(f.wantOp-f.Opacity)>.004||f.frameGate.Closing);
        if(input||moving)idleFastUntil=now.AddSeconds(1);
        if(read)foreach(var f in All)f.TrackPointerLeave(p);
        Master.Interval=Quiet?250:moving?16:now<idleFastUntil?33:100;   // ce 2026-12-15 operator 15:00 PT: 60 fps while a fade/slide runs
    }
    // ce 2026-12-15 (operator: lingering dark panel after the clock/central closes): Windows does not reliably deliver a
    // mouse-leave to the page when the clipped region changes under the cursor, so the page stayed "awake" (tooltip frozen,
    // panel opaque). The host already reads the cursor every tick; when it leaves this window's drawn shape we tell the page.
    bool ptrInside;
    void TrackPointerLeave(POINT p) { if (Role != 7 && Role != 8) return; try {
        bool inside = Visible && Opacity > 0.01 && Bounds.Contains(p.X, p.Y) && (cenPath == null || cenPath.IsVisible(p.X - Left, p.Y - Top));
        if (ptrInside && !inside && CW != null) CW.PostWebMessageAsString("APLEAVE1");
        ptrInside = inside; } catch (Exception) { } }
    void SetClickThrough(bool on) { if (Satin) { if (on == clickThrough) return; clickThrough = on; if (Role != 12 && IsHandleCreated) { if (on) { satinKeep = Region; Region = new Region(Rectangle.Empty); } else if (satinKeep != null) { Region = satinKeep; satinKeep = null; } } return; }
        if (on == clickThrough && IsHandleCreated) return; clickThrough = on; int ex = GetWindowLong(Handle, GWL_EXSTYLE); SetWindowLong(Handle, GWL_EXSTYLE, on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT); }
}
