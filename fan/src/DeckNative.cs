// MooseNet native Stream Deck keys (UUID prefix net.moosenet.*). Drawn and run by MooseNetDeckHost itself: no plugin,
// live data from the MooseNet engines, art from the active theme pack (fan\deck\themes\<scene>\, then default\, then the
// flyout icon set). Settings live in the profile JSON like any Elgato action. C# 5 only.
//
//   net.moosenet.mode        {mode: normal|game|full|overnight}         system mode (tray), lit when active
//   net.moosenet.scene       {scene: <id>}                              lighting scene tile, live-panning preview
//   net.moosenet.scene.step  {dir: 1|-1}                                 next / previous scene
//   net.moosenet.bright      {step: 10|-10}                              lighting brightness
//   net.moosenet.anim        {}                                          animate on/off
//   net.moosenet.audio       {op: channel|up|down|mix|mic|mixer, ch, step}  MooseNet Audio (live meters)
//   net.moosenet.status      {field: water|cpu|gpu|load|tdarr|build|battery|clock|state|scene}
//   net.moosenet.open        {path, args, label, icon}                   launch an app / URL
//   net.moosenet.label       {text, sub, icon}                           section header that shows the canvas through
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;

static class DeckNative {
    public static string FanRoot = "", NodeRoot = "";
    static string AudioDir { get { return Path.Combine(Path.GetDirectoryName(FanRoot), "audio"); } }
    static string St(string f) { return Path.Combine(FanRoot, "state", f); }
    static string Ctl(string f) { return Path.Combine(NodeRoot, "ops", "control", f); }
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    public static Dictionary<string, object> PcStats() {   // for the stream overlays' live.json
        Refresh(); Dictionary<string, object> d = new Dictionary<string, object>();
        d["water_c"] = D(G(status, "water_est_c", "0")); d["cpu_c"] = D(G(status, "cpu_c", "0")); d["gpu_c"] = D(G(status, "gpu_c", "0")); d["load_w"] = D(G(status, "load_w", "0"));
        d["mode"] = G(tray, "game", "0") == "1" ? "game" : G(tray, "full_power", "0") == "1" ? "full" : G(tray, "overnight", "0") == "1" ? "overnight" : "normal"; return d;
    }
    public static bool Handles(DAction a) { return a != null && a.Uuid != null && (a.Uuid.StartsWith("net.moosenet.") || SpotifyNative.Handles(a)); }
    static string Set(DAction a, string k, string def) { object v; return a.Settings != null && a.Settings.TryGetValue(k, out v) && v != null ? Convert.ToString(v, IC) : def; }

    // ---------------- live data (re-read at most 5x/s) ----------------
    static Dictionary<string, string> light = new Dictionary<string, string>(), status = new Dictionary<string, string>(), tray = new Dictionary<string, string>(), au = new Dictionary<string, string>();
    static List<string[]> auCh = new List<string[]>(); static string presence = ""; static DateTime dataAt = DateTime.MinValue;
    public static List<string[]> Scenes = new List<string[]>(); static DateTime scenesAt = DateTime.MinValue;   // id, name, category, palette csv
    static Dictionary<string, string> Kv(string f) {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try { foreach (string l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        return d;
    }
    static string G(Dictionary<string, string> d, string k, string def) { string v; return d.TryGetValue(k, out v) ? v : def; }
    static DateTime auAt = DateTime.MinValue, liveAt = DateTime.MinValue;
    static void RefreshAudio() {   // fast path: audio snapshot at ~20 Hz for meters + the visualizer; keeps the engine in fast mode
        if ((DateTime.Now - auAt).TotalMilliseconds < 45) return; auAt = DateTime.Now;
        if ((DateTime.Now - liveAt).TotalMilliseconds > 400) { liveAt = DateTime.Now; try { File.WriteAllText(Path.Combine(AudioDir, "state", "audio-live"), "1"); } catch (Exception) { } }
        try {
            List<string[]> ch = new List<string[]>(); Dictionary<string, string> kv = new Dictionary<string, string>();
            foreach (string l in File.ReadAllLines(Path.Combine(AudioDir, "state", "audio-channels.txt"))) { if (l.StartsWith("ch=")) ch.Add(l.Substring(3).Split('|')); else { int i = l.IndexOf('='); if (i > 0) kv[l.Substring(0, i)] = l.Substring(i + 1); } }
            auCh = ch; au = kv; string[] m = Chan("Media"); float pk = m != null ? (float)(D(m[4]) * D(m[2])) : 0; if (pk <= 0.001f) foreach (string[] c in ch) if (c.Length > 4) pk = Math.Max(pk, (float)D(c[4]));
            DeckMedia.VizPush(pk);
        } catch (Exception) { }
    }
    public static void Refresh() {
        RefreshAudio();
        if ((DateTime.Now - dataAt).TotalMilliseconds < 200) return; dataAt = DateTime.Now;
        light = Kv(St("light.txt")); status = Kv(St("status.txt")); tray = Kv(Ctl("tray-state.ini"));
        try { presence = File.ReadAllText(Ctl(".presence.json")); } catch (Exception) { }
        if ((DateTime.Now - scenesAt).TotalSeconds > 30) { scenesAt = DateTime.Now;
            try { List<string[]> sc = new List<string[]>(); foreach (string l in File.ReadAllLines(Path.Combine(FanRoot, "config", "scenes.txt"))) { if (l.StartsWith("#")) continue; string[] f = l.Split('|'); if (f.Length > 5) sc.Add(new[] { f[0], f[1], f[2], f[3] }); } Scenes = sc; } catch (Exception) { } }
    }
    static string Presence(string field) { int i = presence.IndexOf("\"" + field + "\":"); if (i < 0) return ""; i += field.Length + 3; int j = presence.IndexOfAny(new[] { ',', '}' }, i); return presence.Substring(i, j - i).Trim().Trim('"'); }
    static void SetKv(string path, string k, string v) {
        try { List<string> o = new List<string>(); bool done = false; if (File.Exists(path)) foreach (string l in File.ReadAllLines(path)) { if (l.StartsWith(k + "=")) { o.Add(k + "=" + v); done = true; } else o.Add(l); }
              if (!done) o.Add(k + "=" + v); File.WriteAllLines(path, o.ToArray()); light[k] = v; } catch (Exception) { }
    }
    public static string AudioOut() { return G(au, "out", "headset").Split('|')[0]; }
    public static void TrayCmdPublic(string c) { TrayCmd(c); }
    static void TrayCmd(string c) { try { File.AppendAllText(Ctl("TRAY_CMD"), c + "\r\n"); } catch (Exception) { } }
    static void AudioCmd(string c) { try { File.AppendAllText(Path.Combine(AudioDir, "state", "audio-cmd"), c + "\r\n"); } catch (Exception) { } }
    static double D(string s) { double v; return double.TryParse(s, NumberStyles.Float, IC, out v) ? v : 0; }
    static string[] Chan(string name) { foreach (string[] c in auCh) if (c.Length > 4 && string.Equals(c[0], name, StringComparison.OrdinalIgnoreCase)) return c; return null; }
    public static string CurScene { get { return G(light, "scene", "neon"); } }
    static List<string> Cyclable() { return Scenes.Where(s => s[2] != "system-event" && s[2] != "overnight").Select(s => s[0]).ToList(); }

    // ---------------- run ----------------
    public static void Run(DAction a) {
        Refresh();
        switch (a.Uuid) {
            case "net.moosenet.mode": { string m = Set(a, "mode", "normal"); TrayCmd(m == "full" ? "full" : m); break; }
            case "net.moosenet.scene": SetKv(St("light.txt"), "scene", Set(a, "scene", "neon")); break;
            case "net.moosenet.scene.step": { List<string> l = Cyclable(); if (l.Count == 0) break; int i = l.IndexOf(CurScene); int d = (int)D(Set(a, "dir", "1")); i = ((i < 0 ? 0 : i + d) % l.Count + l.Count) % l.Count; SetKv(St("light.txt"), "scene", l[i]); break; }
            case "net.moosenet.bright": { int b = (int)D(G(light, "brightness", "60")); int st = (int)D(Set(a, "step", "10")); b = Math.Max(5, Math.Min(100, b + st)); SetKv(St("light.txt"), "brightness", b.ToString(IC)); break; }
            case "net.moosenet.anim": SetKv(St("light.txt"), "anim", G(light, "anim", "1") == "1" ? "0" : "1"); break;
            case "net.moosenet.audio": {
                string op = Set(a, "op", "channel"), ch = Set(a, "ch", "Game"), st = Set(a, "step", "0.05");
                if (op == "channel") AudioCmd("mute " + (ch == "Master" ? "master" : ch));
                else if (op == "up") AudioCmd("volstep " + ch + " " + st);
                else if (op == "down") AudioCmd("volstep " + ch + " -" + st.TrimStart('-'));
                else if (op == "mix") { double m = D(G(au, "mix", "0")) + D(st); AudioCmd("mix " + Math.Max(-1, Math.Min(1, m)).ToString("0.00", IC)); }
                else if (op == "mixreset") AudioCmd("mix 0");
                else if (op == "mic") AudioCmd("micmute");
                else if (op == "out") AudioCmd("out " + Set(a, "value", "toggle"));
                else if (op == "mixer") Open(Path.Combine(AudioDir, "bin", "MooseNetAudio.exe"), "--show");
                break; }
            case "net.moosenet.status": { string f = Set(a, "field", "water"); if (f == "tdarr") TrayCmd("tdarr"); else if (f == "build") TrayCmd("build"); else if (f == "battery") Open(Path.Combine(AudioDir, "bin", "MooseNetAudio.exe"), "--show"); break; }
            case "net.moosenet.pad": PadDeck.Run(a); break;
            case "net.moosenet.open": Open(Set(a, "path", ""), Set(a, "args", "")); break;
        }
        dataAt = DateTime.MinValue;
    }
    static void Open(string path, string args) {
        if (string.IsNullOrEmpty(path)) return;
        try { Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(path), args ?? "") { UseShellExecute = true, WorkingDirectory = File.Exists(path) ? Path.GetDirectoryName(path) : "" }); } catch (Exception) { }
    }

