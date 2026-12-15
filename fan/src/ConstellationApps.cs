// Dock / launcher data for the central widget (A / Bezel Cradle, operator 2026-12-10 14:15 PT):
//  GET  /constellation/apps.json          -> installed launchable apps (shell:AppsFolder), pinned ids, recent apps, open windows
//  POST /constellation/app/launch?id=     -> focus the app's window if open, else launch it by its shell id (only ids from the installed list)
//  POST /constellation/app/pin?id=&on=1|0 -> pin / unpin (state\pinned-apps.txt, user order)
//  POST /constellation/app/move?id=&to=N  -> reorder a pinned app
//  POST /constellation/window/focus?h=    -> bring an open window forward (only handles from the current window list)
// Recent = apps whose windows were in the foreground, sampled every 2 s, persisted in state\recent-apps.txt (newest first).
// No process, icon or name is invented: everything comes from the shell namespace or live windows.
using System; using System.IO; using System.Linq; using System.Text; using System.Threading; using System.Diagnostics;
using System.Collections.Generic; using System.Runtime.InteropServices; using System.Reflection; using System.Collections.Concurrent; using System.Drawing; using System.Drawing.Imaging;

static partial class StreamNative {
    static readonly object appsLock = new object();
    static List<Dictionary<string, object>> appsInstalled = new List<Dictionary<string, object>>();
    static Dictionary<string, string> appsByExe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // exe file name -> app id
    static List<Dictionary<string, object>> appsWindows = new List<Dictionary<string, object>>();
    static Thread appsThread; static DateTime appsScanAt = DateTime.MinValue; static string appsErr = "";

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWinProc cb, IntPtr p);
    delegate bool EnumWinProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);

    // ---------- real app icons (operator 14:45 PT): IShellItemImageFactory on the shell item, 64 px PNG, cached ----------
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE sz, int flags, out IntPtr phbm); }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPI { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAPI bm);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    static readonly ConcurrentDictionary<string, byte[]> iconCache = new ConcurrentDictionary<string, byte[]>();
    static readonly ConcurrentQueue<string> iconQueue = new ConcurrentQueue<string>();
    static readonly ConcurrentDictionary<string, bool> iconQueued = new ConcurrentDictionary<string, bool>();
    static byte[] RenderIcon(string parsingName) {
        Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"); IShellItemImageFactory f;
        if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out f) != 0 || f == null) return null;
        IntPtr hbm = IntPtr.Zero;
        try {
            if (f.GetImage(new SIZE(64, 64), 0x1 | 0x4, out hbm) != 0 || hbm == IntPtr.Zero) return null;   // BIGGERSIZEOK | ICONONLY
            BITMAPI bm; GetObject(hbm, Marshal.SizeOf(typeof(BITMAPI)), out bm);
            if (bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) { using (var b0 = Image.FromHbitmap(hbm)) using (var ms0 = new MemoryStream()) { b0.Save(ms0, ImageFormat.Png); return ms0.ToArray(); } }
            using (var src = new Bitmap(bm.bmWidth, bm.bmHeight, bm.bmWidthBytes, PixelFormat.Format32bppPArgb, bm.bmBits))
            using (var dst = new Bitmap(bm.bmWidth, bm.bmHeight, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(dst)) g.DrawImage(src, 0, 0, bm.bmWidth, bm.bmHeight);
                if (bm.bmHeight > 0) dst.RotateFlip(RotateFlipType.RotateNoneFlipY);   // DIB sections from this API are bottom-up
                using (var ms = new MemoryStream()) { dst.Save(ms, ImageFormat.Png); return ms.ToArray(); }
            }
        } catch (Exception) { return null; }
        finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); Marshal.ReleaseComObject(f); }
    }
    static void IconWork() {
        int n = 0; string key;
        while (n++ < 40 && iconQueue.TryDequeue(out key)) {
            bool _b; iconQueued.TryRemove(key, out _b);
            string parse = key.StartsWith("path:") ? key.Substring(5) : "shell:AppsFolder\\" + key;
            byte[] png = RenderIcon(parse); iconCache[key] = png ?? new byte[0];
        }
    }
    // Only ids from the installed list or paths of currently listed windows are rendered (no arbitrary shell paths).
    public static byte[] AppIcon(string id) {
        AppsEnsure(); if (string.IsNullOrEmpty(id) || id.Length > 512) return null;
        byte[] png; if (iconCache.TryGetValue(id, out png)) return png.Length > 0 ? png : null;
        bool ok;
        lock (appsLock) ok = id.StartsWith("path:") ? appsWindows.Any(w => (string)w["icon"] == id) : appsInstalled.Any(a => string.Equals((string)a["id"], id, StringComparison.OrdinalIgnoreCase));
        if (!ok) ok = LauncherIconKey(id);   // the fixed game-launcher list (operator 19:37 PT)
        if (!ok) return null;
        if (iconQueued.TryAdd(id, true)) iconQueue.Enqueue(id);
        return null;
    }

    static void AppsEnsure() {
        if (appsThread != null) return;
        lock (appsLock) {
            if (appsThread != null) return;
            appsThread = new Thread(AppsLoop) { IsBackground = true, Name = "desk-apps" }; appsThread.SetApartmentState(ApartmentState.STA); appsThread.Start();
        }
    }
    static void AppsLoop() {
        string lastFg = "";
        while (true) {
            try {
                if ((DateTime.Now - appsScanAt).TotalMinutes >= 10) { appsScanAt = DateTime.Now; ScanInstalled(); }
                var wins = ListWindows(); lock (appsLock) appsWindows = wins; ThumbTick(wins);
                IconWork();
                var fg = wins.FirstOrDefault(w => (bool)w["active"]);
                if (fg != null) { string id = (string)fg["app"]; if (id != "" && id != lastFg) { lastFg = id; TouchRecent(id); } }
            } catch (Exception e) { appsErr = e.Message; }
            Thread.Sleep(iconQueue.IsEmpty ? 2000 : 150);
        }
    }
    static object ShellGet(object o, string n) { return o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null); }
    static object ShellCall(object o, string n, params object[] a) { return o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a); }
    static void ScanInstalled() {
        var list = new List<Dictionary<string, object>>(); var byExe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Type t = Type.GetTypeFromProgID("Shell.Application"); object sh = Activator.CreateInstance(t);
        object folder = ShellCall(sh, "NameSpace", "shell:AppsFolder"); object items = ShellCall(folder, "Items");
        int n = Convert.ToInt32(ShellGet(items, "Count"));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < n; i++) {
            try {
                object it = ShellCall(items, "Item", i); string name = Convert.ToString(ShellGet(it, "Name")), id = Convert.ToString(ShellGet(it, "Path"));
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || !seen.Add(id)) continue;
                string lower = name.ToLowerInvariant();
                if (lower.Contains("uninstall") || lower.Contains("readme") || lower.StartsWith("help ") || lower.EndsWith(" help") || lower.Contains("release notes")) continue;
                string exe = ""; if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = Path.GetFileName(id);
                else { int b = id.LastIndexOf('\\'); if (b > 0 && id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = id.Substring(b + 1); }
                list.Add(new Dictionary<string, object> { { "id", id }, { "name", name }, { "cat", AppCategory(name, id) } });
                if (exe != "") byExe[exe] = id;
            } catch (Exception) { }
        }
        list.Sort((a, b) => string.Compare((string)a["name"], (string)b["name"], StringComparison.OrdinalIgnoreCase));
        // Map common UWP / Electron apps by their main exe name when the shell id is an AUMID.
        foreach (var a in list) { string id = (string)a["id"], nm = ((string)a["name"]).ToLowerInvariant().Replace(" ", "");
            if (id.Contains("!")) { string guess = nm + ".exe"; if (!byExe.ContainsKey(guess)) byExe[guess] = id; } }
        lock (appsLock) { appsInstalled = list; appsByExe = byExe; }
    }
    static string AppCategory(string name, string id) {
        string s = (name + " " + id).ToLowerInvariant();
        string[] tools = { "terminal", "powershell", "code", "visual studio", "git", "putty", "winscp", "wireshark", "notepad", "cmd", "device manager", "task manager", "registry", "hwinfo", "cpu-z", "gpu-z", "7-zip", "obs", "streamlabs", "nvidia", "amd", "razer", "corsair", "signal", "putty", "terminus", "aperture", "moosenet", "claude", "codex", "docker", "virtualbox", "vmware", "remote desktop", "sysinternals" };
        string[] work = { "outlook", "word", "excel", "powerpoint", "teams", "onenote", "slack", "zoom", "acrobat", "edge", "chrome", "firefox", "notion", "todoist", "calendar", "mail", "linkedin", "whatsapp", "discord", "phone link", "spotify" };
        foreach (string w in tools) if (s.Contains(w)) return "tools";
        foreach (string w in work) if (s.Contains(w)) return "work";
        return "other";
    }
    static List<Dictionary<string, object>> ListWindows() {
        var outl = new List<Dictionary<string, object>>(); IntPtr fg = GetForegroundWindow(); int me = Process.GetCurrentProcess().Id;
        Dictionary<string, string> byExe; lock (appsLock) byExe = appsByExe;
        EnumWindows((h, p) => {
            if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;            // GW_OWNER: owned popups are not taskbar windows
            int ex = GetWindowLong(h, -20); if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) return true;   // WS_EX_TOOLWINDOW without WS_EX_APPWINDOW
            int cloaked; if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;   // DWMWA_CLOAKED (other desktops, suspended UWP)
            int len = GetWindowTextLength(h); if (len == 0) return true;
            var sb = new StringBuilder(len + 1); GetWindowText(h, sb, sb.Capacity);
            uint pid; GetWindowThreadProcessId(h, out pid); if (pid == me) return true;
            string exe = "", exePath = ""; try { var pr = Process.GetProcessById((int)pid); exe = pr.ProcessName + ".exe"; try { exePath = pr.MainModule.FileName; } catch (Exception) { } } catch (Exception) { }
            if (exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && sb.ToString() == "Program Manager") return true;
            if (exe.StartsWith("MooseNet", StringComparison.OrdinalIgnoreCase)) return true;   // our own surfaces
            string app; if (!byExe.TryGetValue(exe, out app)) app = "";
            outl.Add(new Dictionary<string, object> { { "h", h.ToInt64().ToString() }, { "title", sb.ToString() }, { "exe", exe }, { "app", app }, { "active", h == fg }, { "min", IsIconic(h) }, { "icon", app != "" ? app : (exePath != "" ? "path:" + exePath : "") } });
            return true;
        }, IntPtr.Zero);
        return outl;
    }
    static string AppState(string f) { return StatePath(f); }
    static List<string> ReadIds(string f) { try { return File.ReadAllLines(AppState(f)).Select(l => l.Trim()).Where(l => l != "").Distinct().ToList(); } catch (Exception) { return new List<string>(); } }
    static void WriteIds(string f, List<string> ids) { try { File.WriteAllLines(AppState(f), ids.ToArray()); } catch (Exception) { } }
    static void TouchRecent(string id) {
        lock (appsLock) { var r = ReadIds("recent-apps.txt"); r.Remove(id); r.Insert(0, id + "\t" + DateTime.Now.ToString("s"));
            var seen = new HashSet<string>(); var keep = new List<string>();
            foreach (string l in r) { string k = l.Split('\t')[0]; if (seen.Add(k)) keep.Add(l); if (keep.Count >= 30) break; }
            WriteIds("recent-apps.txt", keep); }
    }
    static string AppsJson() {
        AppsEnsure();
        List<Dictionary<string, object>> inst, wins; lock (appsLock) { inst = appsInstalled; wins = appsWindows; }
        var byId = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase); foreach (var a in inst) byId[(string)a["id"]] = a;
        var pinned = ReadIds("pinned-apps.txt").Where(byId.ContainsKey).ToList();
        var recent = new List<Dictionary<string, object>>();
        foreach (string l in ReadIds("recent-apps.txt")) { string[] p = l.Split('\t'); if (!byId.ContainsKey(p[0]) || pinned.Contains(p[0])) continue;
            recent.Add(new Dictionary<string, object> { { "id", p[0] }, { "name", byId[p[0]]["name"] }, { "at", p.Length > 1 ? p[1] : "" } }); if (recent.Count >= 12) break; }
        return Js.Serialize(new Dictionary<string, object> { { "installed", inst }, { "pinned", pinned }, { "recent", recent }, { "windows", wins },
            { "scanned", appsScanAt == DateTime.MinValue ? "" : appsScanAt.ToString("s") }, { "error", appsErr } });
    }
    static string AppLaunch(string id) {
        Dictionary<string, object> app; lock (appsLock) app = appsInstalled.FirstOrDefault(a => string.Equals((string)a["id"], id, StringComparison.OrdinalIgnoreCase));
        if (app == null) return "{\"ok\":false,\"error\":\"not an installed app\"}";
        List<Dictionary<string, object>> wins; lock (appsLock) wins = appsWindows;
        var w = wins.FirstOrDefault(x => string.Equals((string)x["app"], id, StringComparison.OrdinalIgnoreCase));
        if (w != null) { FocusHandle(new IntPtr(long.Parse((string)w["h"]))); TouchRecent(id); return "{\"ok\":true,\"focused\":true}"; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"shell:AppsFolder\\" + id + "\"") { UseShellExecute = false }); }
        catch (Exception e) { return "{\"ok\":false,\"error\":" + Js.Serialize(e.Message) + "}"; }
        TouchRecent(id); return "{\"ok\":true,\"launched\":true}";
    }
    static void FocusHandle(IntPtr h) { if (IsIconic(h)) ShowWindow(h, 9); SetForegroundWindow(h); }
    static string WindowFocus(string hs) {
        long v; if (!long.TryParse(hs, out v)) return "{\"ok\":false,\"error\":\"bad handle\"}";
        List<Dictionary<string, object>> wins; lock (appsLock) wins = appsWindows;
        if (!wins.Any(x => (string)x["h"] == hs)) return "{\"ok\":false,\"error\":\"not a listed window\"}";
        FocusHandle(new IntPtr(v)); return "{\"ok\":true}";
    }
    static string AppPin(string id, string on) {
        lock (appsLock) {
            if (!appsInstalled.Any(a => string.Equals((string)a["id"], id, StringComparison.OrdinalIgnoreCase))) return "{\"ok\":false,\"error\":\"not an installed app\"}";
            var p = ReadIds("pinned-apps.txt"); p.Remove(id); if (on != "0") p.Add(id); WriteIds("pinned-apps.txt", p);
        }
        return "{\"ok\":true}";
    }
    static string AppMove(string id, string to) {
        int n; if (!int.TryParse(to, out n)) return "{\"ok\":false,\"error\":\"bad index\"}";
        lock (appsLock) { var p = ReadIds("pinned-apps.txt"); if (!p.Remove(id)) return "{\"ok\":false,\"error\":\"not pinned\"}"; p.Insert(Math.Max(0, Math.Min(n, p.Count)), id); WriteIds("pinned-apps.txt", p); }
        return "{\"ok\":true}";
    }
}
