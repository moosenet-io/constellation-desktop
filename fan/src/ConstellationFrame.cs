using System;using System.Drawing;using System.Drawing.Drawing2D;using System.Globalization;using System.Collections.Generic;using System.Web.Script.Serialization;using MooseNet.WidgetFrames;
partial class ConstellationApp {
 readonly FrameGate frameGate=new FrameGate();string frameUrl;readonly System.Diagnostics.Stopwatch frameClock=System.Diagnostics.Stopwatch.StartNew();
 void InitFrame(){AllowTransparency=true;BackColor=Color.FromArgb(1,2,3);TransparencyKey=BackColor;wv.DefaultBackgroundColor=Color.Transparent;}
 string PrepareFrameNavigation(string url){frameGate.Navigate(Guid.NewGuid().ToString("N"));Opacity=0;frameUrl=url+(url.Contains("?")?"&":"?")+"apw="+frameGate.Token;return frameUrl;}
 void FrameCommand(string command){if(wv==null||wv.CoreWebView2==null||frameGate.Token==null)return;wv.CoreWebView2.PostWebMessageAsString("APW1:"+new JavaScriptSerializer().Serialize(new {kind=command,token=frameGate.Token,epoch=frameGate.Epoch}));}
 static long FrameInteger(object value){if(!(value is int||value is long))throw new FormatException();long result=Convert.ToInt64(value,CultureInfo.InvariantCulture);if(result<0||result>9007199254740991L)throw new FormatException();return result;}
 bool OnFrameMessage(string message,string source){if(message==null||!message.StartsWith("APW1:",StringComparison.Ordinal))return false;
  try{if(frameUrl==null||source!=frameUrl||message.Length>262144)return true;var j=new JavaScriptSerializer{MaxJsonLength=262144,RecursionLimit=16}.Deserialize<Dictionary<string,object>>(message.Substring(5));
   string token=(string)j["token"],kind=(string)j["kind"];long sequence=FrameInteger(j["sequence"]),epoch=FrameInteger(j["epoch"]);double duration=j.ContainsKey("duration")?Convert.ToDouble(j["duration"],CultureInfo.InvariantCulture):0;
   if(!frameGate.Accept(token,sequence,epoch,kind,frameClock.Elapsed.TotalMilliseconds,duration))return true;
   if(kind=="dom")FrameCommand(wantOp>0?"open":"prepare");
   if(kind=="region"&&(Role==7||Role==8)){string region=PolygonProtocol.Region(j["polygons"]);cenPending=region;if(Role==7)ApplyRegion();else ApplyRegionW(2560);}
   Apply();
  }catch(Exception ex){Log("frame protocol rejected: "+ex.GetType().Name);}return true;
 }
 double FrameOpacity(double desired){if(Role==10)return desired;string command=frameGate.Request(desired,frameClock.Elapsed.TotalMilliseconds);
  if(command=="open"){if(!Visible){Opacity=0;Show();}FrameCommand("open");}else if(command=="close")FrameCommand("close");
  double next=frameGate.Opacity(frameClock.Elapsed.TotalMilliseconds);if(next==0&&frameGate.Hidden&&Visible)Hide();return next;
 }
 void ApplyPolygonRegion(string text,double logicalWidth){if(cenScr.IsEmpty)return;double[][] polygons;if(!PolygonProtocol.Parse(text,out polygons)){Log("region rejected: malformed coordinates");return;}
  var path=new GraphicsPath(FillMode.Winding);try{double sx=cenScr.Width/logicalWidth,sy=cenScr.Height/1440.0;
   foreach(var values in polygons){var points=new PointF[values.Length/2];for(int i=0;i<points.Length;i++)points[i]=new PointF((float)(values[i*2]*sx),(float)(values[i*2+1]*sy));double area=0;for(int i=0;i<points.Length;i++){var a=points[i];var b=points[(i+1)%points.Length];area+=a.X*b.Y-b.X*a.Y;}if(area<0)Array.Reverse(points);path.AddPolygon(points);}
   var region=new Region(path);var oldPath=cenPath;var oldRegion=Region;cenPath=path;Region=region;path=null;if(oldPath!=null)oldPath.Dispose();if(oldRegion!=null)oldRegion.Dispose();RegionAck(polygons);
  }finally{if(path!=null)path.Dispose();}
 }
}
