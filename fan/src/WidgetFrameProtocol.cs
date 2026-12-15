using System;using System.Collections.Generic;using System.Globalization;using System.Linq;using System.Web.Script.Serialization;
namespace MooseNet.WidgetFrames {
 public sealed class FrameGate {
  public string Token {get;private set;} public long Epoch {get;private set;} public bool Painted {get;private set;} public bool Closing {get;private set;} public bool Hidden {get;private set;}
  double wanted,held,deadline,closeAt;long sequence=-1;
  public void Navigate(string token){Token=token;Epoch=0;Painted=false;Closing=false;Hidden=false;wanted=held=0;sequence=-1;}
  public string Request(double opacity,double now){if(double.IsNaN(opacity)||double.IsInfinity(opacity))opacity=0;opacity=Math.Max(0,Math.Min(.996,opacity));bool open=opacity>0,was=wanted>0;wanted=opacity;
   if(open&&!was){Epoch++;Painted=false;Closing=false;Hidden=false;return "open";}
   if(!open&&was){Epoch++;Closing=true;closeAt=now;deadline=now+4000;return "close";}return null;}
  public bool Accept(string token,long serial,long epoch,string kind,double now,double duration){if(token!=Token||serial<=sequence||serial<0||serial>9007199254740991L||epoch<0||epoch>9007199254740991L||double.IsNaN(duration)||double.IsInfinity(duration)||double.IsNaN(now)||double.IsInfinity(now))return false;if(kind!="dom"&&epoch!=Epoch)return false;sequence=serial;
   if(kind=="paint"){Painted=true;return true;}
   if(kind=="closing"&&Closing){deadline=Math.Min(closeAt+10000,now+Math.Max(0,Math.Min(9750,duration))+250);return true;}
   if(kind=="closed"&&Closing){Closing=false;Hidden=true;return true;}return kind=="dom"||kind=="region";
  }
  public double Opacity(double now){if(Closing&&now>=deadline){Closing=false;Hidden=true;}if(Hidden)return 0;if(Closing)return held;if(!Painted)return 0;held=wanted;return wanted;}
 }
 public static class PolygonProtocol {
  public static bool Parse(string text,out double[][] polygons){polygons=null;if(text==null||text.Length>262144)return false;var result=new List<double[]>();int total=0,coordinates=0;
   foreach(string poly in text.Split(';')){if(poly.Length==0)continue;string[] parts=poly.Split(',');if(parts.Length<6||parts.Length%2!=0||parts.Length>2048||++total>256||(coordinates+=parts.Length)>32768)return false;var values=new double[parts.Length];
    for(int i=0;i<parts.Length;i++)if(!double.TryParse(parts[i],NumberStyles.Float,CultureInfo.InvariantCulture,out values[i])||double.IsNaN(values[i])||double.IsInfinity(values[i])||values[i]< -16384||values[i]>32768)return false;result.Add(values);}
   polygons=result.ToArray();return true;
  }
  public static string Region(object raw){var arrays=raw as System.Collections.ArrayList;if(arrays==null||arrays.Count>256)throw new FormatException();var output=new List<string>();foreach(object a in arrays){var points=a as System.Collections.ArrayList;if(points==null||points.Count<3||points.Count>1024)throw new FormatException();var values=new List<string>();foreach(object p in points){var xy=p as System.Collections.ArrayList;if(xy==null||xy.Count!=2)throw new FormatException();foreach(object n in xy){if(!(n is int||n is long||n is double||n is decimal))throw new FormatException();values.Add(Convert.ToDouble(n,CultureInfo.InvariantCulture).ToString("R",CultureInfo.InvariantCulture));}}output.Add(string.Join(",",values));}string text=string.Join(";",output);double[][] checkedValues;if(!Parse(text,out checkedValues))throw new FormatException();return text;}
 }
}
