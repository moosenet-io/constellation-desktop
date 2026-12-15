// Pure validation plus an atomic local receipt. No browser, timers, credentials or network.
using System; using System.IO; using System.Text; using System.Globalization; using System.Collections.Generic; using System.Web.Script.Serialization; using System.Security.Cryptography;
internal sealed class SimBriefRequest { internal string Id, Url; }
internal static class SimBriefDispatchPolicy {
    internal static bool TryRead(string json, out SimBriefRequest request) {
        request=null; if(String.IsNullOrEmpty(json)||json.Length>65536)return false;
        try { var d=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json); object i,u;
            if(d==null||!d.TryGetValue("id",out i)||!d.TryGetValue("url",out u)||!(i is string)||!(u is string))return false;
            string id=(string)i,url=(string)u; DateTime when; Uri uri;
            if(id.Length<14||id.Length>160||!DateTime.TryParseExact(id.Substring(0,14),"yyyyMMddHHmmss",CultureInfo.InvariantCulture,DateTimeStyles.None,out when))return false;
            foreach(char c in id)if(!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='_'))return false;
            if(url.Length>8192||!Uri.TryCreate(url,UriKind.Absolute,out uri)||uri.Scheme!="https"||!uri.Host.Equals("dispatch.simbrief.com",StringComparison.OrdinalIgnoreCase)||!uri.IsDefaultPort||uri.UserInfo!=""||url.IndexOf('\\')>=0)return false;
            request=new SimBriefRequest{Id=id,Url=uri.AbsoluteUri}; return true;
        } catch(Exception){return false;}
    }
    internal static bool Handled(string status,string id) {
        if(String.IsNullOrWhiteSpace(status))return false;
        try {var d=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(status);object i,s;
            if(d==null||!d.TryGetValue("id",out i)||!d.TryGetValue("state",out s)||!(i is string)||!(s is string)||(string)i!=id)return false;
            switch((string)s){case "opening":case "generated":case "timeout":case "dismissed":case "needs_you":case "generating":case "login":return true;default:return false;}
        }catch(Exception){throw new InvalidDataException("Unreadable dispatch status; refusing replay");}
    }
    internal static string Reject(SimBriefRequest request,string status,DateTime writeUtc,DateTime sessionUtc,DateTime nowUtc,TimeZoneInfo zone) {
        if(request==null)return "invalid";
        if(writeUtc<=sessionUtc)return "pre-session"; // preserve the stricter original startup guard
        if(writeUtc>nowUtc.AddMinutes(2))return "future-file";
        DateTime local=DateTime.ParseExact(request.Id.Substring(0,14),"yyyyMMddHHmmss",CultureInfo.InvariantCulture,DateTimeStyles.None);
        if(zone.IsInvalidTime(local))return "invalid-job-time";
        // Ambiguous DST jobs use the earlier possible instant, never extending freshness.
        DateTime jobUtc=TimeZoneInfo.ConvertTimeToUtc(local,zone);
        if(zone.IsAmbiguousTime(local)){var offsets=zone.GetAmbiguousTimeOffsets(local);foreach(var offset in offsets){var candidate=DateTime.SpecifyKind(local-offset,DateTimeKind.Utc);if(candidate<jobUtc)jobUtc=candidate;}}
        if(jobUtc<nowUtc.AddMinutes(-15))return "stale";
        if(jobUtc>nowUtc.AddMinutes(2))return "future-job";
        if(Handled(status,request.Id))return "handled-status";
        return null;
    }
    internal static string ReceiptName(string id) {using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-","").ToLowerInvariant()+".json";}
    internal static bool TryReserve(string directory,SimBriefRequest request,DateTime nowUtc,out string reason) {
        reason=null; try {Directory.CreateDirectory(directory);string file=Path.Combine(directory,ReceiptName(request.Id));
            string json=new JavaScriptSerializer().Serialize(new {id=request.Id,state="opening",at=nowUtc.ToString("o",CultureInfo.InvariantCulture)});byte[] bytes=Encoding.UTF8.GetBytes(json);
            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){stream.Write(bytes,0,bytes.Length);stream.Flush(true);}return true;
        }catch(IOException){reason="handled-or-receipt-io";return false;}catch(UnauthorizedAccessException){reason="receipt-denied";return false;}
    }
}
