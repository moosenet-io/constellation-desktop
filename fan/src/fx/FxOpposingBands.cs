using System;
// Alternating broad colour bands sweep in opposite directions across the two halves.
// (codex canvasfx-tune-1207: 2 wraps per frame instead of 14)
class FxOpposingBands : CanvasFx {
    Rgb even, odd;
    void DrawHalf(int offset, double time) {
        double x = FxMath.Wrap(time * 34 - 96, 208) - 24;
        for (int i = -2; i < 5; i++) {
            Line(offset + x, 0, offset + x + 34, 200, 18, (i & 1) == 0 ? even : odd, .3);
            x += 48;
            if (x >= 184) x -= 208;
        }
    }
    public override void Step(double dt) {
        even = Pal[2]; odd = Pal[3];
        Fill(Pal[1], .11);
        DrawHalf(0, T);
        DrawHalf(160, -T);
    }
}
