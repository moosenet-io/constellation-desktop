// Deck frame prototype (operator 2026-12-09, theme spec 7.7): the theme's frame continues onto the Stream Deck XL.
// Kept deliberately quiet ("the key is to not over-do it"):
//   - a thin wood band on the OUTSIDE of the 8x4 key grid only; inner keys stay clean
//   - left and right sides run full height; top and bottom runs start at the outer corners and stop after
//     three keys with a small carved knot, leaving the middle of the Deck clean (echoes the screen WRAP)
//   - grain runs continuously across keys (the gaps are treated like bezels)
//   - presence: the frame GROWS in from the outer corners on first input and retires after 90 s idle,
//     the same timing as the screen frame (spec 7.5); the overnight page never shows it
// Setting (state\light.txt): deck_frame=wood (default) | off ; deck_frame_linger=<seconds>
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;

static class DeckFrame {
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO p);
    [DllImport("kernel32.dll")] static extern uint GetTickCount();

    const int Cols = 8, Rows = 4, K = 96, Gap = 26;          // key face px; gap treated as ~26 px of world
    const int Band = 9;                                     // frame band inside the key face (px)
    const int RunKeys = 3;                                  // top/bottom runs cover 3 keys from each corner
    const float BuildMs = 1400f, RetireMs = 1400f;
    public static readonly int[] Perimeter;
    static float prog = 0f; static DateTime lastTick = DateTime.Now, lastPaint = DateTime.MinValue, lastCfg = DateTime.MinValue;
    static bool enabled = true; static int lingerS = 90;
    static Bitmap grainH;                                    // procedural walnut strip, grain along X

    static DeckFrame() {
        System.Collections.Generic.List<int> p = new System.Collections.Generic.List<int>();
        for (int k = 0; k < Cols * Rows; k++) { int r = k / Cols, c = k % Cols; if (r == 0 || r == Rows - 1 || c == 0 || c == Cols - 1) p.Add(k); }
        Perimeter = p.ToArray();
        grainH = MakeGrain(2048, Band * 4);
    }

    static double IdleSeconds() {
        LASTINPUTINFO li = new LASTINPUTINFO(); li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
        if (!GetLastInputInfo(ref li)) return 0;
        return unchecked(GetTickCount() - li.dwTime) / 1000.0;
    }

    static void ReadCfg(string root) {
        if ((DateTime.Now - lastCfg).TotalSeconds < 2) return; lastCfg = DateTime.Now;
        try { foreach (string l in File.ReadAllLines(Path.Combine(root, "state", "light.txt"))) {
                if (l.StartsWith("deck_frame=")) enabled = l.Substring(11).Trim() != "off";
                if (l.StartsWith("deck_frame_linger=")) { int v; if (int.TryParse(l.Substring(18).Trim(), out v) && v >= 5) lingerS = v; } } } catch (Exception) { }
    }

    // advance the grow/retire animation; true = perimeter keys need redrawing (throttled to ~12 fps on the Deck)
    public static bool Tick(string root, bool night) {
        ReadCfg(root);
        DateTime now = DateTime.Now; float dt = (float)(now - lastTick).TotalMilliseconds; lastTick = now;
        float target = (enabled && !night && IdleSeconds() < lingerS) ? 1f : 0f;
        float before = prog;
        if (prog < target) prog = Math.Min(target, prog + dt / BuildMs);
        else if (prog > target) prog = Math.Max(target, prog - dt / RetireMs);
        if (prog == before) return false;
        bool ends = prog == 0f || prog == 1f;
        if (!ends && (now - lastPaint).TotalMilliseconds < 80) return false;
        lastPaint = now; return true;
    }

    static float Ease(float t) { t = Math.Max(0f, Math.Min(1f, t)); return t * t * (3f - 2f * t); }

    // Paint this key's part of the frame (called last in Render, before the image is rotated for the Deck).
    public static void Paint(Graphics g, int key) {
        if (prog <= 0f || key < 0) return;
        int r = key / Cols, c = key % Cols; float p = Ease(prog);
        int pitch = K + Gap;
        float gridW = Cols * pitch - Gap, gridH = Rows * pitch - Gap;
        float kx = c * pitch, ky = r * pitch;                // this key's origin in deck-world px
        SmoothingMode sm = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        // sides: full height, growing from the top and bottom corners toward the middle
        float sideReach = gridH / 2f * p;
        if (c == 0) Side(g, true, kx, ky, gridH, sideReach);
        if (c == Cols - 1) Side(g, false, kx, ky, gridH, sideReach);
        // top/bottom runs: from each outer corner, RunKeys keys long, ending in a knot
        float runLen = RunKeys * pitch - Gap - 6;
        float reach = runLen * p;
        if (r == 0) Run(g, true, kx, ky, gridW, reach, runLen);
        if (r == Rows - 1) Run(g, false, kx, ky, gridW, reach, runLen);
        g.SmoothingMode = sm;
    }

    static void Side(Graphics g, bool left, float kx, float ky, float gridH, float reach) {
        float x = left ? 0 : K - Band;
        // visible where the distance to the nearer outer corner (top or bottom of the grid) is within reach
        float y0 = Math.Max(0, Math.Min(K, 0 - ky + reach)), y1 = Math.Max(0, Math.Min(K, gridH - reach - ky));
        if (y0 > 0) Strip(g, new RectangleF(x, 0, Band, y0), true, ky, left);
        if (y1 < K) Strip(g, new RectangleF(x, y1, Band, K - y1), true, ky, left);
    }

    static void Run(Graphics g, bool top, float kx, float ky, float gridW, float reach, float runLen) {
        float y = top ? 0 : K - Band;
        // left run: x in [0, reach]; right run: x in [gridW - reach, gridW] (deck-world px)
        Seg(g, kx, y, 0, reach, top);
        Seg(g, kx, y, gridW - reach, gridW, top);
        // carved knot where a fully grown run ends
        if (reach >= runLen - 0.5f) { Knot(g, runLen - kx, y + Band / 2f, top); Knot(g, gridW - runLen - kx, y + Band / 2f, top); }
    }

    static void Seg(Graphics g, float kx, float y, float wx0, float wx1, bool top) {
        float a = Math.Max(0, wx0 - kx), b = Math.Min(K, wx1 - kx);
        if (b <= a) return;
        // mitre at the outer corners: the run yields to the side band in the first/last Band px of the grid
        Strip(g, new RectangleF(a, y, b - a, Band), false, kx, top);
    }

    static void Knot(Graphics g, float cx, float cy, bool top) {
        if (cx < -8 || cx > K + 8) return;
        float rr = Band * 0.78f;
        using (GraphicsPath gp = new GraphicsPath()) { gp.AddEllipse(cx - rr, cy - rr, rr * 2, rr * 2);
            using (PathGradientBrush br = new PathGradientBrush(gp)) { br.CenterColor = Color.FromArgb(255, 132, 88, 50); br.SurroundColors = new[] { Color.FromArgb(255, 58, 34, 18) };
                br.CenterPoint = new PointF(cx - rr * 0.3f, cy - rr * 0.35f); g.FillPath(br, gp); } }
        using (Pen hl = new Pen(Color.FromArgb(120, 255, 214, 160), 1f)) g.DrawArc(hl, cx - rr + 1, cy - rr + 1, rr * 2 - 2, rr * 2 - 2, 200, 100);
        using (Pen rim = new Pen(Color.FromArgb(160, 20, 12, 6), 1f)) g.DrawEllipse(rim, cx - rr, cy - rr, rr * 2, rr * 2);
    }

    // a piece of the moulded wood band; grain continues across keys (offset by the key's world position)
    static void Strip(Graphics g, RectangleF rc, bool vertical, float worldOff, bool outerFirst) {
        if (rc.Width <= 0 || rc.Height <= 0) return;
        using (TextureBrush tb = new TextureBrush(grainH, WrapMode.Tile)) {
            if (vertical) { tb.RotateTransform(90); tb.TranslateTransform(0, -worldOff, MatrixOrder.Append); }
            else tb.TranslateTransform(-worldOff, 0, MatrixOrder.Append);
            g.FillRectangle(tb, rc);
        }
        // moulding light: outer rim catch, a bead, and a soft shadow cast onto the key face
        Color lit = Color.FromArgb(90, 255, 210, 150), dark = Color.FromArgb(150, 12, 7, 4);
        using (Pen bead = new Pen(lit, 1f)) using (Pen sh = new Pen(dark, 1.4f)) {
            if (vertical) {
                float xo = outerFirst ? rc.Left : rc.Right - 1, xb = outerFirst ? rc.Left + Band * 0.42f : rc.Right - Band * 0.42f, xi = outerFirst ? rc.Right : rc.Left;
                g.DrawLine(bead, xo, rc.Top, xo, rc.Bottom); g.DrawLine(bead, xb, rc.Top, xb, rc.Bottom);
                g.DrawLine(sh, xi, rc.Top, xi, rc.Bottom);
                using (LinearGradientBrush cast = new LinearGradientBrush(new PointF(xi, 0), new PointF(outerFirst ? xi + 6 : xi - 6, 0), Color.FromArgb(110, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)))
                    g.FillRectangle(cast, outerFirst ? xi : xi - 6, rc.Top, 6, rc.Height);
            } else {
                float yo = outerFirst ? rc.Top : rc.Bottom - 1, yb = outerFirst ? rc.Top + Band * 0.42f : rc.Bottom - Band * 0.42f, yi = outerFirst ? rc.Bottom : rc.Top;
                g.DrawLine(bead, rc.Left, yo, rc.Right, yo); g.DrawLine(bead, rc.Left, yb, rc.Right, yb);
                g.DrawLine(sh, rc.Left, yi, rc.Right, yi);
                using (LinearGradientBrush cast = new LinearGradientBrush(new PointF(0, yi), new PointF(0, outerFirst ? yi + 6 : yi - 6), Color.FromArgb(110, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)))
                    g.FillRectangle(cast, rc.Left, outerFirst ? yi : yi - 6, rc.Width, 6);
            }
        }
    }

    // walnut: grain lines run along X, gently warped; deterministic (seeded)
    static Bitmap MakeGrain(int w, int h) {
        Bitmap b = new Bitmap(w, h);
        Random rnd = new Random(1209);
        double[] warp = new double[w / 64 + 3]; for (int i = 0; i < warp.Length; i++) warp[i] = rnd.NextDouble();
        for (int x = 0; x < w; x++) {
            double f = x / 64.0; int i0 = (int)f; double t = f - i0; t = t * t * (3 - 2 * t);
            double wv = warp[i0] * (1 - t) + warp[i0 + 1] * t;
            for (int y = 0; y < h; y++) {
                double across = (double)y / h;
                double gline = 0.5 + 0.5 * Math.Sin((across * 2.4 + wv * 1.3) * Math.PI * 2 + Math.Sin(x * 0.011) * 0.6);
                double pore = ((x * 7919 + y * 104729) % 97) / 97.0;
                double v = 0.55 * gline + 0.12 * pore;
                int rr = (int)(52 + 60 * v), gg = (int)(30 + 38 * v), bb = (int)(16 + 20 * v);
                b.SetPixel(x, y, Color.FromArgb(255, rr, gg, bb));
            }
        }
        return b;
    }
}
