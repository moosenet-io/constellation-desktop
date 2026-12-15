// ATC-SIM integration partial; all SimConnect calls stay on RunSession's owner thread.
using System; using System.IO; using System.Linq; using System.Text; using System.Diagnostics;
using System.Collections.Generic; using System.Runtime.InteropServices; using System.Threading; using System.Net;
using System.Web.Script.Serialization; using Microsoft.FlightSimulator.SimConnect;
static partial class FlightLink {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Ansi, Pack=1)] internal struct FCom {
        public int type, hz; [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string name;
    }
    static class Atc {
        static readonly object gate=new object(); static readonly Stopwatch clock=Stopwatch.StartNew();
        static readonly Dictionary<string,AtcSimLogic.Sample> samples=new Dictionary<string,AtcSimLogic.Sample>();
        static readonly HashSet<string> used=new HashSet<string>();
        static string session="", metar=null, station=null, nearest=null; static long metarAt, lastStep=-1000, lastConfig=-1000, lastFacilities=-60000;
        static AtcSimLogic.Policy policy=new AtcSimLogic.Policy(); static bool monitor, defined, busy; static int epoch;
        static string[] route=new string[0]; static Dictionary<string,object> response; static long responseSent;
        static uint weatherRequest=12300;static int weatherEpoch=-1;
        static string Dir { get { return Path.Combine(State,"atc"); } }
        static long Now { get { return clock.ElapsedMilliseconds; } }
        static void Atomic(string path,string text) { Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+".tmp";File.WriteAllText(tmp,text,new UTF8Encoding(false));if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path); }
        static void Config() {
            if(Now-lastConfig<1000)return;lastConfig=Now;
            var next=new AtcSimLogic.Policy(); bool enabled=false; string[] nextRoute=new string[0];
            try { var c=new Dictionary<string,string>(); foreach(string l in File.ReadAllLines(Path.Combine(State,"constellation.ini"))) { int e=l.IndexOf('=');if(e>0)c[l.Substring(0,e).Trim()]=l.Substring(e+1).Trim(); }
                string v; enabled=c.TryGetValue("msfs.atc.mode",out v)&&(v=="monitor"||v=="copilot"); next.Enabled=v=="copilot";
                next.Radio=c.TryGetValue("msfs.atc.copilot.radio",out v)&&v=="true";next.Mcp=c.TryGetValue("msfs.atc.copilot.mcp",out v)&&v=="true";
                // Do not fight existing route controllers for the same selector surface.
                if((c.TryGetValue("msfs.route.lnav",out v)&&v=="on")||(c.TryGetValue("msfs.route.vnav",out v)&&v=="on"))next.Mcp=false;
                next.Com=c.TryGetValue("msfs.atc.copilot.com",out v)&&v=="2"?2:1;
                if(c.TryGetValue("msfs.atc.route_airports",out v)) nextRoute=v.Split(',').Select(x=>x.Trim().ToUpperInvariant()).Where(ValidIcao).Distinct().Take(20).ToArray();
            }catch(IOException){}catch(UnauthorizedAccessException){}
            if(enabled!=monitor||next.Enabled!=policy.Enabled||next.Radio!=policy.Radio||next.Mcp!=policy.Mcp||next.Com!=policy.Com) { session=Guid.NewGuid().ToString("D"); lock(gate){epoch++;response=null;} used.Clear(); samples.Clear();nearest=null;metar=null; }
            monitor=enabled;policy=next;route=nextRoute;
        }
        static bool ValidIcao(string s) { return System.Text.RegularExpressions.Regex.IsMatch(s??"","^[A-Z0-9]{3,5}$"); }
        public static bool Owns(uint id) { return id>=12000&&id<12000+AtcSimLogic.Fields.Length; }
        public static void Data(SIMCONNECT_RECV_SIMOBJECT_DATA d) {
            if(!monitor||d.dwData==null||d.dwData.Length==0)return;int i=(int)d.dwRequestID-12000;
            samples[AtcSimLogic.Fields[i].Key]=new AtcSimLogic.Sample{At=Now,Value=((Dbl)d.dwData[0]).v};
        }
        public static void Define(SimConnect sc) {
            Disconnected();defined=false;lastConfig=-1000;Config();session=Guid.NewGuid().ToString("D");
            sc.OnRecvAirportList+=delegate(SimConnect s,SIMCONNECT_RECV_AIRPORT_LIST d) { if(d.dwRequestID!=12100||!monitor)return;
                var t=AtcSimLogic.Snapshot(samples,Now); if(t["latitude"]==null||t["longitude"]==null)return;
                double lat=(double)t["latitude"],lon=(double)t["longitude"];
                var airports=d.rgData.OfType<SIMCONNECT_DATA_FACILITY_AIRPORT>().Where(a=>ValidIcao(a.Ident)).Select(a=>new {a.Ident, Distance=Distance(lat,lon,a.Latitude,a.Longitude)}).Where(a=>a.Distance<=200).OrderBy(a=>a.Distance).Take(12).ToArray();
                // Airport lists can span packets: keep the closest across the request, reset before requesting.
                foreach(var a in airports) { if(a.Distance<nearestDistance){nearest=a.Ident;nearestDistance=a.Distance;} Fac.Request(sc,a.Ident); }
            };
            sc.OnRecvWeatherObservation+=delegate(SimConnect s,SIMCONNECT_RECV_WEATHER_OBSERVATION d) { if(d.dwRequestID==weatherRequest&&weatherEpoch==epoch&&monitor) { metar=(d.szMetar??"").Trim();if(metar.Length==0||metar.Length>4096)metar=null;metarAt=Now; } };
            // Individual definitions isolate unsupported SimVars. No subscriptions while default off.
            for(int i=0;i<AtcSimLogic.Fields.Length;i++) { var f=AtcSimLogic.Fields[i];try{sc.AddToDataDefinition((DEF)(12000+i),f.Variable,f.Unit,SIMCONNECT_DATATYPE.FLOAT64,0,SimConnect.SIMCONNECT_UNUSED);sc.RegisterDataDefineStruct<Dbl>((DEF)(12000+i));}catch(Exception e){Log("ATC definition "+f.Key+": "+e.GetType().Name);} }
            foreach(var e in new[]{"COM_RADIO_SET_HZ","COM2_RADIO_SET_HZ","XPNDR_SET","AP_ALT_VAR_SET_ENGLISH","HEADING_BUG_SET"}.Select((name,i)=>new{name,i}))sc.MapClientEventToSimEvent((EVT)(12200+e.i),e.name);
            defined=true;
        }
        static double nearestDistance=double.MaxValue;
        static double Distance(double a,double b,double c,double d) { double rad=Math.PI/180;double x=Math.Sin((c-a)*rad/2),y=Math.Sin((d-b)*rad/2);double h=x*x+Math.Cos(a*rad)*Math.Cos(c*rad)*y*y;return 3440.065*2*Math.Asin(Math.Sqrt(Math.Min(1,h))); }
        public static void Tick(SimConnect sc) {
            Config();if(!defined)return;
            if(!monitor){if(subscribed)Subscribe(sc,false);return;}if(!subscribed)Subscribe(sc,true);
            long now=Now;if(now-lastStep<1000)return;lastStep=now;
            var t=AtcSimLogic.Snapshot(samples,now);t["nearest_airport"]=nearest;t["route_airports"]=route;
            t["station_weather"]=new Dictionary<string,object>{{"station",station},{"metar",metar!=null&&now>=metarAt&&now-metarAt<=600000?metar:null},{"age_ms",metar==null?null:(object)(now-metarAt)},{"source","simconnect-weather-observation"}};
            var core=AtcSimLogic.Core(t,now);
            Atomic(Path.Combine(Dir,"snapshot.json"),Js.Serialize(new{version=1,session_id=session,now_ms=now,enabled=monitor,core=core,telemetry=t}));
            Dictionary<string,object> r;long sent;lock(gate){r=response;sent=responseSent;response=null;}
            if(core!=null&&r!=null)Apply(sc,r,sent,now);
            if(now-lastFacilities>=60000) {lastFacilities=now;nearest=null;nearestDistance=double.MaxValue;
                try{sc.RequestFacilitiesList(SIMCONNECT_FACILITY_LIST_TYPE.AIRPORT,(REQ)12100);}catch(Exception e){Log("ATC airports: "+e.GetType().Name);}
                foreach(string a in route)Fac.Request(sc,a);
                station=route.LastOrDefault()??nearest;metar=null;weatherEpoch=epoch;weatherRequest++;if(weatherRequest>12399)weatherRequest=12300;
                try { if(station!=null)sc.WeatherRequestObservationAtStation((REQ)weatherRequest,station);else if(t["latitude"]!=null&&t["longitude"]!=null)sc.WeatherRequestObservationAtNearestStation((REQ)weatherRequest,(float)(double)t["latitude"],(float)(double)t["longitude"]); }catch(Exception e){Log("ATC weather unavailable: "+e.GetType().Name);}
            }
            if(core!=null)Step(new{version=1,session_id=session,now_ms=now,core=core,telemetry=t,inputs=new object[0]},now);
        }
        static bool subscribed;
        static void Subscribe(SimConnect sc,bool on) { samples.Clear();for(int i=0;i<AtcSimLogic.Fields.Length;i++)sc.RequestDataOnSimObject((REQ)(12000+i),(DEF)(12000+i),SimConnect.SIMCONNECT_OBJECT_ID_USER,on?SIMCONNECT_PERIOD.SECOND:SIMCONNECT_PERIOD.NEVER,0,0,0,0);subscribed=on; }
        static void Step(object payload,long sent) {
            int generation;lock(gate){if(busy)return;busy=true;generation=epoch;}string body=Js.Serialize(payload);
            ThreadPool.QueueUserWorkItem(delegate { try {
                string dir=Path.Combine(State,"voice"); int port;if(!int.TryParse(File.ReadAllText(Path.Combine(dir,"port")).Trim(),out port)||port<1024||port>65535)return;
                string token=File.ReadAllText(Path.Combine(dir,"token")).Trim();if(token.Length<16||token.Length>512||token.Any(c=>c<33||c>126))return;
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+"/atc/step");req.Proxy=null;req.AllowAutoRedirect=false;req.Timeout=1000;req.ReadWriteTimeout=1000;req.Method="POST";req.ContentType="application/json";req.Headers["Authorization"]="Bearer "+token;
                using(var deadline=new Timer(delegate { req.Abort(); },null,1000,Timeout.Infinite)) {
                byte[] data=Encoding.UTF8.GetBytes(body);req.ContentLength=data.Length;using(var stream=req.GetRequestStream())stream.Write(data,0,data.Length);
                string json;using(var res=(HttpWebResponse)req.GetResponse())using(var stream=res.GetResponseStream())using(var output=new MemoryStream()) {byte[] buf=new byte[4096];int count;while((count=stream.Read(buf,0,buf.Length))>0){if(output.Length+count>262144)throw new IOException("response too large");output.Write(buf,0,count);}json=Encoding.UTF8.GetString(output.ToArray());}
                var parser=new JavaScriptSerializer{MaxJsonLength=262144,RecursionLimit=32};var parsed=AtcSimLogic.Obj(parser.DeserializeObject(json));lock(gate){if(generation==epoch){response=parsed;responseSent=sent;}} }
            }catch(Exception e){Log("ATC host unavailable: "+e.GetType().Name);}finally{lock(gate){busy=false;}} });
        }
        static void Apply(SimConnect sc,Dictionary<string,object> r,long sent,long now) {
            long version;if(AtcSimLogic.Str(r,"session_id")!=session||!AtcSimLogic.Num(r,"version",out version)||version!=1||now<sent||now-sent>3000)return;
            object raw;if(!r.TryGetValue("transmissions",out raw))return;var items=raw as object[];if(items==null||items.Length>32)return;
            Atomic(Path.Combine(Dir,"transmissions.json"),Js.Serialize(r));
            foreach(var item in items){var tr=AtcSimLogic.Obj(item);if(tr==null)continue;var effect=AtcSimLogic.Decide(policy,session,now,sent,r,tr,used);if(effect==null)continue;
                var telemetry=AtcSimLogic.Snapshot(samples,now);string feedback=effect.Event=="XPNDR_SET"?"squawk":effect.Event=="HEADING_BUG_SET"?"ap_heading_deg":effect.Event=="AP_ALT_VAR_SET_ENGLISH"?"ap_altitude_ft":policy.Com==1?"com1_active_khz":"com2_active_khz";
                if(telemetry[feedback]==null)continue;
                // Persist intent before effect; an uncertain send is never retried in this sim session.
                File.AppendAllText(Path.Combine(Dir,"intents.jsonl"),Js.Serialize(new{session_id=session,clearance_id=effect.ClearanceId,at_ms=now,event_name=effect.Event,value=effect.Value})+"\n");used.Add(effect.ClearanceId);
                string[] names={"COM_RADIO_SET_HZ","COM2_RADIO_SET_HZ","XPNDR_SET","AP_ALT_VAR_SET_ENGLISH","HEADING_BUG_SET"};int index=Array.IndexOf(names,effect.Event);
                sc.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER,(EVT)(12200+index),effect.Value,(GRP)SimConnect.SIMCONNECT_GROUP_PRIORITY_HIGHEST,SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
            }
        }
        public static void Disconnected() { lock(gate){epoch++;response=null;}session=Guid.NewGuid().ToString("D");samples.Clear();used.Clear();subscribed=false;defined=false;metar=null;nearest=null;lastStep=-1000;lastFacilities=-60000;
            try{Atomic(Path.Combine(Dir,"snapshot.json"),Js.Serialize(new{version=1,session_id=session,connected=false,core=(object)null}));}catch(IOException){} }
    }
}
