using System;
// Expanding rings bloom at changing locations, remaining calm and widely spaced.
class FxBloomRings : CanvasFx {
    double mark; double x=80,y=100;
    public override void Step(double dt) { Fade(Math.Pow(.18,dt)); Fill(Pal[1],.025); if(T>mark+1.1) { mark=T; x=20+Rn()*280; y=20+Rn()*160; } double r=(T-mark)*42; for(int n=0;n<20;n++) { double a=n*Math.PI*2/20; Glow(x+Math.Cos(a)*r,y+Math.Sin(a)*r,3,Pal[n%2==0?2:3],.62); } }
}
