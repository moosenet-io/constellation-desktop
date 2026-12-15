// Painting for the native Hue (net.moosenet.hue) and Spotify (net.moosenet.spotify + BarRaider) keys. C# 5 only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;

static class DeckMedia {
    static readonly Color White = Color.FromArgb(245, 243, 255), Muted = Color.FromArgb(190, 186, 210), Green = Color.FromArgb(30, 215, 96), Red = Color.FromArgb(255, 90, 106);
    static string Set(DAction a, string k, string d) { object v; return a.Settings != null && a.Settings.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : d; }
    static string Title(DAction a) { return a.States.Count > 0 && a.States[0].ContainsKey("Title") ? Convert.ToString(a.States[0]["Title"]) : ""; }
    static GraphicsPath Round(RectangleF r, float rad) { GraphicsPath p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
    public static void Text(Graphics g, string s, float size, Color c, RectangleF r, StringAlignment h, bool bold) {
        if (string.IsNullOrEmpty(s)) return;
        using (GraphicsPath gp = new GraphicsPath()) using (StringFormat sf = new StringFormat { Alignment = h, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter }) {
            gp.AddString(s, new FontFamily("Segoe UI"), (int)(bold ? FontStyle.Bold : FontStyle.Regular), size, r, sf);
            using (Pen o = new Pen(Color.FromArgb(200, 0, 0, 0), 3.2f) { LineJoin = LineJoin.Round }) g.DrawPath(o, gp); using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, gp); }
    }
    static void TextC(Graphics g, string s, float size, Color c, float y, float h, bool bold) { Text(g, s, size, c, new RectangleF(4, y, 88, h), StringAlignment.Center, bold); }
    static void Glass(Graphics g, bool live, Color edge, bool on) {
        using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) {
            using (SolidBrush b = new SolidBrush(live ? Color.FromArgb(on ? 110 : 150, 8, 6, 20) : Color.FromArgb(255, 22, 19, 44))) g.FillPath(b, p);
            if (on) { using (Pen glow = new Pen(Color.FromArgb(100, edge), 7f)) g.DrawPath(glow, p); using (Pen pen = new Pen(edge, 2.2f)) g.DrawPath(pen, p); }
            else using (Pen pen = new Pen(Color.FromArgb(live ? 90 : 120, 255, 255, 255), 1f)) g.DrawPath(pen, p);
        }
    }
    static void Clip(Graphics g, Bitmap b, RectangleF dst, RectangleF src, float rad) {
        using (GraphicsPath p = Round(dst, rad)) { Region old = g.Clip; g.SetClip(p); g.DrawImage(b, dst, src, GraphicsUnit.Pixel); g.Clip = old; }
    }
    static void Shade(Graphics g, float y0) { using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0, y0, 96, 96 - y0), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(210, 0, 0, 0), 90f)) using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) { Region old = g.Clip; g.SetClip(p); g.FillRectangle(lb, 0, y0, 96, 96 - y0); g.Clip = old; } }
    static void Bar(Graphics g, RectangleF r, double v, Color c) {
        using (GraphicsPath p = Round(r, r.Height / 2)) using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 30, 26, 56))) g.FillPath(b, p);
        v = Math.Max(0, Math.Min(1, v)); if (v < 0.01) return; RectangleF f = new RectangleF(r.X, r.Y, r.Width * (float)v, r.Height);
        using (GraphicsPath p = Round(f, f.Height / 2)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
    }
    static void Orb(Graphics g, float cx, float cy, float r, Color c, bool on) {
        if (on) using (GraphicsPath gp = new GraphicsPath()) { gp.AddEllipse(cx - r * 1.9f, cy - r * 1.9f, r * 3.8f, r * 3.8f); using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = Color.FromArgb(150, c); pb.SurroundColors = new[] { Color.FromArgb(0, c) }; g.FillPath(pb, gp); } }
        using (SolidBrush b = new SolidBrush(on ? c : Color.FromArgb(60, 60, 70))) g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
        using (Pen p = new Pen(Color.FromArgb(on ? 220 : 90, 255, 255, 255), 1.5f)) g.DrawEllipse(p, cx - r, cy - r, r * 2, r * 2);
    }
    static Color Hex(string h) { try { return ColorTranslator.FromHtml(h.StartsWith("#") ? h : "#" + h); } catch (Exception) { return Color.Gray; } }

    // ================= HUE =================
    public static int PaintHue(Graphics g, DAction a, bool live, Color acc) {
        string op = Set(a, "op", "toggle"), target = Set(a, "target", "g-1"), val = Set(a, "value", ""), label = Set(a, "label", "");
        if (!HueNative.Paired) { Glass(g, live, acc, false); TextC(g, "Hue not paired", 11, White, 30, 20, true); TextC(g, "Room > Pair Hue", 9, acc, 52, 18, false); return 2000; }
        switch (op) {
            case "toggle": case "effect": case "alert": {
                bool on = HueNative.IsOn(target); Color[] cols = HueNative.ColorsOf(target); Glass(g, live, cols.Length > 0 && on ? cols[0] : acc, on);
                if (cols.Length <= 1) Orb(g, 48, 32, 15, cols.Length > 0 ? cols[0] : Color.Gray, on);
                else for (int i = 0; i < cols.Length; i++) { double ang = Math.PI * 2 * i / cols.Length - Math.PI / 2; Orb(g, 48 + (float)Math.Cos(ang) * 15, 32 + (float)Math.Sin(ang) * 15, 7, cols[i], on && cols[i].GetBrightness() > 0.2f); }
                string nm = label != "" ? label : HueNative.NameOf(target);
                if (op == "effect") nm = "Colour loop"; if (op == "alert") nm = "Identify";
                TextC(g, nm, 11, on ? White : Muted, 56, 18, true);
                int bp = HueNative.BriPct(target); if (op == "toggle") { if (on) Bar(g, new RectangleF(16, 78, 64, 5), bp / 100.0, cols.Length > 0 ? cols[0] : acc); else TextC(g, "off", 9, Muted, 72, 14, false); }
                return 700; }
            case "allon": case "alloff": { bool on = op == "allon"; Glass(g, live, acc, false); Orb(g, 48, 32, 14, on ? Color.FromArgb(255, 214, 160) : Color.FromArgb(60, 60, 70), on);
                TextC(g, on ? "All on" : "All off", 13, White, 56, 22, true); return 0; }
            case "bri": case "briset": { Glass(g, live, acc, false); int bp = HueNative.BriPct(target);
                string big = op == "bri" ? (val.StartsWith("-") ? "−" : "+") : val + "%"; TextC(g, big, op == "bri" ? 28 : 20, White, 8, 36, true);
                TextC(g, (label != "" ? label : HueNative.NameOf(target)), 9.5f, Muted, 46, 16, false); TextC(g, bp + "%", 11, White, 60, 16, true); Bar(g, new RectangleF(16, 78, 64, 5), bp / 100.0, acc); return 700; }
            case "color": { Color c = Hex(val); using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) { using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(5, 5, 86, 86), Color.FromArgb(255, Math.Min(255, c.R + 40), Math.Min(255, c.G + 40), Math.Min(255, c.B + 40)), Color.FromArgb(255, c.R * 2 / 3, c.G * 2 / 3, c.B * 2 / 3), 60f)) g.FillPath(lb, p);
                    using (Pen pen = new Pen(Color.FromArgb(160, 255, 255, 255), 1.2f)) g.DrawPath(pen, p); }
                TextC(g, label, 11, White, 62, 22, true); return 0; }
            case "ct": { Color c = HueNative.KelvinToRgb(double.Parse(val, CultureInfo.InvariantCulture)); using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                TextC(g, label != "" ? label : val + "K", 11.5f, Color.FromArgb(40, 30, 20), 56, 24, true); TextC(g, val + "K", 9, Color.FromArgb(90, 70, 40), 74, 14, false); return 0; }
            case "scene": { HueNative.SceneInfo si; HueNative.Scenes.TryGetValue(val, out si); Color[] cols = si != null && si.Cols != null && si.Cols.Length > 0 ? si.Cols : new[] { acc };
                using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) { Region old = g.Clip; g.SetClip(p);
                    float w = 86f / cols.Length; for (int i = 0; i < cols.Length; i++) using (SolidBrush b = new SolidBrush(cols[i])) g.FillRectangle(b, 5 + i * w, 5, w + 1, 86);
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0, 5, 96, 86), Color.FromArgb(30, 255, 255, 255), Color.FromArgb(190, 0, 0, 0), 90f)) g.FillRectangle(lb, 0, 5, 96, 86);
                    g.Clip = old; using (Pen pen = new Pen(Color.FromArgb(150, 255, 255, 255), 1.1f)) g.DrawPath(pen, p); }
                TextC(g, label != "" ? label : si != null ? si.Name : "Scene", 11.5f, White, 52, 32, true); return si != null && si.Cols == null ? 1500 : 0; }
            case "mood": case "random": { string[] pal = op == "random" ? new[] { "#FF2B6E", "#FFC15E", "#2BE7DF", "#934BFF", "#4BFF8A" } : HueNative.PaletteOf(val);
                using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) { Region old = g.Clip; g.SetClip(p);
                    for (int i = 0; i < pal.Length; i++) { Color c = Hex(pal[i]); using (GraphicsPath gp = new GraphicsPath()) { float cx = 5 + 86f * ((i * 37) % 100) / 100f, cy = 5 + 86f * ((i * 61 + 20) % 100) / 100f; gp.AddEllipse(cx - 46, cy - 46, 92, 92);
                        using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = Color.FromArgb(255, c); pb.SurroundColors = new[] { Color.FromArgb(0, c) }; g.FillPath(pb, gp); } } }
                    using (SolidBrush sh = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillRectangle(sh, 0, 0, 96, 96); g.Clip = old; using (Pen pen = new Pen(Color.FromArgb(150, 255, 255, 255), 1.1f)) g.DrawPath(pen, p); }
                TextC(g, label != "" ? label : op == "random" ? "Shuffle" : char.ToUpper(val[0]) + val.Substring(1), 12, White, 56, 26, true); return 0; }
            case "routine": case "sync": {
                string n = op == "sync" ? "sync" : val; bool on = op == "sync" ? HueNative.Sync : HueNative.Routine == n; Glass(g, live, acc, on);
                Text(g, RoutineGlyph(n), 26, on ? acc : White, new RectangleF(4, 6, 88, 42), StringAlignment.Center, false);
                TextC(g, label != "" ? label : n, 11.5f, White, 50, 20, true);
                if (on && HueNative.RoutineMinutes > 0) { double f = (DateTime.Now - HueNative.RoutineStart).TotalMinutes / HueNative.RoutineMinutes; Bar(g, new RectangleF(16, 76, 64, 5), f, acc); }
                else TextC(g, on ? "running · tap to stop" : RoutineSub(n), 8.5f, on ? acc : Muted, 70, 16, false);
                return on ? 1000 : 0; }
        }
        Glass(g, live, acc, false); TextC(g, op, 11, White, 30, 30, true); return 0;
    }
    static string RoutineGlyph(string n) { switch (n) { case "wake": return "☀"; case "winddown": return "☾"; case "movie": return "▶"; case "focus": return "◎"; case "party": return "✦"; case "candle": return "♨"; case "storm": return "ϟ"; case "circadian": return "◷"; case "goodnight": return "☽"; case "away": return "⌂"; case "sunset": return "◒"; case "sync": return "⇄"; } return "•"; }
    static string RoutineSub(string n) { switch (n) { case "wake": return "30 min sunrise"; case "winddown": return "20 min fade"; case "movie": return "dim + warm"; case "focus": return "Concentrate"; case "party": return "colour loop"; case "candle": return "flicker"; case "storm": return "lightning"; case "circadian": return "time of day"; case "goodnight": return "off + overnight"; case "away": return "all off"; case "sunset": return "2 min glow"; case "sync": return "follow PC lights"; } return ""; }

    // ================= SPOTIFY =================
    static readonly Queue<float> viz = new Queue<float>();   // media level history for the visualizer
    public static void VizPush(float v) { lock (viz) { viz.Enqueue(v); while (viz.Count > 64) viz.Dequeue(); } }
    public static int PaintSpotify(Graphics g, DAction a, bool live, Color acc, string theme) {
        string op = a.Uuid == "net.moosenet.spotify" ? Set(a, "op", "now") : a.Uuid == "net.moosenet.spotify.now" ? "now" : a.Uuid.Replace("com.barraider.spotify", "br-");
        Color ac = SpotifyNative.ArtPal.Length > 0 ? SpotifyNative.ArtPal[0] : Green;
        if (!SpotifyNative.Linked || (op == "relink")) { Glass(g, live, Green, false); Text(g, "♫", 28, Green, new RectangleF(4, 6, 88, 44), StringAlignment.Center, false);
            TextC(g, SpotifyNative.Linking ? "Approve in browser" : SpotifyNative.Linked ? "Re-link Spotify" : "Link Spotify", 11, White, 52, 20, true); TextC(g, SpotifyNative.Status, 8, acc, 70, 18, false); return 1000; }
        if (SpotifyNative.NeedsRelink && (op == "top" || op == "artists" || op == "recent" || op == "like" || op == "liked" || op == "bookmark")) { Glass(g, live, Green, false); TextC(g, "Tap Re-link", 11, White, 30, 20, true); TextC(g, "needs new permission", 8.5f, acc, 52, 16, false); return 2000; }
        Bitmap art = SpotifyNative.Art;
        switch (op) {
            case "now": case "br-playpause": case "play": {
                if (art != null) { Clip(g, art, new RectangleF(5, 5, 86, 86), new RectangleF(0, 0, art.Width, art.Height), 14); Shade(g, 40);
                    using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) using (Pen pen = new Pen(SpotifyNative.Playing ? Color.FromArgb(220, ac) : Color.FromArgb(110, 255, 255, 255), SpotifyNative.Playing ? 2.4f : 1f)) g.DrawPath(pen, p); }
                else Glass(g, live, Green, SpotifyNative.Playing);
                if (op != "now" || art == null || !SpotifyNative.Playing) { using (SolidBrush sb = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillEllipse(sb, 31, 14, 34, 34); Glyph(g, SpotifyNative.Playing ? "pause" : "play", 48, 31, 20, White); }
                TextC(g, SpotifyNative.Track == "" ? "Nothing playing" : SpotifyNative.Track, 10.5f, White, 54, 18, true); TextC(g, SpotifyNative.Artist, 9, Color.FromArgb(255, ac), 71, 15, false);
                if (StreamNative.Live && SpotifyNative.Playing && !SpotifyNative.IsSafeNow) {   // on air with music that is not stream-safe
                    using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) using (Pen pen = new Pen(Color.FromArgb(255, 255, 59, 72), 3.5f)) g.DrawPath(pen, p);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(220, 255, 59, 72))) g.FillRectangle(b, 5, 5, 86, 16); TextC(g, "⚠ NOT STREAM-SAFE", 8.5f, White, 5, 16, true); }
                return 400; }
            case "art": {   // multi-key album art wall: tx,ty of tw x th
                int tx = int.Parse(Set(a, "tx", "0")), ty = int.Parse(Set(a, "ty", "0")), tw = int.Parse(Set(a, "tw", "4")), th = int.Parse(Set(a, "th", "2"));
                Bitmap big = SpotifyNative.ArtBig;
                if (big == null) { Glass(g, live, Green, false); if (tx == 0 && ty == 0) TextC(g, "♫", 30, Green, 20, 50, false); return 2000; }
                // the wall is square art letterboxed into tw x th keys: use the centre band of the art
                float cw = big.Width / (float)tw, chh = big.Width / (float)tw; float y0 = (big.Height - chh * th) / 2;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(big, new RectangleF(0, 0, 96, 96), new RectangleF(tx * cw, y0 + ty * chh, cw, chh), GraphicsUnit.Pixel);
                if (ty == th - 1 && tx == 0) { using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0, 40, 96, 56), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(200, 0, 0, 0), 90f)) g.FillRectangle(lb, 0, 40, 96, 56); Text(g, SpotifyNative.Track, 11, White, new RectangleF(6, 54, 90, 20), StringAlignment.Near, true); Text(g, SpotifyNative.Artist, 9, Color.FromArgb(255, ac), new RectangleF(6, 72, 90, 16), StringAlignment.Near, false); }
                if (ty == th - 1 && tx == tw - 1) { double f = SpotifyNative.DurationMs > 0 ? SpotifyNative.Pos() / (double)SpotifyNative.DurationMs : 0; using (SolidBrush b = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(b, 0, 88, 96, 8); }
                if (ty == th - 1) { double f = SpotifyNative.DurationMs > 0 ? SpotifyNative.Pos() / (double)SpotifyNative.DurationMs : 0; float fx = (float)(f * tw - tx); if (fx > 0) using (SolidBrush b = new SolidBrush(ac)) g.FillRectangle(b, 0, 91, Math.Min(96, fx * 96), 5); }
                return 500; }
            case "title": case "artistname": case "albumname": { Glass(g, live, ac, false); string cap = op == "title" ? "TRACK" : op == "artistname" ? "ARTIST" : "ALBUM", v = op == "title" ? SpotifyNative.Track : op == "artistname" ? SpotifyNative.Artist : SpotifyNative.Album;
                TextC(g, cap, 8.5f, Color.FromArgb(255, ac), 10, 14, true); Text(g, v == "" ? "–" : v, 12, White, new RectangleF(7, 26, 82, 60), StringAlignment.Center, true); return 1000; }
            case "progress": { Glass(g, live, ac, false); int p = SpotifyNative.Pos(), d = Math.Max(1, SpotifyNative.DurationMs);
                TextC(g, Fmt(p), 20, White, 12, 30, true); TextC(g, "−" + Fmt(d - p), 10, Muted, 44, 16, false); Bar(g, new RectangleF(12, 68, 72, 7), p / (double)d, ac); return 250; }
            case "upnext": { Glass(g, live, ac, false); TextC(g, "UP NEXT", 8.5f, Color.FromArgb(255, ac), 10, 14, true); Text(g, SpotifyNative.UpNext == "" ? "–" : SpotifyNative.UpNext, 11, White, new RectangleF(7, 26, 82, 40), StringAlignment.Center, true); TextC(g, SpotifyNative.UpNextArtist, 9, Muted, 68, 18, false); return 1500; }
            case "next": case "prev": case "br-next": case "br-previous": case "br-prev": case "seekback": case "seekfwd": {
                Glass(g, live, ac, false); string k = op.Contains("next") ? "next" : op.Contains("prev") ? "prev" : op;
                if (k == "seekback" || k == "seekfwd") TextC(g, k == "seekfwd" ? "+15s" : "−15s", 20, White, 16, 34, true); else Glyph(g, k, 48, 34, 34, White);
                TextC(g, k == "next" ? "Next" : k == "prev" ? "Previous" : "Seek", 11, Muted, 60, 20, true); return 0; }
            case "volup": case "voldown": case "mute": case "br-volup": case "br-voldown": case "br-voltoggle": {
                string k = op.EndsWith("up") ? "volup" : op.EndsWith("down") ? "voldown" : "mute"; Glass(g, live, ac, k == "mute" && SpotifyNative.Volume == 0); Glyph(g, k, 48, 30, 32, White);
                TextC(g, SpotifyNative.Volume < 0 ? "Spotify" : SpotifyNative.Volume + "%", 12, White, 52, 18, true); Bar(g, new RectangleF(16, 76, 64, 5), Math.Max(0, SpotifyNative.Volume) / 100.0, ac); return 800; }
            case "shuffle": { bool on = SpotifyNative.Shuffle; Glass(g, live, Green, on); Text(g, "⤮", 30, on ? Green : White, new RectangleF(4, 6, 88, 44), StringAlignment.Center, false); TextC(g, on ? "Shuffle on" : "Shuffle", 11, on ? White : Muted, 56, 20, true); return 1000; }
            case "repeat": { string r = SpotifyNative.Repeat; bool on = r != "off"; Glass(g, live, Green, on); Text(g, r == "track" ? "↻¹" : "↻", 30, on ? Green : White, new RectangleF(4, 6, 88, 44), StringAlignment.Center, false); TextC(g, r == "track" ? "Repeat one" : on ? "Repeat" : "Repeat off", 11, on ? White : Muted, 56, 20, true); return 1000; }
            case "like": { bool on = SpotifyNative.Liked; Glass(g, live, Green, on); Text(g, on ? "♥" : "♡", 32, on ? Green : White, new RectangleF(4, 4, 88, 46), StringAlignment.Center, false); TextC(g, on ? "Liked" : "Like", 12, White, 56, 20, true); return 1000; }
            case "bookmark": { Glass(g, live, ac, false); Text(g, "✚", 26, White, new RectangleF(4, 8, 88, 40), StringAlignment.Center, false); TextC(g, "Deck Picks", 11.5f, White, 52, 18, true); TextC(g, "save this track", 8.5f, Muted, 70, 14, false); return 0; }
            case "device": { Glass(g, live, ac, false); Text(g, "⇆", 26, White, new RectangleF(4, 6, 88, 40), StringAlignment.Center, false); TextC(g, SpotifyNative.DeviceName == "" ? "No device" : SpotifyNative.DeviceName, 10.5f, White, 50, 20, true); TextC(g, "switch device", 8.5f, Muted, 70, 14, false); return 2000; }
            case "artist": case "album": { Glass(g, live, ac, false); if (art != null) Clip(g, art, new RectangleF(22, 10, 52, 52), new RectangleF(0, 0, art.Width, art.Height), op == "artist" ? 26 : 6);
                TextC(g, op == "artist" ? "Artist radio" : "Play album", 11, White, 62, 18, true); TextC(g, op == "artist" ? SpotifyNative.Artist : SpotifyNative.Album, 8.5f, Muted, 78, 14, false); return 2000; }
            case "slot": case "br-playplaylist": {
                SpotifyNative.Item it = op == "slot" ? SpotifyNative.Slot(Set(a, "list", "mine"), int.Parse(Set(a, "index", "0"))) : null;
                string name = it != null ? it.Name : Title(a); Bitmap img = it != null ? SpotifyNative.Image(it.Image) : null;
                if (op == "slot" && it == null) return 0;   // empty slot: canvas window
                bool cur = it != null && it.Uri == SpotifyNative.ContextUri;
                if (img != null) { Clip(g, img, new RectangleF(5, 5, 86, 86), new RectangleF(0, 0, img.Width, img.Height), 14); Shade(g, 46); }
                else { Glass(g, live, ac, false); Text(g, "♫", 24, Color.FromArgb(255, acc), new RectangleF(4, 8, 88, 36), StringAlignment.Center, false); }
                using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) using (Pen pen = new Pen(cur ? Color.FromArgb(230, Green) : Color.FromArgb(90, 255, 255, 255), cur ? 2.6f : 1f)) g.DrawPath(pen, p);
                Text(g, name, 10.5f, White, new RectangleF(7, 54, 82, 34), StringAlignment.Center, true);
                if (cur && SpotifyNative.Playing) { using (SolidBrush b = new SolidBrush(Green)) g.FillEllipse(b, 76, 12, 9, 9); }
                return img == null && it != null && it.Image != "" ? 600 : 1500; }
            case "page": case "pageinfo": { string l = Set(a, "list", "mine"); int per = int.Parse(Set(a, "per", "24")), n = SpotifyNative.ListOf(l).Count, off; SpotifyNative.Offset.TryGetValue(l, out off);
                Glass(g, live, acc, false);
                if (op == "page") { Glyph(g, Set(a, "dir", "1") == "1" ? "next" : "prev", 48, 32, 28, White); TextC(g, Set(a, "dir", "1") == "1" ? "More" : "Back", 11, Muted, 56, 18, true); }
                else { TextC(g, Set(a, "label", "Playlists"), 11.5f, White, 14, 20, true); TextC(g, n == 0 ? "loading…" : (off / per + 1) + " / " + ((n + per - 1) / per), 15, Color.FromArgb(255, acc), 38, 24, true); TextC(g, n + " total", 9, Muted, 64, 16, false); }
                return n == 0 ? 800 : 0; }
            case "top": { Glass(g, live, ac, false); string rg = Set(a, "range", "short_term"); Text(g, "★", 24, Color.FromArgb(255, acc), new RectangleF(4, 6, 88, 38), StringAlignment.Center, false);
                TextC(g, "Your top 50", 11, White, 46, 18, true); TextC(g, rg == "short_term" ? "last 4 weeks" : rg == "medium_term" ? "last 6 months" : "all time", 9, Muted, 64, 16, false); return 0; }
            case "liked": { Glass(g, live, Green, false); Text(g, "♥", 26, Green, new RectangleF(4, 6, 88, 40), StringAlignment.Center, false); TextC(g, "Liked Songs", 11.5f, White, 48, 18, true); TextC(g, "shuffled", 9, Muted, 66, 16, false); return 0; }
            case "mypick": {   // random pick from the user's own playlists: palette glow, no API call while painting
                string[] pal = HueNative.PaletteOf(Set(a, "hue", "ember"));
                using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) { Region old = g.Clip; g.SetClip(p);
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 14, 10, 18))) g.FillPath(bg, p);
                    for (int i = 0; i < pal.Length; i++) { Color c = Hex(pal[i]); using (GraphicsPath gp = new GraphicsPath()) { float cx = 5 + 86f * ((i * 37) % 100) / 100f, cy = 5 + 86f * ((i * 61 + 20) % 100) / 100f; gp.AddEllipse(cx - 50, cy - 50, 100, 100);
                        using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = Color.FromArgb(200, c); pb.SurroundColors = new[] { Color.FromArgb(0, c) }; g.FillPath(pb, gp); } } }
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0, 30, 96, 66), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(200, 0, 0, 0), 90f)) g.FillRectangle(lb, 0, 30, 96, 66);
                    g.Clip = old; using (Pen pen = new Pen(Color.FromArgb(150, 255, 255, 255), 1.1f)) g.DrawPath(pen, p); }
                string ic = Set(a, "icon", "♛"); Text(g, ic, 22, White, new RectangleF(4, 6, 88, 34), StringAlignment.Center, false);
                TextC(g, Set(a, "label", "My playlists"), 11.5f, White, 50, 22, true); TextC(g, Set(a, "sub", "random pick"), 8.5f, Color.FromArgb(230, Hex(pal[0])), 70, 14, false);
                return 0; }
            case "vibe": {
                string q = Set(a, "q", ""); string[] pal = HueNative.PaletteOf(Set(a, "hue", "neon")); List<SpotifyNative.Item> l = SpotifyNative.ListOf("search:" + q);
                Bitmap img = l.Count > 0 ? SpotifyNative.Image(l[Math.Min(int.Parse(Set(a, "pick", "0")), l.Count - 1)].Image) : null;
                using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) { Region old = g.Clip; g.SetClip(p);
                    for (int i = 0; i < pal.Length; i++) { Color c = Hex(pal[i]); using (GraphicsPath gp = new GraphicsPath()) { float cx = 5 + 86f * ((i * 37) % 100) / 100f, cy = 5 + 86f * ((i * 61 + 20) % 100) / 100f; gp.AddEllipse(cx - 50, cy - 50, 100, 100);
                        using (PathGradientBrush pb = new PathGradientBrush(gp)) { pb.CenterColor = Color.FromArgb(230, c); pb.SurroundColors = new[] { Color.FromArgb(0, c) }; g.FillPath(pb, gp); } } }
                    if (img != null) { using (System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes()) { System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix(); cm.Matrix33 = 0.55f; ia.SetColorMatrix(cm);
                        g.DrawImage(img, new Rectangle(5, 5, 86, 86), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia); } }
                    using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0, 30, 96, 66), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(200, 0, 0, 0), 90f)) g.FillRectangle(lb, 0, 30, 96, 66);
                    g.Clip = old; using (Pen pen = new Pen(Color.FromArgb(150, 255, 255, 255), 1.1f)) g.DrawPath(pen, p); }
                string ic = Set(a, "icon", ""); if (ic != "") Text(g, ic, 22, White, new RectangleF(4, 6, 88, 34), StringAlignment.Center, false);
                TextC(g, Set(a, "label", q), 11.5f, White, 50, 22, true); TextC(g, Set(a, "sub", ""), 8.5f, Color.FromArgb(230, Hex(pal[0])), 70, 14, false);
                return img == null ? 900 : 0; }
            case "safe": { bool on = SpotifyNative.SafeMode; Glass(g, live, Green, on); Text(g, "🛡", 24, on ? Green : White, new RectangleF(4, 6, 88, 38), StringAlignment.Center, false);
                TextC(g, on ? "Safe mode on" : "Safe mode off", 11, White, 48, 18, true); TextC(g, on ? "StreamBeats when live" : "your music when live", 8.5f, on ? Green : Muted, 66, 16, false);
                if (SpotifyNative.Playing) TextC(g, SpotifyNative.IsSafeNow ? "✓ playing safe" : "playing: not safe", 8, SpotifyNative.IsSafeNow ? Green : Color.FromArgb(255, 255, 90, 106), 78, 12, false); return 1000; }
            case "safeplay": { List<SpotifyNative.Item> l = SpotifyNative.ListOf("search:" + Set(a, "q", "StreamBeats lofi")); SpotifyNative.Item it = l.FirstOrDefault(x => (x.Name + " " + x.Owner).ToLowerInvariant().Contains("streambeats")) ?? l.FirstOrDefault();
                Bitmap img = it != null ? SpotifyNative.Image(it.Image) : null; bool cur = it != null && it.Uri == SpotifyNative.ContextUri;
                if (img != null) { Clip(g, img, new RectangleF(5, 5, 86, 86), new RectangleF(0, 0, img.Width, img.Height), 14); Shade(g, 40); } else Glass(g, live, Green, false);
                using (GraphicsPath p = Round(new RectangleF(5, 5, 86, 86), 14)) using (Pen pen = new Pen(cur ? Green : Color.FromArgb(120, Green), cur ? 2.8f : 1.2f)) g.DrawPath(pen, p);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(200, 20, 140, 70))) g.FillRectangle(b, 60, 8, 28, 13); Text(g, "SAFE", 7.5f, White, new RectangleF(60, 8, 28, 13), StringAlignment.Center, true);
                TextC(g, Set(a, "label", "StreamBeats"), 11.5f, White, 54, 20, true); TextC(g, it != null ? it.Name : "searching…", 8, Muted, 72, 14, false); return img == null ? 900 : 1500; }
            case "albumlights": { bool on = SpotifyNative.AlbumLights; Glass(g, live, ac, on);
                Color[] p = SpotifyNative.ArtPal; for (int i = 0; i < Math.Min(3, p.Length); i++) Orb(g, 30 + i * 18, 30, 8, p[i], on);
                TextC(g, "Album → Room", 11, White, 50, 20, true); TextC(g, on ? "lights follow art" : "tap to match lights", 8.5f, on ? ac : Muted, 70, 14, false); return 1000; }
            case "sleep": { int min = int.Parse(Set(a, "min", "30")); bool on = SpotifyNative.SleepAt != DateTime.MaxValue && Math.Abs((SpotifyNative.SleepAt - DateTime.Now).TotalMinutes - min) <= min; Glass(g, live, acc, on && SpotifyNative.SleepAt != DateTime.MaxValue);
                Text(g, "☾", 24, White, new RectangleF(4, 6, 88, 38), StringAlignment.Center, false);
                bool any = SpotifyNative.SleepAt != DateTime.MaxValue; TextC(g, min > 0 ? "Sleep " + min + "m" : "Sleep off", 11.5f, White, 46, 20, true);
                TextC(g, any ? "pausing in " + Math.Ceiling((SpotifyNative.SleepAt - DateTime.Now).TotalMinutes) + "m" : Set(a, "lights", "0") == "1" ? "+ Hue wind-down" : "pause music", 8.5f, any ? acc : Muted, 66, 16, false); return any ? 5000 : 0; }
            case "viz": { // 32-key visualizer: each key is one column slice of a scrolling level graph, coloured by the album
                int idx = int.Parse(Set(a, "index", "0")), cols = 8, col = idx % cols, row = idx / cols, rows = int.Parse(Set(a, "rows", "4"));
                float[] h; lock (viz) h = viz.ToArray(); if (h.Length == 0) return 100;
                Color[] pal = SpotifyNative.ArtPal.Length >= 3 ? SpotifyNative.ArtPal : new[] { acc, Color.FromArgb(147, 75, 255), Color.FromArgb(43, 231, 223) };
                for (int s = 0; s < 4; s++) { int hi = h.Length - 1 - ((cols - 1 - col) * 4 + (3 - s)); if (hi < 0) continue; float v = Math.Min(1, h[hi] * 1.4f);
                    float barTop = (1 - v) * rows * 96 - row * 96; float x = s * 24 + 3;
                    if (barTop < 96) { float y0 = Math.Max(0, barTop); Color c = pal[Math.Min(2, (int)((rows - 1 - row + (96 - y0) / 96f) / rows * 3))];
                        using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(x, 0, 18, 97), Color.FromArgb(255, c), Color.FromArgb(160, c), 90f)) g.FillRectangle(lb, x, y0, 18, 96 - y0);
                        if (barTop >= 0) using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, x, y0, 18, 3); } }
                if (row == 0 && col == 0) Text(g, SpotifyNative.Track, 10, White, new RectangleF(4, 4, 260, 18), StringAlignment.Near, true);
                return 60; }
        }
        Glass(g, live, ac, false); TextC(g, op, 11, White, 30, 30, true); return 0;
    }
    static string Fmt(int ms) { int s = Math.Max(0, ms / 1000); return (s / 60) + ":" + (s % 60).ToString("00"); }
    public static void Glyph(Graphics g, string kind, float cx, float cy, float s, Color c) {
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

    // ================= STREAMLABS =================
    public static int PaintStream(Graphics g, DAction a, bool live, Color acc) {
        string op = Set(a, "op", "status"); Color red = Color.FromArgb(255, 59, 72), purple = Color.FromArgb(145, 70, 255);
        if (!StreamNative.HasToken && op != "launch" && op != "overlay") { Glass(g, live, purple, false); Text(g, "◉", 24, purple, new RectangleF(4, 6, 88, 40), StringAlignment.Center, false); TextC(g, "Connect", 12, White, 48, 18, true); TextC(g, "Streamlabs", 9, Muted, 66, 14, false); return 2000; }
        switch (op) {
            case "status": {
                bool on = StreamNative.Live; Glass(g, live, on ? red : purple, on);
                if (!StreamNative.Connected) { TextC(g, System.Diagnostics.Process.GetProcessesByName("Streamlabs OBS").Length == 0 ? "Launch" : "Connecting", 12, White, 22, 20, true); TextC(g, "Streamlabs", 10, Muted, 44, 16, false); TextC(g, StreamNative.Status, 8, acc, 62, 24, false); return 1500; }
                using (SolidBrush b = new SolidBrush(on ? red : Color.FromArgb(90, 90, 100))) g.FillEllipse(b, 16, 16, 12, 12);
                Text(g, on ? "LIVE" : "OFFLINE", 13, on ? red : Muted, new RectangleF(32, 10, 60, 24), StringAlignment.Near, true);
                TextC(g, on ? Up(DateTime.Now - StreamNative.LiveSince) : "Twitch", on ? 18 : 12, White, 36, 26, true); TextC(g, StreamNative.Collection, 8.5f, Muted, 66, 16, false); return 1000; }
            case "live": { bool on = StreamNative.Live; Glass(g, live, red, on); Text(g, "◉", 26, on ? red : White, new RectangleF(4, 6, 88, 40), StringAlignment.Center, false);
                TextC(g, on ? "End stream" : "Go live", 12.5f, White, 50, 20, true); TextC(g, on ? Up(DateTime.Now - StreamNative.LiveSince) : "hold steady", 9, on ? red : Muted, 70, 14, false); return 1000; }
            case "record": { bool on = StreamNative.Recording; Glass(g, live, red, on); using (SolidBrush b = new SolidBrush(on ? red : White)) { if (on) g.FillRectangle(b, 38, 16, 20, 20); else g.FillEllipse(b, 37, 15, 22, 22); }
                TextC(g, on ? "Stop rec" : "Record", 12.5f, White, 50, 20, true); TextC(g, on ? Up(DateTime.Now - StreamNative.RecSince) : "", 9, red, 70, 14, false); return 1000; }
            case "replay": { bool on = StreamNative.ReplayOn; Glass(g, live, acc, on); Text(g, "↺", 26, on ? acc : White, new RectangleF(4, 6, 88, 40), StringAlignment.Center, false);
                TextC(g, on ? "Save replay" : "Replay buffer", 11, White, 50, 20, true); TextC(g, on ? "buffer running" : "tap to start", 8.5f, on ? acc : Muted, 70, 14, false); return 1500; }
            case "studio": { bool on = StreamNative.Studio; Glass(g, live, acc, on); Text(g, "⧉", 26, on ? acc : White, new RectangleF(4, 6, 88, 40), StringAlignment.Center, false); TextC(g, on ? "Studio on" : "Studio mode", 11.5f, White, 52, 20, true); return 1500; }
            case "transition": { Glass(g, live, acc, false); Text(g, "⇢", 28, White, new RectangleF(4, 6, 88, 40), StringAlignment.Center, false); TextC(g, "Transition", 12, White, 52, 20, true); TextC(g, "preview → live", 8.5f, Muted, 70, 14, false); return 0; }
            case "scene": { string sc = Set(a, "scene", ""); bool on = string.Equals(StreamNative.ActiveScene, sc, StringComparison.OrdinalIgnoreCase); bool exists = StreamNative.SceneList.Any(x => string.Equals(x[1], sc, StringComparison.OrdinalIgnoreCase));
                string th = sc.StartsWith("Concorde") ? "concorde" : sc.StartsWith("MSFS") ? "msfs" : sc.StartsWith("Factorio") ? "factorio" : sc.StartsWith("RimWorld") ? "rimworld" : "moosenet";
                Color tc = th == "concorde" ? Color.FromArgb(255, 179, 71) : th == "msfs" ? Color.FromArgb(43, 231, 160) : th == "factorio" ? Color.FromArgb(245, 160, 40) : th == "rimworld" ? Color.FromArgb(200, 190, 120) : purple;
                Glass(g, live, on ? red : tc, on);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(on ? 255 : 160, tc))) g.FillRectangle(b, 16, 14, 64, 4);
                string glyph = sc.Contains("Cam Off") ? "▭" : sc.Contains("Gameplay") ? "▣" : sc.Contains("Chatting") ? "☺" : sc.Contains("Starting") ? "▶" : sc.Contains("Right Back") ? "⏸" : sc.Contains("Ending") ? "■" : "◇";
                Text(g, glyph, 20, on ? White : tc, new RectangleF(4, 20, 88, 30), StringAlignment.Center, false);
                Text(g, Set(a, "label", sc), 11, exists ? White : Muted, new RectangleF(6, 50, 84, 34), StringAlignment.Center, true);
                if (on) TextC(g, StreamNative.Live ? "ON AIR" : "active", 8.5f, red, 80, 12, true); return 1000; }
            case "mute": { string src = Set(a, "source", "Mic"); bool m; StreamNative.Muted.TryGetValue(src, out m); Glass(g, live, red, m);
                Text(g, src.ToLowerInvariant().Contains("mic") ? "🎙" : "♪", 22, m ? red : White, new RectangleF(4, 8, 88, 36), StringAlignment.Center, false);
                TextC(g, Set(a, "label", src), 11, White, 50, 18, true); TextC(g, m ? "muted on stream" : "on stream", 8.5f, m ? red : Muted, 68, 14, false); return 1000; }
            case "visible": { Glass(g, live, acc, false); Text(g, "◐", 24, White, new RectangleF(4, 8, 88, 36), StringAlignment.Center, false); TextC(g, Set(a, "label", Set(a, "source", "")), 11, White, 50, 20, true); TextC(g, "show / hide", 8.5f, Muted, 70, 14, false); return 0; }
            case "collection": { string n = Set(a, "name", "MooseNet Live"); bool on = StreamNative.Collection == n; Glass(g, live, acc, on); Text(g, "▤", 22, on ? acc : White, new RectangleF(4, 8, 88, 34), StringAlignment.Center, false); Text(g, n, 10.5f, White, new RectangleF(6, 44, 84, 34), StringAlignment.Center, true); TextC(g, on ? "active" : "load", 8.5f, on ? acc : Muted, 78, 12, false); return 1500; }
            case "build": { Glass(g, live, acc, false); Text(g, "⚒", 24, White, new RectangleF(4, 8, 88, 36), StringAlignment.Center, false); TextC(g, "Build setup", 11.5f, White, 48, 20, true); TextC(g, "MooseNet Live", 8.5f, Muted, 68, 14, false); return 0; }
            case "launch": { Glass(g, live, purple, false); Text(g, "▶", 24, purple, new RectangleF(4, 8, 88, 36), StringAlignment.Center, false); TextC(g, "Streamlabs", 12, White, 50, 20, true); TextC(g, "launch app", 8.5f, Muted, 70, 14, false); return 0; }
            case "overlay": { Glass(g, live, acc, false); Text(g, "◫", 22, White, new RectangleF(4, 8, 88, 36), StringAlignment.Center, false); TextC(g, Set(a, "label", "Overlay"), 11, White, 50, 20, true); TextC(g, "preview", 8.5f, Muted, 70, 14, false); return 0; }
            case "director": { bool on = StreamNative.DirectorOn; Color am = Color.FromArgb(255, 179, 71); Glass(g, live, am, on); Text(g, on ? "✈" : "✋", 22, on ? am : White, new RectangleF(4, 6, 88, 34), StringAlignment.Center, false);
                TextC(g, on ? "Auto director" : "Manual", 11.5f, White, 48, 18, true); TextC(g, StreamNative.PhaseNow.ToUpperInvariant(), 9, am, 66, 14, true); TextC(g, StreamNative.PhaseScene.Replace("Concorde ", ""), 8, Muted, 80, 12, false); return 1000; }
            case "phase": { Dictionary<string, object> f = StreamNative.Flight(); Color am = Color.FromArgb(255, 179, 71); bool con = Convert.ToString(f.ContainsKey("connected") ? f["connected"] : false) == "True";
                Glass(g, live, am, con); TextC(g, (StreamNative.PhaseNow ?? "").ToUpperInvariant(), 11, am, 18, 16, true);
                double m = 0; object mo; if (f.TryGetValue("mach", out mo) && mo != null) m = Convert.ToDouble(mo, CultureInfo.InvariantCulture);
                TextC(g, con ? "M " + m.ToString("0.00", CultureInfo.InvariantCulture) : "sim off", con ? 17 : 12, White, 44, 26, true);
                object al; double alt = f.TryGetValue("alt_ft", out al) && al != null ? Convert.ToDouble(al, CultureInfo.InvariantCulture) : 0; TextC(g, con ? "FL" + Math.Round(alt / 100).ToString("000") : "", 9, Muted, 72, 14, false); return 1000; }
            case "concorde": { Glass(g, live, acc, false); Text(g, "⚒", 22, White, new RectangleF(4, 8, 88, 34), StringAlignment.Center, false); TextC(g, "Build show", 11.5f, White, 48, 20, true); TextC(g, "Concorde scenes", 8.5f, Muted, 68, 14, false); return 0; }
            case "simbrief": { Glass(g, live, acc, false); Text(g, "⟳", 22, White, new RectangleF(4, 8, 88, 34), StringAlignment.Center, false); TextC(g, "SimBrief", 12, White, 48, 20, true); TextC(g, "reload plan", 8.5f, Muted, 68, 14, false); return 0; }
            case "cabin": { Color am = Color.FromArgb(255, 179, 71); Glass(g, live, am, StreamNative.ActiveScene == "Concorde Cabin"); Text(g, "🥂", 22, am, new RectangleF(4, 8, 88, 34), StringAlignment.Center, false); TextC(g, "Cabin cut", 12, White, 48, 20, true); TextC(g, "interlude now", 8.5f, Muted, 68, 14, false); return 1000; }
            case "ctl": { string[] cs = StreamNative.MsfsDeckState(Set(a, "id", "")); Color am = Color.FromArgb(255, 179, 71); bool on = cs[2] == "1";
                Glass(g, live, am, on); string lb = Set(a, "label", "") != "" ? Set(a, "label", "") : cs[0];
                Text(g, lb, lb.Length > 12 ? 10f : 12f, White, new RectangleF(4, 10, 88, 46), StringAlignment.Center, true);
                TextC(g, cs[1], 9f, on ? am : Muted, 62, 18, on); return 600; }
            case "sim": { Dictionary<string, object> f = StreamNative.Flight(); Color am = Color.FromArgb(255, 179, 71); string stp = Set(a, "state", ""); string sv = "";
                object cur = f; foreach (string part in stp.Split('.')) { Dictionary<string, object> dd = cur as Dictionary<string, object>; cur = dd != null && part != "" && dd.ContainsKey(part) ? dd[part] : null; }
                if (stp != "" && cur != null) sv = Convert.ToString(cur, CultureInfo.InvariantCulture);
                bool on = sv == "True"; string sub = Set(a, "sub", "");
                if (stp.StartsWith("gsx.") && sv != "") { string[] gs = { "—", "available", "not avail.", "bypassed", "requested", "in progress", "complete" }; int gi; int.TryParse(sv, out gi); sub = gi >= 0 && gi < gs.Length ? gs[gi] : sv; on = gi == 5; }
                else if (stp == "flaps_index") sub = "position " + sv;
                Glass(g, live, am, on); Text(g, Set(a, "glyph", "●"), 22, on ? am : White, new RectangleF(4, 6, 88, 34), StringAlignment.Center, false);
                Text(g, Set(a, "label", "Sim"), 10.5f, White, new RectangleF(4, 42, 88, 30), StringAlignment.Center, true);
                TextC(g, sub != "" ? sub : (stp == "" ? "" : on ? "ON" : "off"), 8.5f, on ? am : Muted, 78, 14, on); return 700; }
            case "const": {   // a constellation readout: path into /constellation.json, optional name path, kind num|pct|lamp|bar|age
                Dictionary<string, object> cd = StreamNative.Const(); string path = Set(a, "path", ""), kind = Set(a, "kind", "num"), unit = Set(a, "unit", "");
                Color mc = ModColor(Set(a, "sec", "")); string sec = Set(a, "sec", "");
                object secObj = sec == "" ? null : StreamNative.ConstPath(cd, "sections." + sec); object v = path == "" ? null : StreamNative.ConstPath(cd, path);
                string label = Set(a, "label", ""); if (Set(a, "namepath", "") != "") { object nm = StreamNative.ConstPath(cd, Set(a, "namepath", "")); if (nm != null) label = Convert.ToString(nm, CultureInfo.InvariantCulture); }
                bool stale = false; object ts = secObj == null ? null : StreamNative.ConstPath(cd, "sections." + sec + ".ts"); DateTime tsd;
                if (ts != null && DateTime.TryParse(Convert.ToString(ts, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out tsd)) stale = (DateTime.UtcNow - tsd).TotalSeconds > 120;
                bool lampOn = false; string big = "—", sub = Set(a, "sub", "");
                if (v != null) { string sv = Convert.ToString(v, CultureInfo.InvariantCulture); double dv;
                    if (kind == "lamp") { lampOn = sv == "True" || sv == "up" || sv == "OK" || sv == "up_to_date"; big = sv == "True" ? "ON" : sv == "False" ? "off" : sv; }
                    else if (double.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) big = kind == "pct" ? Math.Round(dv) + "%" : dv >= 1000 ? (dv / 1000).ToString("0.#") + "k" : dv % 1 == 0 ? dv.ToString("0") : dv.ToString("0.0#", CultureInfo.InvariantCulture);
                    else big = sv.Length > 8 ? sv.Substring(0, 8) : sv; }
                Color edge = kind == "lamp" ? (v == null ? Muted : lampOn ? Green : Color.FromArgb(255, 90, 106)) : mc;
                Glass(g, live, edge, kind == "lamp" && lampOn);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(stale || v == null ? 90 : 230, mc))) g.FillRectangle(b, 16, 12, 64, 3);
                TextC(g, label, 9, stale ? Muted : White, 24, 14, true);
                TextC(g, v == null ? (secObj == null ? "awaiting" : "—") : big + (unit != "" && kind != "pct" ? unit : ""), v == null ? 10 : big.Length > 5 ? 15 : 20, v == null ? Muted : kind == "lamp" ? edge : White, 50, 28, true);
                if (kind == "pct" && v != null) { double dv; double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out dv);
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillRectangle(bg, 16, 72, 64, 5); using (SolidBrush fb = new SolidBrush(dv > 90 ? Color.FromArgb(255, 90, 106) : dv > 70 ? Color.FromArgb(255, 179, 71) : mc)) g.FillRectangle(fb, 16, 72, (float)(64 * Math.Min(1, dv / 100)), 5); }
                if (Set(a, "path2", "") != "") { object v2 = StreamNative.ConstPath(cd, Set(a, "path2", "")); if (v2 != null) sub = Set(a, "pre2", "") + Convert.ToString(v2, CultureInfo.InvariantCulture) + Set(a, "unit2", ""); }
                TextC(g, stale ? "stale" : sub, 8, stale ? Color.FromArgb(255, 179, 71) : Muted, 82, 12, false); return 2000; }
            case "peek": { Glass(g, live, Color.FromArgb(147, 75, 255), false); Text(g, "✦", 24, Color.FromArgb(43, 231, 223), new RectangleF(4, 6, 88, 36), StringAlignment.Center, false); TextC(g, "Show strip", 11, White, 52, 20, true); TextC(g, "constellation", 8.5f, Muted, 72, 14, false); return 0; }
            case "fit": { bool fill = Set(a, "mode", "fit") == "fill"; Glass(g, live, acc, false); Text(g, fill ? "⛶" : "▭", 22, White, new RectangleF(4, 6, 88, 34), StringAlignment.Center, false); TextC(g, fill ? "Fill 16:9" : "Fit ultrawide", 10.5f, White, 50, 20, true); TextC(g, fill ? "crop the sides" : "letterbox", 8.5f, Muted, 70, 14, false); return 0; }
            case "hdr": { Glass(g, live, Color.FromArgb(255, 179, 71), false); Text(g, "HDR", 18, Color.FromArgb(255, 179, 71), new RectangleF(4, 8, 88, 32), StringAlignment.Center, true); TextC(g, "HDR on/off", 11, White, 52, 20, true); TextC(g, "Win+Alt+B", 8.5f, Muted, 72, 14, false); return 0; }
            case "show": { string id = Set(a, "show", ""); bool run = ShowRunner.Running == id, arm = ShowRunner.Armed(id); bool ret = id == "_return"; Color am = Color.FromArgb(255, 179, 71), go = ret ? Color.FromArgb(43, 231, 223) : Color.FromArgb(61, 220, 151);
                Glass(g, live, arm || run ? am : go, arm || run); Text(g, run ? "◌" : ret ? "⟲" : "▶", 22, arm || run ? am : go, new RectangleF(4, 4, 88, 32), StringAlignment.Center, false);
                Text(g, Set(a, "label", ShowRunner.Title(id)), 10, White, new RectangleF(4, 36, 88, 30), StringAlignment.Center, true);
                TextC(g, run ? ShowRunner.Step + "/" + ShowRunner.Steps + " " + ShowRunner.StepText : arm ? "press again to run" : ShowRunner.Last != "" && ShowRunner.Last.StartsWith(ShowRunner.Title(id)) ? "done" : ret ? "back to default" : "one-press start", 7.5f, arm || run ? am : Muted, 78, 14, arm); return run || arm ? 250 : 1500; }
            case "title": { string k = Set(a, "key", ""); string[] tc = TwitchNative.TitleFor(k); Color tw = Color.FromArgb(145, 70, 255);
                Glass(g, live, tw, false); Text(g, "T", 20, tw, new RectangleF(4, 6, 88, 30), StringAlignment.Center, true); TextC(g, "Set title", 11, White, 48, 18, true);
                TextC(g, !TwitchNative.HasClient ? "connect Twitch" : !TwitchNative.Linked ? (TwitchNative.UserCode != "" ? "code " + TwitchNative.UserCode : "link Twitch") : tc == null ? "no title: " + k : tc[1], 7.5f, TwitchNative.UserCode != "" ? Color.FromArgb(255, 179, 71) : Muted, 70, 22, TwitchNative.UserCode != ""); return 1000; }
            case "twitchlink": { Color tw = Color.FromArgb(145, 70, 255); Glass(g, live, tw, TwitchNative.Linked); TextC(g, "Twitch", 12, White, 34, 20, true);
                TextC(g, TwitchNative.UserCode != "" ? "code " + TwitchNative.UserCode : TwitchNative.Linked ? "linked" : TwitchNative.HasClient ? "press to link" : "press to set up", 8.5f, TwitchNative.UserCode != "" ? Color.FromArgb(255, 179, 71) : Muted, 60, 20, TwitchNative.UserCode != ""); return 1000; }
            case "desk": { string act = Set(a, "action", ""), seat = Set(a, "seat", ""); DateTime at; bool armedNow = StreamNative.armed.TryGetValue(act + "|" + seat, out at) && (DateTime.Now - at).TotalSeconds <= 4;
                string res; StreamNative.deskResult.TryGetValue(act + "|" + seat, out res); Color am = Color.FromArgb(255, 179, 71);
                Glass(g, live, armedNow ? am : purple, armedNow); Text(g, Set(a, "glyph", "✉"), 20, armedNow ? am : White, new RectangleF(4, 6, 88, 32), StringAlignment.Center, false);
                Text(g, Set(a, "label", act), 10, White, new RectangleF(4, 40, 88, 30), StringAlignment.Center, true);
                TextC(g, armedNow ? "press again to send" : res == null || res == "arm" ? "signed request" : res, 7.5f, armedNow ? am : Muted, 80, 12, armedNow); return armedNow ? 250 : 1500; }
            case "local": { Dictionary<string, object> cd = StreamNative.Const(); object v = StreamNative.ConstPath(cd, "local.tray." + Set(a, "state", "")); bool on = v != null && Convert.ToString(v) == "1";
                Glass(g, live, acc, on); Text(g, Set(a, "glyph", "●"), 20, on ? acc : White, new RectangleF(4, 6, 88, 32), StringAlignment.Center, false); TextC(g, Set(a, "label", ""), 11, White, 52, 20, true); TextC(g, on ? "ON" : "off", 8.5f, on ? acc : Muted, 74, 14, on); return 1500; }
            case "connect": { Glass(g, live, purple, false); TextC(g, "Streamlabs", 12, White, 30, 20, true); TextC(g, StreamNative.Connected ? "connected" : "connect", 9, StreamNative.Connected ? acc : Muted, 52, 16, false); return 2000; }
        }
        Glass(g, live, acc, false); TextC(g, op, 11, White, 30, 30, true); return 0;
    }
    static Color ModColor(string sec) { switch (sec) { case "harmony": return Color.FromArgb(147, 75, 255); case "terminus": return Color.FromArgb(43, 231, 223); case "chord": return Color.FromArgb(255, 179, 71);
            case "mint": return Color.FromArgb(61, 220, 151); case "lumina": return Color.FromArgb(120, 170, 255); case "muse": return Color.FromArgb(255, 105, 180); } return Color.FromArgb(180, 180, 200); }
    static string Up(TimeSpan t) { if (t.TotalSeconds < 0) t = TimeSpan.Zero; return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes + ":" + t.Seconds.ToString("00"); }
}
