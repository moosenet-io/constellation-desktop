// Deck canvas prototype (operator 2026-12-09, theme spec 7.7): gadgets live only on FREE keys (no function on the
// current page) and use the gaps between keys as part of the design. First gadget: the BUILD GAUGE.
//   - region: the longest horizontal run of free keys on the page (bottom row preferred), 3..5 keys, centred in the run
//   - each key is one segment; the gap between keys is the division between segments (negative space)
//   - one continuous rail runs through every segment at the same height, so it reads as one instrument across gaps
//   - data: Terminus build door (sections.terminus.door): running = solid mint segments, queued = amber outlines
//   - presence: on wake the segments light up one after another (~1.4 s); after 90 s idle the gauge dims to a quiet rail
// Restraint: one gadget per page; functional keys are never drawn over; pages without 3 free keys in a row show nothing.
// Setting (state\light.txt): deck_gadget=build (default) | off
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;

static class DeckGadget {
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO p);
    [DllImport("kernel32.dll")] static extern uint GetTickCount();

    const int Cols = 8;
    static readonly Color Mint = Color.FromArgb(124, 245, 196), Amber = Color.FromArgb(255, 181, 71), Ink = Color.FromArgb(245, 243, 255),
                          Quiet = Color.FromArgb(185, 182, 205), Rail = Color.FromArgb(74, 69, 112);
    static int[] region = new int[0];             // key indices left -> right
    static string pageId = null;
    static int running = 0, queued = 0; static bool haveData = false;
    static float prog = 0f; static DateTime lastTick = DateTime.Now, lastData = DateTime.MinValue, lastCfg = DateTime.MinValue, lastPaint = DateTime.MinValue;
    static bool enabled = true; static int lingerS = 90;

    public static bool Owns(int key) { return Array.IndexOf(region, key) >= 0; }
    public static int[] Keys { get { return region; } }

    // called each loop with the current page's free-key mask; returns true when the region changed
    public static bool SetPage(string id, bool[] free) {
        if (id == pageId) return false;
        pageId = id;
        int[] best = new int[0];
        for (int r = 3; r >= 0; r--) {                         // bottom row first
            int c = 0;
            while (c < Cols) {
                if (!free[r * Cols + c]) { c++; continue; }
                int s = c; while (c < Cols && free[r * Cols + c]) c++;
                int len = c - s;
                if (len >= 3 && len > best.Length) {
                    int n = Math.Min(5, len), start = s + (len - n) / 2;
                    best = new int[n]; for (int i = 0; i < n; i++) best[i] = r * Cols + start + i;
                }
            }
            if (best.Length >= 5) break;
        }
        region = best; prog = 0f; return true;
    }

    static double IdleSeconds() {
        LASTINPUTINFO li = new LASTINPUTINFO(); li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
        if (!GetLastInputInfo(ref li)) return 0; return unchecked(GetTickCount() - li.dwTime) / 1000.0;
    }
    static int Num(object o) { try { return o == null ? 0 : (int)Math.Round(Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture)); } catch (Exception) { return 0; } }

    // returns true when the gauge keys need redrawing (data changed or animating; ~12 fps cap)
    public static bool Tick(string root, bool night) {
        if ((DateTime.Now - lastCfg).TotalSeconds > 2) { lastCfg = DateTime.Now;
            try { foreach (string l in File.ReadAllLines(Path.Combine(root, "state", "light.txt"))) if (l.StartsWith("deck_gadget=")) enabled = l.Substring(12).Trim() != "off"; } catch (Exception) { } }
        if (region.Length == 0) return false;
        bool changed = false;
        if ((DateTime.Now - lastData).TotalSeconds > 5) { lastData = DateTime.Now;
            try { Dictionary<string, object> c = StreamNative.Const();
                  int rn = Num(StreamNative.ConstPath(c, "sections.terminus.door.running")), q = Num(StreamNative.ConstPath(c, "sections.terminus.door.queued"));
                  bool hd = StreamNative.ConstPath(c, "sections.terminus.door") != null;
                  if (rn != running || q != queued || hd != haveData) { running = rn; queued = q; haveData = hd; changed = true; } } catch (Exception) { } }
        DateTime now = DateTime.Now; float dt = (float)(now - lastTick).TotalMilliseconds; lastTick = now;
        float target = (enabled && !night && IdleSeconds() < lingerS) ? 1f : 0f, before = prog;
        if (prog < target) prog = Math.Min(target, prog + dt / 1400f); else if (prog > target) prog = Math.Max(target, prog - dt / 1400f);
        if (prog != before) { bool ends = prog == 0f || prog == 1f; if (ends || (now - lastPaint).TotalMilliseconds >= 80) changed = true; }
        if (changed) lastPaint = now;
        return changed;
    }

    // paint segment `key` of the gauge (only called for free keys)
    public static void Paint(Graphics g, int key) {
        int i = Array.IndexOf(region, key); if (i < 0 || !enabled) return;
        int n = region.Length;
        SmoothingMode sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        // presence: segments appear in order; idle leaves only a faint rail
        float appear = Math.Max(0f, Math.Min(1f, prog * (n + 1) - i));
        // the rail: same height on every key, so it reads as one line passing behind the gaps
        int railY = 78;
        using (Pen rail = new Pen(Color.FromArgb((int)(70 + 110 * prog), Rail), 2f)) g.DrawLine(rail, i == 0 ? 14 : 0, railY, i == n - 1 ? 82 : 96, railY);
        if (i == 0) using (SolidBrush cap = new SolidBrush(Color.FromArgb((int)(90 + 120 * prog), Rail))) g.FillEllipse(cap, 9, railY - 4, 8, 8);
        if (i == n - 1) using (SolidBrush cap = new SolidBrush(Color.FromArgb((int)(90 + 120 * prog), Rail))) g.FillEllipse(cap, 79, railY - 4, 8, 8);
        if (appear > 0f) {
            // the segment: a capsule standing on the rail
            RectangleF seg = new RectangleF(30, 18, 36, 56);
            int state = i < running ? 2 : (i < running + queued ? 1 : 0);
            int a = (int)(255 * appear);
            using (GraphicsPath cp = Capsule(seg)) {
                using (SolidBrush glass = new SolidBrush(Color.FromArgb((int)(150 * appear), 11, 9, 24))) g.FillPath(glass, cp);
                if (state == 2) {
                    using (LinearGradientBrush fill = new LinearGradientBrush(seg, Color.FromArgb(a, Mint), Color.FromArgb(a, 40, 150, 120), 90f)) g.FillPath(fill, cp);
                    using (Pen glow = new Pen(Color.FromArgb((int)(90 * appear), Mint), 5f)) g.DrawPath(glow, cp);
                } else if (state == 1) {
                    using (Pen q = new Pen(Color.FromArgb(a, Amber), 2.2f)) g.DrawPath(q, cp);
                } else {
                    using (Pen e = new Pen(Color.FromArgb((int)(140 * appear), Rail), 1.6f)) g.DrawPath(e, cp);
                }
            }
            // captions, small and only at the ends
            using (Font f = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel)) {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center };
                if (i == 0) using (SolidBrush b = new SolidBrush(Color.FromArgb(a, Quiet))) g.DrawString("BUILD", f, b, new RectangleF(0, 82, 96, 14), sf);
                if (i == n - 1) {
                    string t = !haveData ? "no data" : (running == 0 && queued == 0 ? "idle" : running + " run" + (queued > 0 ? " · " + queued + " q" : ""));
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(a, running > 0 ? Mint : Quiet))) g.DrawString(t, f, b, new RectangleF(0, 82, 96, 14), sf);
                }
            }
        }
        g.SmoothingMode = sm;
    }

    static GraphicsPath Capsule(RectangleF r) {
        GraphicsPath p = new GraphicsPath(); float d = r.Width;
        p.AddArc(r.X, r.Y, d, d, 180, 180); p.AddArc(r.X, r.Bottom - d, d, d, 0, 180); p.CloseFigure(); return p;
    }
}
