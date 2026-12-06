using System;
// Soft colour blobs advect along curving currents like drifting wet ink.
class FxInkCurrent : CanvasFx {
    public override void Step(double dt) { Fade(Math.Pow(.12,dt)); Fill(Pal[1],.05); for(int i=0;i<13;i++) { double x=FxMath.Wrap(T*(11+i%4)+i*37,360)-20, y=100+Math.Sin(T*.7+i*1.9)*58+Math.Sin(x*.04+T)*15; Glow(x,y,13,Pal[i%2==0?2:3],.18); Glow(x+8,y-5,8,Pal[3],.13); } }
}
