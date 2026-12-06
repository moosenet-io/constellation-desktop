using System;
// Alternating broad colour bands sweep in opposite directions across the two halves.
class FxOpposingBands : CanvasFx {
    public override void Step(double dt) { Fill(Pal[1],.11); for(int h=0;h<2;h++) for(int i=-2;i<5;i++) { double x=h*160+FxMath.Wrap((h==0?1:-1)*T*34+i*48,208)-24; Line(x,0,x+34,200,18,i%2==0?Pal[2]:Pal[3],.3); } }
}
