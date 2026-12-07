// MooseNet Light - canvas effects. Each effect paints a small RGB framebuffer covering the 320x200 canvas (case on the
// left, desk on the right) every frame; every LED in the rig samples the buffer at its own calibrated position. This is
// how things visibly *move*: a fish, a comet or a firework burst travels across keys, fans, RAM and GPU in one picture.
// Writing a new effect: subclass CanvasFx, override Step(dt) and paint with Fade/Dot/Line/Glow (canvas units, 320x200).
// C# 5 only (in-box csc): no $"", no ?., no expression-bodied members.
using System;
using System.Collections.Generic;

abstract class CanvasFx {
    public const int BW = 160, BH = 100;                // buffer: 2 canvas units per cell
    public float[] R = new float[BW * BH], G = new float[BW * BH], B = new float[BW * BH];
    public Rgb[] Pal = { new Rgb(0, 0, 0), new Rgb(0, 255, 128), new Rgb(144, 0, 234), new Rgb(0, 229, 255) };
    public double Speed = 0.5, T;                        // speed 0..1 from the scene; T = seconds since start
    protected Random Rnd = new Random(1206);
    public abstract void Step(double dt);
    public void Advance(double dt) { T += dt; Step(dt * (0.4 + Speed * 1.2)); }
    // ---- painting helpers (canvas units) ----
    public void Fill(Rgb c, double a) { for (int i = 0; i < R.Length; i++) { R[i] += (float)((c.R - R[i]) * a); G[i] += (float)((c.G - G[i]) * a); B[i] += (float)((c.B - B[i]) * a); } }
    public void Fade(double keep) { float k = (float)keep; for (int i = 0; i < R.Length; i++) { R[i] *= k; G[i] *= k; B[i] *= k; } }
    public void Add(int bx, int by, Rgb c, double a) {
        if (bx < 0 || by < 0 || bx >= BW || by >= BH) return; int i = by * BW + bx;
        R[i] = Math.Min(255, R[i] + (float)(c.R * a)); G[i] = Math.Min(255, G[i] + (float)(c.G * a)); B[i] = Math.Min(255, B[i] + (float)(c.B * a));
    }
    public void Glow(double x, double y, double radius, Rgb c, double a) {   // soft round blob, additive
        int r = (int)Math.Ceiling(radius / 2) + 1, cx = (int)(x / 2), cy = (int)(y / 2);
        for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++) {
            double d = Math.Sqrt((dx * 2 + cx * 2 - x) * (dx * 2 + cx * 2 - x) + (dy * 2 + cy * 2 - y) * (dy * 2 + cy * 2 - y)) / radius;
            if (d < 1) Add(cx + dx, cy + dy, c, a * (1 - d * d));
        }
    }
    public void Line(double x0, double y0, double x1, double y1, double width, Rgb c, double a) {
        // blobs every ~1/3 of the width (was every 1.5 units): same coverage, alpha scaled to keep the same total light
        double len = Math.Max(1, Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0))); double step = Math.Max(1.5, width * 0.33); int n = (int)(len / step) + 1;
        double aa = Math.Min(1, a * (len / n) / 1.5);
        for (int i = 0; i <= n; i++) { double f = i / (double)n; Glow(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, width, c, aa); }
    }
    public Rgb Sample(double x, double y) {   // bilinear
        double fx = Math.Max(0, Math.Min(BW - 1.001, x / 2)), fy = Math.Max(0, Math.Min(BH - 1.001, y / 2));
        int ix = (int)fx, iy = (int)fy; double ax = fx - ix, ay = fy - iy; int i0 = iy * BW + ix, i1 = i0 + 1, i2 = i0 + BW, i3 = i2 + 1;
        Func<float[], double> L = delegate (float[] P) { return (P[i0] * (1 - ax) + P[i1] * ax) * (1 - ay) + (P[i2] * (1 - ax) + P[i3] * ax) * ay; };
        return new Rgb((int)L(R), (int)L(G), (int)L(B));
    }
    protected Rgb Mix(Rgb a, Rgb b, double f) { return Rgb.Lerp(a, b, Math.Max(0, Math.Min(1, f))); }
    // visible ambient base: dark palette colour lifted toward the main colour, so every LED shows the scene's mood
    protected Rgb Base { get { return Mix(Pal[1], Pal[2], 0.28); } }
    protected void Ambient(double dt, double rate) { Fill(Base, Math.Min(1, rate * dt)); }
    protected double Rn() { return Rnd.NextDouble(); }

    // ---- registry: scene anim name -> effect ----
    static Dictionary<string, Func<CanvasFx>> reg;
    public static CanvasFx Create(string anim) {
        if (reg == null) {
            reg = new Dictionary<string, Func<CanvasFx>>();
            reg["aquarium"] = delegate { return new FxAquarium(); };
            reg["hyperspace"] = delegate { return new FxHyperspace(); };
            reg["fireworks"] = delegate { return new FxFireworks(); };
            reg["bubbles"] = delegate { return new FxBubbles(); };
            reg["neural"] = delegate { return new FxNeural(); };
            reg["lava"] = delegate { return new FxLava(); };
            reg["radar"] = delegate { return new FxRadar(); };
            reg["aurora"] = delegate { return new FxAurora(); };
            foreach (KeyValuePair<string, Func<CanvasFx>> kv in FxExtra.All()) reg[kv.Key] = kv.Value;   // codex-lane effects
        }
        Func<CanvasFx> f; return reg.TryGetValue(anim, out f) ? f() : null;
    }
    public static bool Has(string anim) { return Create(anim) != null; }
}

