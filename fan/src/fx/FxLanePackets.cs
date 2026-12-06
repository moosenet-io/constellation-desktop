using System;
// Bright packets travel along horizontal and vertical hardware-like lanes, with slow pulse bursts.
class FxLanePackets : CanvasFx {
    double p;
    static readonly int[] Ys={18,54,112,158};
    public override void Step(double dt) { p+=dt*42; Fade(Math.Pow(.12,dt)); Fill(Pal[1],.03); for(int h=0;h<2;h++) for(int i=0;i<4;i++) { double x=FxMath.Wrap(p+i*72+h*28,160)+h*160; Line(x-12,Ys[i],x,Ys[i],4,Pal[2],.7); if(((int)(T*1.2+i))%5==0) Glow(x,Ys[i],9,Pal[3],.55); } }
}
