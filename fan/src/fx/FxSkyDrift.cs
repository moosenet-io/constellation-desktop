using System;
// Gentle cloud banks glide over a deep sky gradient from one side of the rig to the other.
// (codex canvasfx-tune-1207: gradient prepared once per palette instead of 17 lerps per frame)
class FxSkyDrift : CanvasFx {
    readonly Rgb[] gradient = new Rgb[17];
    Rgb cloud, k1, k2;
    bool ready;
    void Prepare() {
        if (ready && k1.R == Pal[1].R && k1.G == Pal[1].G && k1.B == Pal[1].B && k2.R == Pal[2].R && k2.G == Pal[2].G && k2.B == Pal[2].B && cloud.R == Pal[3].R && cloud.G == Pal[3].G && cloud.B == Pal[3].B) return;
        for (int i = 0; i < 17; i++) gradient[i] = Mix(Pal[1], Pal[2], i * 12 / 500.0);
        k1 = Pal[1]; k2 = Pal[2]; cloud = Pal[3]; ready = true;
    }
    public override void Step(double dt) {
        Fill(Pal[1], .05);
        Prepare();
        for (int i = 0; i < 17; i++) Line(0, i * 12, 320, i * 12, 12, gradient[i], .18);
        for (int i = 0; i < 10; i++) {
            double x = FxMath.Wrap(T * (8 + i % 3) + i * 43, 370) - 25;
            double y = 18 + (i % 5) * 38;
            Glow(x, y, 16, cloud, .16);
            Glow(x + 14, y + 2, 12, cloud, .15);
        }
    }
}