    // ---------------- art ----------------
    static Dictionary<string, Bitmap> art = new Dictionary<string, Bitmap>(); static Dictionary<string, DateTime> miss = new Dictionary<string, DateTime>();
    static Bitmap Load(string f) {
        Bitmap b; if (art.TryGetValue(f, out b)) return b; DateTime m; if (miss.TryGetValue(f, out m) && (DateTime.Now - m).TotalSeconds < 10) return null;
        try { if (File.Exists(f)) { using (Bitmap t = new Bitmap(f)) b = new Bitmap(t); art[f] = b; return b; } } catch (Exception) { }
        miss[f] = DateTime.Now; return null;
    }
    // theme pack lookup: themes\<scene>\<icon>.png -> themes\default\<icon>.png -> flyout icon set
    public static Bitmap Icon(string name, string theme) {
        if (string.IsNullOrEmpty(name)) return null;
        string t = Path.Combine(FanRoot, "deck", "themes");
        return Load(Path.Combine(t, theme ?? "", name + ".png")) ?? Load(Path.Combine(t, "default", name + ".png")) ?? Load(Path.Combine(FanRoot, "assets", "flyout", "icons", name + "-48.png"));
    }
    static Bitmap SceneThumb(string id) { return Load(Path.Combine(FanRoot, "assets", "flyout", "scenes", id + ".png")); }
    static Color Hex(string h, Color def) { try { return ColorTranslator.FromHtml(h.StartsWith("#") ? h : "#" + h); } catch (Exception) { return def; } }
    public static Color Accent(string theme, int idx) {   // scene palette colour 1..3 of the active theme (from DeckCanvas or scenes.txt)
        string pal = DeckCanvas.Pal; string[] p = pal.Split(',');
        if (p.Length >= 3 && p[0].Length == 6) return Hex(p[Math.Max(0, Math.Min(2, idx - 1))], Color.FromArgb(43, 231, 223));
        foreach (string[] s in Scenes) if (s[0] == theme) { string[] q = s[3].Split(','); if (q.Length > idx) return Hex(q[idx], Color.FromArgb(43, 231, 223)); }
        return idx == 3 ? Color.FromArgb(43, 231, 223) : Color.FromArgb(147, 75, 255);
    }

