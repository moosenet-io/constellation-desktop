using System;
// Paired dark vortices pull spiral arms around the two major canvas regions.
class FxTwinVortex : CanvasFx {
    public override void Step(double dt) { Fade(Math.Pow(.11,dt)); Fill(Pal[1],.04); for(int h=0;h<2;h++) { double cx,cy; FxMath.Half(h,out cx,out cy); Glow(cx,cy,13,Pal[1],.9); for(int arm=0;arm<3;arm++) for(int n=0;n<18;n++) { double r=12+n*3.4, a=T*1.35+arm*2.09+n*.42; Glow(cx+Math.Cos(a)*r,cy+Math.Sin(a)*r,3.2,arm%2==0?Pal[2]:Pal[3],.55); } } }
}
