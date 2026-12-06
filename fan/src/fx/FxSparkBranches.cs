using System;
// Brief branching electric arcs leap from each half's centre, then dissolve into darkness.
class FxSparkBranches : CanvasFx {
    double next;
    public override void Step(double dt) { Fade(Math.Pow(.035,dt)); Fill(Pal[1],.02); if(T>next) { next=T+.42+Rn()*.25; for(int h=0;h<2;h++) { double x,y; FxMath.Half(h,out x,out y); for(int b=0;b<4;b++) { double px=x,py=y,a=Rn()*6.28; for(int n=0;n<5;n++) { double nx=px+Math.Cos(a)*12,ny=py+Math.Sin(a)*12; Line(px,py,nx,ny,4,Pal[b%2==0?2:3],.9); px=nx; py=ny; a+=(Rn()-.5)*1.5; } } } } }
}
