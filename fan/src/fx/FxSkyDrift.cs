using System;
// Gentle cloud banks glide over a deep sky gradient from one side of the rig to the other.
class FxSkyDrift : CanvasFx {
    public override void Step(double dt) { Fill(Pal[1],.05); for(int y=0;y<200;y+=12) Line(0,y,320,y,12,Mix(Pal[1],Pal[2],y/500.0),.18); for(int i=0;i<10;i++) { double x=FxMath.Wrap(T*(8+i%3)+i*43,370)-25, y=18+(i%5)*38; Glow(x,y,16,Pal[3],.16); Glow(x+14,y+2,12,Pal[3],.15); } }
}
