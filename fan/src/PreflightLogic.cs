// Pure, no SimConnect, devices, processes or state I/O.
using System;
namespace MooseNet.Meridian.Preflight {
 public sealed class TakeoffGate {
  DateTime armedAt=DateTime.MinValue, previousAt=DateTime.MinValue, inhibitUntil=DateTime.MinValue;
  double lat=double.NaN,lon; bool fired;
  public void Reset(){armedAt=previousAt=DateTime.MinValue;lat=double.NaN;fired=false;}
  public void Loading(DateTime now){Reset();inhibitUntil=now.AddSeconds(15);}
  public bool Update(DateTime now,bool ground,double agl,double ias,double la,double lo){
   bool valid=!(double.IsNaN(la)||double.IsNaN(lo)||double.IsInfinity(la)||double.IsInfinity(lo))&&Math.Abs(la)<=90&&Math.Abs(lo)<=180;
   double dt=previousAt==DateTime.MinValue?0:(now-previousAt).TotalSeconds;
   double jump=double.IsNaN(lat)?0:Distance(lat,lon,la,lo);
   bool discontinuity=dt<=0||dt>5||jump>Math.Max(0.5,dt*0.3);
   previousAt=now;lat=la;lon=lo;
   if(!valid||Math.Abs(la)+Math.Abs(lo)<.001||discontinuity){armedAt=DateTime.MinValue;if(jump>1)inhibitUntil=now.AddSeconds(15);return false;}
   if(ground){armedAt=DateTime.MinValue;fired=false;return false;}
   if(fired||now<inhibitUntil||double.IsNaN(agl)||double.IsInfinity(agl)||double.IsNaN(ias)||double.IsInfinity(ias)||agl<=50||ias<=80){armedAt=DateTime.MinValue;return false;}
   if(armedAt==DateTime.MinValue){armedAt=now;return false;}
   if((now-armedAt).TotalSeconds<3)return false;
   fired=true;return true;
  }
  static double Distance(double a,double b,double c,double d){
   double r=Math.PI/180,x=Math.Sin((c-a)*r/2),y=Math.Sin((d-b)*r/2),h=x*x+Math.Cos(a*r)*Math.Cos(c*r)*y*y;
   return 3440.065*2*Math.Asin(Math.Sqrt(Math.Min(1,h)));
  }
 }
}
