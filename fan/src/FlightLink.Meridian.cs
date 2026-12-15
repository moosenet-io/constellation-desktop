// Source candidate for MooseNetFlight. No live hooks are installed by Codex.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using MooseNet.Meridian.Core;
static partial class FlightLink {
 static SessionRuntimeOwner meridianOwner;static int meridianStopped;
 static string MeridianSetting(string key){try{foreach(string line in File.ReadAllLines(Path.Combine(State,"constellation.ini"))){int at=line.IndexOf('=');if(at>0&&line.Substring(0,at).Trim()==key)return line.Substring(at+1).Trim();}}catch(IOException){}catch(UnauthorizedAccessException){}return "";}
 static void MeridianSessionInit(){ThreadPool.QueueUserWorkItem(_=>{if(Volatile.Read(ref meridianStopped)!=0||MeridianSetting("meridian.core")!="on")return;var owner=new SessionRuntimeOwner(State,()=>MeridianSetting("meridian.core")=="on");if(Interlocked.CompareExchange(ref meridianOwner,owner,null)!=null){owner.Dispose();return;}var session=new Dictionary<string,object>{{"id",Guid.NewGuid().ToString("N")},{"aircraft",MeridianSetting("meridian.session.aircraft")},{"tail",MeridianSetting("meridian.session.tail")},{"callsign",MeridianSetting("meridian.session.callsign")},{"flight_no",MeridianSetting("meridian.session.flight_no")},{"route",new object[0]},{"plan_ref",null},{"phase","cold-dark"}};if(Volatile.Read(ref meridianStopped)!=0){MeridianSessionStop();return;}owner.TryBeginLeg(session,false);});}
 static void MeridianSessionStop(){Interlocked.Exchange(ref meridianStopped,1);var owner=Interlocked.Exchange(ref meridianOwner,null);if(owner!=null)owner.Dispose();}
}
