// Desk day feed for the central widget: GET /constellation/day.json
//  weather  - Open-Meteo (no key), lat/lon from constellation.ini wx_lat / wx_lon (default San Francisco), every 10 min
//  comms    - counts of toasts waiting in the Windows notification centre, read-only from the user's own wpndatabase.db
//             (winsqlite3.dll ships with Windows). Phone Link mirrors phone apps, so WhatsApp/LinkedIn/Discord/Gmail/texts
//             arrive as YourPhoneNotifications_<android package>. Nothing is written, nothing leaves the PC.
//  calendar / mail / tasks - classic Outlook through its own COM object model (accounts already signed in there;
//             no passwords handled here). Only attaches when constellation.ini outlook=1. Runs on its own STA thread.
// Read-only throughout. Part of StreamNative (same 127.0.0.1:4220 server).
using System; using System.IO; using System.Linq; using System.Text; using System.Threading; using System.Globalization;
using System.Collections.Generic; using System.Runtime.InteropServices; using System.Reflection;

static partial class StreamNative {
    static readonly object dayLock = new object();
    static Dictionary<string, object> dayWx, dayComms, dayOl; static string dayOlErr = "", dayWxErr = "", dayCommsErr = "";
    static Thread dayThread; static DateTime dayWxAt = DateTime.MinValue, dayCommsAt = DateTime.MinValue, dayOlAt = DateTime.MinValue;

    static string DayJson() {
        if (dayThread == null) lock (dayLock) if (dayThread == null) {
            dayThread = new Thread(DayLoop) { IsBackground = true, Name = "desk-day" }; dayThread.SetApartmentState(ApartmentState.STA); dayThread.Start(); }
        var d = new Dictionary<string, object> { { "v", 1 }, { "ts", DateTime.Now.ToString("s") } };
        lock (dayLock) {
            d["weather"] = dayWx != null ? (object)dayWx : new Dictionary<string, object> { { "error", dayWxErr == "" ? "loading" : dayWxErr } };
            d["comms"] = dayComms != null ? (object)dayComms : new Dictionary<string, object> { { "error", dayCommsErr == "" ? "loading" : dayCommsErr } };
            d["outlook"] = dayOl != null ? (object)dayOl : new Dictionary<string, object> { { "error", dayOlErr == "" ? (ConstCfg("outlook", "0") == "1" ? "loading" : "off") : dayOlErr } };
        }
        return Js.Serialize(d);
    }

    static void DayLoop() {
        while (true) {
            DateTime now = DateTime.Now;
            if ((now - dayCommsAt).TotalSeconds >= 10) { dayCommsAt = now; try { var c = ReadComms(); lock (dayLock) { dayComms = c; dayCommsErr = ""; } } catch (Exception e) { lock (dayLock) { dayComms = null; dayCommsErr = e.Message; } } }
            if ((now - dayWxAt).TotalSeconds >= 600) { dayWxAt = now; try { var w = ReadWeather(); lock (dayLock) { dayWx = w; dayWxErr = ""; } } catch (Exception e) { dayWxAt = now.AddSeconds(-480); lock (dayLock) { dayWxErr = e.Message; } } }
            if ((now - dayOlAt).TotalSeconds >= 60) { dayOlAt = now;
                if (ConstCfg("outlook", "0") == "1") { try { var o = ReadOutlook(); lock (dayLock) { dayOl = o; dayOlErr = ""; } } catch (Exception e) { lock (dayLock) { dayOl = null; dayOlErr = e.Message; } } }
                else lock (dayLock) { dayOl = null; dayOlErr = "off"; } }
            Thread.Sleep(2000);
        }
    }

    // ---------- weather ----------
    static Dictionary<string, object> ReadWeather() {
        string lat = ConstCfg("wx_lat", "37.7749"), lon = ConstCfg("wx_lon", "-122.4194");
        string u = "https://api.open-meteo.com/v1/forecast?latitude=" + lat + "&longitude=" + lon +
            "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,wind_speed_10m,is_day" +
            "&hourly=temperature_2m,precipitation_probability,weather_code&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,precipitation_probability_max" +
            "&temperature_unit=fahrenheit&wind_speed_unit=mph&timezone=America%2FLos_Angeles&forecast_days=7";
        var raw = Js.Deserialize<Dictionary<string, object>>(GetGz(u));
        if (raw == null || !raw.ContainsKey("current")) throw new Exception("weather: bad reply");
        raw.Remove("hourly_units"); raw.Remove("daily_units"); raw.Remove("current_units");
        raw["place"] = ConstCfg("wx_place", "San Francisco"); raw["fetched"] = DateTime.Now.ToString("s");
        return raw;
    }

