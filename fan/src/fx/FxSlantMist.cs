using System;
// Broad soft diagonal drizzle strokes descend steadily through the entire rig.
class FxSlantMist : CanvasFx {
    double fall;
    public override void Step(double dt) { fall=FxMath.Wrap(fall+dt*31,42); Fade(Math.Pow(.20,dt)); Fill(Pal[1],.04); for(int x=-25;x<345;x+=18) for(int k=0;k<5;k++) { double y=FxMath.Wrap(fall+k*42+x*.13,210)-5; Line(x,y,x-12,y+18,4,Pal[k%3==0?3:2],.32); } }
}
