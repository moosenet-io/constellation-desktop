// Steam on this PC (operator 17:44 PT: "see how much data we can get in from steam"). Local files only: no API key, no network.
//  GET /constellation/steam.json        -> running game (registry RunningAppID), recent + installed library, downloads, playtime
//  GET /constellation/steam/icon?appid= -> the game's cached library icon (jpg) from Steam's own librarycache; 404 when none
// Reads: HKCU\Software\Valve\Steam (SteamPath, RunningAppID), steamapps\libraryfolders.vdf, appmanifest_*.acf,
// userdata\<id>\config\localconfig.vdf (LastPlayed / Playtime per app). Friends data in localconfig is never read or served.
//  GET /constellation/steam/news?appids=a,b  -> recent public news for those games (Steam's public news API, no key; cached 30 min)
//  POST /constellation/zone/dock?app=steam   -> moves the Steam window into the right monitor's open game zone (left of the game bar)
//  GET /constellation/zone.json              -> {"app":"steam","in_zone":bool,"fullscreen":bool}
using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Text.RegularExpressions; using System.Net; using System.Runtime.InteropServices;

static partial class StreamNative {
    static string steamJson; static DateTime steamAt = DateTime.MinValue;
    static readonly HashSet<string> SteamSkip = new HashSet<string> { "228980", "1070560", "1391110", "1628350", "1826330", "2180100" };   // redistributables / runtimes
    static string SteamRoot() { try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) { var p = k == null ? null : k.GetValue("SteamPath") as string; return p == null ? null : p.Replace('/', '\\'); } } catch (Exception) { return null; } }
    static int SteamRunning() { try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) { object v = k == null ? null : k.GetValue("RunningAppID"); return v is int ? (int)v : 0; } } catch (Exception) { return 0; } }
    static string Vdf(string text, string key) { var m = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : null; }
    static long VdfL(string text, string key) { long v; return long.TryParse(Vdf(text, key), out v) ? v : 0; }
    static List<string> SteamLibs(string root) {
        var libs = new List<string> { root }; try { string lf = Path.Combine(root, @"steamapps\libraryfolders.vdf"); if (File.Exists(lf)) foreach (Match m in Regex.Matches(File.ReadAllText(lf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\")); } catch (Exception) { }
        return libs.Select(l => l.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
    }
    // per-app LastPlayed / Playtime (minutes) from the most recently written localconfig.vdf: scan "apps" { "<appid>" { ... } }
    static Dictionary<string, long[]> SteamPlay(string root) {
        var d = new Dictionary<string, long[]>(); try {
            var cfg = Directory.GetDirectories(Path.Combine(root, "userdata")).Select(u => Path.Combine(u, @"config\localconfig.vdf")).Where(File.Exists).OrderByDescending(File.GetLastWriteTime).FirstOrDefault(); if (cfg == null) return d;
            string t = File.ReadAllText(cfg); int a = t.IndexOf("\"apps\"", t.IndexOf("\"Steam\"") < 0 ? 0 : t.IndexOf("\"Steam\""), StringComparison.Ordinal); if (a < 0) return d;
            int i = t.IndexOf('{', a), depth = 0; string cur = null; int start = 0;
            for (int j = i; j < t.Length; j++) { char c = t[j];
                if (c == '{') { depth++; if (depth == 2) { var km = Regex.Match(t.Substring(Math.Max(i, j - 40), j - Math.Max(i, j - 40)), "\"(\\d+)\"\\s*$"); cur = km.Success ? km.Groups[1].Value : null; start = j; } }
                else if (c == '}') { if (depth == 2 && cur != null) { string blk = t.Substring(start, j - start); d[cur] = new[] { VdfL(blk, "LastPlayed"), VdfL(blk, "Playtime") }; cur = null; } depth--; if (depth == 0) break; } }
        } catch (Exception) { } return d;
    }
    static string SteamJson() {
        if (steamJson != null && (DateTime.Now - steamAt).TotalSeconds < 10) return steamJson;
        string root = SteamRoot(); var o = new Dictionary<string, object>();
        if (root == null || !Directory.Exists(root)) { o["connected"] = false; o["error"] = "Steam not installed"; return steamJson = Js.Serialize(o); }
        var play = SteamPlay(root); var apps = new Dictionary<string, Dictionary<string, object>>();
        foreach (string lib in SteamLibs(root)) { string sa = Path.Combine(lib, "steamapps"); if (!Directory.Exists(sa)) continue;
            foreach (string f in Directory.GetFiles(sa, "appmanifest_*.acf")) { try { string t = File.ReadAllText(f), id = Vdf(t, "appid"); if (id == null || SteamSkip.Contains(id) || apps.ContainsKey(id)) continue;
                long toDl = VdfL(t, "BytesToDownload"), dl = VdfL(t, "BytesDownloaded"), flags = VdfL(t, "StateFlags"); long[] pl; play.TryGetValue(id, out pl);
                long last = Math.Max(VdfL(t, "LastPlayed"), pl != null ? pl[0] : 0);
                var a = new Dictionary<string, object> { { "appid", id }, { "name", Vdf(t, "name") ?? id }, { "last", last }, { "size_gb", Math.Round(VdfL(t, "SizeOnDisk") / 1073741824.0, 1) }, { "minutes", pl != null ? pl[1] : 0 } };
                if (toDl > 0 && dl < toDl) { a["dl_pct"] = Math.Round(100.0 * dl / toDl, 1); a["dl_gb"] = Math.Round(toDl / 1073741824.0, 2); }
                if (flags != 4) a["state"] = (flags & 1024) != 0 ? "updating" : (flags & 2) != 0 ? "update required" : "flags " + flags;
                apps[id] = a; } catch (Exception) { } } }
        int run = SteamRunning(); var all = apps.Values.ToList();
        o["connected"] = true; o["running_appid"] = run; o["running_name"] = run != 0 && apps.ContainsKey(run.ToString()) ? apps[run.ToString()]["name"] : null;
        o["installed_n"] = all.Count; o["installed_gb"] = Math.Round(all.Sum(a => (double)a["size_gb"]), 0);
        o["recent"] = all.Where(a => (long)a["last"] > 0).OrderByDescending(a => (long)a["last"]).Take(16).ToList();
        o["most_played"] = all.Where(a => (long)a["minutes"] > 0).OrderByDescending(a => (long)a["minutes"]).Take(10).ToList();
        o["downloads"] = all.Where(a => a.ContainsKey("dl_pct") || a.ContainsKey("state")).Take(10).ToList();
        o["library"] = all.OrderBy(a => (string)a["name"]).Select(a => new Dictionary<string, object> { { "appid", a["appid"] }, { "name", a["name"] } }).ToList();
        o["source"] = "local Steam files"; steamAt = DateTime.Now; return steamJson = Js.Serialize(o);
    }
    static readonly Dictionary<string, byte[]> steamIcons = new Dictionary<string, byte[]>();
    static byte[] SteamIcon(string appid) {
        if (string.IsNullOrEmpty(appid) || !Regex.IsMatch(appid, @"^\d{1,10}$")) return null; byte[] b; if (steamIcons.TryGetValue(appid, out b)) return b;
        try { string root = SteamRoot(); if (root == null) return null; string lc = Path.Combine(root, @"appcache\librarycache");
            string dir = Path.Combine(lc, appid), pick = null;
            if (Directory.Exists(dir)) pick = Directory.GetFiles(dir, "*.jpg", SearchOption.AllDirectories).Where(f => Regex.IsMatch(Path.GetFileNameWithoutExtension(f), "^[0-9a-f]{40}$")).OrderBy(f => new FileInfo(f).Length).FirstOrDefault();   // the hashed small jpg is the icon
            if (pick == null && File.Exists(Path.Combine(lc, appid + "_icon.jpg"))) pick = Path.Combine(lc, appid + "_icon.jpg");
            b = pick == null ? null : File.ReadAllBytes(pick); } catch (Exception) { b = null; }
        if (steamIcons.Count < 400) steamIcons[appid] = b; return b;
    }
    // ---- news (public, no key) ----
    static readonly Dictionary<string, KeyValuePair<DateTime, List<Dictionary<string, object>>>> steamNews = new Dictionary<string, KeyValuePair<DateTime, List<Dictionary<string, object>>>>();
    static string SteamNews(string appids) {
        var all = new List<Dictionary<string, object>>(); if (string.IsNullOrEmpty(appids)) return Js.Serialize(new Dictionary<string, object> { { "items", all } });
        foreach (string id in appids.Split(',').Where(a => Regex.IsMatch(a, @"^\d{1,10}$")).Distinct().Take(8)) {
            KeyValuePair<DateTime, List<Dictionary<string, object>>> c;
            if (!steamNews.TryGetValue(id, out c) || (DateTime.Now - c.Key).TotalMinutes > 30) {
                var items = new List<Dictionary<string, object>>();
                try { var w = (HttpWebRequest)WebRequest.Create("https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid=" + id + "&count=3&maxlength=160&format=json"); w.Timeout = 6000; w.UserAgent = "MooseNet-desk";
                    using (var r = new StreamReader(w.GetResponse().GetResponseStream())) { var d = Js.DeserializeObject(r.ReadToEnd()) as Dictionary<string, object>; var ni = d != null && d.ContainsKey("appnews") ? (d["appnews"] as Dictionary<string, object>) : null;
                        var arr = ni != null && ni.ContainsKey("newsitems") ? ni["newsitems"] as object[] : null;
                        if (arr != null) foreach (var o in arr) { var n = o as Dictionary<string, object>; if (n == null) continue; items.Add(new Dictionary<string, object> { { "appid", id }, { "title", n.ContainsKey("title") ? n["title"] : "" }, { "date", n.ContainsKey("date") ? n["date"] : 0 }, { "feed", n.ContainsKey("feedlabel") ? n["feedlabel"] : "" }, { "url", n.ContainsKey("url") ? n["url"] : "" } }); } } }
                catch (Exception) { }
                c = new KeyValuePair<DateTime, List<Dictionary<string, object>>>(DateTime.Now, items); steamNews[id] = c; }
            all.AddRange(c.Value); }
        return Js.Serialize(new Dictionary<string, object> { { "items", all.OrderByDescending(n => Convert.ToInt64(n["date"])).Take(12).ToList() } });
    }
    // ---- game zone: put the Steam window in the open area of the right monitor; report fullscreen apps there ----
    static class ZW { public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l); [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid); [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r); [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c); [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        public struct RECT { public int L, T, R, B; } }
    static System.Drawing.Rectangle ZoneMon() { var s = System.Windows.Forms.Screen.AllScreens.OrderBy(q => q.Bounds.Width).ToArray(); if (s.Length < 3) return System.Drawing.Rectangle.Empty;
        return s.First(q => q.Bounds.Width > q.Bounds.Height && q.Bounds.Width < s.Last().Bounds.Width).Bounds; }
    static System.Drawing.Rectangle ZoneRect() { var m = ZoneMon(); if (m.IsEmpty) return m; double k = m.Height / 1440.0;   // the open area: right of the game wedge's column, left of the spine, between the bars
        return new System.Drawing.Rectangle(m.X + (int)(16 * k), m.Y + (int)(76 * k), m.Width - (int)((16 + 112) * k), m.Height - (int)((76 + 72) * k)); }
    static IntPtr SteamWindow() { IntPtr best = IntPtr.Zero; int area = 0; var ids = new HashSet<uint>(System.Diagnostics.Process.GetProcessesByName("steamwebhelper").Concat(System.Diagnostics.Process.GetProcessesByName("steam")).Select(p => (uint)p.Id));
        ZW.EnumWindows((h, l) => { if (!ZW.IsWindowVisible(h)) return true; uint pid; ZW.GetWindowThreadProcessId(h, out pid); if (!ids.Contains(pid)) return true; var sb = new System.Text.StringBuilder(256); ZW.GetWindowText(h, sb, 256); if (sb.ToString() != "Steam") return true;
            ZW.RECT r; ZW.GetWindowRect(h, out r); int a = (r.R - r.L) * (r.B - r.T); if (a > area) { area = a; best = h; } return true; }, IntPtr.Zero); return best; }
    static string ZoneDock(string app) {
        if (app != "steam") return "{\"ok\":false,\"error\":\"only steam is supported\"}"; var z = ZoneRect(); if (z.IsEmpty) return "{\"ok\":false,\"error\":\"right monitor not found\"}";
        IntPtr h = SteamWindow(); if (h == IntPtr.Zero) { try { System.Diagnostics.Process.Start("steam://open/main"); } catch (Exception) { } return "{\"ok\":false,\"error\":\"Steam window not open yet; asked Steam to open it, try again\"}"; }
        ZW.ShowWindow(h, 9); ZW.SetWindowPos(h, IntPtr.Zero, z.X, z.Y, z.Width, z.Height, 0x0040 | 0x0004); return "{\"ok\":true}";   // restore, then place (SHOWWINDOW | NOZORDER)
    }
    static string ZoneJson() { System.Drawing.Rectangle z = ZoneRect(), m = ZoneMon(); bool inZone = false, full = false;
        if (!z.IsEmpty) { IntPtr h = SteamWindow(); if (h != IntPtr.Zero) { ZW.RECT r; ZW.GetWindowRect(h, out r); var wr = System.Drawing.Rectangle.FromLTRB(r.L, r.T, r.R, r.B); inZone = z.IntersectsWith(wr) && wr.Width * wr.Height > 0 && System.Drawing.Rectangle.Intersect(z, wr).Width * System.Drawing.Rectangle.Intersect(z, wr).Height > wr.Width * wr.Height / 2; }
            IntPtr f = ZW.GetForegroundWindow(); if (f != IntPtr.Zero) { ZW.RECT r; ZW.GetWindowRect(f, out r); full = Math.Abs(r.L - m.X) <= 2 && Math.Abs(r.T - m.Y) <= 2 && Math.Abs(r.R - m.Right) <= 2 && Math.Abs(r.B - m.Bottom) <= 2; } }
        return "{\"app\":\"steam\",\"in_zone\":" + (inZone ? "true" : "false") + ",\"fullscreen\":" + (full ? "true" : "false") + "}"; }
}