// A school of glowing fish swimming across the whole rig (left->right and back), tails leaving soft trails.
class FxAquarium : CanvasFx {
    class Fish { public double X, Y, V, Ph, Size; public int Col; }
    List<Fish> fish = new List<Fish>();
    public FxAquarium() { for (int i = 0; i < 14; i++) fish.Add(new Fish { X = Rn() * 320, Y = 8 + Rn() * 184, V = (Rn() < 0.5 ? -1 : 1) * (22 + Rn() * 30), Ph = Rn() * 6, Size = 10 + Rn() * 9, Col = 2 + i % 2 }); }
    public override void Step(double dt) {
        Fade(Math.Pow(0.08, dt)); Ambient(dt, 3);
        for (int k = 0; k < 6; k++) Glow((T * 25 + k * 57) % 360 - 20, 100 + Math.Sin(T * 0.5 + k) * 80, 28, Mix(Pal[2], Pal[3], 0.5), 0.10);   // caustic shimmer
        foreach (Fish f in fish) {
            f.X += f.V * dt; f.Y += Math.Sin(T * 1.3 + f.Ph) * 8 * dt;
            if (f.X > 340 || f.X < -20) { f.V = -f.V; f.Y = 10 + Rn() * 180; }
            double dir = Math.Sign(f.V);
            Glow(f.X, f.Y, f.Size, Pal[f.Col], 0.9);                                         // body
            Glow(f.X - dir * f.Size * 1.1, f.Y + Math.Sin(T * 8 + f.Ph) * 2, f.Size * 0.6, Pal[f.Col], 0.5);   // wagging tail
        }
    }
}
// Star streaks flying out from the centre of each half (case + desk) - warp speed.
class FxHyperspace : CanvasFx {
    class Star { public double A, D, V; public int Side; }
    List<Star> s = new List<Star>();
    public override void Step(double dt) {
        Fade(Math.Pow(0.01, dt)); Ambient(dt, 2);
        while (s.Count < 110) s.Add(new Star { A = Rn() * 6.283, D = 2 + Rn() * 10, V = 30 + Rn() * 60, Side = Rnd.Next(2) });
        for (int i = s.Count - 1; i >= 0; i--) {
            Star st = s[i]; double cx = st.Side == 0 ? 80 : 240, cy = 100; double d0 = st.D; st.D += st.V * dt * (1 + st.D / 40);
            Line(cx + Math.Cos(st.A) * d0, cy + Math.Sin(st.A) * d0 * 0.8, cx + Math.Cos(st.A) * st.D, cy + Math.Sin(st.A) * st.D * 0.8, 4.5, Mix(Pal[2], Pal[3], st.D / 120), 0.9);
            if (st.D > 170) s.RemoveAt(i);
        }
    }
}
// Rockets rise and burst into falling sparks anywhere on the rig.
class FxFireworks : CanvasFx {
    class P { public double X, Y, VX, VY, Life; public int Col; public bool Rocket; }
    List<P> ps = new List<P>(); double next;
    public override void Step(double dt) {
        Fade(Math.Pow(0.03, dt)); Ambient(dt, 1.5);
        next -= dt; if (next <= 0) { next = 0.35 + Rn() * 0.7; ps.Add(new P { X = 20 + Rn() * 280, Y = 200, VX = (Rn() - 0.5) * 20, VY = -(90 + Rn() * 50), Life = 1.2 + Rn() * 0.6, Col = 1 + Rnd.Next(3), Rocket = true }); }
        for (int i = ps.Count - 1; i >= 0; i--) {
            P p = ps[i]; p.X += p.VX * dt; p.Y += p.VY * dt; p.VY += (p.Rocket ? 30 : 45) * dt; p.Life -= dt;
            Glow(p.X, p.Y, p.Rocket ? 7 : 6, p.Rocket ? new Rgb(255, 255, 255) : Pal[p.Col], p.Rocket ? 0.8 : Math.Max(0, p.Life));
            if (p.Life <= 0) { ps.RemoveAt(i); if (p.Rocket) for (int k = 0; k < 36; k++) { double a = k / 36.0 * 6.283, v = 30 + Rn() * 40; ps.Add(new P { X = p.X, Y = p.Y, VX = Math.Cos(a) * v, VY = Math.Sin(a) * v, Life = 0.9 + Rn() * 0.6, Col = p.Col }); } }
        }
    }
}
// Bubbles of different sizes rising and wobbling up the whole rig.
class FxBubbles : CanvasFx {
    class Bb { public double X, Y, R, V, Ph; public int Col; }
    List<Bb> bs = new List<Bb>();
    public override void Step(double dt) {
        Fade(Math.Pow(0.05, dt)); Ambient(dt, 3);
        while (bs.Count < 45) bs.Add(new Bb { X = Rn() * 320, Y = 205 + Rn() * 40, R = 7 + Rn() * 11, V = 14 + Rn() * 22, Ph = Rn() * 6, Col = 2 + Rnd.Next(2) });
        for (int i = bs.Count - 1; i >= 0; i--) { Bb b = bs[i]; b.Y -= b.V * dt; double x = b.X + Math.Sin(T * 2 + b.Ph) * 4; Glow(x, b.Y, b.R, Pal[b.Col], 0.55); Glow(x - b.R * 0.3, b.Y - b.R * 0.3, b.R * 0.35, new Rgb(255, 255, 255), 0.25); if (b.Y < -15) bs.RemoveAt(i); }
    }
}
// Drifting nodes that light up the links between close neighbours; pulses run along the links.
class FxNeural : CanvasFx {
    class N { public double X, Y, VX, VY; }
    List<N> ns = new List<N>();
    public FxNeural() { for (int i = 0; i < 26; i++) ns.Add(new N { X = Rn() * 320, Y = Rn() * 200, VX = (Rn() - 0.5) * 16, VY = (Rn() - 0.5) * 12 }); }
    public override void Step(double dt) {
        Fade(Math.Pow(0.002, dt)); Ambient(dt, 4);
        foreach (N n in ns) { n.X += n.VX * dt; n.Y += n.VY * dt; if (n.X < 0 || n.X > 320) n.VX = -n.VX; if (n.Y < 0 || n.Y > 200) n.VY = -n.VY; }
        for (int i = 0; i < ns.Count; i++) for (int j = i + 1; j < ns.Count; j++) {
            double dx = ns[j].X - ns[i].X, dy = ns[j].Y - ns[i].Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 70) { Line(ns[i].X, ns[i].Y, ns[j].X, ns[j].Y, 3.5, Pal[2], 0.45 * (1 - d / 70));
                double ph = (T * 0.8 + i * 0.37 + j * 0.11) % 1.0; Glow(ns[i].X + dx * ph, ns[i].Y + dy * ph, 3, Pal[3], 0.7 * (1 - d / 60)); }
        }
        foreach (N n in ns) Glow(n.X, n.Y, 7, Pal[3], 0.9);
    }
}
// Big soft blobs that rise, sink and merge (lava lamp) across both halves.
class FxLava : CanvasFx {
    class Bl { public double X, Y, R, Ph, Sp; public int Col; }
    List<Bl> bl = new List<Bl>();
    public FxLava() { for (int i = 0; i < 8; i++) bl.Add(new Bl { X = 20 + i * 40, Y = Rn() * 200, R = 22 + Rn() * 18, Ph = Rn() * 6, Sp = 0.15 + Rn() * 0.2, Col = 2 + i % 2 }); }
    public override void Step(double dt) {
        Fill(Base, 1.0);
        foreach (Bl b in bl) { double y = 100 + Math.Sin(T * b.Sp * 2 + b.Ph) * 85; Glow(b.X + Math.Sin(T * 0.3 + b.Ph) * 10, y, b.R, Pal[b.Col], 0.8); }
    }
}
// Radar sweep on each half: a bright arm sweeps round, leaving a fading wake; blips appear when it passes.
class FxRadar : CanvasFx {
    public override void Step(double dt) {
        Fade(Math.Pow(0.25, dt)); Ambient(dt, 1.5);
        double a = T * 1.6;
        foreach (int cx in new[] { 80, 240 }) { for (int k = 0; k < 60; k++) { double d = k * 1.6; Glow(cx + Math.Cos(a) * d, 100 + Math.Sin(a) * d, 5, Pal[3], 0.5); }
            if (Rn() < dt * 3) { double ba = a - 0.2, bd = 20 + Rn() * 70; Glow(cx + Math.Cos(ba) * bd, 100 + Math.Sin(ba) * bd, 5, Pal[2], 1.0); } }
    }
}
// Aurora curtains: vertical bands that ripple sideways and shimmer up the rig.
class FxAurora : CanvasFx {
    public override void Step(double dt) {
        for (int by = 0; by < BH; by++) for (int bx = 0; bx < BW; bx++) {
            double x = bx * 2, y = by * 2;
            double w = Math.Sin(x / 23 + T * 0.7 + Math.Sin(y / 31 + T * 0.4) * 1.8) * 0.5 + 0.5;
            double band = Math.Pow(Math.Max(0, Math.Sin(x / 11 - T * 0.9 + w * 3)), 3) * (0.35 + 0.65 * (1 - y / 200.0));
            Rgb c = Mix(Base, Mix(Pal[2], Pal[3], w), 0.15 + band * 0.85); int i = by * BW + bx; R[i] = c.R; G[i] = c.G; B[i] = c.B;
        }
    }
}
