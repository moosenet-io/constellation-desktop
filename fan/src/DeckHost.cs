// MooseNet Deck host - runs the Stream Deck XL from operator's existing Elgato profiles (ProfilesV3, read-only) and hosts the
// existing Stream Deck plugins over the public Stream Deck SDK WebSocket protocol, so Spotify, Hue, Streamlabs, Discord,
// Volume Controller, Advanced Launcher, Lorby AAO, FlightTracker... keep working without the Elgato app.
// Built-in actions implemented natively: hotkey (up to 4 strokes), multi-action routines (+ delays), folders (open child /
// back to parent), pages (goto / next / previous), switch profile, website, open, text, sleep. Animated GIF key images.
// MooseNet native actions (title prefix "mn:" or our own config\deck pages) drive lighting, system modes and Terminus tiles.
// C# 5 (in-box csc). Settings that plugins write are kept in fan\state\deck-store.json; Elgato's files are never written.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using HidSharp;

// ---------------------------------------------------------------- minimal RFC 6455 WebSocket server (text frames only)
class WsConn {
    public TcpClient Tcp; public NetworkStream S; public string PluginUuid, RequestHead, PiCtx, PiPlugin; readonly object wlock = new object();
    public bool Handshake() {
        StringBuilder sb = new StringBuilder(); byte[] one = new byte[1];
        while (!sb.ToString().EndsWith("\r\n\r\n")) { if (S.Read(one, 0, 1) <= 0) return false; sb.Append((char)one[0]); if (sb.Length > 16384) return false; }
        RequestHead = sb.ToString(); string key = null; foreach (string line in sb.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None)) if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)) key = line.Substring(18).Trim();
        if (key == null) return false;
        string acc; using (SHA1 sha = SHA1.Create()) acc = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        byte[] resp = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + acc + "\r\n\r\n");
        S.Write(resp, 0, resp.Length); return true;
    }
    static void ReadFull(NetworkStream s, byte[] b, int n) { int got = 0; while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) throw new IOException("closed"); got += r; } }
    public string Receive() {   // returns null on close
        MemoryStream msg = new MemoryStream();
        while (true) {
            byte[] h = new byte[2]; ReadFull(S, h, 2);
            bool fin = (h[0] & 0x80) != 0; int op = h[0] & 0x0F; bool masked = (h[1] & 0x80) != 0; long len = h[1] & 0x7F;
            if (len == 126) { byte[] e = new byte[2]; ReadFull(S, e, 2); len = (e[0] << 8) | e[1]; }
            else if (len == 127) { byte[] e = new byte[8]; ReadFull(S, e, 8); len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | e[i]; }
            byte[] mask = new byte[4]; if (masked) ReadFull(S, mask, 4);
            byte[] data = new byte[len]; ReadFull(S, data, (int)len); if (masked) for (int i = 0; i < data.Length; i++) data[i] ^= mask[i % 4];
            if (op == 8) return null;
            if (op == 9) { SendFrame(10, data); continue; }
            if (op == 10) continue;
            msg.Write(data, 0, data.Length); if (fin) return Encoding.UTF8.GetString(msg.ToArray());
        }
    }
    void SendFrame(int op, byte[] data) {
        lock (wlock) {
            MemoryStream m = new MemoryStream(); m.WriteByte((byte)(0x80 | op));
            if (data.Length < 126) m.WriteByte((byte)data.Length);
            else if (data.Length < 65536) { m.WriteByte(126); m.WriteByte((byte)(data.Length >> 8)); m.WriteByte((byte)data.Length); }
            else { m.WriteByte(127); for (int i = 7; i >= 0; i--) m.WriteByte((byte)((long)data.Length >> (8 * i))); }
            m.Write(data, 0, data.Length); byte[] all = m.ToArray(); S.Write(all, 0, all.Length);
        }
    }
    public void Send(string json) { try { SendFrame(1, Encoding.UTF8.GetBytes(json)); } catch (Exception) { } }
}

// ---------------------------------------------------------------- model
class DAction {
    public string Uuid, Context, Name, PluginUuid; public Dictionary<string, object> Settings; public int State;
    public List<Dictionary<string, object>> States = new List<Dictionary<string, object>>();
    public List<List<DAction>> Routine;            // multi-action: list of steps (each a list of actions run together)
    public string PageDir;                          // folder containing Images/
    public string ImgOverride, TitleOverride;       // set by plugins
    public Dictionary<int, string> ImgByState = new Dictionary<int, string>(), TitleByState = new Dictionary<int, string>();
    public DateTime Flash = DateTime.MinValue; public bool FlashOk;
}
class DPage { public string Id, Dir, Name; public DAction[] Keys = new DAction[32]; }
class DProfile { public string Id, Name, Dir, App; public List<string> PageOrder = new List<string>(); public Dictionary<string, DPage> Pages = new Dictionary<string, DPage>(StringComparer.OrdinalIgnoreCase); public string DefaultPage; }

static class DeckHost {
    static string Root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
    static string Node = Path.Combine(Path.GetDirectoryName(Root), "node");
    // Elgato data: the app's own folder while it exists, otherwise MooseNet's copy (deck-runtime) after the app is uninstalled
    static string Elgato = Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Elgato", "StreamDeck", "Plugins"))
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Elgato", "StreamDeck") : Path.Combine(RuntimeDir, "appdata");
    static string RuntimeDir { get { return Path.Combine(Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')), "deck-runtime"); } }
    static JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 512 };
    static void Log(string s) { try { lock (Js) File.AppendAllText(Path.Combine(Root, "logs", "deck.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n"); } catch (Exception) { } }
    const string DeviceId = "MNDECK1";

    // ---------------- profiles ----------------
    static Dictionary<string, DProfile> profiles = new Dictionary<string, DProfile>(StringComparer.OrdinalIgnoreCase);
    static object O(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
    static string S(Dictionary<string, object> d, string k) { object v = O(d, k); return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture); }
    static DAction ParseAction(Dictionary<string, object> a, string dir) {
        DAction x = new DAction(); x.Uuid = S(a, "UUID") ?? ""; x.Context = S(a, "ActionID") ?? Guid.NewGuid().ToString(); x.Name = S(a, "Name") ?? "";
        Dictionary<string, object> pl = O(a, "Plugin") as Dictionary<string, object>; x.PluginUuid = pl != null ? S(pl, "UUID") : null;
        x.Settings = O(a, "Settings") as Dictionary<string, object> ?? new Dictionary<string, object>();
        object st = O(a, "State"); x.State = st == null ? 0 : Convert.ToInt32(st);
        ArrayList sts = O(a, "States") as ArrayList; if (sts != null) foreach (object o in sts) x.States.Add(o as Dictionary<string, object> ?? new Dictionary<string, object>());
        x.PageDir = dir;
        ArrayList acts = O(a, "Actions") as ArrayList;
        if (acts != null) { x.Routine = new List<List<DAction>>(); foreach (object step in acts) { List<DAction> l = new List<DAction>(); ArrayList inner = O(step as Dictionary<string, object>, "Actions") as ArrayList; if (inner != null) foreach (object ia in inner) l.Add(ParseAction(ia as Dictionary<string, object>, dir)); x.Routine.Add(l); } }
        return x;
    }
    static void LoadProfiles() {
        profiles.Clear();
        string pv = Path.Combine(Elgato, "ProfilesV3"); if (!Directory.Exists(pv)) { Log("no ProfilesV3"); return; }
        foreach (string pd in Directory.GetDirectories(pv, "*.sdProfile")) {
            try {
                Dictionary<string, object> m = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(pd, "manifest.json")));
                DProfile p = new DProfile(); p.Id = Path.GetFileNameWithoutExtension(pd); p.Name = S(m, "Name"); p.Dir = pd; p.App = S(m, "AppIdentifier");
                Dictionary<string, object> pages = O(m, "Pages") as Dictionary<string, object>;
                if (pages != null) { ArrayList order = O(pages, "Pages") as ArrayList; if (order != null) foreach (object o in order) p.PageOrder.Add(Convert.ToString(o)); p.DefaultPage = S(pages, "Current") ?? S(pages, "Default"); }
                foreach (string sub in Directory.GetDirectories(Path.Combine(pd, "Profiles"))) {
                    string mf = Path.Combine(sub, "manifest.json"); if (!File.Exists(mf)) continue;
                    Dictionary<string, object> pm = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(mf));
                    DPage pg = new DPage(); pg.Id = Path.GetFileName(sub); pg.Dir = sub; pg.Name = S(pm, "Name");
                    ArrayList ctls = O(pm, "Controllers") as ArrayList;
                    if (ctls != null) foreach (object c in ctls) {
                        Dictionary<string, object> acts = O(c as Dictionary<string, object>, "Actions") as Dictionary<string, object>; if (acts == null) continue;
                        foreach (KeyValuePair<string, object> kv in acts) { string[] cr = kv.Key.Split(','); int col = int.Parse(cr[0]), row = int.Parse(cr[1]); int idx = row * 8 + col; if (idx >= 0 && idx < 32) pg.Keys[idx] = ParseAction(kv.Value as Dictionary<string, object>, sub); }
                    }
                    p.Pages[pg.Id] = pg;
                }
                profiles[p.Id] = p;
            } catch (Exception e) { Log("profile " + pd + ": " + e.Message); }
        }
        Log("profiles: " + string.Join(", ", profiles.Values.Select(p => p.Name + "(" + p.Pages.Count + ")").ToArray()));
    }

