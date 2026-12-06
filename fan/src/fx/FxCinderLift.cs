using System;
using System.Collections.Generic;
// Slow glowing cinders rise and fade from the lower edge without rapid flicker.
class FxCinderLift : CanvasFx {
    class C { public double X,Y,V; } List<C> c=new List<C>();
    public override void Step(double dt) { if(c.Count==0) for(int i=0;i<34;i++) c.Add(new C { X=Rn()*320,Y=Rn()*200,V=18+Rn()*24 }); Fade(Math.Pow(.10,dt)); Fill(Pal[1],.03); foreach(C a in c) { a.Y-=a.V*dt; a.X+=Math.Sin(T+a.Y*.08)*8*dt; if(a.Y<-8) { a.Y=205; a.X=Rn()*320; } Glow(a.X,a.Y,4,Pal[2],.55); Glow(a.X,a.Y+2,2,Pal[3],.4); } }
}
