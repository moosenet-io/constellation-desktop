using System;
using System.Collections.Generic;
// Colour-graded worms climb upward in broad, readable curves across both halves.
class FxClimbingWorms : CanvasFx {
    class W { public double X,Y,P; } List<W> w=new List<W>();
    public override void Step(double dt) { if(w.Count==0) for(int i=0;i<8;i++) w.Add(new W { X=20+Rn()*280,Y=Rn()*210,P=Rn()*6.28 }); Fade(Math.Pow(.14,dt)); Fill(Pal[1],.025); foreach(W a in w) { a.Y-=25*dt; if(a.Y<-24) { a.Y=222; a.X=20+Rn()*280; } for(int n=0;n<8;n++) Glow(a.X+Math.Sin(T*2+a.P+n*.5)*7,a.Y+n*5,5,n<4?Pal[2]:Pal[3],.48); } }
}