    // ---------------- deck HID ----------------
    static HidStream hs; static HidDevice dev; static int outLen;
    static bool Open() { foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x0FD9, 0x006C)) { HidStream s; if (d.TryOpen(out s)) { dev = d; hs = s; outLen = d.GetMaxOutputReportLength(); hs.ReadTimeout = 30; return true; } } return false; }
    static DateTime nightBriAt = DateTime.MinValue;
    static bool Brightness(int pct) { try { byte[] r = new byte[dev.GetMaxFeatureReportLength()]; r[0] = 0x03; r[1] = 0x08; r[2] = (byte)Math.Max(0, Math.Min(100, pct)); hs.SetFeature(r); return true; } catch (Exception e) { Log("brightness " + pct + ": " + e.Message); return false; } }
    // ---- overnight page (operator 2026-12-09 12:04 PT): while control\OVERNIGHT exists the deck shows ONLY the power buttons
    // light.txt deck_night_keys=normal (default, one key) | normal,high ; deck_night_brightness=30 (0-100)
    static volatile bool nightNow = false; static string nightKeys = "normal";
    static int NightKeyAt(int k) { bool both = nightKeys.Contains("high"); if (k == 11) return 1; if (both && k == 12) return 2; return 0; }   // 1 normal, 2 high power
    static byte[] NightKey(int k, bool pressed) {
        int kind = NightKeyAt(k);
        using (Bitmap b = new Bitmap(96, 96)) {
            using (Graphics g = Graphics.FromImage(b)) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.Clear(Color.Black);
                if (kind != 0) {
                    Color c = kind == 1 ? Color.FromArgb(124, 245, 196) : Color.FromArgb(255, 196, 107);
                    using (GraphicsPath rp = RoundRect(new RectangleF(6, 6, 84, 84), 16)) {
                        if (pressed) using (SolidBrush f = new SolidBrush(Color.FromArgb(90, c))) g.FillPath(f, rp);
                        using (Pen rim = new Pen(Color.FromArgb(pressed ? 255 : 150, c), 2f)) g.DrawPath(rim, rp); }
                    using (Pen p = new Pen(c, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                        if (kind == 1) { g.DrawArc(p, 30, 22, 36, 36, -55, 290); g.DrawLine(p, 48, 16, 48, 38); }   // power glyph
                        else { PointF[] bolt = { new PointF(53, 14), new PointF(36, 44), new PointF(49, 44), new PointF(42, 66), new PointF(62, 34), new PointF(49, 34) }; using (SolidBrush bf = new SolidBrush(c)) g.FillPolygon(bf, bolt); } }
                    using (Font f = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel)) using (SolidBrush br = new SolidBrush(Color.FromArgb(230, 245, 243, 255)))
                        g.DrawString(kind == 1 ? "Normal" : "High power", f, br, new RectangleF(0, 68, 96, 20), new StringFormat { Alignment = StringAlignment.Center });
                }
            }
            b.RotateFlip(RotateFlipType.Rotate180FlipNone);
            using (MemoryStream ms = new MemoryStream()) { b.Save(ms, jpeg, jq); return ms.ToArray(); }
        }
    }
    static readonly object hidLock = new object();
    static void SendImage(int key, byte[] jpg) {
        lock (hidLock) {
            int pageNo = 0, sent = 0, payload = outLen - 8;
            while (sent < jpg.Length) {
                int n = Math.Min(payload, jpg.Length - sent); byte[] p = new byte[outLen];
                p[0] = 0x02; p[1] = 0x07; p[2] = (byte)key; p[3] = (byte)(sent + n >= jpg.Length ? 1 : 0); p[4] = (byte)(n & 255); p[5] = (byte)(n >> 8); p[6] = (byte)(pageNo & 255); p[7] = (byte)(pageNo >> 8);
                Array.Copy(jpg, sent, p, 8, n); hs.Write(p); sent += n; pageNo++;
            }
        }
    }

    // ---------------- images (png/jpg/gif via GDI+, webp via WIC when the codec is installed, data URLs from plugins) ----------------
    class Anim { public List<Bitmap> Frames = new List<Bitmap>(); public List<int> Delays = new List<int>(); }
    static Dictionary<string, Anim> imgCache = new Dictionary<string, Anim>();
    static Anim LoadImage(string src) {
        if (string.IsNullOrEmpty(src)) return null; Anim a; if (imgCache.TryGetValue(src, out a)) return a; a = null;
        try {
            byte[] bytes = null;
            if (src.StartsWith("data:")) {
                int comma = src.IndexOf(','); string meta = src.Substring(0, comma); string body = src.Substring(comma + 1);
                bytes = meta.Contains("base64") ? Convert.FromBase64String(body) : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(body));
                if (meta.Contains("svg")) { a = SvgAnim(Encoding.UTF8.GetString(bytes)); imgCache[src] = a; return a; }
            } else if (src.TrimStart().StartsWith("<svg") || src.TrimStart().StartsWith("<?xml")) { a = SvgAnim(src); imgCache[src] = a; return a; }
            else {
                string f = ResolveImg(src);
                if (f != null && f.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) { a = SvgAnim(File.ReadAllText(f)); imgCache[src] = a; return a; }
                if (f != null) bytes = File.ReadAllBytes(f);
            }
            if (bytes != null) a = Decode(bytes);
        } catch (Exception e) { Log("image " + (src.Length > 60 ? src.Substring(0, 60) : src) + ": " + e.Message); }
        if (imgCache.Count > 400) imgCache.Clear();
        imgCache[src] = a; return a;
    }
    static Anim SvgAnim(string svg) {
        try { Bitmap b = SvgLite.Render(svg, 96); if (b == null) return null; Anim a = new Anim(); a.Frames.Add(b); a.Delays.Add(1000); return a; }
        catch (Exception e) { Log("svg: " + e.Message); return null; }
    }
    // a path as plugins/manifests give it: maybe without extension; prefer the @2x bitmap, then svg
    static string ResolveImg(string src) {
        if (string.IsNullOrEmpty(src)) return null;
        foreach (string c in new[] { src, src + "@2x.png", src + ".png", src + ".svg", src + ".gif", src + ".jpg" }) { try { if (File.Exists(c)) return c; } catch (Exception) { } }
        return null;
    }
    // default key icon when the profile has no custom image: plugin manifest (if readable) else a best name match in the plugin folder
    static Dictionary<string, string> defIcon = new Dictionary<string, string>();
    static string DefaultIcon(DAction a) {
        string key = a.Uuid + "#" + a.State; string hit; if (defIcon.TryGetValue(key, out hit)) return hit; hit = null;
        try {
            string pu = PluginOf(a); string dir;
            if (pu == null || !pluginDirs.TryGetValue(pu, out dir)) {   // built-in action: Elgato's own plugin folders in the install dir
                dir = null; string bi = Directory.Exists(@"C:\Program Files\Elgato\StreamDeck\Plugins") ? @"C:\Program Files\Elgato\StreamDeck\Plugins" : Path.Combine(RuntimeDir, "builtin-plugins");
                for (string u = a.Uuid; u.Contains("."); u = u.Substring(0, u.LastIndexOf('.'))) { string d = Path.Combine(bi, u + ".sdPlugin"); if (Directory.Exists(d)) { dir = d; pu = u; break; } }
                if (dir == null) { defIcon[key] = null; return null; }
            }
            string mf = Path.Combine(dir, "manifest.json"); string txt = File.Exists(mf) ? File.ReadAllText(mf) : "";
            if (txt.TrimStart().StartsWith("{")) {
                Dictionary<string, object> m = Js.Deserialize<Dictionary<string, object>>(txt);
                foreach (object o in (O(m, "Actions") as System.Collections.ArrayList) ?? new System.Collections.ArrayList()) {
                    Dictionary<string, object> ac = o as Dictionary<string, object>; if (ac == null || !string.Equals(S(ac, "UUID"), a.Uuid, StringComparison.OrdinalIgnoreCase)) continue;
                    System.Collections.ArrayList sts = O(ac, "States") as System.Collections.ArrayList; string img = null;
                    if (sts != null && sts.Count > 0) { Dictionary<string, object> st = sts[Math.Max(0, Math.Min(sts.Count - 1, a.State))] as Dictionary<string, object>; if (st != null) img = S(st, "Image"); }
                    if (img == null) img = S(ac, "Icon");
                    if (img != null) hit = ResolveImg(Path.Combine(dir, img.Replace('/', '\\')));
                }
            }
            if (hit == null) hit = GuessIcon(dir, pu, a);
        } catch (Exception e) { Log("default icon " + a.Uuid + ": " + e.Message); }
        defIcon[key] = hit; return hit;
    }
    static string Norm(string x) { StringBuilder b = new StringBuilder(); foreach (char ch in x.ToLowerInvariant()) if (char.IsLetterOrDigit(ch)) b.Append(ch); return b.ToString(); }
    static string GuessIcon(string dir, string pluginUuid, DAction a) {
        string suffix = a.Uuid.StartsWith(pluginUuid + ".", StringComparison.OrdinalIgnoreCase) ? a.Uuid.Substring(pluginUuid.Length + 1) : a.Uuid.Substring(a.Uuid.LastIndexOf('.') + 1);
        string pname = pluginUuid.Substring(pluginUuid.LastIndexOf('.') + 1).ToLowerInvariant();
        List<string> toks = new List<string>();
        foreach (string t in suffix.ToLowerInvariant().Split('.', '-', '_')) {
            string u = t; if (u.StartsWith(pname) && u.Length > pname.Length) u = u.Substring(pname.Length);
            u = u.Replace("voltoggle", "volumemute").Replace("vol", "volume").Replace("volumeume", "volume");
            if (u != "") toks.Add(Norm(u));
        }
        if (toks.Count == 0) return null;
        string best = null; int bestScore = int.MaxValue;
        foreach (string f in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories)) {
            string ext = Path.GetExtension(f).ToLowerInvariant(); if (ext != ".png" && ext != ".svg") continue;
            string rel = f.Substring(dir.Length).ToLowerInvariant(); if (rel.Contains("node_modules") || rel.Contains("\\pi\\") || rel.Contains("setup") || rel.Contains("@2x")) continue;
            string n = Norm(Path.ChangeExtension(rel, null)); if (n.Contains("category") || n.Contains("plugin") || n.Contains("marketplace")) continue;
            if (!toks.All(t => n.Contains(t))) continue;
            int score = n.Length * 2 + (n.EndsWith(a.State.ToString()) ? -6 : 0) + (rel.Contains("action") || rel.Contains("icon") ? -3 : 0);
            if (score < bestScore) { bestScore = score; best = f; }
        }
        if (best == null) foreach (string c in new[] { "icon.png", "Images\\icon.png", "imgs\\icon.png" }) { string f = Path.Combine(dir, c); if (File.Exists(f)) { best = f; break; } }
        if (best != null && best.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) { string x2 = best.Substring(0, best.Length - 4) + "@2x.png"; if (File.Exists(x2)) best = x2; }
        return best;
    }
    // Animated WebP (how the Elgato app stores GIF buttons). Windows' WebP codec decodes still images only, so each
    // ANMF frame is re-wrapped as a still WebP, decoded with WIC, then composited (blend/dispose) onto the canvas.
    static Anim DecodeWebpAnim(byte[] b) {
        if (b.Length < 30 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WEBP" || Encoding.ASCII.GetString(b, 12, 4) != "VP8X") return null;
        if ((b[20] & 0x02) == 0) return null;   // not animated
        int cw = 1 + (b[24] | b[25] << 8 | b[26] << 16), ch = 1 + (b[27] | b[28] << 8 | b[29] << 16);
        Anim a = new Anim();
        using (Bitmap canvas = new Bitmap(cw, ch, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
            Rectangle prevRect = Rectangle.Empty; bool prevDispose = false;
            int pos = 12;
            while (pos + 8 <= b.Length && a.Frames.Count < 240) {
                string id = Encoding.ASCII.GetString(b, pos, 4); int size = BitConverter.ToInt32(b, pos + 4); int data = pos + 8;
                if (size < 0 || data + size > b.Length) break;
                if (id == "ANMF" && size >= 16) {
                    int fx = 2 * (b[data] | b[data + 1] << 8 | b[data + 2] << 16), fy = 2 * (b[data + 3] | b[data + 4] << 8 | b[data + 5] << 16);
                    int fw = 1 + (b[data + 6] | b[data + 7] << 8 | b[data + 8] << 16), fh = 1 + (b[data + 9] | b[data + 10] << 8 | b[data + 11] << 16);
                    int dur = b[data + 12] | b[data + 13] << 8 | b[data + 14] << 16; byte flags = b[data + 15];
                    bool noBlend = (flags & 0x02) != 0, dispose = (flags & 0x01) != 0;
                    // frame sub-chunks (optional ALPH + VP8/VP8L) -> standalone WebP
                    int sub = data + 16, end = data + size; byte[] alph = null, img = null; string imgId = null;
                    while (sub + 8 <= end) { string sid = Encoding.ASCII.GetString(b, sub, 4); int ss = BitConverter.ToInt32(b, sub + 4); if (ss < 0 || sub + 8 + ss > end) break;
                        byte[] chunk = new byte[8 + ss + (ss & 1)]; Array.Copy(b, sub, chunk, 0, Math.Min(chunk.Length, end - sub));
                        if (sid == "ALPH") alph = chunk; else if (sid == "VP8 " || sid == "VP8L") { img = chunk; imgId = sid; }
                        sub += 8 + ss + (ss & 1); }
                    if (img != null) {
                        MemoryStream w = new MemoryStream(); BinaryWriter bw = new BinaryWriter(w);
                        bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write(0); bw.Write(Encoding.ASCII.GetBytes("WEBP"));
                        if (alph != null && imgId == "VP8 ") {
                            bw.Write(Encoding.ASCII.GetBytes("VP8X")); bw.Write(10); bw.Write((byte)0x10); bw.Write(new byte[3]);
                            int w1 = fw - 1, h1 = fh - 1; bw.Write((byte)w1); bw.Write((byte)(w1 >> 8)); bw.Write((byte)(w1 >> 16)); bw.Write((byte)h1); bw.Write((byte)(h1 >> 8)); bw.Write((byte)(h1 >> 16));
                            bw.Write(alph);
                        }
                        bw.Write(img); bw.Flush(); byte[] still = w.ToArray(); BitConverter.GetBytes(still.Length - 8).CopyTo(still, 4);
                        Bitmap fr = DecodeStill(still);
                        using (Graphics g = Graphics.FromImage(canvas)) {
                            if (prevDispose && prevRect.Width > 0) { g.CompositingMode = CompositingMode.SourceCopy; using (SolidBrush clr = new SolidBrush(Color.Transparent)) g.FillRectangle(clr, prevRect); }
                            if (fr != null) { g.CompositingMode = noBlend ? CompositingMode.SourceCopy : CompositingMode.SourceOver; g.DrawImage(fr, new Rectangle(fx, fy, fw, fh)); fr.Dispose(); }
                        }
                        Bitmap k = new Bitmap(96, 96); using (Graphics g = Graphics.FromImage(k)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(canvas, 0, 0, 96, 96); }
                        a.Frames.Add(k); a.Delays.Add(Math.Max(20, dur == 0 ? 100 : dur));
                        prevRect = new Rectangle(fx, fy, fw, fh); prevDispose = dispose;
                    }
                }
                pos = data + size + (size & 1);
            }
        }
        return a.Frames.Count > 0 ? a : null;
    }
    static Bitmap DecodeStill(byte[] webp) {
        try {
            using (MemoryStream ms = new MemoryStream(webp)) {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(ms, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var src = new System.Windows.Media.Imaging.FormatConvertedBitmap(dec.Frames[0], System.Windows.Media.PixelFormats.Bgra32, null, 0);
                int w = src.PixelWidth, h = src.PixelHeight; byte[] px = new byte[w * h * 4]; src.CopyPixels(px, w * 4, 0);
                Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var bd = bmp.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(px, y * w * 4, bd.Scan0 + y * bd.Stride, w * 4);
                bmp.UnlockBits(bd); return bmp;
            }
        } catch (Exception e) { Log("webp frame: " + e.Message); return null; }
    }
    static Anim Decode(byte[] bytes) {
        Anim a = new Anim();
        try { Anim wa = DecodeWebpAnim(bytes); if (wa != null) return wa; } catch (Exception e) { Log("webp anim: " + e.Message); }
        try {
            using (MemoryStream ms = new MemoryStream(bytes)) using (Image img = Image.FromStream(ms)) {
                int frames = 1; FrameDimension fd = null;
                try { fd = new FrameDimension(img.FrameDimensionsList[0]); frames = img.GetFrameCount(fd); } catch (Exception) { }
                byte[] delays = null; try { delays = img.GetPropertyItem(0x5100).Value; } catch (Exception) { }
                for (int i = 0; i < frames; i++) {
                    if (frames > 1) img.SelectActiveFrame(fd, i);
                    Bitmap b = new Bitmap(96, 96); using (Graphics g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, 96, 96); }
                    a.Frames.Add(b); int d = delays != null && delays.Length >= (i + 1) * 4 ? BitConverter.ToInt32(delays, i * 4) * 10 : 100; a.Delays.Add(Math.Max(40, d));
                }
            }
            return a;
        } catch (Exception) { }
        try {   // WIC (WebP etc.)
            using (MemoryStream ms = new MemoryStream(bytes)) {
                var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(ms, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(dec.Frames[0]);
                using (MemoryStream o = new MemoryStream()) { enc.Save(o); o.Position = 0; using (Image img = Image.FromStream(o)) { Bitmap b = new Bitmap(96, 96); using (Graphics g = Graphics.FromImage(b)) g.DrawImage(img, 0, 0, 96, 96); a.Frames.Add(b); a.Delays.Add(1000); } }
            }
            return a;
        } catch (Exception) { return null; }
    }

    // ---------------- rendering ----------------
    static ImageCodecInfo jpeg; static EncoderParameters jq; static bool Shine = true;   // light.txt deck_shine=0 turns the sweep off
    static Dictionary<string, object> StateOf(DAction a) { return a.States.Count == 0 ? new Dictionary<string, object>() : a.States[Math.Max(0, Math.Min(a.States.Count - 1, a.State))]; }
    static byte[] Render(DAction a, int frame, bool pressed, out int delay) { return Render(a, frame, pressed, out delay, -1); }
    // ---------------- live canvas: the deck's slice of the room lighting (DeckCanvas.cs) ----------------
    static byte[] canvasRgb = new byte[DeckCanvas.W * DeckCanvas.H * 3]; static Bitmap canvasBmp; static bool canvasOn = true; static int deckFps = 15;
    static DateTime canvasAt = DateTime.MinValue, canvasSeen = DateTime.MinValue; static int cvFrames; static double cvMs; static DateTime cvStat = DateTime.Now;
    static bool CanvasLive { get { return canvasOn && canvasBmp != null && (DateTime.Now - canvasSeen).TotalSeconds < 3; } }
    static void PullCanvas() {
        if (!canvasOn || (DateTime.Now - canvasAt).TotalMilliseconds < 1000.0 / Math.Max(1, deckFps)) return; canvasAt = DateTime.Now;
        if (!DeckCanvas.Read(canvasRgb)) return; canvasSeen = DateTime.Now;
        Bitmap nb = new Bitmap(DeckCanvas.W, DeckCanvas.H, PixelFormat.Format24bppRgb);
        BitmapData bd = nb.LockBits(new Rectangle(0, 0, DeckCanvas.W, DeckCanvas.H), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        byte[] row = new byte[bd.Stride];
        for (int y = 0; y < DeckCanvas.H; y++) { for (int x = 0; x < DeckCanvas.W; x++) { int i = (y * DeckCanvas.W + x) * 3; row[x * 3] = canvasRgb[i + 2]; row[x * 3 + 1] = canvasRgb[i + 1]; row[x * 3 + 2] = canvasRgb[i]; }
            System.Runtime.InteropServices.Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, bd.Stride); }
        nb.UnlockBits(bd); Bitmap old = canvasBmp; canvasBmp = nb; if (old != null) old.Dispose();
        for (int k = 0; k < 32; k++) dirty[k] = true;
    }
    static void PaintCanvas(Graphics g, int key) {
        int r = key / 8, c = key % 8; int cw = DeckCanvas.W / 8, ch = DeckCanvas.H / 4;
        InterpolationMode im = g.InterpolationMode; PixelOffsetMode pm = g.PixelOffsetMode; g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(canvasBmp, new Rectangle(0, 0, 96, 96), new RectangleF(c * cw, r * ch, cw, ch), GraphicsUnit.Pixel);
        g.InterpolationMode = im; g.PixelOffsetMode = pm;
    }
    static GraphicsPath RoundRect(RectangleF r, float rad) { GraphicsPath p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
    static Dictionary<Bitmap, bool> opaqueCache = new Dictionary<Bitmap, bool>();
    static bool Opaque(Bitmap b) {
        bool o; if (opaqueCache.TryGetValue(b, out o)) return o;
        // a "tile" = artwork that fills most of the key (rounded corners allowed); glyph icons on transparency are not tiles
        try { int n = 0, hit = 0; for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) { Color px = b.GetPixel((int)((x + 0.5) * b.Width / 16), (int)((y + 0.5) * b.Height / 16)); n++;
                  if (px.A > 200) hit++; }
              o = hit > n * 0.62; } catch (Exception) { o = true; }
        opaqueCache[b] = o; return o;
    }
    static byte[] Render(DAction a, int frame, bool pressed, out int delay, int key) {
        delay = 0; bool live = key >= 0 && CanvasLive;
        using (Bitmap b = new Bitmap(96, 96)) {
            using (Graphics g = Graphics.FromImage(b)) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.Clear(Color.Black);
                if (live) PaintCanvas(g, key);
                if (a != null && DeckNative.Handles(a)) { delay = DeckNative.Paint(g, a, live, DeckCanvas.Scene != "" ? DeckCanvas.Scene : DeckNative.CurScene); }
                else if (a != null) {
                    Dictionary<string, object> st = StateOf(a);
                    string img = null; string ov; if (a.ImgByState.TryGetValue(a.State, out ov)) img = ov; else if (a.ImgOverride != null) img = a.ImgOverride;
                    if (img == null && S(st, "Image") != null) img = Path.Combine(a.PageDir, S(st, "Image").Replace('/', '\\'));
                    // a user-chosen animated image (GIF buttons) beats a plugin-supplied icon, as in the Elgato app
                    string userImg = S(st, "Image") != null ? Path.Combine(a.PageDir, S(st, "Image").Replace('/', '\\')) : null;
                    if (userImg != null && img != userImg) { Anim ua = LoadImage(userImg); if (ua != null && ua.Frames.Count > 1) img = userImg; }
                    if (img == null) img = DefaultIcon(a);
                    Anim an = LoadImage(img);
                    if (an != null && an.Frames.Count > 0) { int f = frame % an.Frames.Count;
                        if (!live) g.DrawImage(an.Frames[f], 0, 0, 96, 96);
                        else if (Opaque(an.Frames[f])) {
                            using (SolidBrush sh = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) using (GraphicsPath sp = RoundRect(new RectangleF(9, 10, 80, 80), 14)) g.FillPath(sh, sp);
                            using (GraphicsPath rp = RoundRect(new RectangleF(8, 8, 80, 80), 14)) { Region old = g.Clip; g.SetClip(rp); g.DrawImage(an.Frames[f], 8, 8, 80, 80); g.Clip = old;
                                using (Pen rim = new Pen(Color.FromArgb(150, 255, 255, 255), 1.2f)) g.DrawPath(rim, rp); } }
                        else { using (SolidBrush sc = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(sc, 0, 0, 96, 96); g.DrawImage(an.Frames[f], 0, 0, 96, 96); }
                        if (an.Frames.Count > 1) delay = an.Delays[f];
                        else if (Shine && !live && !faceMode && S(st, "Image") != null) {   // static picture: a light sweep every ~8 s, staggered per key
                            long ms = (long)(DateTime.Now - DateTime.Today).TotalMilliseconds + (a.Context.GetHashCode() & 0x1FFF); long ph = ms % 8000;
                            if (ph < 700) { float x = -60 + 216 * ph / 700f;
                                using (LinearGradientBrush lb = new LinearGradientBrush(new PointF(x, 0), new PointF(x + 40, 40), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255))) {
                                    ColorBlend cb = new ColorBlend(3); cb.Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(110, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) }; cb.Positions = new[] { 0f, 0.5f, 1f }; lb.InterpolationColors = cb;
                                    g.FillRectangle(lb, 0, 0, 96, 96); }
                                delay = 40; }
                            else delay = (int)Math.Min(8000 - ph, 2000);
                        } }
                    else if (!live && !(st.ContainsKey("Title") || a.TitleOverride != null)) { using (SolidBrush br = new SolidBrush(Color.FromArgb(28, 24, 56))) g.FillRectangle(br, 4, 4, 88, 88); }
                    string title = null; if (a.TitleByState.TryGetValue(a.State, out ov)) title = ov; else if (a.TitleOverride != null) title = a.TitleOverride; else title = S(st, "Title");
                    bool show = !(O(st, "ShowTitle") is bool) || (bool)O(st, "ShowTitle");
                    if (show && !string.IsNullOrEmpty(title)) {
                        float size = 13; object fs = O(st, "FontSize"); if (fs != null) size = Math.Max(8, Convert.ToSingle(fs) * 0.95f);
                        Color col = Color.White; string tc = S(st, "TitleColor"); if (tc != null && tc.StartsWith("#") && tc.Length == 7) col = ColorTranslator.FromHtml(tc);
                        string align = S(st, "TitleAlignment") ?? "bottom"; string fam = S(st, "FontFamily"); if (string.IsNullOrEmpty(fam)) fam = "Segoe UI";
                        using (Font f = new Font(fam, size, FontStyle.Bold, GraphicsUnit.Pixel)) using (GraphicsPath gp = new GraphicsPath()) {
                            StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = align == "top" ? StringAlignment.Near : align == "middle" ? StringAlignment.Center : StringAlignment.Far };
                            gp.AddString(title.Replace("\\n", "\n"), f.FontFamily, (int)FontStyle.Bold, size, new RectangleF(2, 4, 92, 88), sf);
                            using (Pen o = new Pen(Color.Black, 3f) { LineJoin = LineJoin.Round }) g.DrawPath(o, gp); using (SolidBrush br = new SolidBrush(col)) g.FillPath(br, gp);
                        }
                    }
                    if ((DateTime.Now - a.Flash).TotalMilliseconds < 1200) { using (SolidBrush br = new SolidBrush(Color.FromArgb(170, a.FlashOk ? Color.FromArgb(0, 170, 90) : Color.FromArgb(200, 30, 40)))) g.FillEllipse(br, 30, 30, 36, 36); using (Pen p = new Pen(Color.White, 4f)) { if (a.FlashOk) g.DrawLines(p, new[] { new PointF(38, 48), new PointF(46, 56), new PointF(60, 40) }); else { g.DrawLine(p, 40, 40, 56, 56); g.DrawLine(p, 56, 40, 40, 56); } } }
                }
                if (a == null && key >= 0) DeckGadget.Paint(g, key);   // Deck canvas: gadgets only on free keys (DeckGadget.cs)
                if (pressed) using (Pen p = new Pen(Color.FromArgb(43, 231, 223), 4f)) g.DrawRectangle(p, 2, 2, 91, 91);
            }
            b.RotateFlip(RotateFlipType.Rotate180FlipNone);
            using (MemoryStream ms = new MemoryStream()) { b.Save(ms, jpeg, jq); return ms.ToArray(); }
        }
    }

    // ---------------- plugin host ----------------
    class Plugin { public string Uuid, Dir; public Process Proc; public WsConn Conn; public List<string> Monitor = new List<string>(); }
    static Dictionary<string, Plugin> plugins = new Dictionary<string, Plugin>(StringComparer.OrdinalIgnoreCase);
    static int port; static TcpListener listener;
    static Dictionary<string, object> store;   // { "settings": {ctx: {...}}, "global": {plugin: {...}} }
    static string StorePath { get { return Path.Combine(Root, "state", "deck-store.json"); } }
    static Dictionary<string, object> StoreSection(string name) { object o; if (!store.TryGetValue(name, out o) || !(o is Dictionary<string, object>)) { o = new Dictionary<string, object>(); store[name] = o; } return (Dictionary<string, object>)o; }
    static void SaveStore() { try { lock (store) File.WriteAllText(StorePath, Js.Serialize(store)); } catch (Exception) { } }
    static string PluginOf(DAction a) {
        if (a.PluginUuid != null && !a.PluginUuid.StartsWith("com.elgato.streamdeck.")) return a.PluginUuid;
        if (a.Uuid.StartsWith("com.elgato.streamdeck.")) return null;
        string best = null; foreach (string id in PluginDirs().Keys) if (a.Uuid.StartsWith(id, StringComparison.OrdinalIgnoreCase) && (best == null || id.Length > best.Length)) best = id;
        return best;
    }
    static Dictionary<string, string> pluginDirs;
    static Dictionary<string, string> PluginDirs() {
        if (pluginDirs != null) return pluginDirs; pluginDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string d in Directory.GetDirectories(Path.Combine(Elgato, "Plugins"), "*.sdPlugin")) pluginDirs[Path.GetFileName(d).Replace(".sdPlugin", "")] = d;
        return pluginDirs;
    }
    static string InfoJson(string uuid) {
        return Js.Serialize(new Dictionary<string, object> {
            { "application", new Dictionary<string, object> { { "font", "Segoe UI" }, { "language", "en" }, { "platform", "windows" }, { "platformVersion", "10.0.26100" }, { "version", "6.9.0.0" } } },
            { "plugin", new Dictionary<string, object> { { "uuid", uuid }, { "version", "1.0" } } },
            { "devicePixelRatio", 2 },
            { "colors", new Dictionary<string, object> { { "buttonPressedBackgroundColor", "#303030FF" }, { "buttonPressedBorderColor", "#646464FF" }, { "buttonPressedTextColor", "#969696FF" }, { "disabledColor", "#F7821B59" }, { "highlightColor", "#F7821BFF" }, { "mouseDownColor", "#CF6304FF" } } },
            { "devices", new object[] { new Dictionary<string, object> { { "id", DeviceId }, { "name", "Stream Deck XL" }, { "size", new Dictionary<string, object> { { "columns", 8 }, { "rows", 4 } } }, { "type", 2 } } } } });
    }
    static Plugin EnsurePlugin(string uuid) {
        if (uuid != null && (uuid.StartsWith("com.elgato.philips-hue") || uuid.StartsWith("com.barraider.spotify"))) return null;   // Hue + Spotify run natively   // Hue runs natively (HueNative.cs)
        Plugin p; if (plugins.TryGetValue(uuid, out p)) return p;
        p = new Plugin { Uuid = uuid }; plugins[uuid] = p;
        string dir; if (!PluginDirs().TryGetValue(uuid, out dir)) { Log("plugin not installed: " + uuid); return p; }
        p.Dir = dir;
        // code path: readable manifest first, otherwise the plugin's own executable (Elgato encrypts marketplace manifests; we never decrypt them)
        string code = null, html = null, js = null;
        try { string mt = File.ReadAllText(Path.Combine(dir, "manifest.json")); if (mt.TrimStart().StartsWith("{")) { Dictionary<string, object> m = Js.Deserialize<Dictionary<string, object>>(mt); string cp = S(m, "CodePathWin") ?? S(m, "CodePath");
            if (cp != null) { if (cp.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) code = Path.Combine(dir, cp); else if (cp.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) html = Path.Combine(dir, cp); else if (cp.EndsWith(".js", StringComparison.OrdinalIgnoreCase)) js = Path.Combine(dir, cp); }
            Dictionary<string, object> mon = O(m, "ApplicationsToMonitor") as Dictionary<string, object>; if (mon != null) { ArrayList w = O(mon, "windows") as ArrayList; if (w != null) foreach (object o in w) p.Monitor.Add(Convert.ToString(o).ToLowerInvariant()); } } } catch (Exception) { }
        if (code == null && html == null && js == null) {
            string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories).Where(f => !f.ToLowerInvariant().Contains("setup") && !f.ToLowerInvariant().Contains("uninst")).ToArray();
            string tail = uuid.Split('.').Last().ToLowerInvariant();
            code = exes.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant().Contains(tail)) ?? exes.FirstOrDefault(f => Path.GetFileName(Path.GetDirectoryName(f)).ToLowerInvariant() == "win-x64") ?? exes.FirstOrDefault();
            if (code == null) { string[] jss = Directory.GetFiles(dir, "plugin.js", SearchOption.AllDirectories); if (jss.Length > 0) js = jss[0]; }
        }
        string args = "-port " + port + " -pluginUUID " + uuid + " -registerEvent registerPlugin -info \"" + InfoJson(uuid).Replace("\"", "\\\"") + "\"";
        try {
            ProcessStartInfo si = null;
            if (code != null) si = new ProcessStartInfo(code, args) { WorkingDirectory = Path.GetDirectoryName(code) };
            else if (js != null) { string node = NodeExe(); if (node != null) si = new ProcessStartInfo(node, "\"" + js + "\" " + args) { WorkingDirectory = dir }; }   // node plugins run from the plugin root (the SDK reads ./manifest.json) }
            else if (html != null) si = HtmlHost(uuid, html);
            if (si == null) { Log("plugin " + uuid + ": no runnable code (html/node runtime missing?)"); return p; }
            si.UseShellExecute = false; si.CreateNoWindow = true;
            p.Proc = Process.Start(si); Log("plugin " + uuid + " started: " + Path.GetFileName(si.FileName) + " pid " + p.Proc.Id);
        } catch (Exception e) { Log("plugin " + uuid + " start failed: " + e.Message); }
        return p;
    }
    static string NodeExe() {
        string nd = Path.Combine(Elgato, "NodeJS"); if (!Directory.Exists(nd)) nd = Path.Combine(RuntimeDir, "NodeJS"); if (!Directory.Exists(nd)) return null;
        return Directory.GetFiles(nd, "node.exe", SearchOption.AllDirectories).OrderByDescending(f => f).FirstOrDefault();
    }
    // HTML plugins (Lorby AAO, Hue): run headless in Edge; a wrapper page loads the plugin and calls its connect function.
    static ProcessStartInfo HtmlHost(string uuid, string html) {
        string edge = new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }.FirstOrDefault(File.Exists);
        if (edge == null) return null;
        string dir = Path.GetDirectoryName(html), wrapName = "_moosenet_host.html", wrap = Path.Combine(Root, "state", "deckhost", uuid);
        // copy the plugin's html folder (read-only source) so the wrapper can sit next to it (same origin for file://)
        try { CopyDir(dir, wrap); } catch (Exception e) { Log("html copy: " + e.Message); return null; }
        string rel = Path.GetFileName(html);
        string page = "<!doctype html><html><head><meta charset='utf-8'></head><body><iframe id='p' src='" + rel + "' style='display:none'></iframe><script>\n" +
            "var f=document.getElementById('p');f.onload=function(){var w=f.contentWindow;var fn=w.connectElgatoStreamDeckSocket||w.connectSocket;" +
            "if(fn){fn(" + port + ",'" + uuid + "','registerPlugin'," + Js.Serialize(InfoJson(uuid)) + ");}else{console.log('no connect fn');}};</script></body></html>";
        File.WriteAllText(Path.Combine(wrap, wrapName), page);
        string prof = Path.Combine(Root, "state", "deckhost", "_edge-" + uuid);
        return new ProcessStartInfo(edge, "--headless=new --disable-gpu --allow-file-access-from-files --disable-web-security --user-data-dir=\"" + prof + "\" \"file:///" + Path.Combine(wrap, wrapName).Replace('\\', '/') + "\"");
    }
    static void CopyDir(string src, string dst) {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src)) { string t = Path.Combine(dst, Path.GetFileName(f)); if (!File.Exists(t) || File.GetLastWriteTimeUtc(t) < File.GetLastWriteTimeUtc(f)) File.Copy(f, t, true); }
        foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }
    static void Listen() {
        listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Thread t = new Thread(delegate () {
            while (true) {
                TcpClient c; try { c = listener.AcceptTcpClient(); } catch (Exception) { return; }
                Thread ct = new Thread(delegate () { Serve(c); }); ct.IsBackground = true; ct.Start();
            }
        }); t.IsBackground = true; t.Start();
        Log("SDK host on 127.0.0.1:" + port); try { File.WriteAllText(Path.Combine(Root, "state", "deck-pi-url.txt"), "http://127.0.0.1:" + port + "/pi"); } catch (Exception) { }
    }
    static void Serve(TcpClient c) {
        WsConn w = new WsConn { Tcp = c, S = c.GetStream() };
        try {
            if (!w.Handshake()) { if (w.RequestHead != null && w.RequestHead.StartsWith("GET ")) PiHttp.Handle(w); try { c.Close(); } catch (Exception) { } return; }
            while (true) { string m = w.Receive(); if (m == null) break; try { OnMessage(w, m); } catch (Exception e) { Log("msg: " + e.Message); } }
        } catch (Exception) { }
        if (w.PluginUuid != null) Log("plugin disconnected: " + w.PluginUuid);
        if (w.PiCtx != null) { lock (piConns) { WsConn cw; if (piConns.TryGetValue(w.PiCtx, out cw) && cw == w) piConns.Remove(w.PiCtx); } DAction pa = FindCtx(w.PiCtx); if (pa != null) SendTo(pa, "propertyInspectorDidDisappear"); }
    }
    static DAction FindCtx(string ctx) {
        lock (pageLock) { if (cur != null) foreach (DAction a in cur.Keys) if (a != null && a.Context == ctx) return a; }
        DAction r; return allCtx.TryGetValue(ctx ?? "", out r) ? r : null;
    }
    static Dictionary<string, DAction> allCtx = new Dictionary<string, DAction>();
    public static Dictionary<string, WsConn> piConns = new Dictionary<string, WsConn>();
    static void OnMessage(WsConn w, string json) {
        Dictionary<string, object> m = Js.Deserialize<Dictionary<string, object>>(json); string ev = S(m, "event"); string ctx = S(m, "context");
        Dictionary<string, object> pl = O(m, "payload") as Dictionary<string, object>;
        if (ev == "registerPlugin" || ev == "registerPropertyInspector") {
            if (ev == "registerPlugin") { w.PluginUuid = S(m, "uuid"); Plugin p = EnsurePlugin(w.PluginUuid); p.Conn = w; Log("plugin registered: " + w.PluginUuid);
                w.Send(Js.Serialize(new Dictionary<string, object> { { "event", "deviceDidConnect" }, { "device", DeviceId }, { "deviceInfo", new Dictionary<string, object> { { "name", "Stream Deck XL" }, { "type", 2 }, { "size", new Dictionary<string, object> { { "columns", 8 }, { "rows", 4 } } } } } }));
                Appear(w.PluginUuid, true); }
            else { w.PiCtx = S(m, "uuid"); DAction pa = FindCtx(w.PiCtx); w.PiPlugin = pa == null ? null : PluginOf(pa); lock (piConns) piConns[w.PiCtx] = w;
                Log("settings page open: " + (pa == null ? w.PiCtx : pa.Uuid)); if (pa != null) SendTo(pa, "propertyInspectorDidAppear"); }
            return;
        }
        DAction a = FindCtx(ctx);
        switch (ev) {
            case "setTitle": if (a != null) { string t = pl == null ? null : S(pl, "title"); object st = O(pl, "state"); if (st != null) a.TitleByState[Convert.ToInt32(st)] = t; else { a.TitleOverride = t; a.TitleByState.Clear(); } Dirty(a); } break;
            case "setImage": if (a != null) { string im = pl == null ? null : S(pl, "image"); if (im == "") im = null; if (im != null && !im.StartsWith("data:") && !im.TrimStart().StartsWith("<") && !Path.IsPathRooted(im) && w.PluginUuid != null && pluginDirs.ContainsKey(w.PluginUuid)) im = Path.Combine(pluginDirs[w.PluginUuid], im.Replace('/', '\\')); object st = O(pl, "state"); if (st != null) { if (im == null) a.ImgByState.Remove(Convert.ToInt32(st)); else a.ImgByState[Convert.ToInt32(st)] = im; } else { a.ImgOverride = string.IsNullOrEmpty(im) ? null : im; a.ImgByState.Clear(); } Dirty(a); } break;
            case "setState": if (a != null && pl != null) { a.State = Convert.ToInt32(O(pl, "state")); Dirty(a); } break;
            case "showOk": case "showAlert": if (a != null) { a.Flash = DateTime.Now; a.FlashOk = ev == "showOk"; Dirty(a); } break;
            case "setSettings": if (a != null && pl != null) { a.Settings = pl; lock (store) StoreSection("settings")[a.Context] = pl; SaveStore();
                    if (w.PiCtx != null) SendTo(a, "didReceiveSettings"); else { WsConn pc; lock (piConns) piConns.TryGetValue(a.Context, out pc); if (pc != null) pc.Send(Js.Serialize(Ev("didReceiveSettings", a, null))); } } break;
            case "getSettings": if (a != null) w.Send(Js.Serialize(Ev("didReceiveSettings", a, null))); break;
            case "setGlobalSettings": { string gk = w.PiPlugin ?? w.PluginUuid ?? ctx ?? "?"; lock (store) StoreSection("global")[gk] = pl; SaveStore();
                    string gmsg = Js.Serialize(new Dictionary<string, object> { { "event", "didReceiveGlobalSettings" }, { "payload", new Dictionary<string, object> { { "settings", pl ?? new Dictionary<string, object>() } } } });
                    if (w.PiCtx != null) { Plugin gp; if (plugins.TryGetValue(gk, out gp) && gp.Conn != null) gp.Conn.Send(gmsg); }
                    else { List<WsConn> l; lock (piConns) l = piConns.Values.Where(x => x.PiPlugin == gk).ToList(); foreach (WsConn x in l) x.Send(gmsg); }
                    break; }
            case "getGlobalSettings": { object g; lock (store) StoreSection("global").TryGetValue(w.PiPlugin ?? w.PluginUuid ?? ctx ?? "?", out g); w.Send(Js.Serialize(new Dictionary<string, object> { { "event", "didReceiveGlobalSettings" }, { "payload", new Dictionary<string, object> { { "settings", g ?? new Dictionary<string, object>() } } } })); break; }
            case "sendToPlugin": { string pu = w.PiPlugin ?? (a == null ? null : PluginOf(a)); Plugin tp; if (pu != null && plugins.TryGetValue(pu, out tp) && tp.Conn != null)
                    tp.Conn.Send(Js.Serialize(new Dictionary<string, object> { { "action", S(m, "action") ?? (a == null ? null : a.Uuid) }, { "event", "sendToPlugin" }, { "context", ctx }, { "payload", pl ?? new Dictionary<string, object>() } })); break; }
            case "sendToPropertyInspector": { WsConn pc; lock (piConns) piConns.TryGetValue(ctx ?? "", out pc);
                    if (pc != null) pc.Send(Js.Serialize(new Dictionary<string, object> { { "action", S(m, "action") ?? (a == null ? null : a.Uuid) }, { "event", "sendToPropertyInspector" }, { "context", ctx }, { "payload", pl ?? new Dictionary<string, object>() } })); break; }
            case "openUrl": { string url = S(pl, "url"); Log("openUrl " + (w.PiPlugin ?? w.PluginUuid) + ": " + (url != null && url.Length > 120 ? url.Substring(0, 120) + "…" : url));
                    try { File.AppendAllText(Path.Combine(Root, "state", "deck-openurl.txt"), DateTime.Now.ToString("s") + " " + (w.PiPlugin ?? w.PluginUuid) + " " + url + "\r\n"); } catch (Exception) { }
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { } break; }
            case "logMessage": Log("[" + w.PluginUuid + "] " + S(pl, "message")); break;
            case "switchToProfile": break;
        }
    }
    static Dictionary<string, object> Ev(string ev, DAction a, Dictionary<string, object> extra) {
        int idx = -1; lock (pageLock) { if (cur != null) for (int i = 0; i < 32; i++) if (cur.Keys[i] == a) idx = i; }
        Dictionary<string, object> payload = new Dictionary<string, object> { { "settings", a.Settings ?? new Dictionary<string, object>() }, { "coordinates", new Dictionary<string, object> { { "column", idx < 0 ? 0 : idx % 8 }, { "row", idx < 0 ? 0 : idx / 8 } } }, { "state", a.State }, { "isInMultiAction", idx < 0 }, { "controller", "Keypad" } };
        if (extra != null) foreach (KeyValuePair<string, object> kv in extra) payload[kv.Key] = kv.Value;
        return new Dictionary<string, object> { { "action", a.Uuid }, { "event", ev }, { "context", a.Context }, { "device", DeviceId }, { "payload", payload } };
    }
    static void SendTo(DAction a, string ev) {
        string pu = PluginOf(a); if (pu == null) return; Plugin p = EnsurePlugin(pu); if (p.Conn == null) return;
        p.Conn.Send(Js.Serialize(Ev(ev, a, null)));
    }
    static void Appear(string pluginUuid, bool appear) {
        List<DAction> l = new List<DAction>(); lock (pageLock) { if (cur != null) foreach (DAction a in cur.Keys) if (a != null && string.Equals(PluginOf(a), pluginUuid, StringComparison.OrdinalIgnoreCase)) l.Add(a); }
        foreach (DAction a in l) SendTo(a, appear ? "willAppear" : "willDisappear");
    }

    // ---------------- navigation + built-in actions ----------------
    static readonly object pageLock = new object(); static DPage cur; static DProfile curProf, homeProf; static Stack<DPage> folderStack = new Stack<DPage>();
    // devices widget (operator 2026-12-09 22:49): what the deck shows + where it is, for /constellation/devices.json
    static Dictionary<string, object> DeckInfoNow(int bri) {
        DProfile pr; DPage pg; lock (pageLock) { pr = curProf; pg = cur; }
        var d = new Dictionary<string, object> { { "model", "Stream Deck XL" }, { "cols", 8 }, { "rows", 4 }, { "brightness", bri }, { "night", nightNow }, { "fps", deckFps }, { "canvas", canvasOn }, { "face_ver", faceVer } }; faceWanted = DateTime.Now;
        if (pr != null) { d["profile"] = pr.Name; var ids = pr.PageOrder.Where(id => pr.Pages.ContainsKey(id)).ToList(); ids.AddRange(pr.Pages.Keys.Where(id => !ids.Contains(id)).OrderBy(id => pr.Pages[id].Name ?? id)); d["pages"] = ids.Select(id => pr.Pages[id].Name ?? "").Where(n => n != "").Distinct().Select(n => (object)n).ToArray(); }
        if (pg != null) { d["page"] = pg.Name; d["keys"] = pg.Keys.Select(a => (object)(a == null ? "" : (a.Name ?? ""))).ToArray(); }
        d["profiles"] = profiles.Values.Select(x => (object)x.Name).OrderBy(x => x).ToArray(); d["depth"] = folderStack.Count;
        return d;
    }
    static void VirtualPress(DPage page) {   // key taps from the devices widget: same path as a physical press (down, then up)
        DAction va; while (StreamNative.VAct.TryDequeue(out va)) { DAction aa = va; ThreadPool.QueueUserWorkItem(delegate { try { Run(aa, true, false); Thread.Sleep(60); Run(aa, false, false); } catch (Exception e) { Log("widget act " + aa.Uuid + ": " + e.Message); } }); }   // controls widget
        int vk; while (StreamNative.VPress.TryDequeue(out vk)) {
            if (vk < 0 || vk >= 32 || nightNow) continue; DAction a = page.Keys[vk]; if (a == null) continue; dirty[vk] = true;
            DAction aa = a; ThreadPool.QueueUserWorkItem(delegate { try { Run(aa, true, false); Thread.Sleep(90); Run(aa, false, false); } catch (Exception e) { Log("vpress " + aa.Uuid + ": " + e.Message); } });
        }
    }
    // widget key faces (operator 2026-12-10: "no need to show the background of the deck on the widget"): each key rendered once WITHOUT the
    // lighting canvas, gadgets or shine sweep, only when that key's content changes; served as /deck-face.png, version in devices.json face_ver
    static byte[][] faceImg = new byte[32][]; static string[] faceSig = new string[32]; static int faceVer = 0; static DateTime[] faceAt = new DateTime[32]; static DateTime faceWanted = DateTime.MinValue;
    [ThreadStatic] static bool faceMode; static byte[] faceSheet; static int faceSheetVer = -1; static readonly object faceLock = new object();
    static void FaceTick(DPage page) {
        if (nightNow || page == null || (DateTime.Now - faceWanted).TotalSeconds > 10) return;
        long slot = DateTime.Now.Ticks / (5 * TimeSpan.TicksPerSecond);
        for (int k = 0; k < 32; k++) { DAction a = page.Keys[k];
            string sig = (page.Id ?? page.Name) + "|" + (a == null ? "-" : a.Context + "|" + a.State + "|" + (a.TitleOverride ?? "") + "|" + (a.ImgOverride ?? "").GetHashCode() + "|" + ((DateTime.Now - a.Flash).TotalMilliseconds < 1200 ? 1 : 0) + "|" + (DeckNative.Handles(a) ? slot : 0));
            if (sig == faceSig[k]) continue;
            string pg = (page.Id ?? page.Name) + "|"; bool flashNow = a != null && (DateTime.Now - a.Flash).TotalMilliseconds < 1200;
            if (faceSig[k] != null && faceSig[k].StartsWith(pg) && !flashNow && (DateTime.Now - faceAt[k]).TotalSeconds < 5) continue;   // churny plugin keys: at most every 5 s
            faceAt[k] = DateTime.Now;
            int fd; faceMode = true; try { faceImg[k] = Render(a, 0, false, out fd, -1); } catch (Exception) { } finally { faceMode = false; }
            faceSig[k] = sig; faceVer++; }
    }
    public static byte[] FaceSheetNow() {
        faceWanted = DateTime.Now;
        lock (faceLock) {
            if (faceSheet != null && faceSheetVer == faceVer) return faceSheet;
            int v = faceVer;
            try { using (Bitmap sheet = new Bitmap(8 * 100, 4 * 100)) { using (Graphics sg = Graphics.FromImage(sheet)) { sg.Clear(Color.FromArgb(0, 0, 0, 0));
                    for (int k = 0; k < 32; k++) { byte[] jb = faceImg[k]; if (jb == null) continue; using (MemoryStream ms = new MemoryStream(jb)) using (Bitmap kb = new Bitmap(ms)) { kb.RotateFlip(RotateFlipType.Rotate180FlipNone);
                        using (GraphicsPath rp = new GraphicsPath()) { RectangleF rr = new RectangleF((k % 8) * 100 + 2, (k / 8) * 100 + 2, 96, 96); float d = 28; rp.AddArc(rr.X, rr.Y, d, d, 180, 90); rp.AddArc(rr.Right - d, rr.Y, d, d, 270, 90); rp.AddArc(rr.Right - d, rr.Bottom - d, d, d, 0, 90); rp.AddArc(rr.X, rr.Bottom - d, d, d, 90, 90); rp.CloseFigure();
                            Region old = sg.Clip; sg.SetClip(rp); sg.DrawImage(kb, rr); sg.Clip = old; } } } }
                using (MemoryStream o = new MemoryStream()) { sheet.Save(o, ImageFormat.Png); faceSheet = o.ToArray(); faceSheetVer = v; } } } catch (Exception) { }
            return faceSheet;
        }
    }
    static bool[] dirty = new bool[32]; static int[] frame = new int[32]; static DateTime[] nextFrame = new DateTime[32]; static bool[] pressedKey = new bool[32];
    static void Dirty(DAction a) { lock (pageLock) if (cur != null) for (int i = 0; i < 32; i++) if (cur.Keys[i] == a) dirty[i] = true; }
    static void Show(DProfile prof, DPage page) {
        if (page == null) return;
        DPage old; lock (pageLock) old = cur;
        // a key that fails to notify its plugin must never block navigation (Back/Home were stuck on the Hue "Classic" page)
        if (old != null) foreach (DAction a in old.Keys) if (a != null) { try { SendTo(a, "willDisappear"); } catch (Exception e) { Log("willDisappear " + a.Uuid + ": " + e.Message); } }
        lock (pageLock) { cur = page; curProf = prof ?? curProf ?? homeProf; for (int i = 0; i < 32; i++) { dirty[i] = true; frame[i] = 0; nextFrame[i] = DateTime.MinValue; } }
        foreach (DAction a in page.Keys) if (a != null && a.Context != null) { try { object st; lock (store) if (StoreSection("settings").TryGetValue(a.Context, out st) && st is Dictionary<string, object>) a.Settings = (Dictionary<string, object>)st; allCtx[a.Context] = a; } catch (Exception e) { Log("settings " + a.Uuid + ": " + e.Message); } }
        HashSet<string> started = new HashSet<string>(); foreach (DAction a in page.Keys) if (a != null) { try { string pu = PluginOf(a); if (pu != null && started.Add(pu)) EnsurePlugin(pu); SendTo(a, "willAppear"); } catch (Exception e) { Log("willAppear " + a.Uuid + ": " + e.Message); } }
        { bool sv = false; foreach (DAction a in page.Keys) if (a != null && a.Uuid != null && (a.Uuid.IndexOf("spotify", StringComparison.OrdinalIgnoreCase) >= 0 || a.Uuid.IndexOf("media", StringComparison.OrdinalIgnoreCase) >= 0)) { sv = true; break; } SpotifyNative.Visible = sv; }
        DProfile shown = curProf; Log("show " + (shown != null ? shown.Name : "?") + " / " + (page.Name ?? page.Id));
        try { File.WriteAllText(Path.Combine(Root, "state", "deck-status.txt"), "profile=" + (shown != null ? shown.Name : "?") + "\r\npage=" + (page.Name ?? page.Id) + "\r\nupdated=" + DateTime.Now.ToString("s") + "\r\n"); } catch (Exception) { }
    }
    // pages the operator disabled (state\deck-hidden-pages.txt, one page name per line); folder keys to them do nothing
    static bool HiddenPage(DPage pg) {
        try { string f = Path.Combine(Root, "state", "deck-hidden-pages.txt"); if (!File.Exists(f)) return false;
              foreach (string l in File.ReadAllLines(f)) if (l.Trim() != "" && (string.Equals(l.Trim(), pg.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Trim(), pg.Id, StringComparison.OrdinalIgnoreCase))) { Log("folder to hidden page " + pg.Name + " ignored"); return true; } } catch (Exception) { }
        return false;
    }
    // live Deck mirror for stream overlays (/deck.png): only rendered while an overlay asks for it; cached 700 ms
    static byte[][] lastImg = new byte[32][]; static byte[] liveSheet; static DateTime liveSheetAt = DateTime.MinValue; static readonly object liveLock = new object();
    public static byte[] LiveSheet() {
        lock (liveLock) {
            if (liveSheet != null && (DateTime.Now - liveSheetAt).TotalMilliseconds < 700) return liveSheet;
            try { DPage dp; lock (pageLock) dp = cur; if (dp == null) return liveSheet;
                using (Bitmap sheet = new Bitmap(8 * 100, 4 * 100)) { using (Graphics sg = Graphics.FromImage(sheet)) { sg.Clear(Color.FromArgb(0, 0, 0, 0));
                    for (int k = 0; k < 32; k++) { byte[] jb = lastImg[k]; if (jb == null) continue; /* copy of what the device last got: no drawing on this thread */ using (MemoryStream ms = new MemoryStream(jb)) using (Bitmap kb = new Bitmap(ms)) { kb.RotateFlip(RotateFlipType.Rotate180FlipNone);
                        using (GraphicsPath rp = new GraphicsPath()) { RectangleF rr = new RectangleF((k % 8) * 100 + 2, (k / 8) * 100 + 2, 96, 96); float d = 28; rp.AddArc(rr.X, rr.Y, d, d, 180, 90); rp.AddArc(rr.Right - d, rr.Y, d, d, 270, 90); rp.AddArc(rr.Right - d, rr.Bottom - d, d, d, 0, 90); rp.AddArc(rr.X, rr.Bottom - d, d, d, 90, 90); rp.CloseFigure();
                            Region old = sg.Clip; sg.SetClip(rp); sg.DrawImage(kb, rr); sg.Clip = old; } } } }
                    using (MemoryStream o = new MemoryStream()) { sheet.Save(o, ImageFormat.Png); liveSheet = o.ToArray(); liveSheetAt = DateTime.Now; } }
            } catch (Exception) { }
            return liveSheet;
        }
    }
    static DPage PageByIndex(DProfile p, int idx1) { if (p.PageOrder.Count == 0) return null; int i = Math.Max(0, Math.Min(p.PageOrder.Count - 1, idx1 - 1)); DPage pg; return p.Pages.TryGetValue(p.PageOrder[i], out pg) ? pg : null; }
    static void Hotkey(Dictionary<string, object> s) {
        ArrayList hk = O(s, "Hotkeys") as ArrayList; if (hk == null) return;
        foreach (object o in hk) {
            Dictionary<string, object> h = o as Dictionary<string, object>; if (h == null) continue;
            int vk = Convert.ToInt32(O(h, "VKeyCode") ?? -1); if (vk <= 0) continue;
            int mods = Convert.ToInt32(O(h, "KeyModifiers") ?? 0); List<ushort> keys = new List<ushort>();
            if ((mods & 2) != 0 || true.Equals(O(h, "KeyCtrl"))) keys.Add(0xA2); if ((mods & 1) != 0 || true.Equals(O(h, "KeyShift"))) keys.Add(0xA0);
            if ((mods & 4) != 0 || true.Equals(O(h, "KeyOption"))) keys.Add(0xA4); if ((mods & 8) != 0 || true.Equals(O(h, "KeyCmd"))) keys.Add(0x5B);
            keys.Add((ushort)vk); Act act = new Act(); act.Keys = keys; Out.Press(act, true); Thread.Sleep(25); Out.Press(act, false); Thread.Sleep(25);
        }
    }
    static void Run(DAction a, bool down, bool inRoutine) {
        if (StreamNative.Handles(a)) { if (down) { StreamNative.Run(a); lock (pageLock) for (int k = 0; k < 32; k++) dirty[k] = true; } return; }
        if (SpotifyNative.Handles(a)) { if (down) { SpotifyNative.Run(a); lock (pageLock) for (int k = 0; k < 32; k++) dirty[k] = true; } return; }
        if (HueNative.Handles(a)) { if (down) { HueNative.Run(a); Dirty(a); lock (pageLock) for (int k = 0; k < 32; k++) dirty[k] = true; } return; }
        if (a.Uuid == "net.moosenet.folder") { if (down) { DPage pg; string pid = S(a.Settings, "page") ?? ""; if ((curProf ?? homeProf).Pages.TryGetValue(pid, out pg) && !HiddenPage(pg)) { folderStack.Push(cur); Show(curProf, pg); } } return; }
        if (a.Uuid == "net.moosenet.back") { if (down) { if (folderStack.Count > 0) Show(curProf, folderStack.Pop()); else Show(curProf ?? homeProf, First(curProf ?? homeProf)); } return; }
        if (a.Uuid == "net.moosenet.home") { if (down) { folderStack.Clear(); Show(curProf ?? homeProf, First(curProf ?? homeProf)); } return; }
        if (a.Uuid == "net.moosenet.profile") { if (down) { DProfile p; string id = (S(a.Settings, "profile") ?? "").ToUpperInvariant(); if (profiles.TryGetValue(id, out p) || (p = profiles.Values.FirstOrDefault(x => string.Equals(x.Name, S(a.Settings, "name"), StringComparison.OrdinalIgnoreCase))) != null) { folderStack.Clear(); Show(p, First(p)); } } return; }
        if (DeckNative.Handles(a)) { if (down) { DeckNative.Run(a); lock (pageLock) for (int k = 0; k < 32; k++) dirty[k] = true; } return; }
        string u = a.Uuid;
        if (u.StartsWith("com.elgato.streamdeck.") && !down) return;
        switch (u) {
            case "com.elgato.streamdeck.system.hotkey": Hotkey(a.Settings); return;
            case "com.elgato.streamdeck.system.hotkeyswitch": Hotkey(a.Settings); return;
            case "com.elgato.streamdeck.system.website": try { Process.Start(new ProcessStartInfo(S(a.Settings, "path")) { UseShellExecute = true }); } catch (Exception) { } return;
            case "com.elgato.streamdeck.system.open": try { Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(S(a.Settings, "path") ?? "").Trim('"')) { UseShellExecute = true }); } catch (Exception) { } return;
            case "com.elgato.streamdeck.system.text": { string t = S(a.Settings, "pastedText") ?? ""; System.Windows.Forms.SendKeys.SendWait(t.Replace("{", "{{}").Replace("+", "{+}").Replace("^", "{^}").Replace("%", "{%}").Replace("~", "{~}").Replace("(", "{(}").Replace(")", "{)}")); return; }
            case "com.elgato.streamdeck.system.sleep": return;
            case "com.elgato.streamdeck.multiactions.delay": Thread.Sleep(Convert.ToInt32(O(a.Settings, "delayInMs") ?? O(a.Settings, "delay") ?? 100)); return;
            case "com.elgato.streamdeck.multiactions.routine": case "com.elgato.streamdeck.multiactions.routine2": case "com.elgato.streamdeck.multiactions":
                ThreadPool.QueueUserWorkItem(delegate {
                    if (a.Routine != null) foreach (List<DAction> step in a.Routine) { foreach (DAction s in step) { Run(s, true, true); if (PluginOf(s) != null) Run(s, false, true); } Thread.Sleep(25); }
                    a.Flash = DateTime.Now; a.FlashOk = true; Dirty(a);
                }); return;
            case "com.elgato.streamdeck.profile.openchild": { string id = S(a.Settings, "ProfileUUID"); DPage pg; if (id != null && curProf.Pages.TryGetValue(id, out pg)) { folderStack.Push(cur); Show(curProf, pg); } return; }
            case "com.elgato.streamdeck.profile.backtoparent": if (folderStack.Count > 0) Show(curProf, folderStack.Pop()); return;
            case "com.elgato.streamdeck.profile.rotate": { string id = S(a.Settings, "ProfileUUID"); DProfile p = null; if (id != null && profiles.TryGetValue(id, out p)) { folderStack.Clear(); int pi = Convert.ToInt32(O(a.Settings, "PageIndex") ?? 1); Show(p, PageByIndex(p, pi) ?? First(p)); } return; }
            case "com.elgato.streamdeck.page.goto": Show(curProf, PageByIndex(curProf, Convert.ToInt32(O(a.Settings, "PageIndex") ?? 1))); return;
            case "com.elgato.streamdeck.page.next": { int i = curProf.PageOrder.FindIndex(x => string.Equals(x, cur.Id, StringComparison.OrdinalIgnoreCase)); Show(curProf, PageByIndex(curProf, i + 2 > curProf.PageOrder.Count ? 1 : i + 2)); return; }
            case "com.elgato.streamdeck.page.previous": { int i = curProf.PageOrder.FindIndex(x => string.Equals(x, cur.Id, StringComparison.OrdinalIgnoreCase)); Show(curProf, PageByIndex(curProf, i < 1 ? curProf.PageOrder.Count : i)); return; }
        }
        if (PluginOf(a) != null) {   // plugin action: forward the press
            Plugin p = EnsurePlugin(PluginOf(a)); if (p.Conn == null) { a.Flash = DateTime.Now; a.FlashOk = false; Dirty(a); return; }
            p.Conn.Send(Js.Serialize(Ev(down ? "keyDown" : "keyUp", a, inRoutine ? new Dictionary<string, object> { { "isInMultiAction", true } } : null)));
        }
    }
    static DPage First(DProfile p) { DPage pg; if (p.DefaultPage != null && p.Pages.TryGetValue(p.DefaultPage, out pg)) return pg; return PageByIndex(p, 1) ?? p.Pages.Values.FirstOrDefault(); }

    // ---------------- property inspectors (plugin settings pages) over local HTTP ----------------
    // http://127.0.0.1:<port>/pi lists the keys; each opens the plugin's own settings page, connected back to this host.
    static class PiHttp {
        public static void Handle(WsConn w) {
            try {
                string first = w.RequestHead.Split('\r')[0]; string target = first.Split(' ')[1];
                string path = target, query = ""; int q = target.IndexOf('?'); if (q >= 0) { path = target.Substring(0, q); query = target.Substring(q + 1); }
                Dictionary<string, string> qs = new Dictionary<string, string>(); foreach (string kv in query.Split('&')) { int e = kv.IndexOf('='); if (e > 0) qs[Uri.UnescapeDataString(kv.Substring(0, e))] = Uri.UnescapeDataString(kv.Substring(e + 1).Replace('+', ' ')); }
                path = Uri.UnescapeDataString(path);
                if (path == "/" || path == "/pi") { Reply(w, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Hub())); return; }
                if (path == "/pi/open") {
                    DAction a = qs.ContainsKey("ctx") ? FindCtx(qs["ctx"]) : null; if (a == null) { Reply(w, 404, "text/plain", Encoding.UTF8.GetBytes("no such key")); return; }
                    string pu = PluginOf(a), dir, pi = null; if (pu == null || !PluginDirs().TryGetValue(pu, out dir)) { Reply(w, 404, "text/plain", Encoding.UTF8.GetBytes("built-in action: no settings page")); return; }
                    pi = PiPath(dir, a); if (pi == null) { Reply(w, 404, "text/plain", Encoding.UTF8.GetBytes("this plugin has no settings page")); return; }
                    string rel = pi.Substring(dir.Length).TrimStart('\\').Replace('\\', '/');
                    Redirect(w, "/p/" + Uri.EscapeDataString(pu) + "/" + string.Join("/", rel.Split('/').Select(Uri.EscapeDataString)) + "?ctx=" + Uri.EscapeDataString(a.Context)); return;
                }
                if (path.StartsWith("/p/")) {
                    string rest = path.Substring(3); int sl = rest.IndexOf('/'); if (sl < 0) { Reply(w, 404, "text/plain", new byte[0]); return; }
                    string pu = rest.Substring(0, sl), rel = rest.Substring(sl + 1), dir; if (!PluginDirs().TryGetValue(pu, out dir)) { Reply(w, 404, "text/plain", new byte[0]); return; }
                    string full = Path.GetFullPath(Path.Combine(dir, rel.Replace('/', '\\'))); if (!full.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) { Reply(w, 404, "text/plain", new byte[0]); return; }
                    byte[] body = File.ReadAllBytes(full); string ext = Path.GetExtension(full).ToLowerInvariant();
                    if ((ext == ".html" || ext == ".htm") && qs.ContainsKey("ctx")) {
                        DAction a = FindCtx(qs["ctx"]);
                        if (a != null) {
                            Dictionary<string, object> ai = Ev("willAppear", a, null); ai.Remove("event");
                            string inject = "<script>window.addEventListener('load',function(){setTimeout(function(){var f=window.connectElgatoStreamDeckSocket||window.connectSocket;if(f){f(" + port + "," + Js.Serialize(a.Context) + ",'registerPropertyInspector'," + Js.Serialize(InfoJson(pu)) + "," + Js.Serialize(Js.Serialize(ai)) + ");}else{document.body.insertAdjacentHTML('afterbegin','<p style=\"color:red\">MooseNet: no connect function on this page</p>');}},50);});</script>"
                                + "<style>body{background:#2d2d2d;color:#ddd;min-height:100vh}</style>";
                            string html = Encoding.UTF8.GetString(body); int bi = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
                            html = bi >= 0 ? html.Substring(0, bi) + inject + html.Substring(bi) : html + inject; body = Encoding.UTF8.GetBytes(html);
                        }
                    }
                    Reply(w, 200, Mime(ext), body); return;
                }
                Reply(w, 404, "text/plain", Encoding.UTF8.GetBytes("not found"));
            } catch (Exception e) { Log("pi http: " + e.Message); }
        }
        static string PiPath(string dir, DAction a) {
            string mf = Path.Combine(dir, "manifest.json"); string txt = File.Exists(mf) ? File.ReadAllText(mf) : "";
            if (txt.TrimStart().StartsWith("{")) {
                Dictionary<string, object> m = Js.Deserialize<Dictionary<string, object>>(txt); string pi = S(m, "PropertyInspectorPath");
                foreach (object o in (O(m, "Actions") as ArrayList) ?? new ArrayList()) { Dictionary<string, object> ac = o as Dictionary<string, object>; if (ac != null && string.Equals(S(ac, "UUID"), a.Uuid, StringComparison.OrdinalIgnoreCase) && S(ac, "PropertyInspectorPath") != null) pi = S(ac, "PropertyInspectorPath"); }
                if (pi != null) { string f = Path.Combine(dir, pi.Replace('/', '\\')); if (File.Exists(f)) return f; }
            }
            // encrypted manifest: best html match under a property-inspector folder
            string suffix = a.Uuid.Substring(a.Uuid.LastIndexOf('.') + 1).ToLowerInvariant(); string best = null; int bs = int.MaxValue;
            foreach (string f in Directory.GetFiles(dir, "*.htm*", SearchOption.AllDirectories)) {
                string rel = f.Substring(dir.Length).ToLowerInvariant(); if (rel.Contains("node_modules")) continue;
                bool piDir = rel.Contains("propertyinspector") || rel.Contains("\\pi\\") || rel.Contains("inspector") || rel.Contains("\\ui\\");
                if (!piDir) continue; string n = Norm(Path.GetFileNameWithoutExtension(rel));
                int score = rel.Length + (n == Norm(suffix) || Norm(suffix).Contains(n) && n.Length > 3 || n.Contains(Norm(suffix)) ? -200 : 0) + (rel.Contains("setup") ? 100 : 0);
                if (score < bs) { bs = score; best = f; }
            }
            return best;
        }
        static string Hub() {
            StringBuilder b = new StringBuilder("<!doctype html><html><head><meta charset='utf-8'><title>MooseNet deck - plugin settings</title><style>body{font-family:Segoe UI,sans-serif;background:#0D0B1A;color:#B9B4D0;margin:24px}h1{color:#F3F0FF;font-weight:600}a{color:#2BE7DF}td{padding:6px 12px;border-bottom:1px solid #432566}.m{color:#77718F}</style></head><body><h1>Stream Deck plugin settings</h1><p class='m'>Open a key's settings to sign in or configure it. Changes apply live.</p><table>");
            HashSet<string> seen = new HashSet<string>();
            List<DAction> list = new List<DAction>(); lock (pageLock) { if (cur != null) list.AddRange(cur.Keys.Where(x => x != null)); } list.AddRange(allCtx.Values);
            foreach (DAction a in list) {
                if (!seen.Add(a.Context)) continue; string pu = PluginOf(a); if (pu == null) continue;
                Plugin p; bool live = plugins.TryGetValue(pu, out p) && p.Conn != null;
                string title = S(StateOf(a), "Title"); b.Append("<tr><td>" + System.Net.WebUtility.HtmlEncode(string.IsNullOrEmpty(title) ? a.Uuid.Substring(a.Uuid.LastIndexOf('.') + 1) : title.Replace("\n", " ")) + "</td><td class='m'>" + System.Net.WebUtility.HtmlEncode(a.Uuid) + "</td><td>" + (live ? "running" : "<span class='m'>not running</span>") + "</td><td><a href='/pi/open?ctx=" + Uri.EscapeDataString(a.Context) + "'>settings</a></td></tr>");
            }
            return b.Append("</table></body></html>").ToString();
        }
        static string Mime(string ext) {
            switch (ext) { case ".html": case ".htm": return "text/html; charset=utf-8"; case ".js": case ".mjs": return "text/javascript"; case ".css": return "text/css"; case ".json": return "application/json";
                case ".png": return "image/png"; case ".svg": return "image/svg+xml"; case ".jpg": case ".jpeg": return "image/jpeg"; case ".gif": return "image/gif"; case ".woff": return "font/woff"; case ".woff2": return "font/woff2"; case ".ttf": return "font/ttf"; }
            return "application/octet-stream";
        }
        static void Reply(WsConn w, int code, string type, byte[] body) {
            byte[] h = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + (code == 200 ? " OK" : " Not Found") + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            w.S.Write(h, 0, h.Length); w.S.Write(body, 0, body.Length); w.S.Flush();
        }
        static void Redirect(WsConn w, string to) { byte[] h = Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: " + to + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"); w.S.Write(h, 0, h.Length); w.S.Flush(); }
    }

    // ---------------- main ----------------
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    // Volume Controller actions need Elgato's audio server. Elgato's watcher has the Program Files path baked in, so once the
    // app is uninstalled we run the server from deck-runtime ourselves and restart it if it exits (checked every 5 s).
    static DateTime audioCheck = DateTime.MinValue;
    // retired 2026-12-07: the Elgato Volume Controller helper listened on :1844 (all interfaces); MooseNet Audio replaces it
    static void EnsureAudioServer() { return;
        if ((DateTime.Now - audioCheck).TotalSeconds < 5) return; audioCheck = DateTime.Now;
        try {
            if (Process.GetProcessesByName("ElgatoAudioControlServer").Length > 0) return;
            string pf = @"C:\Program Files\Elgato\Volume Controller\ElgatoAudioControlServer.exe";
            string exe = File.Exists(pf) ? pf : Path.Combine(RuntimeDir, "volume-controller", "ElgatoAudioControlServer.exe");
            if (!File.Exists(exe)) return;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) });
            Log("started Elgato audio server: " + exe);
        } catch (Exception ex) { Log("audio server start failed: " + ex.Message); }
    }
    static Mutex singleLock;
    static int Main(string[] args) {
        DeckNative.FanRoot = Root; DeckNative.NodeRoot = Node; HueNative.FanRoot = Root; HueNative.NodeRoot = Node; SpotifyNative.FanRoot = Root; SpotifyNative.NodeRoot = Node; StreamNative.FanRoot = Root; TwitchNative.FanRoot = StreamNative.FanRoot; ShowRunner.FanRoot = StreamNative.FanRoot; StreamNative.PcStats = DeckNative.PcStats;
        bool mine; singleLock = new Mutex(true, @"Local\MooseNetDeckHost", out mine); if (!mine) return 3;   // one deck host per session
        bool force = Array.IndexOf(args, "--force") >= 0;
        bool first; Mutex single = new Mutex(true, "Global\\MooseNetDeck", out first); if (!first) return 3; GC.KeepAlive(single);
        Directory.CreateDirectory(Path.Combine(Root, "logs")); Directory.CreateDirectory(Path.Combine(Root, "state"));
        foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") jpeg = c;
        jq = new EncoderParameters(1); jq.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 78L);
        if (!force && Process.GetProcessesByName("StreamDeck").Length > 0) { Log("Elgato app running - deck host not started"); return 2; }
        try { store = File.Exists(StorePath) ? Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(StorePath)) : null; } catch (Exception) { } if (store == null) store = new Dictionary<string, object>();
        LoadProfiles(); if (!Open()) { Log("no Stream Deck"); return 1; }
        EnsureAudioServer();
        Listen();
        string startName = args.SkipWhile(x => x != "--profile").Skip(1).FirstOrDefault() ?? "Home";
        DProfile home = profiles.Values.FirstOrDefault(p => string.Equals(p.Name, startName, StringComparison.OrdinalIgnoreCase)) ?? profiles.Values.FirstOrDefault();
        if (home == null) { Log("no profiles"); return 1; }
        homeProf = home;   // fallback so Back/Home always work (a page shown without a profile left curProf null)
        Show(home, First(home));
        try { File.WriteAllLines(Path.Combine(Root, "state", "deck-profiles.txt"), profiles.Values.Select(pr => pr.Name).OrderBy(n => n).ToArray()); } catch (Exception) { }
        string lastPick = File.Exists(Path.Combine(Root, "state", "deck-profile.txt")) ? File.ReadAllText(Path.Combine(Root, "state", "deck-profile.txt")).Trim() : "";
        int lastBri = -1; DateTime lastState = DateTime.MinValue; byte[] input = new byte[dev.GetMaxInputReportLength()]; string lastFg = "";
        DateTime flightCheck = DateTime.MinValue;
        string quit = Path.Combine(Root, "state", "deck-quit");
        while (true) {
            if (File.Exists(quit)) { try { File.Delete(quit); } catch (Exception) { } StreamNative.TrayShutdown(); break; }
            if ((DateTime.Now - lastState).TotalSeconds > 1) {
                lastState = DateTime.Now; EnsureAudioServer();
                if (!force && Process.GetProcessesByName("StreamDeck").Length > 0) { Log("Elgato app started - handing the deck back"); break; }
                if (StreamNative.DeckSheet == null) StreamNative.DeckSheet = LiveSheet;
                if (StreamNative.DeckFace == null) StreamNative.DeckFace = FaceSheetNow;
                if (StreamNative.DeckInfo == null) StreamNative.DeckInfo = () => DeckInfoNow(lastBri);
                // debug: state\deck-dump -> state\deck-sheet.png (what each key shows, as the user sees it)
                if (File.Exists(Path.Combine(Root, "state", "deck-dump"))) {
                    try { File.Delete(Path.Combine(Root, "state", "deck-dump")); DPage dp; lock (pageLock) dp = cur;
                          using (Bitmap sheet = new Bitmap(8 * 100, 4 * 100)) { using (Graphics sg = Graphics.FromImage(sheet)) { sg.Clear(Color.FromArgb(40, 40, 40));
                              for (int k = 0; k < 32; k++) { int dd; byte[] jb = Render(dp.Keys[k], frame[k], false, out dd, k); using (MemoryStream ms = new MemoryStream(jb)) using (Bitmap kb = new Bitmap(ms)) { kb.RotateFlip(RotateFlipType.Rotate180FlipNone); sg.DrawImage(kb, (k % 8) * 100 + 2, (k / 8) * 100 + 2, 96, 96); } } }
                              sheet.Save(Path.Combine(Root, "state", "deck-sheet.png"), ImageFormat.Png); }
                          List<string> info = new List<string>();
                          for (int k = 0; k < 32; k++) { DAction ka = dp.Keys[k]; if (ka == null) continue; string ov2; string src = ka.ImgByState.TryGetValue(ka.State, out ov2) ? ov2 : ka.ImgOverride;
                              info.Add(k + " " + ka.Uuid + " state=" + ka.State + " src=" + (src == null ? "-" : src.Length > 400 ? src.Substring(0, 400) : src) + " default=" + DefaultIcon(ka)); }
                          File.WriteAllLines(Path.Combine(Root, "state", "deck-sheet.txt"), info.ToArray());
                          Log("deck sheet written"); } catch (Exception e) { Log("dump: " + e.Message); }
                }
                // profile picked in the tray panel
                try { string wantProf = File.Exists(Path.Combine(Root, "state", "deck-profile.txt")) ? File.ReadAllText(Path.Combine(Root, "state", "deck-profile.txt")).Trim() : "";
                      if (wantProf != "" && wantProf != lastPick) { lastPick = wantProf; DProfile wp = profiles.Values.FirstOrDefault(pr => string.Equals(pr.Name, wantProf, StringComparison.OrdinalIgnoreCase)); if (wp != null) { folderStack.Clear(); Show(wp, First(wp)); } } } catch (Exception) { }
                try { string ft = Path.Combine(Root, "state", "stream-fit"); if (File.Exists(ft) && StreamNative.Connected) { string fm = File.ReadAllText(ft).Trim(); File.Delete(ft); ThreadPool.QueueUserWorkItem(delegate { StreamNative.FitCaptures(fm == "fill" ? "fill" : "fit"); }); } } catch (Exception) { }
                try { string gt = Path.Combine(Root, "state", "stream-game.txt"); if (File.Exists(gt) && StreamNative.Connected) { string[] gp = File.ReadAllText(gt).Trim().Split('|'); File.Delete(gt); if (gp.Length == 2) ThreadPool.QueueUserWorkItem(delegate { StreamNative.BuildGame(gp[0], gp[1]); }); } } catch (Exception) { }
                try { string ct = Path.Combine(Root, "state", "stream-concorde"); if (File.Exists(ct)) { File.Delete(ct); ThreadPool.QueueUserWorkItem(delegate { StreamNative.BuildConcorde(); }); } } catch (Exception) { }
                try { if ((DateTime.Now - flightCheck).TotalSeconds > 15) { flightCheck = DateTime.Now; string fx = Path.Combine(Root, "bin", "simconnect", "MooseNetFlight.exe");
                        string cx = Path.Combine(Root, "bin", "webview2", "MooseNetConstellation.exe");
                        if (File.Exists(cx) && !File.Exists(Path.Combine(Root, "state", "constellation-off")) && Process.GetProcessesByName("MooseNetConstellation").Length == 0) { Process.Start(new ProcessStartInfo(cx) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(cx) }); Log("started MooseNetConstellation"); }
                        if (File.Exists(fx) && !File.Exists(Path.Combine(Root, "state", "flight-off")) && Process.GetProcessesByName("MooseNetFlight").Length == 0) { Process.Start(new ProcessStartInfo(fx) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(fx) }); Log("started MooseNetFlight"); } } } catch (Exception e) { Log("flight link: " + e.Message); }
                try { string vt = Path.Combine(Root, "state", "stream-vod"); if (File.Exists(vt)) { File.Delete(vt); ThreadPool.QueueUserWorkItem(delegate { StreamNative.SetupVodTrack(); }); } } catch (Exception) { }
                try { string fc = Path.Combine(Root, "state", "stream-fixcam"); if (File.Exists(fc)) { File.Delete(fc); ThreadPool.QueueUserWorkItem(delegate { StreamNative.FixCameras(); }); } } catch (Exception) { }
                try { string sb = Path.Combine(Root, "state", "stream-build"); if (File.Exists(sb)) { File.Delete(sb); ThreadPool.QueueUserWorkItem(delegate { StreamNative.Build(); }); } } catch (Exception) { }
                try { string sl = Path.Combine(Root, "state", "spotify-link"); if (File.Exists(sl)) { File.Delete(sl); SpotifyNative.StartLink(); } } catch (Exception) { }
                // one-shot: state\stream-optimize -> apply game-friendly Streamlabs source settings (result in logs\stream-build.log)
                try { string so = Path.Combine(Root, "state", "stream-optimize"); if (File.Exists(so)) { File.Delete(so); System.Threading.ThreadPool.QueueUserWorkItem(delegate { Log("stream optimize: " + StreamNative.Optimize()); }); } } catch (Exception) { }
                // page picked by name (state\deck-page.txt, one-shot): tray / tooling jump to e.g. "Music"
                try { string pf = Path.Combine(Root, "state", "deck-page.txt"); if (File.Exists(pf)) { string wantPg = File.ReadAllText(pf).Trim(); File.Delete(pf);
                      DPage pg = curProf.Pages.Values.FirstOrDefault(x => string.Equals(x.Name, wantPg, StringComparison.OrdinalIgnoreCase)); if (pg != null) { folderStack.Clear(); if (pg != First(curProf)) folderStack.Push(First(curProf)); Show(curProf, pg); } } } catch (Exception) { }
                bool night = File.Exists(Path.Combine(Node, "ops", "control", "OVERNIGHT"));
                int bri = 80; try { foreach (string l in File.ReadAllLines(Path.Combine(Root, "state", "light.txt"))) { if (l.StartsWith("deck_brightness=")) int.TryParse(l.Substring(16), out bri); if (l.StartsWith("deck_canvas=")) canvasOn = l.Substring(12).Trim() != "0"; if (l.StartsWith("deck_fps=")) { int fp; if (int.TryParse(l.Substring(9).Trim(), out fp)) deckFps = Math.Max(1, Math.Min(30, fp)); } if (l.StartsWith("deck_shine=")) Shine = l.Substring(11).Trim() != "0"; } } catch (Exception) { } if (File.Exists(Path.Combine(Root, "state", "game-quiet.flag"))) canvasOn = false;   // game quiet: static keys, no canvas animation
                int nightBri = 30; string nk = "normal";
                try { foreach (string l in File.ReadAllLines(Path.Combine(Root, "state", "light.txt"))) { if (l.StartsWith("deck_night_brightness=")) int.TryParse(l.Substring(22), out nightBri); if (l.StartsWith("deck_night_keys=")) nk = l.Substring(16).Trim().ToLowerInvariant(); } } catch (Exception) { }
                if (night != nightNow || nk != nightKeys) { nightNow = night; nightKeys = nk; lock (pageLock) for (int dk = 0; dk < 32; dk++) dirty[dk] = true; Log(night ? "overnight page on (" + nk + ")" : "overnight page off"); }
                int want = night ? Math.Max(5, Math.Min(100, nightBri)) : (bri <= 0 ? 80 : bri);
                if (want != lastBri || (DateTime.Now - nightBriAt).TotalSeconds > 30) {   // re-assert every 30 s: survives replug / USB wake
                    if (Brightness(want)) { lastBri = want; nightBriAt = DateTime.Now; }
                    else { lastBri = -1; try { hs.Dispose(); } catch (Exception) { } if (Open() && Brightness(want)) { lastBri = want; nightBriAt = DateTime.Now; lock (pageLock) for (int dk = 0; dk < 32; dk++) dirty[dk] = true; Log("deck reopened after a stale handle"); } }
                }
                // application monitoring for plugins (applicationDidLaunch / Terminate)
                string fg = ""; try { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); fg = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant() + ".exe"; } catch (Exception) { }
                if (fg != lastFg) {
                    foreach (Plugin p in plugins.Values) if (p.Conn != null && p.Monitor.Count > 0) {
                        if (p.Monitor.Contains(fg)) p.Conn.Send(Js.Serialize(new Dictionary<string, object> { { "event", "applicationDidLaunch" }, { "payload", new Dictionary<string, object> { { "application", fg } } } }));
                    }
                    lastFg = fg;
                }
            }
            // render dirty + animated keys
            PullCanvas(); SpotifyNative.Poll(); HueNative.Poll(); HueNative.SyncTick(); StreamNative.Poll(); DateTime rs = DateTime.Now; int sentN = 0;
            DPage page; lock (pageLock) page = cur;
            { bool[] fm = new bool[32]; for (int fk = 0; fk < 32; fk++) fm[fk] = page.Keys[fk] == null;
              bool regionChanged = DeckGadget.SetPage(page.Id ?? page.Name, fm);
              if (DeckGadget.Tick(Root, nightNow) || regionChanged) foreach (int gk in DeckGadget.Keys) dirty[gk] = true; }
            for (int k = 0; k < 32; k++) {
                DAction a = page.Keys[k];
                bool flashing = a != null && (DateTime.Now - a.Flash).TotalMilliseconds < 1300;
                if (dirty[k] || flashing || (nextFrame[k] != DateTime.MinValue && DateTime.Now >= nextFrame[k])) {
                    int d = 0; byte[] img = nightNow ? NightKey(k, pressedKey[k]) : Render(a, frame[k], pressedKey[k], out d, k); sentN++; lastImg[k] = img;
                    try { SendImage(k, img); } catch (Exception e) { Log("hid: " + e.Message); Thread.Sleep(500); if (!Open()) return 1; }
                    dirty[k] = false; if (d > 0) { nextFrame[k] = DateTime.Now.AddMilliseconds(d); frame[k]++; } else nextFrame[k] = DateTime.MinValue;
                }
            }
            if (sentN >= 16) { cvFrames++; cvMs += (DateTime.Now - rs).TotalMilliseconds; }
            if ((DateTime.Now - cvStat).TotalSeconds >= 60) { if (cvFrames > 0) Log(string.Format(System.Globalization.CultureInfo.InvariantCulture, "canvas: {0:0.0} fps, {1:0.0} ms per full frame (target {2})", cvFrames / 60.0, cvMs / cvFrames, deckFps)); cvFrames = 0; cvMs = 0; cvStat = DateTime.Now; }
            FaceTick(page);
            VirtualPress(page);
            // input
            try {
                int n = hs.Read(input);
                if (n > 4 && input[0] == 0x01) for (int k = 0; k < 32 && 4 + k < n; k++) {
                    bool down = input[4 + k] != 0; DAction a = page.Keys[k];
                    if (down != pressedKey[k] && nightNow) { pressedKey[k] = down; dirty[k] = true; int nkind = NightKeyAt(k);
                        if (down && nkind != 0) { DeckNative.TrayCmdPublic(nkind == 1 ? "normal" : "highpower"); Log("overnight page: " + (nkind == 1 ? "normal" : "high power") + " pressed"); }
                        continue; }
                    if (down != pressedKey[k]) { pressedKey[k] = down; dirty[k] = true; if (a != null) { DAction aa = a; bool dd = down; ThreadPool.QueueUserWorkItem(delegate { try { Run(aa, dd, false); } catch (Exception e) { Log("run " + aa.Uuid + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n')[0].Trim()); } }); } }
                }
            } catch (TimeoutException) { } catch (Exception e) { Log("read: " + e.Message); Thread.Sleep(500); if (!Open()) break; }
        }
        foreach (Plugin p in plugins.Values) try { if (p.Proc != null && !p.Proc.HasExited) p.Proc.Kill(); } catch (Exception) { }
        Log("deck host stop"); return 0;
    }
}
