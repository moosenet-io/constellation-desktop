// MooseNet Audio - mixer window (owner-drawn, MooseNet panel style) + take-over / hand-back of the Sonar path.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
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

    class MixerForm : Form {
        static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        static Color Hex(string h) { try { return ColorTranslator.FromHtml(h); } catch (Exception) { return C(0x934BFF); } }
        readonly Color Bg = C(0x0D0B1A), Panel = C(0x15132A), Border = C(0x432566), Violet = C(0x934BFF), Aqua = C(0x2BE7DF), Pink = C(0xF06ACF), Head = C(0xF3F0FF), Body = C(0xB9B4D0), Muted = C(0x77718F);
        Font fTitle = new Font("Segoe UI Semibold", 15f), fLabel = new Font("Segoe UI Semibold", 10f), fBody = new Font("Segoe UI", 9f), fSmall = new Font("Segoe UI", 8f);
        class Hit { public RectangleF R; public Action Click; public Action<Point> Drag; public string AppChip; public Channel DropOn; public Action Right; }
        List<Hit> hits = new List<Hit>(); Point mouse; string dragApp; Point dragAt; Action<Point> dragFader; string msg = ""; DateTime msgAt;
        const int StripW = 96, StripTop = 132, StripH = 330;

        public MixerForm() {
            Text = "MooseNet Audio"; BackColor = Bg; ClientSize = new Size(Math.Max(760, 40 + 10 * (StripW + 8)), 900); StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true; FormBorderStyle = FormBorderStyle.Sizable; MinimumSize = new Size(760, 860);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            MouseMove += (s, e) => { mouse = e.Location; if (dragFader != null) dragFader(e.Location); if (dragApp != null) dragAt = e.Location; Invalidate(); };
            MouseDown += OnDown; MouseUp += OnUp;
        }
        void Say(string s) { msg = s; msgAt = DateTime.Now; }
        void OnDown(object s, MouseEventArgs e) {
            for (int i = hits.Count - 1; i >= 0; i--) { Hit h = hits[i]; if (!h.R.Contains(e.Location)) continue;
                if (e.Button == MouseButtons.Right) { if (h.Right != null) { h.Right(); Invalidate(); } return; }
                if (h.AppChip != null) { dragApp = h.AppChip; dragAt = e.Location; return; }
                if (h.Drag != null) { dragFader = h.Drag; h.Drag(e.Location); Invalidate(); return; }
                if (h.Click != null) { h.Click(); Invalidate(); return; } }
        }
        void OnUp(object s, MouseEventArgs e) {
            if (dragFader != null) { dragFader = null; Engine.Save(); }
            if (dragApp != null) {
                Hit t = hits.LastOrDefault(h => h.DropOn != null && h.R.Contains(e.Location));
                if (t != null) { Engine.Assign(dragApp, t.DropOn); Say(dragApp + " -> " + t.DropOn.Name); }
                else if (hits.Any(h => h.DropOn == null && h.AppChip == null && h.Click == null && h.R.Contains(e.Location))) { }
                dragApp = null;
            }
            Invalidate();
        }
        static GraphicsPath Round(RectangleF r, float rad) { GraphicsPath p = new GraphicsPath(); float d = rad * 2; p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
        void Card(Graphics g, RectangleF r) { using (GraphicsPath p = Round(r, 12)) { using (SolidBrush b = new SolidBrush(Panel)) g.FillPath(b, p); using (Pen pen = new Pen(Border, 1f)) g.DrawPath(pen, p); } }
        void Txt(Graphics g, string t, Font f, Color c, float x, float y) { using (SolidBrush b = new SolidBrush(c)) g.DrawString(t, f, b, x, y); }
        RectangleF Chip(Graphics g, float x, float y, string t, bool on, Color accent) {
            SizeF z = g.MeasureString(t, fSmall); RectangleF r = new RectangleF(x, y, z.Width + 14, 22); bool hv = r.Contains(mouse);
            using (GraphicsPath p = Round(r, 11)) { using (SolidBrush b = new SolidBrush(on ? Color.FromArgb(200, accent) : hv ? C(0x2A2546) : C(0x1F1B3A))) g.FillPath(b, p); using (Pen pen = new Pen(on ? accent : Border, 1f)) g.DrawPath(pen, p); }
            Txt(g, t, fSmall, on ? Color.White : Body, r.X + 7, r.Y + 4); return r;
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; hits.Clear();
            Config cfg = Engine.Cfg; int W = ClientSize.Width;
            // header
            Txt(g, "MOOSENET AUDIO", fTitle, Head, 20, 14);
            string hs = Headset.Status == "connected" ? ("Arctis Nova Pro" + (Headset.Battery >= 0 ? "  ·  " + Headset.Battery + "%" + (Headset.Charging ? " charging" : "") : "")) : "Headset: " + Headset.Status;
            Txt(g, hs + "   ·   routing " + (Core.RoutingAvailable ? "ready" : "unavailable"), fBody, Muted, 22, 46);
            RectangleF tk = Chip(g, W - 200, 18, cfg.Active ? "Live  ·  hand back to Sonar" : "Take over from Sonar", !cfg.Active, Aqua);
            hits.Add(new Hit { R = tk, Click = delegate {
                if (!cfg.Active) { if (MessageBox.Show(this, "MooseNet Audio will make the headphones the default device and route every app by channel. Sonar stops being in the path.\n\nYou can hand back at any time.", "Take over from Sonar", MessageBoxButtons.OKCancel) == DialogResult.OK) Engine.Post(delegate { Say(Cutover.TakeOver()); }); }
                else Engine.Post(delegate { Say(Cutover.HandBack()); }); } });
            // game / chat mix
            RectangleF mixCard = new RectangleF(16, 72, W - 32, 50); Card(g, mixCard);
            Txt(g, "GAME", fLabel, Aqua, 30, 88); Txt(g, "CHAT", fLabel, Pink, W - 74, 88);
            RectangleF track = new RectangleF(90, 95, W - 250, 6); using (LinearGradientBrush lb = new LinearGradientBrush(track, Aqua, Pink, 0f)) g.FillRectangle(lb, track);
            double mix = cfg.UseDial && Headset.DialSeen ? (Headset.Chat - Headset.Game) / 100.0 : cfg.Mix;
            float kx = track.X + (float)((mix + 1) / 2) * track.Width; g.FillEllipse(Brushes.White, kx - 8, 90, 16, 16);
            hits.Add(new Hit { R = new RectangleF(track.X - 10, 84, track.Width + 20, 28), Drag = p => { cfg.UseDial = false; cfg.Mix = Math.Max(-1, Math.Min(1, (p.X - track.X) / track.Width * 2 - 1)); } });
            RectangleF dial = Chip(g, W - 150, 86, Headset.DialSeen && cfg.UseDial ? "Dial " + Headset.Game + "/" + Headset.Chat : "Use dial", cfg.UseDial, Violet);
            hits.Add(new Hit { R = dial, Click = delegate { cfg.UseDial = !cfg.UseDial; Engine.Save(); if (cfg.UseDial && cfg.Active) Headset.EnableChatMix(); } });
            // channel strips
            float x = 16; Dictionary<string, float> peaks = Engine.Peaks;
            HashSet<string> live = new HashSet<string>(Engine.LiveApps);
            foreach (Channel ch in cfg.Channels.ToList()) {
                Channel c = ch; RectangleF sr = new RectangleF(x, StripTop, StripW, StripH); Card(g, sr); Color col = Hex(c.Color);
                if (dragApp != null && sr.Contains(dragAt)) using (Pen p = new Pen(col, 2f)) using (GraphicsPath gp = Round(sr, 12)) g.DrawPath(p, gp);
                hits.Add(new Hit { R = sr, DropOn = c, Right = delegate { StripMenu(c); } });
                using (SolidBrush b = new SolidBrush(col)) g.FillRectangle(b, sr.X + 12, sr.Y + 8, sr.Width - 24, 3);
                Txt(g, c.Name, fLabel, Head, sr.X + 10, sr.Y + 16);
                RectangleF role = Chip(g, sr.X + 8, sr.Y + 40, c.Role, c.Role != "other", c.Role == "game" ? Aqua : c.Role == "chat" ? Pink : Violet);
                hits.Add(new Hit { R = role, Click = delegate { c.Role = c.Role == "game" ? "chat" : c.Role == "chat" ? "other" : "game"; Engine.Save(); } });
                // VU + fader
                float pkv; peaks.TryGetValue(c.Name, out pkv); RectangleF vu = new RectangleF(sr.X + 14, sr.Y + 72, 8, 170); using (SolidBrush b = new SolidBrush(C(0x221D40))) g.FillRectangle(b, vu);
                float vh = vu.Height * Math.Min(1, pkv * (float)(c.Mute ? 0 : 1)); using (SolidBrush b = new SolidBrush(col)) g.FillRectangle(b, vu.X, vu.Bottom - vh, vu.Width, vh);
                RectangleF ft = new RectangleF(sr.X + 46, sr.Y + 72, 6, 170); using (SolidBrush b = new SolidBrush(C(0x2A2546))) g.FillRectangle(b, ft);
                float fy = ft.Bottom - (float)c.Volume * ft.Height; using (SolidBrush b = new SolidBrush(Color.FromArgb(160, col))) g.FillRectangle(b, ft.X, fy, ft.Width, ft.Bottom - fy);
                RectangleF knob = new RectangleF(ft.X - 13, fy - 7, 32, 14); using (GraphicsPath gp = Round(knob, 6)) { g.FillPath(Brushes.White, gp); }
                hits.Add(new Hit { R = new RectangleF(ft.X - 20, ft.Y - 10, 46, ft.Height + 20), Drag = p => { c.Volume = Math.Max(0, Math.Min(1, (ft.Bottom - p.Y) / ft.Height)); } });
                Txt(g, ((int)Math.Round(c.Volume * 100)) + "%", fSmall, Body, sr.X + 62, sr.Y + 236);
                RectangleF mute = Chip(g, sr.X + 10, sr.Y + 254, c.Mute ? "Muted" : "Mute", c.Mute, C(0xE5484D)); hits.Add(new Hit { R = mute, Click = delegate { c.Mute = !c.Mute; Engine.Save(); } });
                Endpoint outp = Engine.Outputs.FirstOrDefault(o => o.Id == Engine.OutputFor(c)); string on = outp == null ? "no output" : (outp.Device ?? outp.Name);
                if (on.Length > 13) on = on.Substring(0, 12) + "…";
                RectangleF od = Chip(g, sr.X + 8, sr.Y + 282, on, false, Violet); hits.Add(new Hit { R = od, Click = delegate { OutputMenu(c, od); } });
                // app chips under the strip
                float ay = sr.Bottom + 8;
                foreach (string app in c.Apps.ToList()) { string a = app; string label = a.Replace(".exe", ""); if (label.Length > 12) label = label.Substring(0, 11) + "…";
                    RectangleF r = Chip(g, x, ay, label, live.Contains(a), col); hits.Add(new Hit { R = r, AppChip = a }); ay += 26; if (ay > StripTop + StripH + 8 + 26 * 4) break; }
                x += StripW + 8;
            }
            if (cfg.Channels.Count < 10) { RectangleF add = new RectangleF(x, StripTop, 44, StripH); using (GraphicsPath p = Round(add, 12)) using (Pen pen = new Pen(Border, 1f) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p); Txt(g, "+", fTitle, Muted, add.X + 14, add.Y + StripH / 2 - 14);
                hits.Add(new Hit { R = add, Click = delegate { cfg.Channels.Add(new Channel { Name = "Channel " + (cfg.Channels.Count + 1), Color = new[] { "#2BE7DF", "#F06ACF", "#F6C75F", "#934BFF", "#35E6C7", "#FF7A59", "#7AA2FF" }[cfg.Channels.Count % 7] }); Engine.Save(); } }); }
            // unassigned live apps
            float uy = StripTop + StripH + 8 + 26 * 5 + 6; Txt(g, "PLAYING NOW  (drag onto a channel)", fSmall, Muted, 20, uy); float ux = 20; uy += 18;
            foreach (string a in live.OrderBy(z => z)) { if (cfg.Channels.Any(c => c.Apps.Contains(a))) continue; string label = a.Replace(".exe", "") + "  -> " + cfg.Unassigned;
                RectangleF r = Chip(g, ux, uy, label, false, Violet); hits.Add(new Hit { R = r, AppChip = a }); ux += r.Width + 6; if (ux > W - 160) { ux = 20; uy += 26; } }
            // headset + mic card
            DrawHeadset(g, new RectangleF(16, ClientSize.Height - 150, W - 32, 136));
            if (dragApp != null) { RectangleF r = Chip(g, dragAt.X + 8, dragAt.Y + 8, dragApp.Replace(".exe", ""), true, Violet); }
            if (msg != "" && (DateTime.Now - msgAt).TotalSeconds < 8) Txt(g, msg, fBody, Aqua, 22, ClientSize.Height - 172);
        }
        void DrawHeadset(Graphics g, RectangleF r) {
            Card(g, r); Config cfg = Engine.Cfg; Txt(g, "HEADSET  ·  base station", fLabel, Head, r.X + 14, r.Y + 10);
            string[] pn = { "Flat", "Bass", "Focus", "Smiley", "Custom" }; float px = r.X + 14;
            for (int i = 0; i < 5; i++) { int p = i; RectangleF c = Chip(g, px, r.Y + 36, pn[i], cfg.EqPreset == i, Aqua); hits.Add(new Hit { R = c, Click = delegate { cfg.EqPreset = p; Engine.Save(); Headset.EqPreset(p); if (p == 4) Headset.EqBands(cfg.Eq); } }); px += c.Width + 4; }
            string[] bands = { "32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
            for (int i = 0; i < 10; i++) { int b = i; float bx = r.X + 14 + i * 30; RectangleF tr = new RectangleF(bx + 10, r.Y + 66, 4, 44);
                using (SolidBrush br = new SolidBrush(C(0x2A2546))) g.FillRectangle(br, tr); float yy = tr.Y + tr.Height / 2 - (float)(cfg.Eq[i] / 10.0) * tr.Height / 2;
                g.FillEllipse(cfg.EqPreset == 4 ? Brushes.White : new SolidBrush(Muted), tr.X - 5, yy - 5, 14, 10); Txt(g, bands[i], fSmall, Muted, bx + 2, r.Y + 112);
                hits.Add(new Hit { R = new RectangleF(bx, tr.Y - 6, 26, tr.Height + 12), Drag = p => { cfg.EqPreset = 4; cfg.Eq[b] = Math.Round(Math.Max(-10, Math.Min(10, (tr.Y + tr.Height / 2 - p.Y) / (tr.Height / 2) * 10)) * 2) / 2; eqDirty = true; } }); }
            float cx = r.X + 340; Txt(g, "Sidetone", fBody, Body, cx, r.Y + 40); string[] st = { "Off", "Low", "Med", "High" }; float sx = cx + 70;
            for (int i = 0; i < 4; i++) { int v = i; RectangleF c = Chip(g, sx, r.Y + 36, st[i], cfg.Sidetone == i, Pink); hits.Add(new Hit { R = c, Click = delegate { cfg.Sidetone = v; Engine.Save(); Headset.Sidetone(v); } }); sx += c.Width + 4; }
            Txt(g, "Auto-off", fBody, Body, cx, r.Y + 70); int[] ao = { 0, 5, 15, 30, 60 }; sx = cx + 70;
            foreach (int m in ao) { int v = m; RectangleF c = Chip(g, sx, r.Y + 66, m == 0 ? "Never" : m + "m", cfg.AutoOff == m, Violet); hits.Add(new Hit { R = c, Click = delegate { cfg.AutoOff = v; Engine.Save(); Headset.AutoOff(v); } }); sx += c.Width + 4; }
            Txt(g, "Base lights", fBody, Body, cx, r.Y + 100); RectangleF lt = new RectangleF(cx + 80, r.Y + 106, 120, 5); using (SolidBrush br = new SolidBrush(C(0x2A2546))) g.FillRectangle(br, lt);
            g.FillEllipse(Brushes.White, lt.X + (cfg.BaseLights - 1) / 9f * lt.Width - 6, lt.Y - 5, 12, 12);
            hits.Add(new Hit { R = new RectangleF(lt.X - 6, lt.Y - 10, lt.Width + 12, 24), Drag = p => { cfg.BaseLights = Math.Max(1, Math.Min(10, 1 + (int)Math.Round((p.X - lt.X) / lt.Width * 9))); lightsDirty = true; } });
            float mx = r.Right - 230; Txt(g, "Microphone", fLabel, Head, mx, r.Y + 10);
            RectangleF mt = new RectangleF(mx, r.Y + 46, 150, 5); using (SolidBrush br = new SolidBrush(C(0x2A2546))) g.FillRectangle(br, mt);
            using (SolidBrush br = new SolidBrush(Aqua)) g.FillRectangle(br, mt.X, mt.Y, (float)cfg.MicVolume * mt.Width, mt.Height); g.FillEllipse(Brushes.White, mt.X + (float)cfg.MicVolume * mt.Width - 6, mt.Y - 5, 12, 12);
            hits.Add(new Hit { R = new RectangleF(mt.X - 6, mt.Y - 10, mt.Width + 12, 24), Drag = p => { cfg.MicVolume = Math.Max(0, Math.Min(1, (p.X - mt.X) / mt.Width)); } });
            Txt(g, ((int)(cfg.MicVolume * 100)) + "%", fSmall, Body, mt.Right + 10, mt.Y - 6);
            RectangleF mm = Chip(g, mx, r.Y + 66, cfg.MicMute ? "Mic muted" : "Mute mic", cfg.MicMute, C(0xE5484D)); hits.Add(new Hit { R = mm, Click = delegate { cfg.MicMute = !cfg.MicMute; Engine.Save(); } });
            RectangleF sv = Chip(g, mx, r.Y + 96, "Save to headset", false, Aqua); hits.Add(new Hit { R = sv, Click = delegate { Engine.ApplyHeadset(); Headset.Save(); Say("Saved to the base station."); } });
            if (eqDirty && dragFader == null) { eqDirty = false; Engine.Save(); Headset.EqBands(cfg.Eq); }
            if (lightsDirty && dragFader == null) { lightsDirty = false; Engine.Save(); Headset.Lights(cfg.BaseLights); }
        }
        bool eqDirty, lightsDirty;
        void OutputMenu(Channel c, RectangleF at) {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Headphones (default)", null, delegate { c.Output = ""; Engine.Save(); });
            foreach (Endpoint o in Engine.Outputs.Where(o => (o.Device ?? "").IndexOf("Sonar", StringComparison.OrdinalIgnoreCase) < 0)) { Endpoint oo = o; m.Items.Add((o.Device ?? "") + " - " + o.Name, null, delegate { c.Output = oo.Id; Engine.Save(); }); }
            m.Show(this, Point.Round(new PointF(at.X, at.Bottom)));
        }
        void StripMenu(Channel c) {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Rename…", null, delegate { string n = Prompt("Channel name", c.Name); if (!string.IsNullOrEmpty(n)) { if (Engine.Cfg.Unassigned == c.Name) Engine.Cfg.Unassigned = n; c.Name = n; Engine.Save(); } });
            m.Items.Add("Colour…", null, delegate { using (ColorDialog d = new ColorDialog { Color = Hex(c.Color) }) if (d.ShowDialog(this) == DialogResult.OK) { c.Color = ColorTranslator.ToHtml(d.Color); Engine.Save(); } });
            m.Items.Add("New apps go here", null, delegate { Engine.Cfg.Unassigned = c.Name; Engine.Save(); });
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
