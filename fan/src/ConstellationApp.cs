// MooseNet Constellation strip: a borderless WebView2 window docked to the right of the system widget
// (top of the portrait monitor). Hidden (fully transparent, click-through) until the cursor touches the
// system widget; stays while the cursor is over either; then fades to semi-transparent, and after a few
// minutes back to invisible. Page: http://127.0.0.1:4220/stream/constellation/strip.html?w=&h=
// Settings: fan\state\constellation.ini (re-read every 10 s).
using System; using System.Diagnostics; using System.Drawing; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Threading; using System.Threading.Tasks; using System.Windows.Forms;
using Microsoft.Web.WebView2.Core; using Microsoft.Web.WebView2.WinForms;

class ConstellationApp : Form {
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
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

    static string Root = @"B:\MooseNet\fan";
    WebView2 wv; System.Windows.Forms.Timer tick; double op = 0, target = 0; DateTime lastHot = DateTime.MinValue; bool clickThrough;
    Rectangle lastBounds = Rectangle.Empty; DateTime cfgAt = DateTime.MinValue, peekAt = DateTime.MinValue;
    int H = 260, Gap = 8; double SemiSet = -1; double Semi { get { return SemiSet > 0 ? SemiSet : wiOpacity; } } double HoldS = 4, SemiS = 180; bool Topmost = true;

