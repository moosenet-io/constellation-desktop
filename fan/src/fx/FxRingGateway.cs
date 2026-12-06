using System;
// Concentric portal rings zoom outward from both half-canvas centres in measured pulses.
class FxRingGateway : CanvasFx {
    public override void Step(double dt) { Fade(Math.Pow(.17,dt)); Fill(Pal[1],.035); for(int h=0;h<2;h++) { double cx,cy; FxMath.Half(h,out cx,out cy); for(int q=0;q<5;q++) { double r=12+FxMath.Wrap(T*24+q*18,90); for(int n=0;n<24;n++) { double a=n*Math.PI*2/24; Glow(cx+Math.Cos(a)*r,cy+Math.Sin(a)*r*.62,3,Pal[q%2==0?2:3],.48); } } } }
}