    // ---------------- paint helpers ----------------
    static GraphicsPath Round(RectangleF r, float rad) { GraphicsPath p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
    static void Text(Graphics g, string s, float size, Color c, RectangleF r, StringAlignment h, StringAlignment v, bool bold) {
        if (string.IsNullOrEmpty(s)) return;
        using (GraphicsPath gp = new GraphicsPath()) using (StringFormat sf = new StringFormat { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter }) {
            gp.AddString(s, new FontFamily("Segoe UI"), (int)(bold ? FontStyle.Bold : FontStyle.Regular), size, r, sf);
            using (Pen o = new Pen(Color.FromArgb(200, 0, 0, 0), 3.2f) { LineJoin = LineJoin.Round }) g.DrawPath(o, gp);
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, gp);
        }
    }
    static void Glass(Graphics g, bool live, Color edge, bool on) {   // tile under native content: frosted over the canvas, solid otherwise
        RectangleF r = new RectangleF(5, 5, 86, 86);
        using (GraphicsPath p = Round(r, 14)) {
            using (SolidBrush b = new SolidBrush(live ? Color.FromArgb(on ? 120 : 150, 8, 6, 20) : Color.FromArgb(255, 22, 19, 44))) g.FillPath(b, p);
            if (on) { using (Pen glow = new Pen(Color.FromArgb(90, edge), 7f)) g.DrawPath(glow, p); using (Pen pen = new Pen(edge, 2.2f)) g.DrawPath(pen, p); }
            else using (Pen pen = new Pen(Color.FromArgb(live ? 90 : 120, 255, 255, 255), 1f)) g.DrawPath(pen, p);
        }
    }
    static void IconAt(Graphics g, Bitmap b, RectangleF r, bool dim) {
        if (b == null) return;
        if (!dim) { g.DrawImage(b, r); return; }
        using (System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes()) {
            System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix(); cm.Matrix33 = 0.45f; ia.SetColorMatrix(cm);
            g.DrawImage(b, Rectangle.Round(r), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
        }
    }
    static void Bar(Graphics g, RectangleF r, double v, Color c, bool vertical) {
        using (GraphicsPath p = Round(r, Math.Min(r.Width, r.Height) / 2)) using (SolidBrush b = new SolidBrush(Color.FromArgb(160, 30, 26, 56))) g.FillPath(b, p);
        v = Math.Max(0, Math.Min(1, v)); if (v <= 0.005) return;
        RectangleF f = vertical ? new RectangleF(r.X, r.Bottom - r.Height * (float)v, r.Width, r.Height * (float)v) : new RectangleF(r.X, r.Y, r.Width * (float)v, r.Height);
        using (GraphicsPath p = Round(f, Math.Min(f.Width, f.Height) / 2)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
    }

    // returns a repaint delay in ms (live values), 0 when static
    public static int Paint(Graphics g, DAction a, bool live, string theme) {
        Refresh(); Color acc = Accent(theme, 3), acc2 = Accent(theme, 2); Color white = Color.FromArgb(245, 243, 255), muted = Color.FromArgb(190, 186, 210);
        RectangleF full = new RectangleF(4, 4, 88, 88);
        if (SpotifyNative.Handles(a)) return DeckMedia.PaintSpotify(g, a, live, acc, theme);
        if (a.Uuid == "net.moosenet.hue") return DeckMedia.PaintHue(g, a, live, acc);
        if (a.Uuid == "net.moosenet.stream") return DeckMedia.PaintStream(g, a, live, acc);
        if (a.Uuid == "net.moosenet.pad") return PadDeck.Paint(g, a, live, acc);
        switch (a.Uuid) {
            case "net.moosenet.label": {
                Text(g, Set(a, "text", ""), 15, white, new RectangleF(4, 26, 88, 28), StringAlignment.Center, StringAlignment.Center, true);
                Text(g, Set(a, "sub", ""), 10, Color.FromArgb(230, acc), new RectangleF(4, 52, 88, 20), StringAlignment.Center, StringAlignment.Center, false);
                Bitmap ic = Icon(Set(a, "icon", ""), theme); if (ic != null) IconAt(g, ic, new RectangleF(34, 6, 28, 28), false);
                return 0; }
            case "net.moosenet.mode": {
                string m = Set(a, "mode", "normal");
                bool game = G(tray, "game", "0") == "1", full_ = G(tray, "full_power", "0") == "1", night = G(tray, "overnight", "0") == "1";
                bool on = m == "game" ? game : m == "full" ? full_ : m == "overnight" ? night : !game && !full_ && !night;
                Glass(g, live, acc, on);
                string icon = m == "game" ? "game" : m == "full" ? "power" : m == "overnight" ? "moon" : "sys";
                IconAt(g, Icon("mode-" + m, theme) ?? Icon(icon, theme), new RectangleF(26, 12, 44, 44), !on);
                Text(g, m == "full" ? "Full power" : m == "overnight" ? "Overnight" : m == "game" ? "Game" : "Normal", 13, on ? white : muted, new RectangleF(4, 58, 88, 22), StringAlignment.Center, StringAlignment.Center, true);
                if (on) using (SolidBrush b = new SolidBrush(acc)) g.FillEllipse(b, 76, 12, 8, 8);
                return 500; }
            case "net.moosenet.scene": {
                string id = Set(a, "scene", "neon"); bool on = CurScene == id;
                Bitmap th = SceneThumb(id);
                using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) {
                    Region old = g.Clip; g.SetClip(p);
                    if (th != null) { double ph = (DateTime.Now.TimeOfDay.TotalSeconds / 10.0 + (id.GetHashCode() & 255) / 255.0) % 2.0; float pan = (float)(ph < 1 ? ph : 2 - ph);
                        float sw = th.Height, sx = (th.Width - sw) * pan; g.DrawImage(th, new RectangleF(5, 5, 86, 86), new RectangleF(sx, 0, sw, th.Height), GraphicsUnit.Pixel); }
                    else using (SolidBrush b = new SolidBrush(Color.FromArgb(40, 30, 70))) g.FillPath(b, p);
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0, 40, 96, 52), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(190, 0, 0, 0), 90f)) g.FillRectangle(lb, 0, 40, 96, 52);
                    g.Clip = old;
                    if (on) { using (Pen glow = new Pen(Color.FromArgb(110, acc), 7f)) g.DrawPath(glow, p); using (Pen pen = new Pen(Color.White, 2.2f)) g.DrawPath(pen, p); }
                }
                string name = id; foreach (string[] s in Scenes) if (s[0] == id) name = s[1];
                Text(g, Set(a, "label", name), 11.5f, white, new RectangleF(6, 58, 84, 30), StringAlignment.Center, StringAlignment.Center, true);
                return th != null ? 120 : 0; }
            case "net.moosenet.scene.step": {
                Glass(g, live, acc, false); int d = (int)D(Set(a, "dir", "1"));
                using (Pen pen = new Pen(white, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                    float cx = 48, cy = 34; if (d > 0) g.DrawLines(pen, new[] { new PointF(cx - 8, cy - 14), new PointF(cx + 8, cy), new PointF(cx - 8, cy + 14) }); else g.DrawLines(pen, new[] { new PointF(cx + 8, cy - 14), new PointF(cx - 8, cy), new PointF(cx + 8, cy + 14) }); }
                string name = CurScene; foreach (string[] s in Scenes) if (s[0] == name) name = s[1];
                Text(g, d > 0 ? "Next" : "Prev", 10, muted, new RectangleF(4, 52, 88, 14), StringAlignment.Center, StringAlignment.Center, false);
                Text(g, name, 10.5f, white, new RectangleF(6, 64, 84, 24), StringAlignment.Center, StringAlignment.Center, true);
                return 500; }
            case "net.moosenet.bright": {
                Glass(g, live, acc, false); int b = (int)D(G(light, "brightness", "60")); int st = (int)D(Set(a, "step", "10"));
                IconAt(g, Icon("brightness", theme), new RectangleF(10, 10, 30, 30), false);
                Text(g, st > 0 ? "+" : "−", 22, white, new RectangleF(54, 6, 34, 36), StringAlignment.Center, StringAlignment.Center, true);
                Text(g, b + "%", 20, white, new RectangleF(4, 40, 88, 30), StringAlignment.Center, StringAlignment.Center, true);
                Bar(g, new RectangleF(14, 76, 68, 6), b / 100.0, acc, false); return 500; }
            case "net.moosenet.anim": {
                bool on = G(light, "anim", "1") == "1"; Glass(g, live, acc, on);
                IconAt(g, Icon(on ? "play" : "pause", theme), new RectangleF(28, 12, 40, 40), !on);
                Text(g, on ? "Animated" : "Still", 12.5f, on ? white : muted, new RectangleF(4, 58, 88, 22), StringAlignment.Center, StringAlignment.Center, true); return 500; }
            case "net.moosenet.folder": case "net.moosenet.profile": {
                Glass(g, live, acc, false);
                Bitmap ic = Icon(Set(a, "icon", "dashboard"), theme); IconAt(g, ic, new RectangleF(26, 9, 44, 44), false);
                string sub = LiveSub(Set(a, "live", ""));
                Text(g, Set(a, "label", ""), sub != "" ? 12 : 13, white, new RectangleF(4, sub != "" ? 52 : 56, 88, 22), StringAlignment.Center, StringAlignment.Center, true);
                if (sub != "") Text(g, sub, 9.5f, Color.FromArgb(255, acc), new RectangleF(4, 71, 88, 16), StringAlignment.Center, StringAlignment.Center, false);
                using (Pen pen = new Pen(Color.FromArgb(200, acc), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(pen, 78, 12, 84, 18); g.DrawLine(pen, 84, 18, 78, 24); }
                return sub != "" ? 1000 : 0; }
            case "net.moosenet.back": case "net.moosenet.home": {
                Glass(g, live, acc, false); bool home = a.Uuid == "net.moosenet.home";
                using (Pen pen = new Pen(white, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                    if (home) { g.DrawLines(pen, new[] { new PointF(28, 42), new PointF(48, 22), new PointF(68, 42) }); g.DrawLines(pen, new[] { new PointF(34, 38), new PointF(34, 56), new PointF(62, 56), new PointF(62, 38) }); }
                    else { g.DrawLines(pen, new[] { new PointF(44, 22), new PointF(30, 38), new PointF(44, 54) }); g.DrawLine(pen, 30, 38, 66, 38); } }
                Text(g, home ? "Home" : Set(a, "label", "Back"), 12, white, new RectangleF(4, 60, 88, 22), StringAlignment.Center, StringAlignment.Center, true); return 0; }
            case "net.moosenet.hue.pair": {
                bool ok = HueNative.Paired; Glass(g, live, acc, ok);
                IconAt(g, Icon("lighting", theme), new RectangleF(30, 8, 36, 36), !ok);
                Text(g, ok ? "Hue paired" : "Pair Hue", 12.5f, white, new RectangleF(4, 46, 88, 20), StringAlignment.Center, StringAlignment.Center, true);
                Text(g, ok ? "bridge ready" : (HueNative.Status == "" ? "press bridge button, tap" : HueNative.Status), 9, Color.FromArgb(255, acc), new RectangleF(4, 66, 88, 24), StringAlignment.Center, StringAlignment.Center, false);
                return 1000; }
            case "net.moosenet.audio": return PaintAudio(g, a, live, theme, acc);
            case "net.moosenet.status": return PaintStatus(g, a, live, theme, acc);
            case "net.moosenet.open": {
                Bitmap ic = Icon(Set(a, "icon", ""), theme); Glass(g, live, acc, false);
                if (ic != null) IconAt(g, ic, new RectangleF(24, 10, 48, 48), false);
                Text(g, Set(a, "label", ""), 12, white, new RectangleF(4, ic != null ? 58 : 20, 88, ic != null ? 24 : 56), StringAlignment.Center, StringAlignment.Center, true); return 0; }
        }
        Text(g, a.Uuid.Replace("net.moosenet.", ""), 11, white, full, StringAlignment.Center, StringAlignment.Center, true); return 0;
    }

    static void Glyph(Graphics g, string kind, float cx, float cy, float s, Color c) {
        using (SolidBrush b = new SolidBrush(c)) using (Pen pen = new Pen(c, s * 0.16f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
            if (kind == "play") g.FillPolygon(b, new[] { new PointF(cx - s * 0.35f, cy - s * 0.45f), new PointF(cx + s * 0.45f, cy), new PointF(cx - s * 0.35f, cy + s * 0.45f) });
            else if (kind == "pause") { g.FillRectangle(b, cx - s * 0.38f, cy - s * 0.42f, s * 0.26f, s * 0.84f); g.FillRectangle(b, cx + s * 0.12f, cy - s * 0.42f, s * 0.26f, s * 0.84f); }
            else if (kind == "next" || kind == "prev") { float d = kind == "next" ? 1 : -1;
                g.FillPolygon(b, new[] { new PointF(cx - d * s * 0.45f, cy - s * 0.4f), new PointF(cx + d * s * 0.15f, cy), new PointF(cx - d * s * 0.45f, cy + s * 0.4f) });
                g.FillRectangle(b, d > 0 ? cx + s * 0.18f : cx - s * 0.30f, cy - s * 0.4f, s * 0.12f, s * 0.8f); }
            else if (kind == "volup" || kind == "voldown" || kind == "mute") {
                g.FillPolygon(b, new[] { new PointF(cx - s * 0.5f, cy - s * 0.15f), new PointF(cx - s * 0.3f, cy - s * 0.15f), new PointF(cx - s * 0.05f, cy - s * 0.4f), new PointF(cx - s * 0.05f, cy + s * 0.4f), new PointF(cx - s * 0.3f, cy + s * 0.15f), new PointF(cx - s * 0.5f, cy + s * 0.15f) });
                if (kind == "mute") { g.DrawLine(pen, cx + s * 0.12f, cy - s * 0.18f, cx + s * 0.45f, cy + s * 0.18f); g.DrawLine(pen, cx + s * 0.45f, cy - s * 0.18f, cx + s * 0.12f, cy + s * 0.18f); }
                else { g.DrawLine(pen, cx + s * 0.12f, cy, cx + s * 0.48f, cy); if (kind == "volup") g.DrawLine(pen, cx + s * 0.3f, cy - s * 0.18f, cx + s * 0.3f, cy + s * 0.18f); } }
        }
    }
    static int PaintSpotify(Graphics g, DAction a, bool live, string theme, Color acc) {
        Color white = Color.FromArgb(245, 243, 255), green = Color.FromArgb(30, 215, 96);
        if (!SpotifyNative.Linked) { Glass(g, live, green, false); Glyph(g, "play", 48, 32, 30, green);
            Text(g, SpotifyNative.Linking ? "Approve in browser" : SpotifyNative.HasClient ? "Link Spotify" : "Spotify setup", 11, white, new RectangleF(4, 52, 88, 20), StringAlignment.Center, StringAlignment.Center, true);
            Text(g, SpotifyNative.Status, 8.5f, Color.FromArgb(220, acc), new RectangleF(4, 70, 88, 20), StringAlignment.Center, StringAlignment.Center, false); return 1000; }
        string u = a.Uuid; string title = a.States.Count > 0 && a.States[0].ContainsKey("Title") ? Convert.ToString(a.States[0]["Title"]) : "";
        if (u == "net.moosenet.spotify.now" || u == "com.barraider.spotifyplaypause") {
            Bitmap art = SpotifyNative.Art;
            using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) {
                if (art != null) { Region old = g.Clip; g.SetClip(p); g.DrawImage(art, new RectangleF(5, 5, 86, 86)); g.Clip = old;
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0, 44, 96, 48), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(200, 0, 0, 0), 90f)) { Region o2 = g.Clip; g.SetClip(p); g.FillRectangle(lb, 0, 44, 96, 48); g.Clip = o2; }
                    using (Pen pen = new Pen(SpotifyNative.Playing ? Color.FromArgb(200, acc) : Color.FromArgb(110, 255, 255, 255), SpotifyNative.Playing ? 2.4f : 1f)) g.DrawPath(pen, p); }
                else Glass(g, live, green, SpotifyNative.Playing);
            }
            if (u == "com.barraider.spotifyplaypause" || art == null) { using (SolidBrush sb = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillEllipse(sb, 30, 14, 36, 36); Glyph(g, SpotifyNative.Playing ? "pause" : "play", 48, 32, 22, white); }
            string line = SpotifyNative.Track == "" ? "Nothing playing" : SpotifyNative.Track;
            Text(g, line, 10.5f, white, new RectangleF(5, 56, 86, 18), StringAlignment.Center, StringAlignment.Center, true);
            Text(g, SpotifyNative.Artist, 9, Color.FromArgb(230, acc), new RectangleF(5, 73, 86, 16), StringAlignment.Center, StringAlignment.Center, false);
            return 500; }
        if (u == "com.barraider.spotifyplayplaylist") {
            Glass(g, live, acc, false);
            Bitmap ic = Icon("folder-music", theme) ?? Icon("play", theme); if (ic != null) IconAt(g, ic, new RectangleF(30, 10, 36, 36), false); else Glyph(g, "play", 48, 28, 26, acc);
            Text(g, title == "" ? "Playlist" : title, 12, white, new RectangleF(4, 50, 88, 36), StringAlignment.Center, StringAlignment.Center, true); return 0; }
        string kind = u.EndsWith("next") ? "next" : u.EndsWith("previous") || u.EndsWith("prev") ? "prev" : u.EndsWith("volup") ? "volup" : u.EndsWith("voldown") ? "voldown" : u.EndsWith("voltoggle") ? "mute" : "";
        Glass(g, live, green, kind == "mute" && SpotifyNative.Volume == 0);
        if (kind != "") Glyph(g, kind, 48, 32, 32, white);
        string sub = kind.StartsWith("vol") || kind == "mute" ? (SpotifyNative.Volume < 0 ? "" : SpotifyNative.Volume + "%") : kind == "next" ? "Next" : kind == "prev" ? "Previous" : title;
        Text(g, sub, 13, white, new RectangleF(4, 56, 88, 24), StringAlignment.Center, StringAlignment.Center, true); return 1000;
    }
    static string LiveSub(string what) {
        switch (what) {
            case "scene": { string n = CurScene; foreach (string[] s in Scenes) if (s[0] == n) n = s[1]; return n; }
            case "water": return D(G(status, "water_est_c", "0")).ToString("0.0", IC) + "° water";
            case "mix": { double m = D(G(au, "mix", "0")); return Math.Abs(m) < 0.03 ? "balanced" : m > 0 ? "chat-leaning" : "game-leaning"; }
            case "state": { string l = Presence("state"); return l; }
            case "clock": return DateTime.Now.ToString("h:mm tt", IC);
            case "music": return G(au, "battery", "") != "" ? "" : "";
        }
        return "";
    }
    static double MeterDb(double p) { if (p <= 0.0001) return 0; return Math.Max(0, Math.Min(1, (20 * Math.Log10(p) + 42) / 36)); }
    static int PaintAudio(Graphics g, DAction a, bool live, string theme, Color acc) {
        string op = Set(a, "op", "channel"), name = Set(a, "ch", "Game"); Color white = Color.FromArgb(245, 243, 255), muted = Color.FromArgb(190, 186, 210);
        if (op == "mic") { bool m = G(au, "micmute", "0") == "1"; Color red = Color.FromArgb(255, 90, 106);
            Glass(g, live, red, m);
            using (Pen pen = new Pen(m ? red : white, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { using (GraphicsPath p = Round(new RectangleF(39, 14, 18, 30), 9)) g.DrawPath(pen, p); g.DrawArc(pen, 31, 26, 34, 28, 0, 180); g.DrawLine(pen, 48, 54, 48, 60); if (m) g.DrawLine(pen, 28, 14, 68, 58); }
            Text(g, m ? "Mic muted" : "Mic live", 12, m ? red : white, new RectangleF(4, 62, 88, 22), StringAlignment.Center, StringAlignment.Center, true); return 250; }
        if (op == "out") { string want = Set(a, "value", "toggle"), cur = G(au, "out", "headset").Split('|')[0]; bool sel = want == cur;
            Color oc = want == "speakers" ? Color.FromArgb(246, 199, 95) : want == "split" ? Color.FromArgb(240, 106, 207) : Color.FromArgb(43, 231, 223);
            Glass(g, live, oc, sel || want == "toggle");
            string nm = want == "toggle" ? (cur == "speakers" ? "Speakers" : cur == "split" ? "Split" : "Headset") : want == "speakers" ? "Speakers" : want == "split" ? "Split" : "Headset";
            using (Pen pen = new Pen(sel || want == "toggle" ? oc : white, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                if (nm == "Headset") { g.DrawArc(pen, 30, 14, 36, 34, 180, 180); g.FillRectangle(new SolidBrush(sel || want == "toggle" ? oc : white), 27, 30, 9, 16); g.FillRectangle(new SolidBrush(sel || want == "toggle" ? oc : white), 60, 30, 9, 16); }
                else if (nm == "Speakers") { using (GraphicsPath p1 = Round(new RectangleF(24, 14, 20, 34), 4)) g.DrawPath(pen, p1); using (GraphicsPath p2 = Round(new RectangleF(52, 14, 20, 34), 4)) g.DrawPath(pen, p2); g.DrawEllipse(pen, 29, 32, 10, 10); g.DrawEllipse(pen, 57, 32, 10, 10); }
                else { g.DrawArc(pen, 24, 16, 24, 24, 180, 180); using (GraphicsPath p2 = Round(new RectangleF(56, 16, 16, 28), 4)) g.DrawPath(pen, p2); g.DrawLine(pen, 48, 14, 48, 46); } }
            Text(g, want == "toggle" ? "Output" : nm, 12, white, new RectangleF(4, 54, 88, 18), StringAlignment.Center, StringAlignment.Center, true);
            Text(g, want == "toggle" ? nm : want == "split" ? "game spk · chat hs" : want == "speakers" ? "Extigy" : "Arctis", 9, sel || want == "toggle" ? oc : muted, new RectangleF(4, 72, 88, 14), StringAlignment.Center, StringAlignment.Center, false);
            return 500; }
        if (op == "mixer") { Glass(g, live, acc, false); Bitmap mic0 = Icon("audio-mixer", theme) ?? Icon("media", theme); IconAt(g, mic0, new RectangleF(26, 10, 44, 44), false);
            Text(g, "Mixer", 13, white, new RectangleF(4, 58, 88, 22), StringAlignment.Center, StringAlignment.Center, true); return 0; }
        if (op == "mix" || op == "mixreset") {
            double mix = D(G(au, "mix", "0")); Glass(g, live, acc, false); Color ga = Color.FromArgb(43, 231, 223), ca = Color.FromArgb(240, 106, 207);
            Text(g, op == "mixreset" ? "Balance" : D(Set(a, "step", "0.25")) < 0 ? "◀ Game" : "Chat ▶", 12, white, new RectangleF(4, 8, 88, 22), StringAlignment.Center, StringAlignment.Center, true);
            RectangleF tr = new RectangleF(14, 44, 68, 8);
            using (LinearGradientBrush lb = new LinearGradientBrush(tr, ga, ca, 0f)) using (GraphicsPath p = Round(tr, 4)) g.FillPath(lb, p);
            float kx = tr.X + (float)((mix + 1) / 2) * tr.Width; g.FillEllipse(Brushes.White, kx - 8, tr.Y - 4, 16, 16);
            int gp = mix > 0 ? (int)Math.Round((1 - mix) * 100) : 100, cp = mix < 0 ? (int)Math.Round((1 + mix) * 100) : 100;
            Text(g, Math.Abs(mix) < 0.03 ? "Balanced" : "G " + gp + " · C " + cp, 11, muted, new RectangleF(4, 60, 88, 22), StringAlignment.Center, StringAlignment.Center, false); return 250; }
        string[] c; double vol, peak; bool mute; Color col;
        if (name == "Master") { string[] mp = G(au, "master", "1|0").Split('|'); vol = D(mp[0]); mute = mp.Length > 1 && mp[1] == "1"; peak = 0; foreach (string[] x in auCh) if (x.Length > 4) peak = Math.Max(peak, D(x[4])); col = Color.FromArgb(147, 75, 255); }
        else { c = Chan(name); if (c == null) { Glass(g, live, acc, false); Text(g, name + "\n(no channel)", 10, muted, new RectangleF(4, 4, 88, 88), StringAlignment.Center, StringAlignment.Center, true); return 1000; }
            vol = D(c[2]); mute = c[3] == "1"; peak = D(c[4]); col = Hex(c[1], acc); }
        if (op == "up" || op == "down") {
            Glass(g, live, col, false);
            using (Pen pen = new Pen(white, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) { float cx = 48, cy = 30;
                if (op == "up") g.DrawLines(pen, new[] { new PointF(cx - 14, cy + 7), new PointF(cx, cy - 7), new PointF(cx + 14, cy + 7) }); else g.DrawLines(pen, new[] { new PointF(cx - 14, cy - 7), new PointF(cx, cy + 7), new PointF(cx + 14, cy - 7) }); }
            Text(g, name, 11, Color.FromArgb(255, col), new RectangleF(4, 46, 88, 18), StringAlignment.Center, StringAlignment.Center, true);
            Text(g, mute ? "muted" : (int)Math.Round(vol * 100) + "%", 12, white, new RectangleF(4, 64, 88, 20), StringAlignment.Center, StringAlignment.Center, true); return 250; }
        // channel tile: name, big level, live meter; tap = mute
        Glass(g, live, Color.FromArgb(255, 90, 106), mute);
        Bitmap ic = Icon("ch-" + name.ToLowerInvariant(), theme) ?? Load(Path.Combine(AudioDir, "art", "ch-" + name.ToLowerInvariant() + ".png"));
        if (ic != null) { using (GraphicsPath p = Round(new RectangleF(10, 10, 28, 28), 7)) using (SolidBrush b = new SolidBrush(Color.FromArgb(110, col))) g.FillPath(b, p); IconAt(g, ic, new RectangleF(12, 12, 24, 24), false); }
        Text(g, name, 11.5f, Color.FromArgb(255, col), new RectangleF(ic != null ? 40 : 8, 12, ic != null ? 50 : 80, 24), ic != null ? StringAlignment.Near : StringAlignment.Center, StringAlignment.Center, true);
        Text(g, mute ? "MUTED" : ((int)Math.Round(vol * 100)).ToString(), mute ? 15 : 24, mute ? Color.FromArgb(255, 90, 106) : white, new RectangleF(4, 38, 72, 34), StringAlignment.Center, StringAlignment.Center, true);
        Bar(g, new RectangleF(78, 14, 8, 68), mute ? 0 : MeterDb(peak), col, true);   // peak is already post-volume (Windows session meter); same -42..-6 dBFS scale as the mixer app
        Bar(g, new RectangleF(12, 76, 60, 5), vol, Color.FromArgb(200, col), false);
        return 80;
    }

    static int PaintStatus(Graphics g, DAction a, bool live, string theme, Color acc) {
        string f = Set(a, "field", "water"); Color white = Color.FromArgb(245, 243, 255), muted = Color.FromArgb(190, 186, 210);
        string big = "–", label = f, icon = "sys"; bool on = false; double meter = -1; Color mc = acc;
        switch (f) {
            case "water": { double w = D(G(status, "water_est_c", "0")); big = w.ToString("0.0", IC) + "°"; label = "water"; icon = "water"; meter = (w - 25) / 20; mc = w > 40 ? Color.FromArgb(255, 90, 106) : w > 36 ? Color.FromArgb(246, 199, 95) : acc; break; }
            case "cpu": { double v = D(G(status, "cpu_c", "0")); big = v.ToString("0", IC) + "°"; label = "CPU " + G(status, "cpu_w", "?") + " W"; icon = "sys"; meter = v / 95; break; }
            case "gpu": { double v = D(G(status, "gpu_c", "0")); big = v.ToString("0", IC) + "°"; label = "GPU " + G(status, "gpu_w", "?") + " W"; icon = "rgb"; meter = v / 90; break; }
            case "load": { double v = D(G(status, "load_w", "0")); big = v.ToString("0", IC); label = "watts"; icon = "power"; meter = v / 700; break; }
            case "tdarr": { on = G(tray, "tdarr", "0") == "1"; big = on ? "On" : "Off"; label = "Tdarr"; icon = "tdarr"; break; }
            case "build": { on = G(tray, "builder", "0") == "1"; big = on ? "On" : "Off"; label = "Builder"; icon = "build"; break; }
            case "state": { big = Presence("label"); if (big.Length > 14) big = Presence("state"); label = "node"; icon = "dashboard"; on = Presence("accepts_work") == "true"; break; }
            case "battery": { double b = D(G(au, "battery", "-1")); big = b < 0 ? "–" : b.ToString("0", IC) + "%"; label = "headset"; icon = "media"; meter = b < 0 ? -1 : b / 100; mc = b >= 0 && b < 25 ? Color.FromArgb(255, 90, 106) : acc; break; }
            case "clock": { big = DateTime.Now.ToString("h:mm", IC); label = DateTime.Now.ToString("ddd d MMM", IC); icon = ""; break; }
            case "scene": { string n = CurScene; foreach (string[] s in Scenes) if (s[0] == n) n = s[1]; big = ""; label = n; icon = "palette"; break; }
        }
        Glass(g, live, acc, on);
        Bitmap ic = Icon(icon, theme); if (ic != null) IconAt(g, ic, new RectangleF(10, 10, 22, 22), false);
        Text(g, label, 10.5f, muted, new RectangleF(ic != null ? 34 : 6, 10, ic != null ? 56 : 84, 22), ic != null ? StringAlignment.Near : StringAlignment.Center, StringAlignment.Center, false);
        Text(g, big, big.Length > 6 ? 13 : 24, white, new RectangleF(4, 34, 88, 36), StringAlignment.Center, StringAlignment.Center, true);
        if (meter >= 0) Bar(g, new RectangleF(12, 76, 72, 6), meter, mc, false);
        return f == "clock" ? 5000 : 1000;
    }
}

// ---------------- Tartarus pad keys (net.moosenet.pad) ----------------
// Talks to MooseNetInput (PadEngine.cs) only through files: reads state\pad-status.txt + config\pad\*.txt,
// writes state\pad-profile.txt (a profile name pins it; "auto" follows the foreground game).
//   {op: status}            active profile, AUTO/PINNED, foreground exe; tap = back to auto
//   {op: auto}              tap = follow the game; lit when nothing is pinned
//   {op: pick, index: n}    n-th profile (default first, then A-Z); tap = pin, tap again = auto
//   {op: key, k: 01..20|thumb|wheel_up|wheel_click|wheel_down}   live key map of the active profile
//   {op: layer}             key map shows base or Hypershift layer
static class PadDeck {
    class Prof { public string Name, Games = ""; public Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); public bool IsDefault; }
    static List<Prof> profs = new List<Prof>(); static DateTime cfgStamp = DateTime.MinValue, readAt = DateTime.MinValue;
    static Dictionary<string, string> status = new Dictionary<string, string>(); static string pin = "";
    public static bool ShowHyper;
    static string Root { get { return DeckNative.FanRoot; } }
    static string St(string f) { return Path.Combine(Root, "state", f); }
    static void Load() {
        if ((DateTime.Now - readAt).TotalMilliseconds < 700) return; readAt = DateTime.Now;
        try { status = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (string l in File.ReadAllLines(St("pad-status.txt"))) { int i = l.IndexOf('='); if (i > 0) status[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        try { pin = File.Exists(St("pad-profile.txt")) ? File.ReadAllText(St("pad-profile.txt")).Trim() : ""; if (pin.Equals("auto", StringComparison.OrdinalIgnoreCase)) pin = ""; } catch (Exception) { }
        try {
            string dir = Path.Combine(Root, "config", "pad"); DateTime st = Directory.GetLastWriteTimeUtc(dir);
            foreach (string f in Directory.GetFiles(dir, "*.txt")) { DateTime t = File.GetLastWriteTimeUtc(f); if (t > st) st = t; }
            if (st == cfgStamp) return; cfgStamp = st;
            List<Prof> l2 = new List<Prof>();
            foreach (string f in Directory.GetFiles(dir, "*.txt")) {
                Prof p = new Prof { Name = Path.GetFileNameWithoutExtension(f) };
                foreach (string raw in File.ReadAllLines(f)) {
                    string line = raw; int h = line.IndexOf('#'); if (h >= 0) line = line.Substring(0, h); int e = line.IndexOf('='); if (e <= 0) continue;
                    string k = line.Substring(0, e).Trim(), v = line.Substring(e + 1).Trim();
                    if (k == "name") p.Name = v; else if (k == "games") p.Games = v; else p.Map[k] = v;
                }
                p.IsDefault = p.Games.Trim() == ""; l2.Add(p);
            }
            profs = l2.OrderBy(x => x.IsDefault ? 0 : 1).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        } catch (Exception) { }
    }
    static string G(string k, string d) { string v; return status.TryGetValue(k, out v) ? v : d; }
    static Prof Active() { string n = G("profile", ""); return profs.FirstOrDefault(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? profs.FirstOrDefault(); }
    static Prof Default() { return profs.FirstOrDefault(p => p.IsDefault); }
    static void Pin(string name) { try { File.WriteAllText(St("pad-profile.txt"), string.IsNullOrEmpty(name) ? "auto" : name); readAt = DateTime.MinValue; } catch (Exception) { } }
    static string S(DAction a, string k, string d) { object v; return a.Settings != null && a.Settings.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : d; }
    public static void Run(DAction a) {
        Load(); string op = S(a, "op", "status");
        if (op == "status" || op == "auto") Pin("");
        else if (op == "layer") ShowHyper = !ShowHyper;
        else if (op == "pick") { int i; int.TryParse(S(a, "index", "0"), out i); if (i < profs.Count) { string n = profs[i].Name; Pin(pin.Equals(n, StringComparison.OrdinalIgnoreCase) ? "" : n); } }
    }
    // ---- paint ----
    static GraphicsPath Round(RectangleF r, float rad) { GraphicsPath p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
    static void Text(Graphics g, string s, float size, Color c, RectangleF r, bool bold) {
        if (string.IsNullOrEmpty(s)) return;
        using (GraphicsPath gp = new GraphicsPath()) using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter }) {
            gp.AddString(s, new FontFamily("Segoe UI"), (int)(bold ? FontStyle.Bold : FontStyle.Regular), size, r, sf);
            using (Pen o = new Pen(Color.FromArgb(200, 0, 0, 0), 3.2f) { LineJoin = LineJoin.Round }) g.DrawPath(o, gp);
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, gp);
        }
    }
    static void Tile(Graphics g, bool live, Color edge, bool on) {
        using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) {
            using (SolidBrush b = new SolidBrush(live ? Color.FromArgb(on ? 120 : 150, 8, 6, 20) : Color.FromArgb(255, 22, 19, 44))) g.FillPath(b, p);
            if (on) { using (Pen glow = new Pen(Color.FromArgb(90, edge), 7f)) g.DrawPath(glow, p); using (Pen pen = new Pen(edge, 2.2f)) g.DrawPath(pen, p); }
            else using (Pen pen = new Pen(Color.FromArgb(live ? 90 : 120, 255, 255, 255), 1f)) g.DrawPath(pen, p);
        }
    }
    static string Nice(string v) {
        if (string.IsNullOrEmpty(v) || v == "none") return "—";
        switch (v.ToUpperInvariant()) { case "WHEELUP": return "Scroll ▲"; case "WHEELDOWN": return "Scroll ▼"; case "MMB": return "Mid click"; case "LMB": return "Left click"; case "RMB": return "Right click"; case "SPACE": return "Space"; case "SHIFT": return "Shift"; case "CTRL": return "Ctrl"; case "ALT": return "Alt"; case "TAB": return "Tab"; case "CAPS": return "Caps"; case "ESC": return "Esc"; case "ENTER": return "Enter"; }
        return v.Length > 10 ? v.Substring(0, 10) : v;
    }
    static string KeyField(string k, bool hyper) {
        if (k == "thumb") return hyper ? "hthumb" : "thumb";
        if (k.StartsWith("wheel")) return hyper ? "h" + k : k;
        return (hyper ? "h" : "k") + k;
    }
    static string KeyLabel(string k) { return k == "thumb" ? "Thumb" : k == "wheel_up" ? "Wheel ▲" : k == "wheel_down" ? "Wheel ▼" : k == "wheel_click" ? "Wheel" : "Key " + k; }
    public static int Paint(Graphics g, DAction a, bool live, Color acc) {
        Load(); Color white = Color.FromArgb(245, 243, 255), muted = Color.FromArgb(190, 186, 210), pinC = Color.FromArgb(255, 196, 64);
        string op = S(a, "op", "status"); bool engine = G("mode", "") == "active";
        switch (op) {
            case "status": {
                Prof cur = Active(); bool pinned = pin != "";
                int xp; int.TryParse(G("xpad", "0"), out xp);
                if (xp > 0) { Color red = Color.FromArgb(255, 70, 90); Tile(g, live, red, true);
                    Text(g, "CONTROLLER ON", 9.5f, red, new RectangleF(4, 8, 88, 16), true); Text(g, "game may ignore", 10f, white, new RectangleF(4, 30, 88, 18), false);
                    Text(g, "mouse aim", 10f, white, new RectangleF(4, 48, 88, 18), false); Text(g, "from the Tartarus", 9f, muted, new RectangleF(4, 68, 88, 16), false); return 700; }
                Tile(g, live, pinned ? pinC : acc, engine);
                Text(g, engine ? (pinned ? "PINNED" : "AUTO") : G("mode", "off").ToUpperInvariant(), 9.5f, pinned ? pinC : acc, new RectangleF(4, 8, 88, 16), true);
                Text(g, cur != null ? cur.Name.Replace("DORK-SLAYER-", "") : "—", 12.5f, white, new RectangleF(6, 26, 84, 40), true);
                string fg = G("foreground", ""); if (fg.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) fg = fg.Substring(0, fg.Length - 4);
                Text(g, G("hypershift", "0") == "1" ? "HYPERSHIFT" : fg, 9f, muted, new RectangleF(4, 68, 88, 16), false);
                return 700; }
            case "auto": {
                bool on = pin == ""; Tile(g, live, acc, on);
                Text(g, "Auto", 16, on ? white : muted, new RectangleF(4, 18, 88, 30), true);
                Text(g, "follow the game", 9.5f, muted, new RectangleF(4, 52, 88, 18), false);
                return 1000; }
            case "layer": {
                Tile(g, live, pinC, ShowHyper);
                Text(g, ShowHyper ? "Hypershift" : "Base", 13, white, new RectangleF(4, 20, 88, 30), true);
                Text(g, "layer shown", 9.5f, muted, new RectangleF(4, 54, 88, 18), false);
                return 0; }
            case "pick": {
                int i; int.TryParse(S(a, "index", "0"), out i); if (i >= profs.Count) return 2000;
                Prof p = profs[i]; Prof cur = Active(); bool act = cur != null && cur.Name == p.Name; bool pinned = pin.Equals(p.Name, StringComparison.OrdinalIgnoreCase);
                Tile(g, live, pinned ? pinC : acc, act);
                Text(g, p.Name.Replace("DORK-SLAYER-", ""), 12f, act ? white : muted, new RectangleF(6, 14, 84, 46), true);
                string sub = p.IsDefault ? (p == Default() ? "default" : "manual") : (p.Games.Split(',')[0].Trim().Replace(".exe", "").Replace(".EXE", ""));
                Text(g, pinned ? "PINNED" : sub, 9f, pinned ? pinC : muted, new RectangleF(4, 64, 88, 18), pinned);
                return 1000; }
            case "key": {
                string k = S(a, "k", "01"); Prof cur = Active(), def = Default();
                string v = cur == null ? "" : (cur.Map.ContainsKey(KeyField(k, ShowHyper)) ? cur.Map[KeyField(k, ShowHyper)] : "");
                string other = cur == null ? "" : (cur.Map.ContainsKey(KeyField(k, !ShowHyper)) ? cur.Map[KeyField(k, !ShowHyper)] : "");
                string dv = def == null ? v : (def.Map.ContainsKey(KeyField(k, ShowHyper)) ? def.Map[KeyField(k, ShowHyper)] : "");
                bool changed = cur != null && def != null && cur != def && !string.Equals(v, dv, StringComparison.OrdinalIgnoreCase);
                Tile(g, live, changed ? pinC : acc, changed);
                Text(g, KeyLabel(k), 9f, muted, new RectangleF(4, 8, 88, 14), false);
                string n = Nice(v); Text(g, n, n.Length > 6 ? 13 : 20, white, new RectangleF(4, 24, 88, 38), true);
                Text(g, (ShowHyper ? "base " : "hyper ") + Nice(other), 8.5f, muted, new RectangleF(4, 66, 88, 16), false);
                return 700; }
        }
        return 0;
    }
}
