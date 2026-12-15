using System;using System.IO;using System.Collections.Generic;
static partial class FlightLink {
 static DateTime integrationFlagsAt=DateTime.MinValue;
 static Dictionary<string,string> integrationFlags=new Dictionary<string,string>(StringComparer.Ordinal);
 // One bounded, fail-closed config observation per second; no timers, process or file writes.
 static bool FlightIntegrationEnabled(string key) {
  DateTime now=DateTime.UtcNow;
  if(now<integrationFlagsAt || (now-integrationFlagsAt).TotalSeconds>=1) {
   integrationFlagsAt=now;var next=new Dictionary<string,string>(StringComparer.Ordinal);
   try {string path=Path.Combine(State,"constellation.ini");if(new FileInfo(path).Length<=262144)
    foreach(string line in File.ReadAllLines(path)){int at=line.IndexOf('=');if(at>0){string name=line.Substring(0,at).Trim();if(name.StartsWith("meridian.",StringComparison.Ordinal))next[name]=line.Substring(at+1).Trim();}}
   }catch(IOException){}catch(UnauthorizedAccessException){}
   integrationFlags=next;
  }
  string value;return integrationFlags.TryGetValue(key,out value)&&value=="on";
 }
}
