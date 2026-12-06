using System;
// Hexagonal paths hold steady while luminous signals race along their edges.
class FxHexRelay : CanvasFx {
    public override void Step(double dt) { Fade(Math.Pow(.22,dt)); Fill(Pal[1],.025); double v=FxMath.Wrap(T*38,42); for(int ox=18;ox<320;ox+=42) for(int oy=18;oy<200;oy+=36) { for(int e=0;e<6;e++) { double a=e*Math.PI/3, b=(e+1)*Math.PI/3; Line(ox+Math.Cos(a)*16,oy+Math.Sin(a)*16,ox+Math.Cos(b)*16,oy+Math.Sin(b)*16,4,Pal[2],.16); } Glow(ox-16+v,oy,4,Pal[3],.65); } }
}
