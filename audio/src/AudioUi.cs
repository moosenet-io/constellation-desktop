// MooseNet Audio - mixer window (owner-drawn, MooseNet panel style) + take-over / hand-back of the Sonar path.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MooseNetAudio {
    static class Cutover {
        // Take over: default output/input -> the headset's own endpoints (the Sonar virtual devices drop out of the path),
        // then the engine routes each app to its channel's output and drives volumes; the base station dial becomes ChatMix.
        public static string TakeOver() {
            Engine.Tick(); if (Engine.HeadsetOut == null) return "Headset output not found - nothing changed.";
            Engine.Cfg.PrevOut = Core.DefaultId(EDataFlow.Render, ERole.Multimedia); Engine.Cfg.PrevMic = Core.DefaultId(EDataFlow.Capture, ERole.Communications);
            bool a = Core.SetDefault(Engine.HeadsetOut), b = Engine.HeadsetMic == null || Core.SetDefault(Engine.HeadsetMic);
            Engine.Cfg.Active = true; Engine.Save();
            if (Headset.Open()) { if (Engine.Cfg.UseDial) Headset.EnableChatMix(); Headset.PollBattery(); }
            Engine.Log("TAKE OVER: default out " + (a ? "ok" : "FAILED " + Core.LastError) + ", mic " + (b ? "ok" : "FAILED"));
            return a ? "Taken over: headphones are now the default device and channels are live." : "Default device change failed: " + Core.LastError;
        }
        public static string HandBack() {
            Engine.Cfg.Active = false; Engine.Save();
            foreach (Session s in Core.Sessions()) if (!s.System) Core.SetRoute(s.Pid, EDataFlow.Render, null);
            if (!string.IsNullOrEmpty(Engine.Cfg.PrevOut)) Core.SetDefault(Engine.Cfg.PrevOut); if (!string.IsNullOrEmpty(Engine.Cfg.PrevMic)) Core.SetDefault(Engine.Cfg.PrevMic);
            Headset.DisableChatMix(); Engine.Log("HAND BACK: routes cleared, previous defaults restored");
            return "Handed back: previous default devices restored, app routes cleared.";
        }
    }

    // Mixer window: Sonar-style columns (Master + up to 10 channels), each with icon, output, big fader + meter, mute, and an
    // Apps list with per-app trim (for MSFS and its add-ons). ChatMix bar and the headset card sit underneath.
    class MixerForm : Form {
        static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        static Color A(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B); }
        static Color Hex(string h) { try { return ColorTranslator.FromHtml(h); } catch (Exception) { return C(0x934BFF); } }
        static Color Mixc(Color a, Color b, float t) { return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        readonly Color Bg = C(0x0B0918), Bg2 = C(0x141029), Panel = C(0x17142E), Panel2 = C(0x201B3D), Track = C(0x2A2448), Border = C(0x31284E),
            Violet = C(0x934BFF), Aqua = C(0x2BE7DF), Pink = C(0xF06ACF), Head = C(0xF5F3FF), Body = C(0xC9C4E0), Muted = C(0x8A84A6), Red = C(0xFF5A6A);
        Font fTitle = new Font("Segoe UI Semibold", 18f), fName = new Font("Segoe UI Semibold", 13f), fLabel = new Font("Segoe UI Semibold", 10.5f),
            fBody = new Font("Segoe UI", 10.5f), fSmall = new Font("Segoe UI", 9.5f), fBig = new Font("Segoe UI Light", 24f), fCaps = new Font("Segoe UI Semibold", 8.5f);
        class Hit { public RectangleF R; public Action Click; public Action<Point> Drag; public string AppChip; public Channel DropOn; public Action Right; public Action<int> Wheel; public string Tip; }
        List<Hit> hits = new List<Hit>(); Point mouse; string dragApp; Point dragAt; Action<Point> dragFader; string msg = ""; DateTime msgAt; DateTime wheelAt = DateTime.MinValue;
        const int HeadsetH = 156, MixH = 70, MasterW = 176;
        static readonly string[] SimApps = { "FlightSimulator.exe", "FlightSimulator2024.exe", "vPilot.exe", "Couatl64_MSFS.exe", "Couatl64_MSFS2024.exe", "Volanta.exe", "FSRealistic.exe", "FSRealisticPro.exe",
            "BeyondATC.exe", "Pilot2ATC.exe", "SayIntentionsAI.exe", "LorbyAxisAndOhs.exe", "littlenavmap.exe", "GSX.exe", "FSUIPC7.exe", "SimConnect.exe", "Navigraph Simlink.exe", "simlink.exe" };

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            try { int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4); int cap = 0x0018090B; DwmSetWindowAttribute(Handle, 35, ref cap, 4); int txt = 0x00FFF3F5; DwmSetWindowAttribute(Handle, 36, ref txt, 4); } catch (Exception) { }
        }

        public MixerForm() {
            Text = "MooseNet Audio"; BackColor = Bg; StartPosition = FormStartPosition.CenterScreen;
            int n = Engine.Cfg.Channels.Count; int want = 24 + MasterW + 14 + n * 186 + 70 + 24;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(wa.Width - 40, Math.Max(1180, want)), Math.Min(wa.Height - 40, 960));
            DoubleBuffered = true; ResizeRedraw = true; FormBorderStyle = FormBorderStyle.Sizable; MinimumSize = new Size(980, 860);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            MouseMove += (s, e) => { mouse = e.Location; if (dragFader != null) dragFader(e.Location); if (dragApp != null) dragAt = e.Location; Invalidate(); };
            MouseDown += OnDown; MouseUp += OnUp;
            MouseWheel += (s, e) => { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Wheel != null && hits[i].R.Contains(e.Location)) { hits[i].Wheel(e.Delta > 0 ? 1 : -1); wheelAt = DateTime.Now; Invalidate(); return; } };
            MouseLeave += (s, e) => { mouse = new Point(-1, -1); Invalidate(); };
        }
        void Say(string s) { msg = s; msgAt = DateTime.Now; }
        void OnDown(object s, MouseEventArgs e) {
            for (int i = hits.Count - 1; i >= 0; i--) { Hit h = hits[i]; if (!h.R.Contains(e.Location)) continue;
                if (e.Button == MouseButtons.Right) { if (h.Right != null) { h.Right(); Invalidate(); return; } continue; }
                if (h.AppChip != null) { dragApp = h.AppChip; dragAt = e.Location; return; }
                if (h.Drag != null) { dragFader = h.Drag; h.Drag(e.Location); Invalidate(); return; }
                if (h.Click != null) { h.Click(); Invalidate(); return; } }
        }
        void OnUp(object s, MouseEventArgs e) {
            if (dragFader != null) { dragFader = null; Engine.Save(); }
            if (dragApp != null) {
                Hit t = hits.LastOrDefault(h => h.DropOn != null && h.R.Contains(e.Location));
                if (t != null) { Engine.Assign(dragApp, t.DropOn); Say(Pretty(dragApp) + "  →  " + t.DropOn.Name); }
                dragApp = null;
            }
            Invalidate();
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        // ---------- drawing helpers ----------
        static GraphicsPath Round(RectangleF r, float rad) { GraphicsPath p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height)); if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
        void Card(Graphics g, RectangleF r) { Card(g, r, Border); }
        void Card(Graphics g, RectangleF r, Color edge) {
            using (GraphicsPath p = Round(r, 14)) {
                using (LinearGradientBrush b = new LinearGradientBrush(r, Panel2, Panel, 90f)) g.FillPath(b, p);
                using (Pen pen = new Pen(edge, 1f)) g.DrawPath(pen, p);
            }
        }
        void Txt(Graphics g, string t, Font f, Color c, float x, float y) { using (SolidBrush b = new SolidBrush(c)) g.DrawString(t, f, b, x, y); }
        void TxtC(Graphics g, string t, Font f, Color c, RectangleF r) { using (SolidBrush b = new SolidBrush(c)) using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap }) g.DrawString(t, f, b, r, sf); }
        void TxtL(Graphics g, string t, Font f, Color c, RectangleF r) { using (SolidBrush b = new SolidBrush(c)) using (StringFormat sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap }) g.DrawString(t, f, b, r, sf); }
        void TxtR(Graphics g, string t, Font f, Color c, RectangleF r) { using (SolidBrush b = new SolidBrush(c)) using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap }) g.DrawString(t, f, b, r, sf); }
        RectangleF Chip(Graphics g, float x, float y, string t, bool on, Color accent) {
            SizeF z = g.MeasureString(t, fSmall); RectangleF r = new RectangleF(x, y, z.Width + 18, 26); Pill(g, r, t, on, accent, fSmall); return r;
        }
        void Pill(Graphics g, RectangleF r, string t, bool on, Color accent, Font f) {
            bool hv = r.Contains(mouse);
            using (GraphicsPath p = Round(r, r.Height / 2)) {
                using (SolidBrush b = new SolidBrush(on ? A(accent, 215) : hv ? C(0x2E2752) : C(0x221D40))) g.FillPath(b, p);
                using (Pen pen = new Pen(on ? Mixc(accent, Color.White, 0.3f) : hv ? A(accent, 170) : Border, 1f)) g.DrawPath(pen, p);
            }
            TxtC(g, t, f, on ? C(0x0B0918) : hv ? Head : Body, r);
        }
        void Glow(Graphics g, float cx, float cy, float rad, Color c, int alpha) {
            using (GraphicsPath gp = new GraphicsPath()) { gp.AddEllipse(cx - rad, cy - rad, rad * 2, rad * 2);
                using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = A(c, alpha); pb.SurroundColors = new[] { A(c, 0) }; g.FillPath(pb, gp); } }
        }
        static string Pretty(string exe) {
            string n = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe.Substring(0, exe.Length - 4) : exe;
            switch (n.ToLowerInvariant()) {
                case "flightsimulator": return "MSFS 2020"; case "flightsimulator2024": return "MSFS 2024"; case "couatl64_msfs": case "couatl64_msfs2024": return "GSX (Couatl)";
                case "msedge": return "Edge"; case "chrome": return "Chrome"; case "discord": return "Discord"; case "spotify": return "Spotify"; case "ms-teams": return "Teams";
                case "factorio": return "Factorio"; case "rimworldwin64": return "RimWorld"; case "streamlabs obs": return "Streamlabs";
            }
            return n.Length > 0 ? char.ToUpperInvariant(n[0]) + n.Substring(1) : n;
        }
        // app icons from the running process (cached per exe)
        static Dictionary<string, Bitmap> appIcons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static Bitmap AppIcon(string exe) {
            Bitmap b; if (appIcons.TryGetValue(exe, out b)) return b; b = null;
            try { uint pid; if (Engine.AppPid.TryGetValue(exe, out pid)) { string path = Process.GetProcessById((int)pid).MainModule.FileName;
                using (Icon ic = Icon.ExtractAssociatedIcon(path)) b = ic.ToBitmap(); } } catch (Exception) { }
            if (b != null || !Engine.AppPid.ContainsKey(exe)) appIcons[exe] = b; return b;
        }
        // channel glyphs: art from audio\art\ch-<name|role>.png when present (Codex art lane), drawn vector glyph otherwise
        static Dictionary<string, Bitmap> art = new Dictionary<string, Bitmap>(); static Dictionary<string, DateTime> artMiss = new Dictionary<string, DateTime>();
        static Bitmap Art(string key) {
            Bitmap b; if (art.TryGetValue(key, out b)) return b; b = null;
            DateTime m; if (artMiss.TryGetValue(key, out m) && (DateTime.Now - m).TotalSeconds < 5) return null;
            try { string f = Path.Combine(Engine.Root, "art", "ch-" + key + ".png"); if (File.Exists(f)) using (Bitmap t = new Bitmap(f)) b = new Bitmap(t); } catch (Exception) { }
            if (b != null) art[key] = b; else artMiss[key] = DateTime.Now; return b;
        }
        void ChannelIcon(Graphics g, string name, string role, RectangleF r, Color col) {
            using (GraphicsPath p = Round(r, 10)) { using (LinearGradientBrush b = new LinearGradientBrush(r, A(col, 90), A(col, 30), 45f)) g.FillPath(b, p); using (Pen pen = new Pen(A(col, 160), 1f)) g.DrawPath(pen, p); }
            Bitmap bm = Art(name.ToLowerInvariant()) ?? Art(role); if (bm != null) { g.DrawImage(bm, RectangleF.Inflate(r, -5, -5)); return; }
            string k = name.ToLowerInvariant(); float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, u = r.Width / 36f;
            using (Pen pen = new Pen(Head, 2f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                if (k == "master") { for (int i = 0; i < 3; i++) { float x = cx - 8 * u + i * 8 * u; g.DrawLine(pen, x, cy - 9 * u, x, cy + 9 * u); g.DrawLine(pen, x - 3 * u, cy + (i == 1 ? -3 : 4) * u, x + 3 * u, cy + (i == 1 ? -3 : 4) * u); } }
                else if (role == "game" || k.Contains("game")) { using (GraphicsPath gp = Round(new RectangleF(cx - 11 * u, cy - 6 * u, 22 * u, 13 * u), 6 * u)) g.DrawPath(pen, gp); g.DrawLine(pen, cx - 7 * u, cy, cx - 3 * u, cy); g.DrawLine(pen, cx - 5 * u, cy - 2 * u, cx - 5 * u, cy + 2 * u); g.DrawEllipse(pen, cx + 4 * u, cy - 1.5f * u, 1.5f * u, 1.5f * u); g.DrawEllipse(pen, cx + 7 * u, cy + 1 * u, 1.5f * u, 1.5f * u); }
                else if (role == "chat" || k.Contains("chat")) { using (GraphicsPath gp = Round(new RectangleF(cx - 10 * u, cy - 8 * u, 20 * u, 13 * u), 5 * u)) g.DrawPath(pen, gp); g.DrawLine(pen, cx - 4 * u, cy + 5 * u, cx - 7 * u, cy + 9 * u); g.DrawLine(pen, cx - 7 * u, cy + 9 * u, cx + 1 * u, cy + 5 * u); }
                else if (k.Contains("sim") || k.Contains("fly") || k.Contains("msfs")) { g.DrawLine(pen, cx, cy - 10 * u, cx, cy + 9 * u); g.DrawLine(pen, cx - 11 * u, cy + 1 * u, cx + 11 * u, cy + 1 * u); g.DrawLine(pen, cx - 4 * u, cy + 9 * u, cx + 4 * u, cy + 9 * u); }
                else if (k.Contains("media") || k.Contains("music")) { g.DrawEllipse(pen, cx - 9 * u, cy + 3 * u, 6 * u, 5 * u); g.DrawEllipse(pen, cx + 3 * u, cy + 1 * u, 6 * u, 5 * u); g.DrawLine(pen, cx - 3 * u, cy + 5 * u, cx - 3 * u, cy - 8 * u); g.DrawLine(pen, cx + 9 * u, cy + 3 * u, cx + 9 * u, cy - 10 * u); g.DrawLine(pen, cx - 3 * u, cy - 8 * u, cx + 9 * u, cy - 10 * u); }
                else if (k.Contains("browser") || k.Contains("web")) { g.DrawEllipse(pen, cx - 10 * u, cy - 10 * u, 20 * u, 20 * u); g.DrawEllipse(pen, cx - 4 * u, cy - 10 * u, 8 * u, 20 * u); g.DrawLine(pen, cx - 10 * u, cy, cx + 10 * u, cy); }
                else if (k.Contains("mic")) { using (GraphicsPath gp = Round(new RectangleF(cx - 4 * u, cy - 11 * u, 8 * u, 14 * u), 4 * u)) g.DrawPath(pen, gp); g.DrawArc(pen, cx - 8 * u, cy - 6 * u, 16 * u, 14 * u, 0, 180); g.DrawLine(pen, cx, cy + 8 * u, cx, cy + 11 * u); }
                else { g.DrawLine(pen, cx - 10 * u, cy - 6 * u, cx + 10 * u, cy - 6 * u); g.DrawLine(pen, cx - 10 * u, cy, cx + 10 * u, cy); g.DrawLine(pen, cx - 10 * u, cy + 6 * u, cx + 10 * u, cy + 6 * u);
                    using (SolidBrush b = new SolidBrush(Head)) { g.FillEllipse(b, cx - 6 * u, cy - 8.5f * u, 5 * u, 5 * u); g.FillEllipse(b, cx + 3 * u, cy - 2.5f * u, 5 * u, 5 * u); g.FillEllipse(b, cx - 2 * u, cy + 3.5f * u, 5 * u, 5 * u); } }
            }
        }
        // vertical fader with meter; returns the knob centre y
        void Fader(Graphics g, RectangleF area, double vol, float peak, Color col, bool mute, Action<double> set) {
            float tx = area.X + area.Width / 2 + 8, tw = 10; RectangleF tr = new RectangleF(tx - tw / 2, area.Y, tw, area.Height);
            using (GraphicsPath p = Round(tr, 5)) using (SolidBrush b = new SolidBrush(Track)) g.FillPath(b, p);
            for (int i = 0; i <= 4; i++) { float yy = tr.Bottom - tr.Height * i / 4f; using (Pen pen = new Pen(A(Muted, 90), 1f)) g.DrawLine(pen, tr.Right + 8, yy, tr.Right + (i % 2 == 0 ? 18 : 13), yy); }
            float fy = tr.Bottom - (float)vol * tr.Height; RectangleF fill = new RectangleF(tr.X, fy, tr.Width, tr.Bottom - fy);
            if (fill.Height > 1) using (GraphicsPath p = Round(fill, 5)) using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(tr.X, tr.Y - 1, tr.Width, tr.Height + 2), mute ? A(Muted, 120) : Mixc(col, Color.White, 0.35f), mute ? A(Muted, 60) : A(col, 150), 90f)) g.FillPath(b, p);
            // meter (segmented) left of the track
            RectangleF mr = new RectangleF(tx - 30, area.Y, 8, area.Height); int segs = (int)(area.Height / 6); float lit = mute ? 0 : Math.Min(1, peak) * segs;
            for (int i = 0; i < segs; i++) { float sy = mr.Bottom - (i + 1) * 6 + 1; Color sc = i < lit ? (i > segs * 0.85f ? Red : i > segs * 0.65f ? C(0xF6C75F) : col) : C(0x231E3E);
                using (SolidBrush b = new SolidBrush(sc)) g.FillRectangle(b, mr.X, sy, mr.Width, 4); }
            float kx = tr.X + tr.Width / 2; Glow(g, kx, fy, 26, col, mute ? 0 : 70);
            RectangleF knob = new RectangleF(kx - 22, fy - 10, 44, 20);
            using (GraphicsPath p = Round(knob, 7)) { using (LinearGradientBrush b = new LinearGradientBrush(knob, Color.White, C(0xD9D4EE), 90f)) g.FillPath(b, p); }
            using (Pen pen = new Pen(mute ? Muted : col, 2.5f)) g.DrawLine(pen, knob.X + 9, fy, knob.Right - 9, fy);
            RectangleF hit = new RectangleF(area.X, area.Y - 12, area.Width, area.Height + 24);
            hits.Add(new Hit { R = hit, Drag = p => set(Math.Max(0, Math.Min(1, (tr.Bottom - p.Y) / tr.Height))), Wheel = d => { set(Math.Max(0, Math.Min(1, Math.Round((vol + d * 0.02) * 50) / 50))); vol = Math.Max(0, Math.Min(1, vol + d * 0.02)); Engine.Save(); }, Tip = "Drag or scroll" });
        }
        void HSlider(Graphics g, RectangleF r, double v, Color col, float peak, Action<double> set) {
            RectangleF tr = new RectangleF(r.X, r.Y + r.Height / 2 - 2, r.Width, 4);
            using (SolidBrush b = new SolidBrush(Track)) g.FillRectangle(b, tr);
            if (peak > 0.01f) using (SolidBrush b = new SolidBrush(A(col, 70))) g.FillRectangle(b, tr.X, tr.Y - 2, tr.Width * Math.Min(1, peak) * (float)v, tr.Height + 4);
            using (SolidBrush b = new SolidBrush(A(col, 220))) g.FillRectangle(b, tr.X, tr.Y, tr.Width * (float)v, tr.Height);
            float kx = tr.X + tr.Width * (float)v; using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, kx - 6, tr.Y + 2 - 6, 12, 12);
            hits.Add(new Hit { R = new RectangleF(r.X - 6, r.Y - 4, r.Width + 12, r.Height + 8), Drag = p => set(Math.Max(0, Math.Min(1, (p.X - tr.X) / tr.Width)))});
        }

        // ---------- paint ----------
        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; g.PixelOffsetMode = PixelOffsetMode.HighQuality; hits.Clear();
            Config cfg = Engine.Cfg; int W = ClientSize.Width, H = ClientSize.Height;
            using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, W, H), Bg2, Bg, 90f)) g.FillRectangle(b, 0, 0, W, H);
            Glow(g, W * 0.18f, -40, 380, Violet, 40); Glow(g, W * 0.85f, H * 0.35f, 420, Aqua, 18);
            // header
            Glow(g, 40, 38, 22, Aqua, 120); using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(28, 26, 24, 24), Aqua, Violet, 45f)) g.FillEllipse(b, 28, 26, 24, 24);
            Txt(g, "MooseNet Audio", fTitle, Head, 62, 16);
            bool hsOk = Headset.Status == "connected";
            string hs = hsOk ? "Arctis Nova Pro Wireless" + (Headset.Battery >= 0 ? "   ·   battery " + Headset.Battery + "%" + (Headset.Charging ? " (charging)" : "") : "") : "Headset " + Headset.Status;
            using (SolidBrush b = new SolidBrush(hsOk ? Aqua : C(0xF6C75F))) g.FillEllipse(b, 64, 56, 8, 8);
            Txt(g, hs + "   ·   per-app routing " + (Core.RoutingAvailable ? "ready" : "unavailable"), fSmall, Body, 78, 50);
            RectangleF tk = new RectangleF(W - 24 - 250, 24, 250, 36);
            // desk output: Arctis headset / Extigy speakers / split (chat stays on the headset)
            string[] om = { "headset", "speakers", "split" }, ol = { "Headset", "Speakers", "Split" }; float ox = W - 24 - 250 - 16 - 3 * 104;
            Txt(g, "OUTPUT", fCaps, Muted, ox, 10);
            for (int i = 0; i < 3; i++) { string m = om[i]; RectangleF orr = new RectangleF(ox + i * 104, 26, 98, 32); bool sel = cfg.DeskOut == m; bool oav = m == "headset" || Engine.SpeakersOut != null;
                Pill(g, orr, ol[i], sel, i == 0 ? Aqua : i == 1 ? C(0xF6C75F) : Pink, fLabel); if (oav) hits.Add(new Hit { R = orr, Click = delegate { Engine.Post(delegate { Say(Engine.SetDeskOut(m)); }); }, Tip = m == "split" ? "Game + media on speakers, chat on headset" : null }); }
            Pill(g, tk, cfg.Active ? "Live  ·  hand back to Sonar" : "Take over from Sonar", !cfg.Active, Aqua, fLabel);
            hits.Add(new Hit { R = tk, Click = delegate {
                if (!cfg.Active) { if (MessageBox.Show(this, "MooseNet Audio will make the headphones the default device and route every app by channel. Sonar stops being in the path.\n\nYou can hand back at any time.", "Take over from Sonar", MessageBoxButtons.OKCancel) == DialogResult.OK) Engine.Post(delegate { Say(Cutover.TakeOver()); }); }
                else Engine.Post(delegate { Say(Cutover.HandBack()); }); } });
            // columns
            float top = 86, bottom = H - HeadsetH - MixH - 40, colH = bottom - top; int n = cfg.Channels.Count;
            float addW = n < 10 ? 64 : 0, avail = W - 48 - MasterW - 14 - addW;
            float colW = Math.Max(136, Math.Min(212, (avail - (n - 1) * 10) / Math.Max(1, n)));
            DrawMaster(g, new RectangleF(24, top, MasterW, colH));
            float x = 24 + MasterW + 14; Dictionary<string, float> peaks = Engine.Peaks; HashSet<string> live = new HashSet<string>(Engine.LiveApps, StringComparer.OrdinalIgnoreCase);
            foreach (Channel ch in cfg.Channels.ToList()) { float pk; peaks.TryGetValue(ch.Name, out pk); DrawStrip(g, ch, new RectangleF(x, top, colW, colH), pk, live); x += colW + 10; }
            if (n < 10) {
                RectangleF add = new RectangleF(x, top, 54, colH); bool hv = add.Contains(mouse);
                using (GraphicsPath p = Round(add, 14)) using (Pen pen = new Pen(hv ? Aqua : Border, 1.2f) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p);
                TxtC(g, "+", fTitle, hv ? Aqua : Muted, new RectangleF(add.X, add.Y + colH / 2 - 40, add.Width, 40));
                TxtC(g, "ADD", fCaps, hv ? Aqua : Muted, new RectangleF(add.X, add.Y + colH / 2, add.Width, 20));
                hits.Add(new Hit { R = add, Click = delegate { AddMenu(add); } });
            }
            DrawMix(g, new RectangleF(24, bottom + 14, W - 48, MixH));
            DrawHeadset(g, new RectangleF(24, H - HeadsetH - 16, W - 48, HeadsetH));
            if (dragApp != null) { Bitmap ic = AppIcon(dragApp); RectangleF r = Chip(g, dragAt.X + 12, dragAt.Y + 8, "   " + Pretty(dragApp), true, Violet); if (ic != null) g.DrawImage(ic, r.X + 6, r.Y + 5, 16, 16); }
            if (msg != "" && (DateTime.Now - msgAt).TotalSeconds < 6) { SizeF z = g.MeasureString(msg, fLabel); RectangleF t = new RectangleF((W - z.Width) / 2 - 18, bottom - 30, z.Width + 36, 34);
                using (GraphicsPath p = Round(t, 17)) { using (SolidBrush b = new SolidBrush(C(0x231C45))) g.FillPath(b, p); using (Pen pen = new Pen(Aqua, 1f)) g.DrawPath(pen, p); } TxtC(g, msg, fLabel, Head, t); }
        }

        void StripHeader(Graphics g, RectangleF sr, string name, string sub, string role, Color col) {
            using (GraphicsPath p = Round(new RectangleF(sr.X + 16, sr.Y, sr.Width - 32, 4), 2)) using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(sr.X, sr.Y, sr.Width, 4), A(col, 40), col, 0f)) { ColorBlend cb = new ColorBlend { Colors = new[] { A(col, 0), col, A(col, 0) }, Positions = new[] { 0f, 0.5f, 1f } }; b.InterpolationColors = cb; g.FillPath(b, p); }
            ChannelIcon(g, name, role, new RectangleF(sr.X + 14, sr.Y + 18, 38, 38), col);
            TxtL(g, name, fName, Head, new RectangleF(sr.X + 60, sr.Y + 14, sr.Width - 68, 26));
            if (sub != null) TxtL(g, sub, fCaps, A(col, 255), new RectangleF(sr.X + 61, sr.Y + 38, sr.Width - 68, 18));
        }
        RectangleF OutputRow(Graphics g, RectangleF sr, string label) {
            RectangleF o = new RectangleF(sr.X + 12, sr.Y + 66, sr.Width - 24, 30); bool hv = o.Contains(mouse);
            using (GraphicsPath p = Round(o, 8)) { using (SolidBrush b = new SolidBrush(hv ? C(0x2A2350) : C(0x1A1634))) g.FillPath(b, p); using (Pen pen = new Pen(hv ? A(Violet, 180) : A(Border, 200), 1f)) g.DrawPath(pen, p); }
            using (Pen pen = new Pen(Muted, 1.6f)) { float cx = o.X + 14, cy = o.Y + 15; g.DrawArc(pen, cx - 6, cy - 6, 12, 12, 180, 180); g.DrawLine(pen, cx - 6, cy, cx - 6, cy + 4); g.DrawLine(pen, cx + 6, cy, cx + 6, cy + 4); }
            TxtL(g, label, fSmall, Body, new RectangleF(o.X + 26, o.Y, o.Width - 40, o.Height)); TxtC(g, "▾", fSmall, Muted, new RectangleF(o.Right - 18, o.Y, 14, o.Height));
            return o;
        }
        void BigPercent(Graphics g, RectangleF sr, double v, bool mute, float y) {
            if (mute) { TxtC(g, "MUTED", fLabel, Red, new RectangleF(sr.X, y, sr.Width, 40)); return; }
            string s = ((int)Math.Round(v * 100)).ToString(); SizeF z = g.MeasureString(s, fBig), z2 = g.MeasureString("%", fSmall); float x0 = sr.X + (sr.Width - z.Width - z2.Width + 6) / 2;
            Txt(g, s, fBig, Head, x0, y - 2); Txt(g, "%", fSmall, Muted, x0 + z.Width - 6, y + 18);
        }
        RectangleF MuteButton(Graphics g, RectangleF sr, float y, bool mute) {
            RectangleF m = new RectangleF(sr.X + 14, y, sr.Width - 28, 32); bool hv = m.Contains(mouse);
            using (GraphicsPath p = Round(m, 9)) { using (SolidBrush b = new SolidBrush(mute ? A(Red, 200) : hv ? C(0x2E2752) : C(0x1E1A3A))) g.FillPath(b, p); using (Pen pen = new Pen(mute ? Red : hv ? A(Red, 160) : Border, 1f)) g.DrawPath(pen, p); }
            float cx = m.X + m.Width / 2 - 28, cy = m.Y + 16;
            using (SolidBrush b = new SolidBrush(mute ? Color.White : Body)) { g.FillRectangle(b, cx - 6, cy - 3, 4, 6); g.FillPolygon(b, new[] { new PointF(cx - 2, cy - 3), new PointF(cx + 4, cy - 8), new PointF(cx + 4, cy + 8), new PointF(cx - 2, cy + 3) }); }
            using (Pen pen = new Pen(mute ? Color.White : Body, 1.6f)) { if (mute) { g.DrawLine(pen, cx + 7, cy - 4, cx + 13, cy + 4); g.DrawLine(pen, cx + 13, cy - 4, cx + 7, cy + 4); } else { g.DrawArc(pen, cx + 2, cy - 5, 8, 10, -50, 100); g.DrawArc(pen, cx + 2, cy - 9, 14, 18, -50, 100); } }
            Txt(g, mute ? "Muted" : "Mute", fLabel, mute ? Color.White : Body, cx + 20, m.Y + 6); return m;
        }

        void DrawMaster(Graphics g, RectangleF sr) {
            Config cfg = Engine.Cfg; Card(g, sr, A(Violet, 140));
            StripHeader(g, sr, "Master", "ALL CHANNELS", "master", Violet);
            Endpoint hp = Engine.Outputs.FirstOrDefault(o => o.Id == Engine.HeadsetOut);
            RectangleF od = OutputRow(g, sr, hp == null ? "Headset not found" : (hp.Device ?? hp.Name));
            float maxPk = Engine.Peaks.Count > 0 ? Engine.Peaks.Values.Max() : 0;
            float fTop = sr.Y + 164, fH = Math.Max(110, Math.Min(210, sr.Height * 0.30f));
            BigPercent(g, sr, cfg.Master, cfg.MasterMute, sr.Y + 106);
            Fader(g, new RectangleF(sr.X + 20, fTop, sr.Width - 40, fH), cfg.Master, maxPk * (float)cfg.Master, Violet, cfg.MasterMute, v => cfg.Master = v);
            RectangleF mb = MuteButton(g, sr, fTop + fH + 18, cfg.MasterMute); hits.Add(new Hit { R = mb, Click = delegate { cfg.MasterMute = !cfg.MasterMute; Engine.Save(); } });
            // unsorted live apps: drag sources
            float ay = fTop + fH + 64; Txt(g, "UNSORTED", fCaps, Muted, sr.X + 16, ay); ay += 20;
            HashSet<string> assigned = new HashSet<string>(cfg.Channels.SelectMany(c => c.Apps), StringComparer.OrdinalIgnoreCase);
            List<string> loose = Engine.LiveApps.Where(a => !assigned.Contains(a)).OrderBy(a => a).ToList();
            if (loose.Count == 0) { TxtL(g, "All playing apps sorted", fSmall, A(Muted, 200), new RectangleF(sr.X + 16, ay, sr.Width - 24, 20)); }
            int shown = 0;
            foreach (string a in loose) {
                if (ay + 30 > sr.Bottom - 8) { TxtL(g, "+" + (loose.Count - shown) + " more", fSmall, Muted, new RectangleF(sr.X + 16, ay, sr.Width - 24, 20)); break; }
                RectangleF r = new RectangleF(sr.X + 10, ay, sr.Width - 20, 28); bool hv = r.Contains(mouse);
                using (GraphicsPath p = Round(r, 8)) { using (SolidBrush b = new SolidBrush(hv ? C(0x2A2350) : C(0x1C1838))) g.FillPath(b, p); }
                Bitmap ic = AppIcon(a); if (ic != null) g.DrawImage(ic, r.X + 6, r.Y + 6, 16, 16); else using (SolidBrush b = new SolidBrush(Muted)) g.FillEllipse(b, r.X + 10, r.Y + 10, 8, 8);
                TxtL(g, Pretty(a), fSmall, Body, new RectangleF(r.X + 28, r.Y, r.Width - 34, r.Height));
                hits.Add(new Hit { R = r, AppChip = a, Tip = "Drag onto a channel" }); ay += 32; shown++;
            }
        }

        void DrawStrip(Graphics g, Channel c, RectangleF sr, float pk, HashSet<string> live) {
            Config cfg = Engine.Cfg; Color col = Hex(c.Color); bool dropHere = dragApp != null && sr.Contains(dragAt);
            Card(g, sr, dropHere ? col : sr.Contains(mouse) ? A(col, 110) : Border);
            if (dropHere) using (GraphicsPath p = Round(RectangleF.Inflate(sr, 2, 2), 16)) using (Pen pen = new Pen(A(col, 120), 3f)) g.DrawPath(pen, p);
            hits.Add(new Hit { R = sr, DropOn = c, Right = delegate { StripMenu(c); } });
            string roleLbl = c.Role == "game" ? "GAME  ·  CHATMIX" : c.Role == "chat" ? "CHAT  ·  CHATMIX" : "FIXED LEVEL";
            StripHeader(g, sr, c.Name, roleLbl, c.Role, col);
            hits.Add(new Hit { R = new RectangleF(sr.X + 60, sr.Y + 38, sr.Width - 68, 18), Click = delegate { c.Role = c.Role == "game" ? "chat" : c.Role == "chat" ? "other" : "game"; Engine.Save(); }, Tip = "Click to change ChatMix role" });
            Endpoint outp = Engine.Outputs.FirstOrDefault(o => o.Id == Engine.OutputFor(c));
            RectangleF od = OutputRow(g, sr, string.IsNullOrEmpty(c.Output) ? "Headset" : outp == null ? "device missing" : (outp.Device ?? outp.Name));
            hits.Add(new Hit { R = od, Click = delegate { OutputMenu(c, od); } });
            float fTop = sr.Y + 164, fH = Math.Max(110, Math.Min(210, sr.Height * 0.30f));
            BigPercent(g, sr, c.Volume, c.Mute, sr.Y + 106);
            double eff = c.Volume * Engine.MixFactor(c);
            Fader(g, new RectangleF(sr.X + 20, fTop, sr.Width - 40, fH), c.Volume, pk, col, c.Mute, v => c.Volume = v);
            if (c.Role != "other" && Math.Abs(eff - c.Volume) > 0.01 && !c.Mute) TxtC(g, "mix → " + (int)Math.Round(eff * 100) + "%", fCaps, A(col, 230), new RectangleF(sr.X, fTop + fH + 0, sr.Width, 16));
            RectangleF mb = MuteButton(g, sr, fTop + fH + 18, c.Mute); hits.Add(new Hit { R = mb, Click = delegate { c.Mute = !c.Mute; Engine.Save(); } });
            // apps with per-app trim
            float ay = fTop + fH + 64; List<string> apps = c.Apps.OrderBy(a => live.Contains(a) ? 0 : 1).ThenBy(a => a).ToList();
            Txt(g, "APPS", fCaps, Muted, sr.X + 16, ay); TxtR(g, apps.Count(a => live.Contains(a)) + " playing", fCaps, A(col, 220), new RectangleF(sr.X, ay - 2, sr.Width - 16, 16)); ay += 20;
            if (apps.Count == 0) { RectangleF dz = new RectangleF(sr.X + 12, ay, sr.Width - 24, Math.Min(64, sr.Bottom - ay - 10));
                using (GraphicsPath p = Round(dz, 8)) using (Pen pen = new Pen(dropHere ? col : A(Border, 255), 1f) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p); TxtC(g, "Drop apps here", fSmall, Muted, dz); return; }
            int fit = Math.Max(1, (int)((sr.Bottom - 8 - ay) / 44)); if (apps.Count > fit) fit = Math.Max(1, (int)((sr.Bottom - 26 - ay) / 44));
            int skip; appScroll.TryGetValue(c.Name, out skip); skip = Math.Max(0, Math.Min(skip, apps.Count - fit)); appScroll[c.Name] = skip; string cn = c.Name; int total = apps.Count;
            hits.Add(new Hit { R = new RectangleF(sr.X, ay, sr.Width, sr.Bottom - ay), DropOn = c, Right = delegate { StripMenu(c); }, Wheel = d => { int k; appScroll.TryGetValue(cn, out k); appScroll[cn] = Math.Max(0, Math.Min(total - fit, k - d)); } });
            if (apps.Count > fit) TxtC(g, (skip > 0 ? "▲ " + skip + "   " : "") + (apps.Count - skip - fit > 0 ? "▼ " + (apps.Count - skip - fit) + " more" : "") + "   ·  scroll", fCaps, Muted, new RectangleF(sr.X, sr.Bottom - 22, sr.Width, 16));
            apps = apps.Skip(skip).Take(fit).ToList();
            int shown = 0;
            foreach (string app in apps) {
                string a = app; bool on = live.Contains(a); RectangleF r = new RectangleF(sr.X + 10, ay, sr.Width - 20, 40); bool hv = r.Contains(mouse);
                using (GraphicsPath p = Round(r, 8)) using (SolidBrush b = new SolidBrush(hv ? C(0x2A2350) : on ? C(0x1E1A3C) : C(0x18142F))) g.FillPath(b, p);
                Bitmap ic = on ? AppIcon(a) : null; if (ic != null) g.DrawImage(ic, r.X + 6, r.Y + 4, 16, 16); else using (SolidBrush b = new SolidBrush(on ? col : A(Muted, 120))) g.FillEllipse(b, r.X + 10, r.Y + 8, 8, 8);
                double trim; if (!cfg.Trim.TryGetValue(a, out trim)) trim = 1;
                TxtL(g, Pretty(a), fSmall, on ? Head : Muted, new RectangleF(r.X + 26, r.Y + 1, r.Width - 64, 22));
                TxtR(g, (int)Math.Round(trim * 100) + "%", fCaps, on ? Body : Muted, new RectangleF(r.Right - 44, r.Y + 2, 38, 20));
                hits.Add(new Hit { R = new RectangleF(r.X, r.Y, r.Width, 22), AppChip = a, Right = delegate { AppMenu(a); } });
                float apk; Engine.AppPeaks.TryGetValue(a, out apk);
                HSlider(g, new RectangleF(r.X + 10, r.Y + 24, r.Width - 20, 12), trim, col, on ? apk : 0, v => { cfg.Trim[a] = Math.Round(v * 50) / 50; });
                ay += 44; shown++;
            }
        }

        void DrawMix(Graphics g, RectangleF r) {
            Config cfg = Engine.Cfg; Card(g, r); bool dial = cfg.UseDial && Headset.DialSeen;
            double mix = dial ? (Headset.Chat - Headset.Game) / 100.0 : cfg.Mix;
            Txt(g, "CHATMIX", fCaps, Muted, r.X + 18, r.Y + 10);
            TxtL(g, "GAME", fName, Aqua, new RectangleF(r.X + 18, r.Y + 28, 80, 30)); TxtR(g, "CHAT", fName, Pink, new RectangleF(r.Right - 290, r.Y + 28, 80, 30));
            RectangleF tr = new RectangleF(r.X + 100, r.Y + 40, r.Width - 100 - 300, 8);
            using (GraphicsPath p = Round(tr, 4)) using (LinearGradientBrush b = new LinearGradientBrush(tr, Aqua, Pink, 0f)) g.FillPath(b, p);
            using (Pen pen = new Pen(A(Head, 120), 1f)) g.DrawLine(pen, tr.X + tr.Width / 2, tr.Y - 6, tr.X + tr.Width / 2, tr.Bottom + 6);
            float kx = tr.X + (float)((mix + 1) / 2) * tr.Width; Color kc = Mixc(Aqua, Pink, (float)((mix + 1) / 2)); Glow(g, kx, tr.Y + 4, 28, kc, 110);
            g.FillEllipse(Brushes.White, kx - 11, tr.Y + 4 - 11, 22, 22); using (SolidBrush b = new SolidBrush(kc)) g.FillEllipse(b, kx - 5, tr.Y + 4 - 5, 10, 10);
            int gp = mix > 0 ? (int)Math.Round((1 - mix) * 100) : 100, cp = mix < 0 ? (int)Math.Round((1 + mix) * 100) : 100;
            TxtC(g, Math.Abs(mix) < 0.03 ? "Balanced" : "Game " + gp + "%   ·   Chat " + cp + "%", fSmall, Body, new RectangleF(tr.X, tr.Bottom + 6, tr.Width, 18));
            hits.Add(new Hit { R = new RectangleF(tr.X - 14, r.Y + 20, tr.Width + 28, 40), Drag = p => { cfg.UseDial = false; double v = Math.Max(-1, Math.Min(1, (p.X - tr.X) / tr.Width * 2 - 1)); cfg.Mix = Math.Abs(v) < 0.05 ? 0 : v; },
                Wheel = d => { cfg.UseDial = false; cfg.Mix = Math.Max(-1, Math.Min(1, Math.Round((cfg.Mix + d * 0.05) * 20) / 20)); Engine.Save(); } });
            RectangleF dl = new RectangleF(r.Right - 190, r.Y + 20, 172, 32);
            Pill(g, dl, dial ? "Dial  " + Headset.Game + " / " + Headset.Chat : cfg.UseDial ? "Base-station dial" : "Use base-station dial", cfg.UseDial, Violet, fSmall);
            hits.Add(new Hit { R = dl, Click = delegate { cfg.UseDial = !cfg.UseDial; Engine.Save(); if (cfg.UseDial && cfg.Active) Headset.EnableChatMix(); } });
        }

        void DrawHeadset(Graphics g, RectangleF r) {
            Card(g, r); Config cfg = Engine.Cfg; Txt(g, "HEADSET  ·  BASE STATION", fCaps, Muted, r.X + 18, r.Y + 12);
            Txt(g, "Equalizer", fLabel, Head, r.X + 18, r.Y + 30);
            string[] pn = { "Flat", "Bass", "Focus", "Smiley", "Custom" }; float px = r.X + 104;
            for (int i = 0; i < 5; i++) { int p = i; RectangleF c = Chip(g, px, r.Y + 28, pn[i], cfg.EqPreset == i, Aqua); hits.Add(new Hit { R = c, Click = delegate { cfg.EqPreset = p; Engine.Save(); Headset.EqPreset(p); if (p == 4) Headset.EqBands(cfg.Eq); Say("EQ: " + pn[p] + (Headset.LastCmd != "" ? "" : "")); } }); px += c.Width + 6; }
            string[] bands = { "32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
            // curve shown = the active preset's shape (approximate onboard curves) or the saved Custom bands
            bool custom = cfg.EqPreset == 4; double[] curve = custom ? cfg.Eq : PresetCurves[Math.Max(0, Math.Min(3, cfg.EqPreset))];
            float top = r.Y + 64, ht = 58, mid = top + ht / 2; PointF[] pts = new PointF[10];
            for (int i = 0; i < 10; i++) pts[i] = new PointF(r.X + 20 + i * 36 + 16, mid - (float)(curve[i] / 10.0) * ht / 2);
            using (Pen pen = new Pen(A(Muted, 70), 1f) { DashStyle = DashStyle.Dot }) g.DrawLine(pen, pts[0].X - 10, mid, pts[9].X + 10, mid);
            using (GraphicsPath area = new GraphicsPath()) {
                area.AddLine(pts[0].X, mid, pts[0].X, pts[0].Y); area.AddCurve(pts, 0.4f); area.AddLine(pts[9].X, pts[9].Y, pts[9].X, mid); area.CloseFigure();
                using (LinearGradientBrush b0 = new LinearGradientBrush(new RectangleF(pts[0].X, top - 2, pts[9].X - pts[0].X + 1, ht + 4), A(Aqua, 90), A(Violet, 90), 0f)) g.FillPath(b0, area);
            }
            using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(pts[0].X, top, pts[9].X - pts[0].X + 1, ht), Aqua, Pink, 0f)) using (Pen pen = new Pen(lb, 2.5f)) g.DrawCurve(pen, pts, 0.4f);
            for (int i = 0; i < 10; i++) { int b = i; float bx = r.X + 20 + i * 36; RectangleF tr = new RectangleF(bx + 14, top, 4, ht);
                float yy = pts[i].Y;
                using (SolidBrush kb = new SolidBrush(custom ? Color.White : A(Head, 150))) g.FillEllipse(kb, pts[i].X - 6, yy - 6, 12, 12);
                if (custom || r.Contains(mouse) && new RectangleF(bx, top - 8, 32, ht + 16).Contains(mouse)) TxtC(g, (curve[i] > 0 ? "+" : "") + curve[i].ToString("0.#"), fCaps, custom ? Body : Muted, new RectangleF(bx - 2, top - 18, 36, 14));
                TxtC(g, bands[i], fCaps, Muted, new RectangleF(bx, r.Y + 126, 32, 16));
                hits.Add(new Hit { R = new RectangleF(bx, tr.Y - 8, 32, tr.Height + 16), Tip = custom ? "Drag to shape Custom" : "Drag to switch to Custom",
                    Drag = p => { if (cfg.EqPreset != 4) { cfg.EqPreset = 4; Headset.EqPreset(4); } cfg.Eq[b] = Math.Round(Math.Max(-10, Math.Min(10, (tr.Y + tr.Height / 2 - p.Y) / (tr.Height / 2) * 10)) * 2) / 2; eqDirty = true; } }); }
            float cx = r.X + 420; Txt(g, "Sidetone", fBody, Body, cx, r.Y + 32); string[] st = { "Off", "Low", "Med", "High" }; float sx = cx + 92;
            for (int i = 0; i < 4; i++) { int v = i; RectangleF c = Chip(g, sx, r.Y + 28, st[i], cfg.Sidetone == i, Pink); hits.Add(new Hit { R = c, Click = delegate { cfg.Sidetone = v; Engine.Save(); Headset.Sidetone(v); } }); sx += c.Width + 6; }
            Txt(g, "Auto-off", fBody, Body, cx, r.Y + 70); int[] ao = { 0, 5, 15, 30, 60 }; sx = cx + 92;
            foreach (int m in ao) { int v = m; RectangleF c = Chip(g, sx, r.Y + 66, m == 0 ? "Never" : m + " min", cfg.AutoOff == m, Violet); hits.Add(new Hit { R = c, Click = delegate { cfg.AutoOff = v; Engine.Save(); Headset.AutoOff(v); } }); sx += c.Width + 6; }
            Txt(g, "Base lights", fBody, Body, cx, r.Y + 108); RectangleF lt = new RectangleF(cx + 96, r.Y + 116, 160, 5); using (SolidBrush br = new SolidBrush(Track)) g.FillRectangle(br, lt);
            using (SolidBrush br = new SolidBrush(A(Aqua, 200))) g.FillRectangle(br, lt.X, lt.Y, (cfg.BaseLights - 1) / 9f * lt.Width, lt.Height);
            g.FillEllipse(Brushes.White, lt.X + (cfg.BaseLights - 1) / 9f * lt.Width - 7, lt.Y - 5, 14, 14);
            hits.Add(new Hit { R = new RectangleF(lt.X - 6, lt.Y - 12, lt.Width + 12, 28), Drag = p => { cfg.BaseLights = Math.Max(1, Math.Min(10, 1 + (int)Math.Round((p.X - lt.X) / lt.Width * 9))); lightsDirty = true; } });
            float mx = r.Right - 270; using (Pen pen = new Pen(Border, 1f)) g.DrawLine(pen, mx - 24, r.Y + 16, mx - 24, r.Bottom - 16);
            Txt(g, "Microphone", fLabel, Head, mx, r.Y + 30);
            RectangleF mt = new RectangleF(mx, r.Y + 74, 180, 5); using (SolidBrush br = new SolidBrush(Track)) g.FillRectangle(br, mt);
            using (SolidBrush br = new SolidBrush(Aqua)) g.FillRectangle(br, mt.X, mt.Y, (float)cfg.MicVolume * mt.Width, mt.Height); g.FillEllipse(Brushes.White, mt.X + (float)cfg.MicVolume * mt.Width - 7, mt.Y - 5, 14, 14);
            hits.Add(new Hit { R = new RectangleF(mt.X - 6, mt.Y - 12, mt.Width + 12, 28), Drag = p => { cfg.MicVolume = Math.Max(0, Math.Min(1, (p.X - mt.X) / mt.Width)); }, Wheel = d => { cfg.MicVolume = Math.Max(0, Math.Min(1, cfg.MicVolume + d * 0.02)); Engine.Save(); } });
            Txt(g, ((int)(cfg.MicVolume * 100)) + "%", fLabel, Body, mt.Right + 14, mt.Y - 10);
            RectangleF mm = Chip(g, mx, r.Y + 100, cfg.MicMute ? "Mic muted" : "Mute mic", cfg.MicMute, Red); hits.Add(new Hit { R = mm, Click = delegate { cfg.MicMute = !cfg.MicMute; Engine.Save(); } });
            RectangleF sv = Chip(g, mm.Right + 8, r.Y + 100, "Save to headset", false, Aqua); hits.Add(new Hit { R = sv, Click = delegate { Engine.ApplyHeadset(); Headset.Save(); Say("Saved to the base station."); } });
            if (eqDirty && dragFader == null) { eqDirty = false; Engine.Save(); Headset.EqBands(cfg.Eq); Headset.Save(); }
            if (lightsDirty && dragFader == null) { lightsDirty = false; Engine.Save(); Headset.Lights(cfg.BaseLights); }
        }
        // approximate shapes of the base station's onboard presets (Flat, Bass boost, Focus, Smiley); Custom uses Config.Eq
        static readonly double[][] PresetCurves = {
            new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
            new double[] { 6, 5.5, 4, 2, 0.5, 0, 0, 0, 0, 0 },
            new double[] { -3, -2.5, -1.5, 0, 1, 2.5, 4, 3, 1.5, 0 },
            new double[] { 5, 4, 2, 0, -2, -2.5, -1, 1.5, 4, 5 } };
        bool eqDirty, lightsDirty; Dictionary<string, int> appScroll = new Dictionary<string, int>();
        void AddMenu(RectangleF at) {
            ContextMenuStrip m = new ContextMenuStrip(); Config cfg = Engine.Cfg;
            string[] cols = { "#2BE7DF", "#F06ACF", "#F6C75F", "#934BFF", "#35E6C7", "#FF7A59", "#7AA2FF" };
            m.Items.Add("Empty channel", null, delegate { cfg.Channels.Add(new Channel { Name = "Channel " + (cfg.Channels.Count + 1), Color = cols[cfg.Channels.Count % 7] }); Engine.Save(); });
            if (!cfg.Channels.Any(c => c.Name == "Flight Sim")) m.Items.Add("Flight Sim  (MSFS + add-ons)", null, delegate {
                Channel c = new Channel { Name = "Flight Sim", Color = "#7AA2FF", Role = "game", Apps = new List<string>() }; cfg.Channels.Add(c);
                foreach (string a in SimApps) Engine.Assign(a, c); Engine.Save(); Say("Flight Sim channel created with " + SimApps.Length + " sim apps"); });
            m.Show(this, Point.Round(new PointF(at.X, at.Y + 40)));
        }
        void AppMenu(string a) {
            ContextMenuStrip m = new ContextMenuStrip();
            foreach (Channel c in Engine.Cfg.Channels) { Channel cc = c; m.Items.Add("Move to " + c.Name, null, delegate { Engine.Assign(a, cc); Say(Pretty(a) + "  →  " + cc.Name); }); }
            m.Items.Add(new ToolStripSeparator()); m.Items.Add("Reset level to 100%", null, delegate { Engine.Cfg.Trim.Remove(a); Engine.Save(); });
            m.Items.Add("Remove from channel", null, delegate { Engine.Assign(a, null); });
            m.Show(this, mouse);
        }
        void OutputMenu(Channel c, RectangleF at) {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Headset (default)", null, delegate { c.Output = ""; Engine.Save(); });
            foreach (Endpoint o in Engine.Outputs.Where(o => (o.Device ?? "").IndexOf("Sonar", StringComparison.OrdinalIgnoreCase) < 0)) { Endpoint oo = o; m.Items.Add((o.Device ?? "") + " - " + o.Name, null, delegate { c.Output = oo.Id; Engine.Save(); }); }
            m.Show(this, Point.Round(new PointF(at.X, at.Bottom)));
        }
        void StripMenu(Channel c) {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Rename…", null, delegate { string n = Prompt("Channel name", c.Name); if (!string.IsNullOrEmpty(n)) { if (Engine.Cfg.Unassigned == c.Name) Engine.Cfg.Unassigned = n; c.Name = n; Engine.Save(); } });
            m.Items.Add("Colour…", null, delegate { using (ColorDialog d = new ColorDialog { Color = Hex(c.Color) }) if (d.ShowDialog(this) == DialogResult.OK) { c.Color = ColorTranslator.ToHtml(d.Color); Engine.Save(); } });
            m.Items.Add("New apps go here" + (Engine.Cfg.Unassigned == c.Name ? "  ✓" : ""), null, delegate { Engine.Cfg.Unassigned = c.Name; Engine.Save(); });
            int idx = Engine.Cfg.Channels.IndexOf(c);
            if (idx > 0) m.Items.Add("Move left", null, delegate { Engine.Cfg.Channels.RemoveAt(idx); Engine.Cfg.Channels.Insert(idx - 1, c); Engine.Save(); });
            if (idx < Engine.Cfg.Channels.Count - 1) m.Items.Add("Move right", null, delegate { Engine.Cfg.Channels.RemoveAt(idx); Engine.Cfg.Channels.Insert(idx + 1, c); Engine.Save(); });
            if (Engine.Cfg.Channels.Count > 1) m.Items.Add("Remove channel", null, delegate { Engine.Cfg.Channels.Remove(c); if (Engine.Cfg.Unassigned == c.Name) Engine.Cfg.Unassigned = Engine.Cfg.Channels[0].Name; Engine.Save(); });
            m.Show(this, mouse);
        }
        string Prompt(string title, string val) {
            Form f = new Form { Text = title, ClientSize = new Size(300, 80), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
            TextBox t = new TextBox { Text = val, Left = 12, Top = 12, Width = 276 }; Button ok = new Button { Text = "OK", Left = 208, Top = 44, DialogResult = DialogResult.OK };
            f.Controls.Add(t); f.Controls.Add(ok); f.AcceptButton = ok; return f.ShowDialog(this) == DialogResult.OK ? t.Text.Trim() : null;
        }
    }
}
