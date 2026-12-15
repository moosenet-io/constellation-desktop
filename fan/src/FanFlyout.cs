// MooseNet tray flyout (FanApp.exe --flyout left|right): the rich panel the tray icon opens instead of a Windows menu.
// Constellation design system (design-system.md): canvas #0D0B1A, panel #15132A, border #432566, violet #934BFF,
// aqua #2BE7DF, pink #F06ACF, amber #F6C75F. Art-lane assets in assets\flyout\ override the procedural drawing
// (header.png, glow.png, icons\<name>-48.png, scenes\<id>.png) when they exist.
// Everything is drawn into one premultiplied bitmap and shown with UpdateLayeredWindow (soft corners + shadow).
// Talks to: node\ops\control\TRAY_CMD + tray-state.ini (tray), fan\state\light.txt (lighting), fan\state\pad-*.txt
// (Tartarus engine), fan\state\status.txt (fans), node\ops\control\.presence.json + queue.json (work).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

class Flyout : Form {
    // ---- design tokens ----
    static readonly Color Canvas = C(0x0D0B1A), Panel = C(0x15132A), Panel2 = C(0x1C1838), Border = C(0x432566), Violet = C(0x934BFF),
        Aqua = C(0x2BE7DF), Pink = C(0xF06ACF), Amber = C(0xF6C75F), Head = C(0xF3F0FF), Body = C(0xB9B4D0), Muted = C(0x77718F),
        Live = C(0x35E6C7), Coral = C(0xFF6B7B);
    static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
    static Color A(Color c, int a) { return Color.FromArgb(a, c); }

    const int W = 420, Pad = 14, Shadow = 18;
    float S = 1f;   // DPI scale
    int H = 720;
    string side; DateTime opened = DateTime.Now; double fade = 0;
    string view = "system";   // system (left click) | devices (right click) | browse (scene library)
    float browseScroll = 0; string browseCat = "All"; int selKey = -1; string editProfile = null; string capture = "";
    Point mouse = new Point(-1, -1); bool down;
    class Hit { public RectangleF R; public Action Click; public Action<float> Drag; public string Tip; }
    List<Hit> hits = new List<Hit>(); Hit dragging; Hit hot;
    Timer tick = new Timer(); int sceneOffset = 0; string menuOpen = "";
    Font fTitle, fSub, fLabel, fBody, fBig, fSmall, fCaps;

