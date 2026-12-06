using System;
// A rolling waterline carries oversized foam bubbles horizontally through the rig.
class FxFoamRun : CanvasFx {
    public override void Step(double dt) { Fade(Math.Pow(.16,dt)); Fill(Pal[1],.04); for(int h=0;h<2;h++) { double baseX=h*160; for(int x=0;x<=160;x+=8) { double y=126+Math.Sin(T*1.5+(x+baseX)*.07)*10; Line(baseX+x,y,baseX+x+8,126+Math.Sin(T*1.5+(x+baseX+8)*.07)*10,4,Pal[2],.42); } for(int i=0;i<6;i++) { double x=baseX+FxMath.Wrap(T*22+i*29,160), y=117+Math.Sin(T+i)*13; Glow(x,y,5+(i%2)*2,Pal[3],.45); } } }
}
