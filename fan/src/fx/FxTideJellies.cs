using System;
// Translucent sea creatures drift across both canvas halves with flowing tentacles.
class FxTideJellies : CanvasFx {
    class Jelly { public double X,Y,P; }
    System.Collections.Generic.List<Jelly> j = new System.Collections.Generic.List<Jelly>();
    public override void Step(double dt) { if(j.Count==0) for(int i=0;i<6;i++) j.Add(new Jelly { X=Rn()*320,Y=25+Rn()*145,P=Rn()*6.28 }); Fade(Math.Pow(.08,dt)); Fill(Pal[1],.025); foreach(Jelly a in j) { a.X=FxMath.Wrap(a.X+(13+8*Math.Sin(a.P))*dt,340)-10; double y=a.Y+Math.Sin(T*.8+a.P)*12; Glow(a.X,y,9,Pal[2],.55); for(int k=-2;k<=2;k++) Line(a.X+k*3,y+4,a.X+k*4,y+18+Math.Sin(T*3+a.P+k)*5,4,Pal[3],.38); } }
}