    public Flyout(string side) {
        this.side = side; if (side == "right") view = "devices";
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true;
        using (Graphics g = CreateGraphics()) S = g.DpiX / 96f;
        fTitle = new Font("Segoe UI Semibold", 15f * S, FontStyle.Bold, GraphicsUnit.Pixel); fSub = new Font("Segoe UI", 11.5f * S, GraphicsUnit.Pixel);
        fLabel = new Font("Segoe UI Semibold", 11f * S, FontStyle.Bold, GraphicsUnit.Pixel); fBody = new Font("Segoe UI", 12.5f * S, GraphicsUnit.Pixel);
        fBig = new Font("Segoe UI Light", 26f * S, GraphicsUnit.Pixel); fSmall = new Font("Segoe UI", 10.5f * S, GraphicsUnit.Pixel);
        fCaps = new Font("Segoe UI Semibold", 10f * S, FontStyle.Bold, GraphicsUnit.Pixel);
        tick.Interval = 33; tick.Tick += delegate { Frame(); }; tick.Start();
        Deactivate += delegate { if ((DateTime.Now - opened).TotalMilliseconds > 300) Close(); };
        KeyPreview = true; KeyDown += delegate (object s, KeyEventArgs e) {
            if (capture != "") { CaptureKey(e); e.Handled = true; e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Escape) { if (view == "browse") view = "system"; else Close(); } };
        MouseWheel += delegate (object s, MouseEventArgs e) { if (view == "browse") browseScroll = Math.Max(0, browseScroll - e.Delta / 3f); };
    }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x8; return cp; } }   // layered, toolwindow, topmost
    protected override void OnShown(EventArgs e) { base.OnShown(e); Place(); Activate(); Frame(); }
    void Place() {
        Point cur = Cursor.Position; Rectangle wa = Screen.FromPoint(cur).WorkingArea;
        int w = (int)((W + Shadow * 2) * S), h = (int)((H + Shadow * 2) * S);
        int x = Math.Min(wa.Right - w + (int)(Shadow * S * 0.5f), Math.Max(wa.Left, cur.X - w / 2));
        int y = wa.Bottom - h + (int)(Shadow * S * 0.5f); if (cur.Y < wa.Top + wa.Height / 2) y = wa.Top - (int)(Shadow * S * 0.5f);
        Location = new Point(x, Math.Max(wa.Top - (int)(Shadow * S), y)); Size = new Size(w, h);
    }

    // ================= data =================
    static string FanRoot { get { return Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')); } }
    static string NodeRoot { get { return Path.Combine(Path.GetDirectoryName(FanRoot), "node"); } }
    static string Ctl(string f) { return Path.Combine(NodeRoot, "ops", "control", f); }
    static string St(string f) { return Path.Combine(FanRoot, "state", f); }
    static Dictionary<string, string> Kv(string path) {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try { foreach (string l in File.ReadAllLines(path)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
        return d;
    }
    static string G(Dictionary<string, string> d, string k, string def) { string v; return d.TryGetValue(k, out v) ? v : def; }
    static void SetKv(string path, string k, string v) {
        try { List<string> o = new List<string>(); bool done = false; if (File.Exists(path)) foreach (string l in File.ReadAllLines(path)) { if (l.StartsWith(k + "=")) { o.Add(k + "=" + v); done = true; } else o.Add(l); }
              if (!done) o.Add(k + "=" + v); File.WriteAllLines(path, o.ToArray()); } catch (Exception) { }
    }
    static string Cap1(string c) { c = (c ?? "").Trim(); return c.Length == 0 ? "Other" : char.ToUpperInvariant(c[0]) + c.Substring(1).Replace('-', ' '); }
    static List<string> ReadList(string f) { List<string> l = new List<string>(); try { foreach (string x in File.ReadAllLines(St(f))) if (x.Trim() != "") l.Add(x.Trim()); } catch (Exception) { } return l; }
    static void WriteList(string f, List<string> l) { try { File.WriteAllLines(St(f), l.ToArray()); } catch (Exception) { } }
    void PickScene(string id) {
        SetKv(St("light.txt"), "scene", id); light["scene"] = id;
        List<string> r = ReadList("scene-recent.txt"); r.Remove(id); r.Insert(0, id); if (r.Count > 12) r.RemoveRange(12, r.Count - 12); WriteList("scene-recent.txt", r);
    }
    void ToggleFav(string id) { List<string> f = ReadList("scene-favs.txt"); if (f.Contains(id)) f.Remove(id); else f.Add(id); WriteList("scene-favs.txt", f); }
    string[] SceneById(string id) { foreach (string[] s in scenes) if (s[0] == id) return s; return null; }
    static void TrayCmd(string c) { try { File.AppendAllText(Ctl("TRAY_CMD"), c + "\r\n"); } catch (Exception) { } }
    static string Presence(string k) {
        try { string j = File.ReadAllText(Ctl(".presence.json")); Match m = Regex.Match(j, "\"" + k + "\"\\s*:\\s*\"?([^\",}]*)"); return m.Success ? m.Groups[1].Value : ""; } catch (Exception) { return ""; }
    }
    Dictionary<string, string> light, tray, fan, pad; DateTime lastData = DateTime.MinValue;
    List<string[]> scenes = new List<string[]>();   // id, name, palette hexes, category
    List<string> padProfiles = new List<string>();
    void LoadData() {
        if ((DateTime.Now - lastData).TotalMilliseconds < 800) return; lastData = DateTime.Now;
        light = Kv(St("light.txt")); tray = Kv(Ctl("tray-state.ini")); fan = Kv(St("status.txt")); pad = Kv(St("pad-status.txt"));
        if (scenes.Count == 0) {
            string[][] builtin = {
                new[] { "aquarium", "Aquarium", "000A1F,00E5FF,B300FF", "Moving" }, new[] { "hyperspace", "Hyperspace", "000000,6A00FF,00E5FF", "Moving" },
                new[] { "fireworks", "Fireworks", "02000A,00FF80,B300FF", "Moving" }, new[] { "neural", "Neural", "000F15,6A00FF,00FFDA", "Moving" },
                new[] { "aurora", "Aurora", "000A10,00FF80,9000EA", "Moving" }, new[] { "bubbles", "Bubbles", "001428,00BFFF,00FFD0", "Moving" },
                new[] { "lava", "Lava lamp", "0B0312,6A00FF,00E5FF", "Moving" }, new[] { "radar", "Radar", "001704,00FF80,00FF2A", "Moving" },
                new[] { "rain", "Rain", "00140A,00FF7A,B8FFE0", "Moving" }, new[] { "plasma", "Plasma", "6A00FF,00E5FF,00FF80", "Moving" },
                new[] { "scanner", "Scanner", "0A0030,7A00FF,00E5FF", "Moving" }, new[] { "stars", "Stars", "04001A,B300FF,00E5FF", "Moving" },
                new[] { "fire-violet", "Violet fire", "12002A,6A00FF,FF40FF", "Moving" },
                new[] { "neon", "Neon", "00FF80,9000EA,00E5FF", "Ambient" }, new[] { "deep", "Deep", "0A4D3C,3A0CA3,0B3D91", "Ambient" },
                new[] { "emerald", "Emerald", "00FF80,00B060,00BFFF", "Ambient" }, new[] { "ocean", "Ocean", "0050FF,00BFFF,00FFD0", "Ambient" },
                new[] { "violet", "Violet", "9000EA,6A00FF,B300FF", "Ambient" } };
            scenes.AddRange(builtin);
            try { foreach (string l in File.ReadAllLines(Path.Combine(FanRoot, "config", "scenes.txt"))) { string[] f = l.Split('|'); if (f.Length > 4 && !l.StartsWith("#")) scenes.Add(new[] { f[0], f[1], f[3].Replace("#", ""), Cap1(f[2]) }); } } catch (Exception) { }
            scenes.Add(new[] { "off", "Off", "000000,111111,000000", "Ambient" });
            try { foreach (string f in Directory.GetFiles(Path.Combine(FanRoot, "config", "pad"), "*.txt")) { string n = Path.GetFileNameWithoutExtension(f); foreach (string l in File.ReadAllLines(f)) if (l.StartsWith("name =") || l.StartsWith("name=")) { n = l.Substring(l.IndexOf('=') + 1).Trim(); break; } padProfiles.Add(n); } } catch (Exception) { }
            padProfiles.Sort(StringComparer.OrdinalIgnoreCase);
        }
    }

    // ================= drawing helpers =================
    static GraphicsPath Round(RectangleF r, float rad) {
        GraphicsPath p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height)); if (d < 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    RectangleF R(float x, float y, float w, float h) { return new RectangleF((x + Shadow) * S, (y + Shadow) * S, w * S, h * S); }
    bool Hover(RectangleF r) { return r.Contains(mouse); }
    void Txt(Graphics g, string s, Font f, Color c, float x, float y) { using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, (x + Shadow) * S, (y + Shadow) * S); }
    void TextR(Graphics g, string s, Font f, Color c, float right, float y) { SizeF z = g.MeasureString(s, f); using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, (right + Shadow) * S - z.Width, (y + Shadow) * S); }
    void Caps(Graphics g, string s, Color c, float x, float y) {   // tracked all-caps label (0.1em)
        float cx = (x + Shadow) * S; using (SolidBrush b = new SolidBrush(c)) foreach (char ch in s.ToUpperInvariant()) { if (ch == ' ') { cx += 5f * S; continue; } string t = ch.ToString(); g.DrawString(t, fCaps, b, cx, (y + Shadow) * S); cx += g.MeasureString(t, fCaps, PointF.Empty, StringFormat.GenericTypographic).Width + 1.3f * S; }
    }
    static Dictionary<string, Bitmap> art = new Dictionary<string, Bitmap>();
    static Bitmap Art(string rel) {
        Bitmap b; if (art.TryGetValue(rel, out b)) return b;
        string f = Path.Combine(FanRoot, "assets", "flyout", rel); b = null;
        try { if (File.Exists(f)) using (Bitmap t = new Bitmap(f)) b = new Bitmap(t); } catch (Exception) { }
        art[rel] = b; return b;
    }
    void Ico(Graphics g, string name, RectangleF r, Color c) {
        Bitmap b = Art(Path.Combine("icons", name + "-48.png")); if (b != null) { g.DrawImage(b, r); return; }
        Glyph.Draw(g, name, r, c);
    }
    void Card(Graphics g, RectangleF r, bool hot) {
        using (GraphicsPath p = Round(r, 12 * S)) {
            using (LinearGradientBrush b = new LinearGradientBrush(r, A(Panel2, 245), A(Panel, 245), 90f)) g.FillPath(b, p);
            using (Pen pen = new Pen(hot ? A(Violet, 180) : Border, 1f * S)) g.DrawPath(pen, p);
        }
    }
    void Toggle(Graphics g, RectangleF r, bool on) {
        using (GraphicsPath p = Round(r, r.Height / 2)) {
            using (LinearGradientBrush b = new LinearGradientBrush(r, on ? Violet : C(0x2A2546), on ? Aqua : C(0x2A2546), 0f)) g.FillPath(b, p);
            using (Pen pen = new Pen(on ? A(Aqua, 160) : Border, 1f * S)) g.DrawPath(pen, p);
        }
        float d = r.Height - 6 * S, x = on ? r.Right - d - 3 * S : r.X + 3 * S;
        using (SolidBrush k = new SolidBrush(on ? Color.White : Muted)) g.FillEllipse(k, x, r.Y + 3 * S, d, d);
    }
    void Slider(Graphics g, RectangleF r, double v, Color a, Color b) {
        RectangleF tr = new RectangleF(r.X, r.Y + r.Height / 2 - 2.5f * S, r.Width, 5 * S);
        using (GraphicsPath p = Round(tr, 2.5f * S)) using (SolidBrush bb = new SolidBrush(C(0x2A2546))) g.FillPath(bb, p);
        RectangleF fill = new RectangleF(tr.X, tr.Y, (float)(tr.Width * Math.Max(0.02, v)), tr.Height);
        using (GraphicsPath p = Round(fill, 2.5f * S)) using (LinearGradientBrush lb = new LinearGradientBrush(tr, a, b, 0f)) g.FillPath(lb, p);
        float kx = tr.X + (float)(tr.Width * v); float kd = 14 * S;
        using (SolidBrush glow = new SolidBrush(A(b, 60))) g.FillEllipse(glow, kx - kd, r.Y + r.Height / 2 - kd, kd * 2, kd * 2);
        using (SolidBrush k = new SolidBrush(Color.White)) g.FillEllipse(k, kx - kd / 2, r.Y + r.Height / 2 - kd / 2, kd, kd);
    }
    void Chip(Graphics g, RectangleF r, string s, bool sel, bool hot) {
        using (GraphicsPath p = Round(r, 8 * S)) {
            using (SolidBrush b = new SolidBrush(sel ? A(Violet, 200) : hot ? C(0x2A2546) : C(0x1F1B3A))) g.FillPath(b, p);
            using (Pen pen = new Pen(sel ? Aqua : hot ? A(Violet, 160) : Border, 1f * S)) g.DrawPath(pen, p);
        }
        SizeF z = g.MeasureString(s, fSmall); using (SolidBrush t = new SolidBrush(sel ? Color.White : Body)) g.DrawString(s, fSmall, t, r.X + (r.Width - z.Width) / 2, r.Y + (r.Height - z.Height) / 2);
    }
    static Color Hex(string h) { try { int v = int.Parse(h.Trim().TrimStart('#'), NumberStyles.HexNumber); return C(v); } catch (Exception) { return Color.Black; } }

    // ================= frame =================
    void Frame() {
        LoadData();
        fade = Math.Min(1, (DateTime.Now - opened).TotalMilliseconds / 140.0);
        int bw = Width, bh = Height; if (bw < 10) return;
        hits.Clear();
        using (Bitmap bmp = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb)) {
            using (Graphics g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);
                float slide = (float)((1 - fade) * 10);
                g.TranslateTransform(0, side == "top" ? -slide * S : slide * S);
                Draw(g);
            }
            Present(bmp, (byte)(255 * fade));
        }
    }
    void Draw(Graphics g) {
        RectangleF panel = R(0, 0, W, H);
        // soft drop shadow
        for (int i = 8; i >= 1; i--) using (GraphicsPath sp = Round(RectangleF.Inflate(panel, i * 2 * S, i * 2 * S), (16 + i * 2) * S)) using (SolidBrush b = new SolidBrush(Color.FromArgb(10, 0, 0, 0))) g.FillPath(b, sp);
        using (GraphicsPath p = Round(panel, 16 * S)) {
            using (SolidBrush b = new SolidBrush(A(Canvas, 250))) g.FillPath(b, p);
            Bitmap glow = Art("glow.png");
            g.SetClip(p);
            if (glow != null) g.DrawImage(glow, panel);
            else {
                using (GraphicsPath gp = new GraphicsPath()) { gp.AddEllipse(panel.X - 120 * S, panel.Y + 40 * S, 420 * S, 420 * S);
                    using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = A(Violet, 38); pb.SurroundColors = new[] { Color.Transparent }; g.FillPath(pb, gp); } }
                using (GraphicsPath gp = new GraphicsPath()) { gp.AddEllipse(panel.Right - 260 * S, panel.Bottom - 300 * S, 420 * S, 420 * S);
                    using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = A(Aqua, 22); pb.SurroundColors = new[] { Color.Transparent }; g.FillPath(pb, gp); } }
            }
            DrawHeader(g);
            g.ResetClip();
            using (Pen pen = new Pen(A(Violet, 140), 1f * S)) g.DrawPath(pen, p);
        }
        float y = 104;
        if (view == "browse") { y = DrawBrowse(g, y); y = DrawFooter(g, y + 12); }
        else if (view == "devices") { y = DrawKeymap(g, y); y = DrawDeviceControls(g, y + 10); y = DrawFooter(g, y + 12); }
        else {
            y = DrawModes(g, y);
            y = DrawLighting(g, y + 10);
            y = DrawAudio(g, y + 10);
            y = DrawDevices(g, y + 10);
            y = DrawCooling(g, y + 10);
            y = DrawFooter(g, y + 12);
        }
        int want = (int)Math.Ceiling(y + 12);
        if (Math.Abs(want - H) > 2) { H = want; if (!shot) BeginInvoke((Action)Place); }
        if (menuOpen != "") DrawMenu(g);
    }

    void DrawHeader(Graphics g) {
        RectangleF hr = R(0, 0, W, 92);
        Bitmap hb = Art("header.png");
        if (hb != null) g.DrawImage(hb, hr);
        else {
            using (LinearGradientBrush b = new LinearGradientBrush(hr, C(0x241451), A(Canvas, 0), 90f)) g.FillRectangle(b, hr);
            // quiet star field + constellation on the right third (procedural, seeded so it doesn't jump)
            Random rnd = new Random(1206);
            for (int i = 0; i < 46; i++) { float sx = (float)(rnd.NextDouble() * W), sy = (float)(rnd.NextDouble() * 88); int a = 40 + rnd.Next(120);
                double tw = 0.6 + 0.4 * Math.Sin((DateTime.Now - opened).TotalSeconds * (0.8 + rnd.NextDouble()) + i);
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(a * tw), 230, 225, 255))) g.FillEllipse(b, (sx + Shadow) * S, (sy + Shadow) * S, 1.6f * S, 1.6f * S); }
            PointF[] stars = { new PointF(286, 62), new PointF(318, 40), new PointF(352, 50), new PointF(378, 24), new PointF(398, 44) };
            using (Pen pen = new Pen(A(Violet, 150), 1f * S)) for (int i = 0; i + 1 < stars.Length; i++) g.DrawLine(pen, (stars[i].X + Shadow) * S, (stars[i].Y + Shadow) * S, (stars[i + 1].X + Shadow) * S, (stars[i + 1].Y + Shadow) * S);
            foreach (PointF s in stars) { using (SolidBrush b = new SolidBrush(A(Aqua, 70))) g.FillEllipse(b, (s.X - 4 + Shadow) * S, (s.Y - 4 + Shadow) * S, 8 * S, 8 * S); using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, (s.X - 1.6f + Shadow) * S, (s.Y - 1.6f + Shadow) * S, 3.2f * S, 3.2f * S); }
        }
        Ico(g, "fan", R(Pad + 2, 22, 30, 30), Aqua);
        using (Pen pen = new Pen(A(Border, 255), 1f * S)) g.DrawLine(pen, R(Pad + 42, 22, 0, 0).X, R(0, 22, 0, 0).Y, R(Pad + 42, 0, 0, 0).X, R(0, 52, 0, 0).Y);
        Txt(g, "MOOSENET", fTitle, Head, Pad + 52, 18);
        Txt(g, view == "devices" ? "Devices & key maps" : view == "browse" ? "Lighting library" : Environment.MachineName.ToLowerInvariant() + "  ·  Constellation", fSub, Body, Pad + 53, 42);
        // status pill
        string st = Presence("state"); bool game = Presence("game_mode") == "true"; bool night = G(tray, "overnight", "0") == "1";
        string label = night ? "OVERNIGHT" : game ? "GAME MODE" : st == "building" ? "BUILDING" : st == "transcoding" ? "TRANSCODING" : "NODE ONLINE";
        Color dot = night ? Violet : game ? Amber : st == "building" || st == "transcoding" ? Pink : Live;
        float pw = g.MeasureString(label, fCaps).Width / S + 34; RectangleF pr = R(W - Pad - pw, 64, pw, 22);
        using (GraphicsPath p = Round(pr, 11 * S)) { using (SolidBrush b = new SolidBrush(A(Canvas, 200))) g.FillPath(b, p); using (Pen pen = new Pen(A(dot, 150), 1f * S)) g.DrawPath(pen, p); }
        double pulse = 0.6 + 0.4 * Math.Sin((DateTime.Now - opened).TotalSeconds * 3);
        using (SolidBrush b = new SolidBrush(A(dot, (int)(90 * pulse)))) g.FillEllipse(b, pr.X + 7 * S, pr.Y + 5 * S, 12 * S, 12 * S);
        using (SolidBrush b = new SolidBrush(dot)) g.FillEllipse(b, pr.X + 10 * S, pr.Y + 8 * S, 6 * S, 6 * S);
        using (SolidBrush b = new SolidBrush(Head)) g.DrawString(label, fCaps, b, pr.X + 23 * S, pr.Y + 4 * S);
    }

    float DrawModes(Graphics g, float y) {
        Caps(g, "System mode", Muted, Pad + 2, y); y += 18;
        string[][] modes = { new[] { "normal", "Normal", "power" }, new[] { "game", "Game", "game" }, new[] { "full", "Full power", "power" }, new[] { "overnight", "Overnight", "moon" } };
        bool night = G(tray, "overnight", "0") == "1", game = G(tray, "game", "0") == "1", full = G(tray, "full_power", "0") == "1";
        float cw = (W - Pad * 2 - 3 * 8) / 4f;
        for (int i = 0; i < 4; i++) {
            RectangleF r = R(Pad + i * (cw + 8), y, cw, 64); string id = modes[i][0];
            bool sel = id == "overnight" ? night : id == "game" ? game && !night : id == "full" ? full && !night && !game : !night && !game && !full;
            bool hv = Hover(r);
            Bitmap tile = Art(Path.Combine("modes", id + (sel ? "-on" : "") + ".png"));
            if (tile != null) g.DrawImage(tile, r);
            else using (GraphicsPath p = Round(r, 10 * S)) {
                if (sel) { using (LinearGradientBrush b = new LinearGradientBrush(r, A(Violet, 230), C(0x5B2BB5), 90f)) g.FillPath(b, p); using (Pen glow = new Pen(A(Aqua, 70), 5f * S)) g.DrawPath(glow, p); }
                else using (SolidBrush b = new SolidBrush(hv ? C(0x231E42) : A(Panel, 240))) g.FillPath(b, p);
                using (Pen pen = new Pen(sel ? Aqua : hv ? A(Violet, 170) : Border, (sel ? 1.5f : 1f) * S)) g.DrawPath(pen, p);
            }
            Ico(g, modes[i][2], new RectangleF(r.X + 10 * S, r.Y + 10 * S, 20 * S, 20 * S), sel ? Color.White : Violet);
            using (SolidBrush b = new SolidBrush(sel ? Color.White : Head)) g.DrawString(modes[i][1], fLabel, b, r.X + 9 * S, r.Bottom - 24 * S);
            string target = id;
            hits.Add(new Hit { R = r, Click = delegate {
                // move to exactly one mode: undo the others first
                if (target != "overnight" && night) TrayCmd("normal");
                if (target != "game" && game) TrayCmd("game");
                if (target != "full" && full) TrayCmd("full");
                if (target == "overnight" && !night) TrayCmd("overnight");
                if (target == "game" && !game) TrayCmd("game");
                if (target == "full" && !full) TrayCmd("full");
                tray[target == "overnight" ? "overnight" : target == "game" ? "game" : target == "full" ? "full_power" : "x"] = "1";
                if (target == "normal") { tray["overnight"] = "0"; tray["game"] = "0"; tray["full_power"] = "0"; }
            } });
        }
        return y + 64;
    }

    // ================= audio quick controls (MooseNet Audio engine snapshot + command file) =================
    static string AudioDir { get { return Path.Combine(Path.GetDirectoryName(FanRoot), "audio"); } }
    List<string[]> auCh = new List<string[]>(); Dictionary<string, string> auKv = new Dictionary<string, string>();
    DateTime auLiveAt = DateTime.MinValue, auRead = DateTime.MinValue, auHold = DateTime.MinValue; Dictionary<string, double> auLocal = new Dictionary<string, double>(), auPk = new Dictionary<string, double>();
    void AudioLoad() {
        if ((DateTime.Now - auLiveAt).TotalMilliseconds > 400) { auLiveAt = DateTime.Now; try { File.WriteAllText(Path.Combine(AudioDir, "state", "audio-live"), "1"); } catch (Exception) { } }
        if ((DateTime.Now - auRead).TotalMilliseconds < 30) return; auRead = DateTime.Now;
        try {
            string[] ls = File.ReadAllLines(Path.Combine(AudioDir, "state", "audio-channels.txt"));
            List<string[]> ch = new List<string[]>(); Dictionary<string, string> kv = new Dictionary<string, string>();
            foreach (string l in ls) { if (l.StartsWith("ch=")) ch.Add(l.Substring(3).Split('|')); else { int i = l.IndexOf('='); if (i > 0) kv[l.Substring(0, i)] = l.Substring(i + 1); } }
            string ms; if (kv.TryGetValue("master", out ms)) { string[] mp = ms.Split('|'); double mx = 0; foreach (string[] c in ch) if (c.Length > 4) mx = Math.Max(mx, PD(c[4]));
                ch.Insert(0, new[] { "Master", "#934BFF", mp[0], mp.Length > 1 ? mp[1] : "0", FD(mx), "" }); }
            auCh = ch; auKv = kv;
        } catch (Exception) { }
        if (DateTime.Now > auHold) auLocal.Clear();
    }
    static void AudioCmd(string c) { try { File.AppendAllText(Path.Combine(AudioDir, "state", "audio-cmd"), c + "\r\n"); } catch (Exception) { } }
    static double PD(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }
    static string FD(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }
    float DrawAudio(Graphics g, float y) {
        AudioLoad();
        int n = Math.Min(11, auCh.Count); float rowH = 30, h = 58 + n * rowH + 44;
        RectangleF card = R(Pad, y, W - Pad * 2, h); Card(g, card, Hover(card));
        Ico(g, "media", R(Pad + 14, y + 14, 22, 22), Aqua);
        Txt(g, "Audio", fLabel, Head, Pad + 44, y + 12);
        bool live = G(auKv, "active", "0") == "1"; int bat = (int)PD(G(auKv, "battery", "-1"));
        Txt(g, (live ? "live" : "idle") + (bat >= 0 ? " · " + bat + "%" : ""), fSmall, Body, Pad + 44, y + 30);
        RectangleF mb = R(W - Pad - 14 - 64, y + 15, 64, 24); Chip(g, mb, "Mixer ›", false, Hover(mb));
        hits.Add(new Hit { R = mb, Tip = "Open the full mixer", Click = delegate { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AudioDir, "bin", "MooseNetAudio.exe"), "--show") { UseShellExecute = false }); } catch (Exception) { } } });
        string outm = G(auKv, "out", "headset").Split('|')[0]; RectangleF oc = R(W - Pad - 14 - 64 - 8 - 70 - 8 - 86, y + 15, 86, 24);
        Chip(g, oc, outm == "speakers" ? "Speakers" : outm == "split" ? "Split" : "Headset", outm != "headset", Hover(oc));
        hits.Add(new Hit { R = oc, Tip = "Desk output: headset > speakers > split", Click = delegate { string nx = outm == "headset" ? "speakers" : outm == "speakers" ? "split" : "headset"; AudioCmd("out " + nx); auKv["out"] = nx; } });
        bool mic = G(auKv, "micmute", "0") == "1"; RectangleF mc = R(W - Pad - 14 - 64 - 8 - 70, y + 15, 70, 24); Chip(g, mc, mic ? "Mic off" : "Mic on", !mic, Hover(mc));
        hits.Add(new Hit { R = mc, Tip = "Toggle microphone mute", Click = delegate { AudioCmd("micmute " + (mic ? "0" : "1")); auKv["micmute"] = mic ? "0" : "1"; } });
        float ry = y + 54;
        if (n == 0) { Txt(g, "Audio engine not running — open the mixer to start it.", fSmall, Muted, Pad + 14, ry + 6); }
        for (int i = 0; i < n; i++) {
            string[] c = auCh[i]; if (c.Length < 5) continue; string name = c[0]; Color col = Hex(c[1]);
            double vol = auLocal.ContainsKey(name) ? auLocal[name] : PD(c[2]); bool mute = c[3] == "1"; double raw = PD(c[4]), held;
            auPk.TryGetValue(name, out held); double peak = raw >= held ? raw : Math.Max(raw, held * 0.88); auPk[name] = peak;
            float cy = ry + i * rowH;
            using (SolidBrush b0 = new SolidBrush(mute ? A(col, 70) : col)) g.FillEllipse(b0, (Pad + 16) * S + Shadow * S, (cy + 10) * S + Shadow * S, 9 * S, 9 * S);
            Txt(g, name, fBody, mute ? Muted : Head, Pad + 32, cy + 5);
            RectangleF sl = R(Pad + 104, cy + 5, W - Pad * 2 - 104 - 108, 20);
            Slider(g, sl, mute ? 0 : vol, A(col, 200), col);
            // peak meter under the track
            RectangleF pm = R(Pad + 104, cy + 24, (float)((W - Pad * 2 - 104 - 108) * Math.Min(1, peak * (mute ? 0 : vol))), 3);
            using (SolidBrush pb = new SolidBrush(A(col, 170))) g.FillRectangle(pb, pm);
            TextR(g, mute ? "muted" : ((int)Math.Round(vol * 100)) + "%", fSmall, mute ? Muted : Body, W - Pad - 14 - 52, cy + 7);
            RectangleF mt = R(W - Pad - 14 - 44, cy + 4, 44, 22); Chip(g, mt, mute ? "Unmute" : "Mute", mute, Hover(mt));
            string nm = name; bool mu = mute;
            hits.Add(new Hit { R = mt, Click = delegate { AudioCmd("mute " + (nm == "Master" ? "master" : nm) + " " + (mu ? "0" : "1")); } });
            hits.Add(new Hit { R = RectangleF.Inflate(sl, 0, 4 * S), Drag = delegate (float f) { double v = Math.Round(Math.Max(0, Math.Min(1, f)) * 50) / 50; auLocal[nm] = v; auHold = DateTime.Now.AddSeconds(1.5); AudioCmd("vol " + (nm == "Master" ? "master" : nm) + " " + FD(v)); } });
        }
        // game <-> chat balance
        float by = ry + n * rowH + 10; double mix = auLocal.ContainsKey("#mix") ? auLocal["#mix"] : PD(G(auKv, "mix", "0"));
        Txt(g, "Game", fSmall, Body, Pad + 14, by + 2); TextR(g, "Chat", fSmall, Body, W - Pad - 14, by + 2);
        RectangleF bs = R(Pad + 60, by, W - Pad * 2 - 120, 20); Slider(g, bs, (mix + 1) / 2, Aqua, Pink);
        hits.Add(new Hit { R = RectangleF.Inflate(bs, 0, 6 * S), Tip = "Game / chat balance", Drag = delegate (float f) { double v = Math.Round((Math.Max(0, Math.Min(1, f)) * 2 - 1) * 20) / 20; if (Math.Abs(v) < 0.06) v = 0; auLocal["#mix"] = v; auHold = DateTime.Now.AddSeconds(1.5); AudioCmd("mix " + FD(v)); } });
        return y + h;
    }

    float DrawLighting(Graphics g, float y) {
        float h = 150; RectangleF card = R(Pad, y, W - Pad * 2, h); Card(g, card, Hover(card));
        Ico(g, "rgb", R(Pad + 14, y + 14, 22, 22), Pink);
        Txt(g, "Lighting", fLabel, Head, Pad + 44, y + 12);
        string cur = G(light, "scene", "neon"); string curName = cur; foreach (string[] s in scenes) if (s[0] == cur) curName = s[1];
        Txt(g, curName + (G(light, "anim", "1") == "1" ? "  ·  animated" : "  ·  still"), fSmall, Body, Pad + 44, y + 28);
        bool on = G(light, "enabled", "1") != "0"; RectangleF tg = R(W - Pad - 14 - 40, y + 16, 40, 22); Toggle(g, tg, on);
        hits.Add(new Hit { R = tg, Click = delegate { SetKv(St("light.txt"), "enabled", on ? "0" : "1"); light["enabled"] = on ? "0" : "1"; } });
        // favourites first, then recents (5 tiles) + Browse
        float ty = y + 60, tw = 58, th = 46;
        List<string> favs = ReadList("scene-favs.txt"), rec = ReadList("scene-recent.txt"); List<string> row = new List<string>();
        foreach (string f in favs) if (row.Count < 5 && SceneById(f) != null && !row.Contains(f)) row.Add(f);
        foreach (string f in rec) if (row.Count < 5 && SceneById(f) != null && !row.Contains(f)) row.Add(f);
        foreach (string[] sc0 in scenes) if (row.Count < 5 && !row.Contains(sc0[0])) row.Add(sc0[0]);
        Txt(g, favs.Count > 0 ? "Favourites & recent" : "Recent", fSmall, Muted, Pad + 14, y + 44);
        for (int i = 0; i < row.Count; i++) { RectangleF r = R(Pad + 14 + i * (tw + 4), ty, tw, th); DrawSceneTile(g, r, SceneById(row[i]), cur, i, favs.Contains(row[i]), false); }
        RectangleF br = R(W - Pad - 14 - 54, ty, 54, th); bool bh = Hover(br);
        using (GraphicsPath p = Round(br, 8 * S)) { using (SolidBrush b0 = new SolidBrush(bh ? C(0x2A2546) : C(0x1F1B3A))) g.FillPath(b0, p); using (Pen pen = new Pen(bh ? Aqua : Border, 1f * S)) g.DrawPath(pen, p); }
        using (SolidBrush b0 = new SolidBrush(bh ? Head : Body)) { g.DrawString("Browse", fSmall, b0, br.X + 7 * S, br.Y + 9 * S); g.DrawString(scenes.Count + " ›", fSmall, b0, br.X + 13 * S, br.Y + 26 * S); }
        hits.Add(new Hit { R = br, Click = delegate { view = "browse"; browseScroll = 0; } });
        // brightness + animate
        float sy = ty + th + 12; Ico(g, "power", R(Pad + 14, sy, 16, 16), Muted);
        int bri; int.TryParse(G(light, "brightness", "60"), out bri);
        RectangleF sl = R(Pad + 38, sy - 2, 230, 20); Slider(g, sl, bri / 100.0, Violet, Aqua);
        TextR(g, bri + "%", fSmall, Body, Pad + 300, sy);
        hits.Add(new Hit { R = RectangleF.Inflate(sl, 0, 6 * S), Drag = delegate (float f) { int v = (int)Math.Round(Math.Max(5, Math.Min(100, f * 100)) / 5) * 5; light["brightness"] = v.ToString(); SetKv(St("light.txt"), "brightness", v.ToString()); } });
        bool anim = G(light, "anim", "1") == "1"; RectangleF ab = R(W - Pad - 14 - 58, sy - 3, 58, 22); Chip(g, ab, anim ? "Animated" : "Still", anim, Hover(ab));
        hits.Add(new Hit { R = ab, Click = delegate { SetKv(St("light.txt"), "anim", anim ? "0" : "1"); light["anim"] = anim ? "0" : "1"; } });
        return y + h;
    }
    void DrawSceneTile(Graphics g, RectangleF r, string[] sc, string cur, int seed, bool fav, bool showStar) {
        if (sc == null) return; bool sel = sc[0] == cur, hv = Hover(r); double t = (DateTime.Now - opened).TotalSeconds;
        Bitmap thumb = Art(Path.Combine("scenes", sc[0] + ".png"));
        using (GraphicsPath p = Round(r, 8 * S)) {
            g.SetClip(p, CombineMode.Intersect);
            if (thumb != null) g.DrawImage(thumb, r);
            else {
                string[] hx = sc[2].Split(','); Color[] pc = new Color[hx.Length]; for (int k = 0; k < hx.Length; k++) pc[k] = Hex(hx[k]); if (pc.Length < 2) pc = new[] { pc[0], pc[0] };
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X - (float)((t * 8 + seed * 13) % r.Width), r.Y, r.Width * 2, r.Height), pc[0], pc[pc.Length - 1], 20f)) {
                    ColorBlend cb = new ColorBlend(pc.Length * 2); Color[] cc = new Color[pc.Length * 2]; float[] pos = new float[pc.Length * 2];
                    for (int k = 0; k < cc.Length; k++) { cc[k] = pc[k % pc.Length]; pos[k] = k / (float)(cc.Length - 1); } cb.Colors = cc; cb.Positions = pos; b.InterpolationColors = cb; g.FillRectangle(b, r); }
                using (LinearGradientBrush shade = new LinearGradientBrush(r, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(160, 8, 6, 20), 90f)) g.FillRectangle(shade, r);
            }
            g.ResetClip();
            using (Pen pen = new Pen(sel ? Aqua : hv ? A(Head, 160) : A(Border, 255), (sel ? 2f : 1f) * S)) g.DrawPath(pen, p);
        }
        string nm = sc[1]; while (nm.Length > 3 && g.MeasureString(nm, fSmall).Width > r.Width - 6 * S) nm = nm.Substring(0, nm.Length - 2) + "…";
        using (SolidBrush b = new SolidBrush(sel ? Color.White : Head)) g.DrawString(nm, fSmall, b, r.X + 3 * S, r.Bottom - 17 * S);
        string id = sc[0]; hits.Add(new Hit { R = r, Click = delegate { PickScene(id); } });
        if (showStar || fav) {
            RectangleF st = new RectangleF(r.Right - 18 * S, r.Y + 3 * S, 15 * S, 15 * S);
            using (SolidBrush b = new SolidBrush(fav ? Amber : A(Head, Hover(st) ? 230 : 120))) g.DrawString(fav ? "★" : "☆", fSmall, b, st.X, st.Y - 1 * S);
            if (showStar) hits.Add(new Hit { R = st, Click = delegate { ToggleFav(id); } });
        }
    }
    void DrawChevron(Graphics g, RectangleF r, bool left, bool hot) {
        using (Pen p = new Pen(hot ? Aqua : Muted, 2f * S)) { p.StartCap = p.EndCap = LineCap.Round; float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, d = 5 * S;
            if (left) { g.DrawLine(p, cx + d / 2, cy - d, cx - d / 2, cy); g.DrawLine(p, cx - d / 2, cy, cx + d / 2, cy + d); } else { g.DrawLine(p, cx - d / 2, cy - d, cx + d / 2, cy); g.DrawLine(p, cx + d / 2, cy, cx - d / 2, cy + d); } }
    }

    float DrawDevices(Graphics g, float y) {
        float h = 132; RectangleF card = R(Pad, y, W - Pad * 2, h); Card(g, card, Hover(card));
        Caps(g, "Devices", Muted, Pad + 14, y + 12);
        // Tartarus
        float ry = y + 34; Ico(g, "keypad", R(Pad + 14, ry, 20, 20), Aqua);
        Txt(g, "Tartarus Pro", fBody, Head, Pad + 42, ry - 1);
        string pm = G(pad, "mode", "stopped"); string prof = G(pad, "profile", "-");
        string over = ""; try { over = File.ReadAllText(St("pad-profile.txt")).Trim(); } catch (Exception) { }
        Txt(g, G(pad, "xpad", "0") != "0" && G(pad, "xpad", "0") != "-1" ? "Tartarus is acting as an Xbox pad - games may ignore mouse aim" : pm == "active" ? (G(pad, "anticheat", "0") == "1" ? "Hardware keys (anti-cheat)" : "MooseNet Input") : pm == "standby" ? "Synapse running" : "Engine stopped", fSmall, pm == "active" ? Live : Amber, Pad + 42, ry + 17);
        RectangleF dd = R(W - Pad - 14 - 150, ry, 150, 26);
        using (GraphicsPath p = Round(dd, 8 * S)) { using (SolidBrush b = new SolidBrush(Hover(dd) || menuOpen == "pad" ? C(0x2A2546) : C(0x1F1B3A))) g.FillPath(b, p); using (Pen pen = new Pen(menuOpen == "pad" ? Aqua : Border, 1f * S)) g.DrawPath(pen, p); }
        string shown = (over == "" || over == "auto" ? "Auto · " : "") + prof; if (shown.Length > 21) shown = shown.Substring(0, 20) + "…";
        using (SolidBrush b = new SolidBrush(Head)) g.DrawString(shown, fSmall, b, dd.X + 9 * S, dd.Y + 5 * S);
        DrawChevron(g, new RectangleF(dd.Right - 20 * S, dd.Y, 16 * S, dd.Height), false, false);
        hits.Add(new Hit { R = dd, Click = delegate { menuOpen = menuOpen == "pad" ? "" : "pad"; menuAnchor = dd; } });
        // Stream Deck
        ry += 44; Ico(g, "stream-deck", R(Pad + 14, ry, 20, 20), Violet);
        Txt(g, "Stream Deck", fBody, Head, Pad + 42, ry - 1);
        int db; int.TryParse(G(light, "deck_brightness", "80"), out db); if (db == 0) db = 80;
        RectangleF sl = R(Pad + 150, ry + 2, 150, 18); Slider(g, sl, db / 100.0, Violet, Pink); TextR(g, db + "%", fSmall, Body, W - Pad - 14, ry + 1);
        hits.Add(new Hit { R = RectangleF.Inflate(sl, 0, 6 * S), Drag = delegate (float f) { int v = (int)Math.Round(Math.Max(10, Math.Min(100, f * 100)) / 10) * 10; light["deck_brightness"] = v.ToString(); SetKv(St("light.txt"), "deck_brightness", v.ToString()); } });
        // Keyboard + mouse
        ry += 30; Ico(g, "keyboard", R(Pad + 14, ry, 20, 20), Pink);
        Txt(g, "Keyboard · mouse · pad", fBody, Head, Pad + 42, ry - 1);
        TextR(g, IsOn("enabled") ? "lit by MooseNet" : "vendor apps", fSmall, IsOn("enabled") ? Live : Muted, W - Pad - 14, ry + 1);
        return y + h;
    }
    bool IsOn(string k) { return G(light, k, "1") != "0"; }
    RectangleF menuAnchor;

    float DrawCooling(Graphics g, float y) {
        float h = 104; RectangleF card = R(Pad, y, W - Pad * 2, h); Card(g, card, Hover(card));
        Caps(g, "Cooling & work", Muted, Pad + 14, y + 12);
        string water = G(fan, "water_est_c", G(fan, "water_c", "-")); double wv; bool ok = double.TryParse(water, NumberStyles.Float, CultureInfo.InvariantCulture, out wv);
        Txt(g, ok ? wv.ToString("0.0", CultureInfo.InvariantCulture) + "°" : "--", fBig, ok && wv >= 40 ? Amber : Head, Pad + 12, y + 30);
        Txt(g, "water · " + G(fan, "load_w", "-") + " W", fSmall, Muted, Pad + 16, y + 70);
        bool max = G(tray, "fan_max", "0") == "1";
        RectangleF ca = R(Pad + 96, y + 36, 66, 24), cm = R(Pad + 166, y + 36, 78, 24);
        Chip(g, ca, "Auto", !max, Hover(ca)); Chip(g, cm, "Max 30 min", max, Hover(cm));
        hits.Add(new Hit { R = ca, Click = delegate { if (max) { TrayCmd("fanauto"); tray["fan_max"] = "0"; } } });
        hits.Add(new Hit { R = cm, Click = delegate { if (!max) { TrayCmd("fanmax"); tray["fan_max"] = "1"; } } });
        // work one-liners
        string st = Presence("state"); string job = Presence("job"); if (job == "") job = Presence("module");
        Ico(g, "build", R(Pad + 256, y + 32, 16, 16), Pink);
        Txt(g, st == "" ? "idle" : st, fSmall, Head, Pad + 276, y + 31);
        Ico(g, "tdarr", R(Pad + 256, y + 54, 16, 16), Aqua);
        bool td = G(tray, "tdarr", "0") == "1"; Txt(g, td ? "Tdarr on" : "Tdarr off", fSmall, td ? Live : Muted, Pad + 276, y + 53);
        RectangleF bt = R(Pad + 96, y + 68, 148, 22); bool bld = G(tray, "builder", "0") == "1"; Chip(g, bt, bld ? "Builder enabled" : "Builder paused", bld, Hover(bt));
        hits.Add(new Hit { R = bt, Click = delegate { TrayCmd("build"); tray["builder"] = bld ? "0" : "1"; } });
        RectangleF tb = R(Pad + 256, y + 76, 120, 20); hits.Add(new Hit { R = tb, Click = delegate { TrayCmd("tdarr"); tray["tdarr"] = td ? "0" : "1"; } });
        return y + h;
    }

    float DrawFooter(Graphics g, float y) {
        string[][] items = { new[] { "dash", "fan", "Dashboard" }, new[] { "widget", "sys", "Widget" }, new[] { "menu", "queue", "Classic menu" }, new[] { "folder", "disk", "Node folder" }, new[] { "admin", "power", "Admin (3h)" }, new[] { "close", "moon", "Close" } };
        float bw = (W - Pad * 2) / items.Length;
        using (Pen pen = new Pen(A(Border, 255), 1f * S)) g.DrawLine(pen, R(Pad, y, 0, 0).Location, R(W - Pad, y, 0, 0).Location);
        y += 8;
        for (int i = 0; i < items.Length; i++) {
            RectangleF r = R(Pad + i * bw, y, bw, 44); bool hv = Hover(r);
            if (hv) using (GraphicsPath p = Round(RectangleF.Inflate(r, -4 * S, 0), 10 * S)) using (SolidBrush b = new SolidBrush(C(0x231E42))) g.FillPath(b, p);
            Ico(g, items[i][1], new RectangleF(r.X + r.Width / 2 - 10 * S, r.Y + 4 * S, 20 * S, 20 * S), hv ? Aqua : Violet);
            SizeF z = g.MeasureString(items[i][2], fSmall); using (SolidBrush b = new SolidBrush(hv ? Head : Muted)) g.DrawString(items[i][2], fSmall, b, r.X + (r.Width - z.Width) / 2, r.Y + 26 * S);
            string id = items[i][0];
            hits.Add(new Hit { R = r, Click = delegate {
                string bin = Path.Combine(FanRoot, "bin", "FanApp.exe");
                if (id == "dash") Process.Start(bin); else if (id == "widget") Process.Start(bin, "--widget");
                else if (id == "menu") TrayCmd("classic-menu"); else if (id == "folder") Process.Start("explorer.exe", NodeRoot);
                else if (id == "admin") {   // temporary elevated runner for debugging: UAC prompt; runs node\ops\admin-inbox\*.ps1 for 3 h; close its window to stop
                    try { Process.Start(new ProcessStartInfo("powershell.exe", "-NoExit -NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(NodeRoot, "ops", "Admin-Runner.ps1") + "\"") { UseShellExecute = true, Verb = "runas" }); } catch (Exception) { } }
                Close();
            } });
        }
        return y + 44;
    }


    // ================= browse view: every scene, by category, favourites first =================
    float DrawBrowse(Graphics g, float y) {
        RectangleF back = R(Pad, y, 70, 24); Chip(g, back, "‹  Back", false, Hover(back)); hits.Add(new Hit { R = back, Click = delegate { view = "system"; } });
        Txt(g, "Lighting scenes", fLabel, Head, Pad + 82, y + 3);
        // categories
        List<string> cats = new List<string> { "All", "Favourites" }; foreach (string[] sc in scenes) if (!cats.Contains(sc[3])) cats.Add(sc[3]);
        float cx = Pad, cy = y + 32;
        foreach (string c in cats) {
            float cw = g.MeasureString(c, fSmall).Width / S + 18; if (cx + cw > W - Pad) { cx = Pad; cy += 28; }
            RectangleF r = R(cx, cy, cw, 22); string cc = c; Chip(g, r, c, browseCat == c, Hover(r)); hits.Add(new Hit { R = r, Click = delegate { browseCat = cc; browseScroll = 0; } });
            cx += cw + 6;
        }
        float gy = cy + 32, viewH = 430; string cur = G(light, "scene", "neon"); List<string> favs = ReadList("scene-favs.txt");
        List<string[]> list = new List<string[]>();
        foreach (string[] sc in scenes) if (browseCat == "All" || (browseCat == "Favourites" ? favs.Contains(sc[0]) : sc[3] == browseCat)) list.Add(sc);
        if (browseCat == "All") list.Sort((a, b) => (favs.Contains(b[0]) ? 1 : 0).CompareTo(favs.Contains(a[0]) ? 1 : 0));
        int cols = 3; float tw = (W - Pad * 2 - (cols - 1) * 8) / cols, th = 58; int rows = (list.Count + cols - 1) / cols;
        float maxScroll = Math.Max(0, rows * (th + 8) - viewH); browseScroll = Math.Min(browseScroll, maxScroll);
        RectangleF clip = R(Pad - 2, gy - 2, W - Pad * 2 + 4, viewH + 4); g.SetClip(clip);
        for (int i = 0; i < list.Count; i++) {
            float ry = gy + (i / cols) * (th + 8) - browseScroll; if (ry + th < gy - 4 || ry > gy + viewH + 4) continue;
            RectangleF r = R(Pad + (i % cols) * (tw + 8), ry, tw, th); DrawSceneTile(g, r, list[i], cur, i, favs.Contains(list[i][0]), true);
            using (SolidBrush b = new SolidBrush(Muted)) g.DrawString(list[i][3], fSmall, b, r.X + 4 * S, r.Y + 3 * S);
        }
        g.ResetClip();
        hits.RemoveAll(h => h.R.Y > clip.Bottom || h.R.Bottom < clip.Y);
        if (maxScroll > 0) { float bar = viewH * viewH / (viewH + maxScroll), by = gy + (viewH - bar) * (browseScroll / maxScroll);
            using (GraphicsPath p = Round(R(W - Pad + 4, by, 4, bar), 2 * S)) using (SolidBrush b = new SolidBrush(A(Violet, 160))) g.FillPath(b, p); }
        Txt(g, list.Count + " scenes  ·  ☆ to favourite  ·  wheel to scroll", fSmall, Muted, Pad, gy + viewH + 6);
        return gy + viewH + 22;
    }

    // ================= devices view (right click): Tartarus key map editor + device controls =================
    static readonly string[] PadDefault = { "", "1", "2", "3", "4", "5", "TAB", "Q", "W", "E", "R", "CAPS", "A", "S", "D", "F", "SHIFT", "Z", "X", "C", "SPACE" };
    string ProfilePath(string name) {
        try { foreach (string f in Directory.GetFiles(Path.Combine(FanRoot, "config", "pad"), "*.txt")) { foreach (string l in File.ReadAllLines(f)) { string t = l.Trim(); if (t.StartsWith("name")) { int e = t.IndexOf('='); if (e > 0 && string.Equals(t.Substring(e + 1).Trim(), name, StringComparison.OrdinalIgnoreCase)) return f; break; } } } } catch (Exception) { }
        return null;
    }
    Dictionary<string, string> ProfileMap(string path) {
        Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try { foreach (string raw in File.ReadAllLines(path)) { string l = raw; int c = l.IndexOf('#'); if (c >= 0) l = l.Substring(0, c); int e = l.IndexOf('='); if (e > 0) d[l.Substring(0, e).Trim()] = l.Substring(e + 1).Trim(); } } catch (Exception) { }
        return d;
    }
    void SetMapping(string path, string key, string value) {
        try {
            List<string> o = new List<string>(); bool done = false;
            foreach (string l in File.ReadAllLines(path)) { string t = l.TrimStart(); int e = t.IndexOf('='); if (e > 0 && string.Equals(t.Substring(0, e).Trim(), key, StringComparison.OrdinalIgnoreCase)) { if (!done && value != null) o.Add(key + " = " + value); done = true; } else o.Add(l); }
            if (!done && value != null) o.Add(key + " = " + value);
            File.WriteAllLines(path, o.ToArray());
        } catch (Exception) { }
    }
    string SlotKey(int i) { return i <= 20 ? "k" + i.ToString("00") : new[] { "thumb", "wheel_up", "wheel_down", "wheel_click", "stick_up", "stick_down", "stick_left", "stick_right" }[i - 21]; }
    string CapLabel(int i) { return i <= 20 ? i.ToString("00") : new[] { "Thumb", "Whl ↑", "Whl ↓", "Whl ●", "Stk ↑", "Stk ↓", "Stk ←", "Stk →" }[i - 21]; }
    string SlotLabel(int i) { return i <= 20 ? i.ToString("00") : new[] { "Thumb", "Wheel ↑", "Wheel ↓", "Wheel ●", "Stick ↑", "Stick ↓", "Stick ←", "Stick →" }[i - 21]; }
    float DrawKeymap(Graphics g, float y) {
        if (editProfile == null) editProfile = G(pad, "profile", "DORK-SLAYER-Default");
        string path = ProfilePath(editProfile); Dictionary<string, string> map = path != null ? ProfileMap(path) : new Dictionary<string, string>();
        // card height follows content: 4 key rows + help line, or + the editor (title + chips, may wrap)
        float h = selKey < 0 ? 252 : 312; RectangleF card = R(Pad, y, W - Pad * 2, h); Card(g, card, false);
        float inL = Pad + 14, inR = W - Pad - 14;   // inner edges of the card
        Ico(g, "keypad", R(inL, y + 14, 20, 20), Aqua); Txt(g, "Key map", fLabel, Head, inL + 28, y + 14);
        RectangleF dd = R(inR - 140, y + 10, 140, 26);
        using (GraphicsPath p = Round(dd, 8 * S)) { using (SolidBrush b = new SolidBrush(Hover(dd) || menuOpen == "edit" ? C(0x2A2546) : C(0x1F1B3A))) g.FillPath(b, p); using (Pen pen = new Pen(menuOpen == "edit" ? Aqua : Border, 1f * S)) g.DrawPath(pen, p); }
        string shown = "Edit: " + editProfile.Replace("DORK-SLAYER-", ""); if (shown.Length > 19) shown = shown.Substring(0, 18) + "…"; using (SolidBrush b = new SolidBrush(Head)) g.DrawString(shown, fSmall, b, dd.X + 9 * S, dd.Y + 5 * S);
        {   // the picker above only chooses what to EDIT; this button makes the edited profile the active one (pins it, like the Deck)
            string pinNow = ""; try { pinNow = File.ReadAllText(St("pad-profile.txt")).Trim(); } catch (Exception) { }
            bool inUse = string.Equals(pinNow, editProfile, StringComparison.OrdinalIgnoreCase) || ((pinNow == "" || pinNow == "auto") && G(pad, "profile", "") == editProfile);
            RectangleF ub = R(inR - 140 - 8 - 64, y + 10, 64, 26); string ep = editProfile;
            using (GraphicsPath p = Round(ub, 8 * S)) { using (SolidBrush b = new SolidBrush(inUse ? A(Aqua, 60) : (Hover(ub) ? C(0x2A2546) : C(0x1F1B3A)))) g.FillPath(b, p); using (Pen pen = new Pen(inUse ? Aqua : Border, 1f * S)) g.DrawPath(pen, p); }
            using (SolidBrush b = new SolidBrush(inUse ? Color.White : Head)) g.DrawString(inUse ? "In use" : "Use now", fSmall, b, ub.X + 9 * S, ub.Y + 5 * S);
            if (!inUse) hits.Add(new Hit { R = ub, Click = delegate { try { File.WriteAllText(St("pad-profile.txt"), ep); } catch (Exception) { } } });
        }
        DrawChevron(g, new RectangleF(dd.Right - 20 * S, dd.Y, 16 * S, dd.Height), false, false);
        hits.Add(new Hit { R = dd, Click = delegate { menuOpen = menuOpen == "edit" ? "" : "edit"; menuAnchor = dd; } });
        // keys: 4 rows of 5 (the pad's 01-20 layout); the bottom row sits slightly right like the real pad
        float kx0 = inL, ky0 = y + 46, kw = 50, kh = 38, gap = 4;
        for (int i = 1; i <= 20; i++) {
            int rI = (i - 1) / 5, cI = (i - 1) % 5; RectangleF r = R(kx0 + cI * (kw + gap) + (rI == 3 ? 8 : 0), ky0 + rI * (kh + 5), kw, kh);
            DrawKeycap(g, r, i, map.ContainsKey(SlotKey(i)) ? map[SlotKey(i)] : PadDefault[i]);
        }
        // thumb, wheel and stick: two columns right-aligned to the card's inner edge
        float xw = 38, ex = inR - (xw * 2 + gap);
        using (Pen sep = new Pen(A(Border, 160), 1f * S)) g.DrawLine(sep, (ex - 7 + Shadow) * S, (ky0 + Shadow) * S, (ex - 7 + Shadow) * S, (ky0 + 4 * (kh + 5) - 5 + Shadow) * S);
        for (int i = 21; i <= 28; i++) { int j = i - 21; RectangleF r = R(ex + (j % 2) * (xw + gap), ky0 + (j / 2) * (kh + 5), xw, kh); DrawKeycap(g, r, i, map.ContainsKey(SlotKey(i)) ? map[SlotKey(i)] : "pass"); }
        // editor strip
        float ey = ky0 + 4 * (kh + 5) + 4;
        if (selKey < 0) Txt(g, "Click a key to change what it does. Changes apply instantly.", fSmall, Muted, inL, ey + 4);
        else {
            string cur = map.ContainsKey(SlotKey(selKey)) ? map[SlotKey(selKey)] : (selKey <= 20 ? PadDefault[selKey] : "pass");
            if (cur.Length > 34) cur = cur.Substring(0, 33) + "…";
            Txt(g, "Key " + SlotLabel(selKey) + ":  " + cur, fBody, Head, inL, ey);
            RectangleF cap = R(inL, ey + 24, 112, 24); Chip(g, cap, capture != "" ? "Press a key…" : "Record a key", capture != "", Hover(cap));
            hits.Add(new Hit { R = cap, Click = delegate { capture = capture == "" ? "on" : ""; Activate(); Focus(); } });
            string[][] quick = { new[] { "None", "none" }, new[] { "Hypershift", "hypershift" }, new[] { "L click", "LMB" }, new[] { "R click", "RMB" }, new[] { "Default", null } };
            float qx = inL + 118, qy = ey + 24;
            foreach (string[] q in quick) { float qw = g.MeasureString(q[0], fSmall).Width / S + 14;
                if (qx + qw > inR) { qx = inL; qy += 28; }   // wrap instead of running off the card
                RectangleF r = R(qx, qy, qw, 24); string val = q[1]; Chip(g, r, q[0], false, Hover(r));
                hits.Add(new Hit { R = r, Click = delegate { if (path != null) SetMapping(path, SlotKey(selKey), val); capture = ""; } }); qx += qw + 4; }
        }
        return y + h;
    }
    void DrawKeycap(Graphics g, RectangleF r, int slot, string action) {
        bool sel = selKey == slot, hv = Hover(r);
        using (GraphicsPath p = Round(r, 7 * S)) {
            using (LinearGradientBrush b = new LinearGradientBrush(r, sel ? A(Violet, 230) : hv ? C(0x2A2546) : C(0x221D40), sel ? C(0x5B2BB5) : C(0x17142C), 90f)) g.FillPath(b, p);
            using (Pen pen = new Pen(sel ? Aqua : hv ? A(Violet, 170) : Border, (sel ? 1.6f : 1f) * S)) g.DrawPath(pen, p);
        }
        using (SolidBrush b = new SolidBrush(sel ? Color.White : Muted)) g.DrawString(CapLabel(slot), fCaps, b, r.X + 4 * S, r.Y + 2 * S);
        string a = action; SizeF z = g.MeasureString(a, fSmall);
        while (a.Length > 2 && z.Width > r.Width - 4 * S) { a = a.Substring(0, a.Length - 2) + "…"; z = g.MeasureString(a, fSmall); } using (SolidBrush b = new SolidBrush(action == "none" ? Muted : Head)) g.DrawString(a, fSmall, b, r.X + (r.Width - z.Width) / 2, r.Bottom - z.Height - 3 * S);
        int s0 = slot; hits.Add(new Hit { R = r, Click = delegate { selKey = s0; capture = ""; } });
    }
    void CaptureKey(KeyEventArgs e) {
        Keys k = e.KeyCode; if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LControlKey || k == Keys.RControlKey || k == Keys.LShiftKey || k == Keys.RShiftKey) { if (e.Modifiers == Keys.Shift && k == Keys.ShiftKey) { } else return; }
        string name = KeyName(k); if (name == null) return;
        List<string> parts = new List<string>(); if (e.Control && name != "CTRL") parts.Add("CTRL"); if (e.Alt && name != "ALT") parts.Add("ALT"); if (e.Shift && name != "SHIFT") parts.Add("SHIFT"); parts.Add(name);
        string path = ProfilePath(editProfile); if (path != null && selKey > 0) SetMapping(path, SlotKey(selKey), string.Join("+", parts.ToArray()));
        capture = "";
    }
    static string KeyName(Keys k) {
        if (k >= Keys.A && k <= Keys.Z) return k.ToString(); if (k >= Keys.D0 && k <= Keys.D9) return ((int)(k - Keys.D0)).ToString();
        if (k >= Keys.F1 && k <= Keys.F24) return k.ToString(); if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "NUM" + (int)(k - Keys.NumPad0);
        switch (k) {
            case Keys.Space: return "SPACE"; case Keys.Tab: return "TAB"; case Keys.Enter: return "ENTER"; case Keys.Escape: return "ESC"; case Keys.Back: return "BACKSPACE";
            case Keys.ShiftKey: return "SHIFT"; case Keys.ControlKey: return "CTRL"; case Keys.Menu: return "ALT"; case Keys.CapsLock: return "CAPS";
            case Keys.Up: return "UP"; case Keys.Down: return "DOWN"; case Keys.Left: return "LEFT"; case Keys.Right: return "RIGHT";
            case Keys.Insert: return "INSERT"; case Keys.Delete: return "DELETE"; case Keys.Home: return "HOME"; case Keys.End: return "END"; case Keys.PageUp: return "PGUP"; case Keys.PageDown: return "PGDN";
            case Keys.OemMinus: return "MINUS"; case Keys.Oemplus: return "EQUALS"; case Keys.OemOpenBrackets: return "LBRACKET"; case Keys.OemCloseBrackets: return "RBRACKET";
            case Keys.OemSemicolon: return "SEMICOLON"; case Keys.OemQuotes: return "QUOTE"; case Keys.Oemcomma: return "COMMA"; case Keys.OemPeriod: return "PERIOD";
            case Keys.OemQuestion: return "SLASH"; case Keys.OemPipe: return "BACKSLASH"; case Keys.Oemtilde: return "GRAVE";
        }
        return null;
    }
    float DrawDeviceControls(Graphics g, float y) {
        float h = 182; RectangleF card = R(Pad, y, W - Pad * 2, h); Card(g, card, false);
        Caps(g, "Device control", Muted, Pad + 14, y + 12);
        // GPU style
        float ry = y + 32; Ico(g, "lighting", R(Pad + 14, ry, 18, 18), Pink); Txt(g, "GPU light", fBody, Head, Pad + 40, ry);
        string gs = G(light, "gpu_style", "auto"); float cx = Pad + 130;
        foreach (string[] o in new[] { new[] { "auto", "Auto" }, new[] { "canvas", "Canvas" }, new[] { "breathe", "Breathe" }, new[] { "accent", "Accent" }, new[] { "pulse", "Pulse" } }) {
            float cw = g.MeasureString(o[1], fSmall).Width / S + 14; RectangleF r = R(cx, ry - 2, cw, 22); string v = o[0]; Chip(g, r, o[1], gs == v, Hover(r));
            hits.Add(new Hit { R = r, Click = delegate { SetKv(St("light.txt"), "gpu_style", v); light["gpu_style"] = v; } }); cx += cw + 4; }
        // RAM while gaming
        ry += 32; Ico(g, "sys", R(Pad + 14, ry, 18, 18), Violet); Txt(g, "RAM in games", fBody, Head, Pad + 40, ry);
        string rb = G(light, "ram_busy", "static"); cx = Pad + 130;
        foreach (string[] o in new[] { new[] { "static", "Steady colour" }, new[] { "off", "Off" } }) {
            float cw = g.MeasureString(o[1], fSmall).Width / S + 14; RectangleF r = R(cx, ry - 2, cw, 22); string v = o[0]; Chip(g, r, o[1], rb == v, Hover(r));
            hits.Add(new Hit { R = r, Click = delegate { SetKv(St("light.txt"), "ram_busy", v); light["ram_busy"] = v; } }); cx += cw + 4; }
        // Stream Deck profile
        ry += 32; Ico(g, "stream-deck", R(Pad + 14, ry, 18, 18), Aqua); Txt(g, "Stream Deck", fBody, Head, Pad + 40, ry);
        Dictionary<string, string> ds = Kv(St("deck-status.txt")); string dp = G(ds, "profile", "-");
        RectangleF dd = R(Pad + 130, ry - 3, 170, 24);
        RectangleF pis = R(Pad + 306, ry - 3, W - Pad * 2 - 306 + Pad - 14, 24); Chip(g, pis, "Plugins", false, Hover(pis));
        hits.Add(new Hit { R = pis, Click = delegate { try { string u = File.ReadAllText(St("deck-pi-url.txt")).Trim(); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u) { UseShellExecute = true }); } catch (Exception) { } } });
        using (GraphicsPath p = Round(dd, 8 * S)) { using (SolidBrush b = new SolidBrush(Hover(dd) || menuOpen == "deck" ? C(0x2A2546) : C(0x1F1B3A))) g.FillPath(b, p); using (Pen pen = new Pen(menuOpen == "deck" ? Aqua : Border, 1f * S)) g.DrawPath(pen, p); }
        using (SolidBrush b = new SolidBrush(Head)) g.DrawString(dp.Length > 22 ? dp.Substring(0, 21) + "…" : dp, fSmall, b, dd.X + 8 * S, dd.Y + 4 * S);
        hits.Add(new Hit { R = dd, Click = delegate { menuOpen = menuOpen == "deck" ? "" : "deck"; menuAnchor = dd; } });
        // SteelSeries
        ry += 32; Ico(g, "keyboard", R(Pad + 14, ry, 18, 18), Pink); Txt(g, "Keyboard · mouse · audio", fBody, Head, Pad + 40, ry);
        RectangleF amx = R(Pad + 210, ry - 3, W - Pad * 2 - 210 - 14 + Pad, 24); Chip(g, amx, "Audio mixer", false, Hover(amx));
        hits.Add(new Hit { R = amx, Click = delegate { try { string au = Path.Combine(Path.GetDirectoryName(FanRoot), "audio", "bin", "MooseNetAudio.exe"); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(au, "--show") { UseShellExecute = false }); } catch (Exception) { } } });
        // Remote play host (on demand, not at boot): flag file read by the lighting engine's app sets
        ry += 32; Ico(g, "gamepad", R(Pad + 14, ry, 18, 18), Amber); Txt(g, "Remote play", fBody, Head, Pad + 40, ry);
        bool rp = File.Exists(St("remote-play-on")); string rps = G(Kv(St("appsets-status.txt")), "remote-play", "off"); cx = Pad + 130;
        foreach (string[] o in new[] { new[] { "on", "On" }, new[] { "off", "Off" } }) {
            float cw = g.MeasureString(o[1], fSmall).Width / S + 14; RectangleF r = R(cx, ry - 2, cw, 22); bool want = o[0] == "on"; Chip(g, r, o[1], rp == want, Hover(r));
            hits.Add(new Hit { R = r, Click = delegate { try { if (want) File.WriteAllText(St("remote-play-on"), DateTime.Now.ToString("s")); else File.Delete(St("remote-play-on")); } catch (Exception) { } } }); cx += cw + 4; }
        TextR(g, rps == "on" ? "Parsec hosting" : rp ? "starting…" : "starts only when on", fSmall, Muted, W - Pad - 14, ry + 2);
        return y + h;
    }

    void DrawMenu(Graphics g) {
        if (menuOpen == "") return;
        List<string> items = new List<string>();
        if (menuOpen == "pad") { items.Add("Auto (follow the game)"); items.AddRange(padProfiles); }
        else if (menuOpen == "edit") items.AddRange(padProfiles);
        else if (menuOpen == "deck") items.AddRange(ReadList("deck-profiles.txt"));
        float ih = 24 * S, mw = menuAnchor.Width + 40 * S; RectangleF m = new RectangleF(menuAnchor.Right - mw, menuAnchor.Bottom + 4 * S, mw, ih * items.Count + 8 * S);
        if (m.Bottom > (H + Shadow) * S) m.Y = menuAnchor.Y - m.Height - 4 * S;
        using (GraphicsPath p = Round(m, 10 * S)) { using (SolidBrush b = new SolidBrush(C(0x1A1633))) g.FillPath(b, p); using (Pen pen = new Pen(Violet, 1f * S)) g.DrawPath(pen, p); }
        string over = ""; try { over = File.ReadAllText(St("pad-profile.txt")).Trim(); } catch (Exception) { }
        hits.Clear();   // the menu is modal
        for (int i = 0; i < items.Count; i++) {
            RectangleF r = new RectangleF(m.X + 4 * S, m.Y + 4 * S + i * ih, m.Width - 8 * S, ih); bool hv = Hover(r);
            string val = menuOpen == "pad" ? (i == 0 ? "auto" : items[i]) : items[i];
            bool sel = menuOpen == "pad" ? (over == "" ? "auto" : over) == val : menuOpen == "edit" ? val == editProfile : val == G(Kv(St("deck-status.txt")), "profile", "");
            if (hv || sel) using (GraphicsPath p = Round(r, 6 * S)) using (SolidBrush b = new SolidBrush(sel ? A(Violet, 150) : C(0x2A2546))) g.FillPath(b, p);
            using (SolidBrush b = new SolidBrush(sel ? Color.White : Head)) g.DrawString(items[i], fSmall, b, r.X + 8 * S, r.Y + 4 * S);
            string mo = menuOpen;
            hits.Add(new Hit { R = r, Click = delegate {
                if (mo == "pad") { try { File.WriteAllText(St("pad-profile.txt"), val); } catch (Exception) { } }
                else if (mo == "edit") { editProfile = val; selKey = -1; }
                else if (mo == "deck") { try { File.WriteAllText(St("deck-profile.txt"), val); } catch (Exception) { } }
                menuOpen = ""; } });
        }
        hits.Add(new Hit { R = new RectangleF(0, 0, Width, Height), Click = delegate { menuOpen = ""; } });
    }

    // ================= input =================
    protected override void OnMouseMove(MouseEventArgs e) {
        mouse = e.Location;
        if (dragging != null && dragging.Drag != null) dragging.Drag((e.X - dragging.R.X) / dragging.R.Width);
        Hit h = Find(e.Location); Cursor = h != null ? Cursors.Hand : Cursors.Default;
    }
    protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); }
    protected override void OnMouseDown(MouseEventArgs e) { Hit h = Find(e.Location); if (h != null && h.Drag != null) { dragging = h; h.Drag((e.X - h.R.X) / h.R.Width); } }
    protected override void OnMouseUp(MouseEventArgs e) {
        if (dragging != null) { dragging = null; return; }
        Hit h = Find(e.Location); if (h != null && h.Click != null) { h.Click(); lastData = DateTime.Now; }
        else if (!new RectangleF(Shadow * S, Shadow * S, W * S, H * S).Contains(e.Location)) Close();
    }
    Hit Find(Point p) { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i]; return null; }

    // ================= layered present =================
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    void Present(Bitmap bmp, byte alpha) {
        IntPtr screenDc = GetDC(IntPtr.Zero), memDc = CreateCompatibleDC(screenDc), hBmp = IntPtr.Zero, old = IntPtr.Zero;
        try {
            BITMAPINFOHEADER bi = new BITMAPINFOHEADER(); bi.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)); bi.biWidth = bmp.Width; bi.biHeight = -bmp.Height; bi.biPlanes = 1; bi.biBitCount = 32;
            IntPtr bits; hBmp = CreateDIBSection(screenDc, ref bi, 0, out bits, IntPtr.Zero, 0);
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { byte[] buf = new byte[bd.Stride * bmp.Height]; Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                  for (int i = 0; i < buf.Length; i += 4) { byte al = buf[i + 3]; if (buf[i] > al) buf[i] = al; if (buf[i + 1] > al) buf[i + 1] = al; if (buf[i + 2] > al) buf[i + 2] = al; }
                  Marshal.Copy(buf, 0, bits, buf.Length); } finally { bmp.UnlockBits(bd); }
            old = SelectObject(memDc, hBmp);
            SIZE sz = new SIZE { cx = bmp.Width, cy = bmp.Height }; POINT src = new POINT(), pos = new POINT { x = Left, y = Top };
            BLENDFUNCTION bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screenDc, ref pos, ref sz, memDc, ref src, 0, ref bf, 2);
        } finally { ReleaseDC(IntPtr.Zero, screenDc); if (hBmp != IntPtr.Zero) { SelectObject(memDc, old); DeleteObject(hBmp); } DeleteDC(memDc); }
    }

    public static void Shot(string path) { Shot(path, "left", -1); }
    public static void Shot(string path, string side, int sel) {   // debug/preview: render one frame to a PNG (no window)
        Flyout f = new Flyout(side); f.selKey = sel; f.opened = DateTime.Now.AddSeconds(-2); f.LoadData();
        for (int pass = 0; pass < 2; pass++) {
            int bw = (int)((W + Shadow * 2) * f.S), bh = (int)((f.H + Shadow * 2) * f.S);
            using (Bitmap bmp = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb)) {
                using (Graphics g = Graphics.FromImage(bmp)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.Clear(Color.FromArgb(255, 60, 90, 40)); f.shot = true; f.Draw(g); }
                if (pass == 1) bmp.Save(path, ImageFormat.Png);
            }
        }
    }
    bool shot;
    public static void Run(string side) {
        bool first; System.Threading.Mutex mx = new System.Threading.Mutex(true, "MooseNetFlyout", out first);
        if (!first) { return; }   // a click while open: the open panel closes itself on deactivate
        Application.Run(new Flyout(side)); GC.KeepAlive(mx);
    }
}
