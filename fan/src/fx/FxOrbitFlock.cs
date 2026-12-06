using System;
// Small comet groups orbit independently around two half-canvas centres.
class FxOrbitFlock : CanvasFx {
    public override void Step(double dt) { Fade(Math.Pow(.13,dt)); Fill(Pal[1],.03); for(int h=0;h<2;h++) { double cx,cy; FxMath.Half(h,out cx,out cy); for(int i=0;i<7;i++) { double a=T*(.65+i*.06)+i*.9, r=23+(i%3)*13, x=cx+Math.Cos(a)*r,y=cy+Math.Sin(a)*r*.65; Line(x-Math.Cos(a)*13,y-Math.Sin(a)*9,x,y,4,Pal[2],.34); Glow(x,y,4,Pal[3],.7); } } }
}