    static string GetGz(string url) {   // gzip only: .NET 4's deflate reader rejects zlib-wrapped bodies ("Block length does not match")
        System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;
        var r = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url); r.Timeout = 15000; r.ReadWriteTimeout = 15000; r.UserAgent = "MooseNet-Desk/1.0";
        r.AutomaticDecompression = System.Net.DecompressionMethods.GZip;
        using (var w = r.GetResponse()) using (var sr = new StreamReader(w.GetResponseStream())) return sr.ReadToEnd();
    }

    // ---------- notification centre counts ----------
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open_v2")] static extern int sq_open(byte[] f, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_prepare16_v2", CharSet = CharSet.Unicode)] static extern int sq_prep(IntPtr db, string sql, int n, out IntPtr st, IntPtr tail);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_step")] static extern int sq_step(IntPtr st);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_text16")] static extern IntPtr sq_text(IntPtr st, int i);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_finalize")] static extern int sq_fin(IntPtr st);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close")] static extern int sq_close(IntPtr db);
    [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_busy_timeout")] static extern int sq_busy(IntPtr db, int ms);

    static string Channel(string id) {
        string s = id.ToLowerInvariant();
        if (s.Contains("discord")) return "discord";
        if (s.Contains("whatsapp")) return "whatsapp";
        if (s.Contains("linkedin")) return "linkedin";
        if (s.Contains("yourphonemessages") || s.Contains("yourphonecalls") || s.Contains("android.dialer") || s.Contains("android.apps.messaging") || s.Contains("android.messaging") || s.Contains("incallui")) return "phonelink";
        if (s.Contains("outlook") || s.Contains("windowslive.mail") || s.Contains("android.gm") || s.Contains("office.outlook") || s.Contains("mail")) return "email";
        return null;
    }
    static string ToastTitle(string payload) {   // first <text> of the toast = sender / caller name
        var m = System.Text.RegularExpressions.Regex.Match(payload ?? "", "<text[^>]*>([^<]{1,80})</text>");
        return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
    }
    static Dictionary<string, object> ReadComms() {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
        var ch = new Dictionary<string, Dictionary<string, object>>();
        foreach (string k in new[] { "discord", "whatsapp", "email", "linkedin", "phonelink" })
            ch[k] = new Dictionary<string, object> { { "unread", 0 }, { "missed", 0 }, { "last", "" }, { "last_at", "" }, { "from", "" } };
        IntPtr db, st; if (sq_open(Encoding.UTF8.GetBytes(path + "\0"), out db, 1, IntPtr.Zero) != 0) throw new Exception("notification db not readable");
        try {
            sq_busy(db, 1500);
            if (sq_prep(db, "select h.PrimaryId, n.ArrivalTime, n.Payload from Notification n join NotificationHandler h on h.RecordId=n.HandlerId where n.Type='toast' order by n.ArrivalTime", -1, out st, IntPtr.Zero) != 0) throw new Exception("notification db query failed");
            try {
                while (sq_step(st) == 100) {
                    string id = Marshal.PtrToStringUni(sq_text(st, 0)) ?? "", at = Marshal.PtrToStringUni(sq_text(st, 1)) ?? "";
                    IntPtr pp = sq_text(st, 2); string payload = pp == IntPtr.Zero ? "" : Marshal.PtrToStringUni(pp);
                    string c = Channel(id);
                    if (c == null && payload.IndexOf("linkedin", StringComparison.OrdinalIgnoreCase) >= 0) c = "linkedin";   // web push via a browser
                    if (c == null) continue;
                    var d = ch[c]; d["unread"] = (int)d["unread"] + 1;
                    if (id.IndexOf("Calls", StringComparison.OrdinalIgnoreCase) >= 0 || payload.IndexOf("missed call", StringComparison.OrdinalIgnoreCase) >= 0) d["missed"] = (int)d["missed"] + 1;
                    long ft; if (long.TryParse(at, out ft) && ft > 0) { DateTime t = DateTime.FromFileTimeUtc(ft).ToLocalTime(); d["last_at"] = t.ToString("s"); d["last"] = Ago(t); }
                    string who = ToastTitle(payload); if (who != "") d["from"] = who;
                }
            } finally { sq_fin(st); }
        } finally { sq_close(db); }
        var outd = new Dictionary<string, object>(); foreach (var kv in ch) outd[kv.Key] = kv.Value;
        return new Dictionary<string, object> { { "channels", outd }, { "source", "windows notification centre" } };
    }
    static string Ago(DateTime t) { TimeSpan s = DateTime.Now - t; if (s.TotalMinutes < 1) return "now"; if (s.TotalMinutes < 60) return (int)s.TotalMinutes + " m ago"; if (s.TotalHours < 24) return (int)s.TotalHours + " h ago"; return (int)s.TotalDays + " d ago"; }

    // ---------- classic Outlook (COM, late bound) ----------
    static object olApp;
    static object P(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, a); }
    static object M(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }
    static void SetP(object o, string name, object v) { o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new[] { v }); }
    static string ShortAcct(string s) { int i = s.IndexOf('@'); s = i > 0 ? s.Substring(0, i) : s; return s.Length > 18 ? s.Substring(0, 18) : s; }
    static Dictionary<string, object> ReadOutlook() {
        if (olApp == null) {
            try { olApp = Marshal.GetActiveObject("Outlook.Application"); }
            catch (Exception) { Type t = Type.GetTypeFromProgID("Outlook.Application"); if (t == null) throw new Exception("classic Outlook not installed"); olApp = Activator.CreateInstance(t); }
        }
        object ns;
        try { ns = M(olApp, "GetNamespace", "MAPI"); } catch (Exception) { olApp = null; throw new Exception("Outlook not reachable (retrying)"); }
        DateTime from = DateTime.Today, to = DateTime.Today.AddDays(2);
        var events = new List<Dictionary<string, object>>(); var mail = new List<object>(); var tasks = new List<Dictionary<string, object>>();
        int unreadTotal = 0;
        object stores = P(ns, "Stores"); int n = Convert.ToInt32(P(stores, "Count"));
        for (int i = 1; i <= n; i++) {
            object store = M(stores, "Item", i); string acct = "";
            try { acct = ShortAcct(Convert.ToString(P(store, "DisplayName"))); } catch (Exception) { }
            try { object inbox = M(store, "GetDefaultFolder", 6); int u = Convert.ToInt32(P(inbox, "UnReadItemCount")); unreadTotal += u; mail.Add(new Dictionary<string, object> { { "acct", acct }, { "unread", u } }); } catch (Exception) { }
            var cals = new List<object>();
            try { cals.Add(M(store, "GetDefaultFolder", 9)); } catch (Exception) {
                try { object root = M(store, "GetRootFolder"); object fs = P(root, "Folders"); int fc = Convert.ToInt32(P(fs, "Count"));
                    for (int j = 1; j <= fc; j++) { object f = M(fs, "Item", j); if (Convert.ToInt32(P(f, "DefaultItemType")) == 1) cals.Add(f); } } catch (Exception) { } }
            foreach (object cal in cals) {
                try {
                    object items = P(cal, "Items"); SetP(items, "IncludeRecurrences", true); M(items, "Sort", "[Start]");
                    string flt = "[Start] < '" + to.ToString("g", CultureInfo.GetCultureInfo("en-US")) + "' AND [End] > '" + from.ToString("g", CultureInfo.GetCultureInfo("en-US")) + "'";
                    object hits = M(items, "Restrict", flt); object it = M(hits, "GetFirst"); int guard = 0;
                    while (it != null && guard++ < 60) {
                        try {
                            DateTime s = (DateTime)P(it, "Start"), e = (DateTime)P(it, "End");
                            if (s >= to) break;
                            events.Add(new Dictionary<string, object> { { "title", Convert.ToString(P(it, "Subject")) }, { "start", s.ToString("s") }, { "end", e.ToString("s") },
                                { "all_day", Convert.ToBoolean(P(it, "AllDayEvent")) }, { "where", Convert.ToString(P(it, "Location")) }, { "cal", acct } });
                        } catch (Exception) { }
                        it = M(hits, "GetNext");
                    }
                } catch (Exception) { }
            }
        }
        try {
            object tf = M(ns, "GetDefaultFolder", 13); object ti = M(P(tf, "Items"), "Restrict", "[Complete] = False"); object it = M(ti, "GetFirst"); int guard = 0;
            while (it != null && guard++ < 80) {
                try { DateTime due = (DateTime)P(it, "DueDate"); tasks.Add(new Dictionary<string, object> { { "title", Convert.ToString(P(it, "Subject")) }, { "due", due.Year > 4000 ? "" : due.ToString("yyyy-MM-dd") } }); } catch (Exception) { }
                it = M(ti, "GetNext");
            }
        } catch (Exception) { }
        events.Sort((a, b) => string.CompareOrdinal((string)a["start"], (string)b["start"]));
        tasks.Sort((a, b) => { string x = (string)a["due"], y = (string)b["due"]; if (x == "") return y == "" ? 0 : 1; if (y == "") return -1; return string.CompareOrdinal(x, y); });
        return new Dictionary<string, object> { { "events", events.Take(24).ToArray() }, { "mail", mail.ToArray() }, { "unread", unreadTotal },
            { "tasks", tasks.Take(20).ToArray() }, { "fetched", DateTime.Now.ToString("s") }, { "source", "outlook" } };
    }
}
