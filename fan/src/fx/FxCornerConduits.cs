using System;
// Square conduit segments zoom diagonally and take crisp right-angle turns in each half.
class FxCornerConduits : CanvasFx {
    double z;
    public override void Step(double dt) { z=FxMath.Wrap(z+dt*.36,1); Fade(Math.Pow(.18,dt)); Fill(Pal[1],.035); for(int h=0;h<2;h++) { double cx,cy; FxMath.Half(h,out cx,out cy); for(int i=0;i<4;i++) { double s=12+(FxMath.Wrap(z+i*.25,1))*62; double q=cy-s*.45; Line(cx-s,q,cx+s,q,5,Pal[2],.55); Line(cx+s,q,cx+s,q+s,5,Pal[3],.62); } } }
}