    [STAThread] static void Main() {
        bool mine; using (Mutex mx = new Mutex(true, @"Local\MooseNetConstellation", out mine)) { if (!mine) return;
            SetProcessDPIAware();
            for (DirectoryInfo d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent) if (Directory.Exists(Path.Combine(d.FullName, "state")) && Directory.Exists(Path.Combine(d.FullName, "src"))) { Root = d.FullName; break; }
            Application.EnableVisualStyles(); Application.Run(new ConstellationApp()); }
    }
    static void Log(string m) { try { File.AppendAllText(Path.Combine(Root, "logs", "constellation.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch (Exception) { } }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }

    ConstellationApp() {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = Color.FromArgb(8, 10, 24); Opacity = 0; TopMost = true; Text = "MooseNet Constellation";
        Bounds = new Rectangle(-1200, -740, 1200, 260);
        wv = new WebView2 { Dock = DockStyle.Fill }; Controls.Add(wv);
        Load += async delegate {
            try {
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Root, "state", "webview2-constellation"));
                await wv.EnsureCoreWebView2Async(env);
                wv.DefaultBackgroundColor = Color.FromArgb(255, 8, 10, 24);
                wv.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false; wv.CoreWebView2.Settings.AreDevToolsEnabled = false; wv.CoreWebView2.Settings.IsZoomControlEnabled = false; wv.CoreWebView2.Settings.IsStatusBarEnabled = false;
                Navigate(); Log("ready");
            } catch (Exception e) { Log("webview2: " + e.Message); }
        };
        tick = new System.Windows.Forms.Timer { Interval = 40 }; tick.Tick += delegate { try { Step(); } catch (Exception e) { Log("tick: " + e.Message); } }; tick.Start();
        SetClickThrough(true);
    }
    void Navigate() { if (wv.CoreWebView2 != null) wv.CoreWebView2.Navigate("http://127.0.0.1:4220/stream/constellation/strip.html?w=" + Width + "&h=" + Height); }
    void ReadCfg() {
        cfgAt = DateTime.Now; string f = Path.Combine(Root, "state", "constellation.ini"); if (!File.Exists(f)) File.WriteAllText(f, "height=0\r\ngap=8\r\nhold_s=4\r\nsemi_s=180\r\ntopmost=1\r\n");
        foreach (string l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim(); double d; if (!double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) continue;
            if (k == "height") H = (int)d; else if (k == "gap") Gap = (int)d; else if (k == "semi_opacity") SemiSet = d; else if (k == "hold_s") HoldS = d; else if (k == "semi_s") SemiS = d; else if (k == "topmost") Topmost = d > 0; }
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
    Rectangle FindWidget() {
        if ((DateTime.Now - wiAt).TotalSeconds > 5) ReadWidgetIni();
        RECT r;
        if (widgetH != IntPtr.Zero && IsWindow(widgetH) && IsWindowVisible(widgetH) && GetWindowRect(widgetH, out r)) {
            Rectangle cur = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            if (wiX == int.MinValue || (Math.Abs(cur.Left - wiX) <= 8 && Math.Abs(cur.Top - wiY) <= 8)) { lastWidget = cur; return cur; }
        }
        widgetH = IntPtr.Zero; uint[] pids = Process.GetProcessesByName("FanApp").Select(p => (uint)p.Id).ToArray();
        if (pids.Length > 0) EnumWindows(delegate (IntPtr h, IntPtr l) { uint pid; GetWindowThreadProcessId(h, out pid); if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            if ((GetWindowLong(h, GWL_EXSTYLE) & WS_EX_LAYERED) == 0) return true; RECT rr; GetWindowRect(h, out rr);
            bool atPos = wiX != int.MinValue && Math.Abs(rr.L - wiX) <= 8 && Math.Abs(rr.T - wiY) <= 8;
            if (atPos) { widgetH = h; lastWidget = Rectangle.FromLTRB(rr.L, rr.T, rr.R, rr.B); return false; } return true; }, IntPtr.Zero);
        return lastWidget;   // menu open / widget briefly gone: stay where we were
    }
    void Step() {
        if ((DateTime.Now - cfgAt).TotalSeconds > 10) ReadCfg();
        Rectangle w = FindWidget();
        Rectangle scr = w.IsEmpty ? Screen.AllScreens.OrderBy(s => s.Bounds.Width).First().Bounds : Screen.FromRectangle(w).Bounds;   // portrait = the narrow screen
        int x = w.IsEmpty ? scr.Left + Gap : w.Right + Gap, y = w.IsEmpty ? scr.Top + Gap : w.Top;
        int hh = H > 0 ? H : (w.IsEmpty ? 260 : Math.Max(200, w.Height));   // height 0 = match the system widget
        Rectangle want = new Rectangle(x, y, Math.Max(400, scr.Right - x - Gap), hh);
        if (want != lastBounds) { lastBounds = want; SetWindowPos(Handle, Topmost ? HWND_TOPMOST : IntPtr.Zero, want.X, want.Y, want.Width, want.Height, 0x0010); Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, want.Width + 1, want.Height + 1, 28, 28)); Navigate(); }
        POINT p; GetCursorPos(out p); Point c = new Point(p.X, p.Y);
        bool onWidget = !w.IsEmpty && w.Contains(c), onMe = op > 0.02 && Bounds.Contains(c);
        if (onWidget || onMe) lastHot = DateTime.Now;
        if ((DateTime.Now - peekAt).TotalMilliseconds > 500) { peekAt = DateTime.Now; string pk = Path.Combine(Root, "state", "constellation-peek"); if (File.Exists(pk)) { try { File.Delete(pk); } catch (Exception) { } lastHot = DateTime.Now; } }   // deck / tooling: show it now
        double idle = (DateTime.Now - lastHot).TotalSeconds;
        target = lastHot == DateTime.MinValue ? 0 : idle < HoldS ? 1.0 : idle < HoldS + SemiS ? Semi : 0;
        double rate = target > op ? 0.25 : 0.04;   // quick in, slow out
        op += (target - op) * rate; if (Math.Abs(target - op) < 0.01) op = target;
        if (Math.Abs(Opacity - op) > 0.004) Opacity = op;
        SetClickThrough(op < 0.05);
    }
    void SetClickThrough(bool on) { if (on == clickThrough && IsHandleCreated) return; clickThrough = on; int ex = GetWindowLong(Handle, GWL_EXSTYLE); SetWindowLong(Handle, GWL_EXSTYLE, on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT); }
}
