// ATC-SIM pure projection and actuator policy. C# 5; no SimConnect or native I/O.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;

internal static class AtcSimLogic {
    internal sealed class Sample { public double Value; public long At; }
    internal sealed class Spec {
        public string Key, Variable, Unit; public double Min, Max;
        public Spec(string k,string v,string u,double lo,double hi) { Key=k; Variable=v; Unit=u; Min=lo; Max=hi; }
    }
    internal static readonly Spec[] Fields = {
        new Spec("latitude","PLANE LATITUDE","degrees",-90,90), new Spec("longitude","PLANE LONGITUDE","degrees",-180,180),
        new Spec("altitude_ft","PLANE ALTITUDE","feet",-2000,100000), new Spec("ias_knots","AIRSPEED INDICATED","knots",0,3000),
        new Spec("gs_knots","GROUND VELOCITY","knots",0,3000), new Spec("vs_fpm","VERTICAL SPEED","feet per minute",-30000,30000),
        new Spec("heading_deg","PLANE HEADING DEGREES MAGNETIC","degrees",0,360), new Spec("heading_true_deg","PLANE HEADING DEGREES TRUE","degrees",0,360),
        new Spec("on_ground","SIM ON GROUND","bool",0,1),
        new Spec("com1_active_khz","COM ACTIVE FREQUENCY:1","Hz",118000000,136990000), new Spec("com1_standby_khz","COM STANDBY FREQUENCY:1","Hz",118000000,136990000),
        new Spec("com2_active_khz","COM ACTIVE FREQUENCY:2","Hz",118000000,136990000), new Spec("com2_standby_khz","COM STANDBY FREQUENCY:2","Hz",118000000,136990000),
        new Spec("com1_transmit","COM TRANSMIT:1","bool",0,1), new Spec("com2_transmit","COM TRANSMIT:2","bool",0,1),
        new Spec("com1_receive","COM RECEIVE EX1:1","bool",0,1), new Spec("com2_receive","COM RECEIVE EX1:2","bool",0,1),
        new Spec("squawk","TRANSPONDER CODE:1","BCO16",0,65535), new Spec("transponder_mode","TRANSPONDER STATE:1","enum",0,5),
        new Spec("ap_altitude_ft","AUTOPILOT ALTITUDE LOCK VAR:1","feet",-2000,100000), new Spec("ap_heading_deg","AUTOPILOT HEADING LOCK DIR:1","degrees",0,360),
        new Spec("ap_speed_knots","AUTOPILOT AIRSPEED HOLD VAR","knots",0,3000), new Spec("ap_master","AUTOPILOT MASTER","bool",0,1),
        new Spec("engine1","GENERAL ENG COMBUSTION:1","bool",0,1),new Spec("engine2","GENERAL ENG COMBUSTION:2","bool",0,1),
        new Spec("engine3","GENERAL ENG COMBUSTION:3","bool",0,1),new Spec("engine4","GENERAL ENG COMBUSTION:4","bool",0,1),
        new Spec("gear","GEAR HANDLE POSITION","bool",0,1),new Spec("flaps_index","FLAPS HANDLE INDEX","number",0,100),
        new Spec("wind_true_deg","AMBIENT WIND DIRECTION","degrees",0,360),new Spec("wind_knots","AMBIENT WIND VELOCITY","knots",0,300),
        new Spec("temperature_c","AMBIENT TEMPERATURE","celsius",-100,100),new Spec("pressure_inhg","AMBIENT PRESSURE","inHg",0,40),
        new Spec("visibility_m","AMBIENT VISIBILITY","meters",0,300000)
    };
    internal static object Project(Spec spec, Sample s, long now) {
        if (s==null || now<s.At || now-s.At>3000 || double.IsNaN(s.Value) || double.IsInfinity(s.Value) || s.Value<spec.Min || s.Value>spec.Max) return null;
        double v=s.Value;
        if(spec.Key.EndsWith("_khz")) return (int)Math.Round(v/1000,MidpointRounding.AwayFromZero);
        if(spec.Key=="squawk") { int n=(int)v; if(n!=v) return null; string digits=n.ToString("X4",CultureInfo.InvariantCulture); return digits.All(c=>c>='0'&&c<='7') ? (object)digits : null; }
        if(spec.Unit=="bool") return v==0 ? (object)false : v==1 ? (object)true : null;
        return v;
    }
    internal static Dictionary<string,object> Snapshot(Dictionary<string,Sample> samples,long now) {
        var result=new Dictionary<string,object>(); var ages=new Dictionary<string,object>();
        foreach(var f in Fields) { Sample s; samples.TryGetValue(f.Key,out s); result[f.Key]=Project(f,s,now); ages[f.Key]=s==null||now<s.At ? null : (object)(now-s.At); }
        result["age_ms"]=ages; result["source"]="msfs-simconnect"; return result;
    }
    internal static object Core(Dictionary<string,object> t,long now) {
        foreach(string k in new[]{"altitude_ft","heading_deg","ias_knots","on_ground"}) if(t[k]==null)return null;
        var ages=(Dictionary<string,object>)t["age_ms"];long oldest=new[]{"altitude_ft","heading_deg","ias_knots","on_ground"}.Max(k=>Convert.ToInt64(ages[k]));
        return new Dictionary<string,object>{{"observed_ms",now-oldest},{"altitude_ft",(int)Math.Round((double)t["altitude_ft"])},{"heading_deg",(int)Math.Round((double)t["heading_deg"])%360},{"speed_knots",(int)Math.Round((double)t["ias_knots"])},{"on_ground",t["on_ground"]}};
    }
    internal sealed class Policy { public bool Enabled, Radio, Mcp; public int Com=1; }
    internal sealed class Effect { public string Event, ClearanceId; public uint Value; }
    internal static Dictionary<string,object> Obj(object o) { return o as Dictionary<string,object>; }
    internal static string Str(Dictionary<string,object> d,string k) { object o; return d!=null&&d.TryGetValue(k,out o)&&o is string ? (string)o : ""; }
    internal static bool Num(Dictionary<string,object>d,string k,out long n) {
        n=0; object o; if(d==null||!d.TryGetValue(k,out o)||o==null||o is string||o is bool)return false;
        try { decimal v=Convert.ToDecimal(o,CultureInfo.InvariantCulture); if(v!=decimal.Truncate(v)||v<long.MinValue||v>long.MaxValue)return false; n=(long)v;return true; }catch{return false;}
    }
    // Only serde's externally tagged typed slots are understood. Unknown actions fail closed.
    internal static Effect Decide(Policy p,string session,long now,long sent,Dictionary<string,object> reply,Dictionary<string,object> transmission,HashSet<string> used) {
        long version; if(!p.Enabled||p.Com<1||p.Com>2||now<sent||now-sent>3000||!Num(reply,"version",out version)||version!=1||Str(reply,"session_id")!=session)return null;
        var c=Obj(transmission.ContainsKey("clearance")?transmission["clearance"]:null); long id,expires;
        if(!Num(c,"id",out id)||id<=0||!Num(c,"expires_ms",out expires)||expires<now||expires-now>120000)return null;
        string key=id.ToString(CultureInfo.InvariantCulture); if(used.Contains(key)||!Receipt(reply,"announced_clearance_ids",id))return null;
        object rb; if(!c.TryGetValue("readback_required",out rb)||!(rb is bool))return null;
        if((bool)rb&&!Receipt(reply,"accepted_readback_ids",id))return null;
        var ins=Obj(c.ContainsKey("instruction")?c["instruction"]:null); if(ins==null||ins.Count!=1)return null;
        long n; var effect=new Effect{ClearanceId=key};
        if(ins.ContainsKey("Contact")&&p.Radio) { var contact=Obj(ins["Contact"]); if(!Num(contact,"frequency_khz",out n)||n<118000||n>136990||n%5!=0)return null; effect.Event=p.Com==1?"COM_RADIO_SET_HZ":"COM2_RADIO_SET_HZ";effect.Value=(uint)n*1000; }
        else if(ins.ContainsKey("Squawk")&&p.Radio) { if(!Num(ins,"Squawk",out n)||n<0||n>7777)return null; string code=n.ToString("D4");if(code.Any(ch=>ch<'0'||ch>'7'))return null; effect.Event="XPNDR_SET";effect.Value=Convert.ToUInt32(code,16); }
        else if(ins.ContainsKey("AltitudeFt")&&p.Mcp) { if(!Num(ins,"AltitudeFt",out n)||n<0||n>60000)return null;effect.Event="AP_ALT_VAR_SET_ENGLISH";effect.Value=(uint)n; }
        else if(ins.ContainsKey("HeadingDeg")&&p.Mcp) { if(!Num(ins,"HeadingDeg",out n)||n<0||n>359)return null;effect.Event="HEADING_BUG_SET";effect.Value=(uint)n; }
        else return null;
        return effect;
    }
    static bool Receipt(Dictionary<string,object> d,string key,long id) { object v;if(!d.TryGetValue(key,out v))return false;var list=v as System.Collections.IEnumerable;if(list==null||v is string)return false;foreach(object o in list){long n;if(Num(new Dictionary<string,object>{{"id",o}},"id",out n)&&n==id)return true;}return false; }
    internal static object Frequency(int type,int hz,string name) { return new Dictionary<string,object>{{"type",type},{"frequency_khz",hz>=118000000&&hz<=136990000?(object)(int)Math.Round(hz/1000.0):null},{"name",(name??"").Trim().TrimEnd('\0')}}; }
}
