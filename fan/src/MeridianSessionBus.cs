// Source-only candidate. Include in MooseNetFlight's explicit source list; opt-in runtime below.
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MooseNet.Meridian.Core {
 public static class SessionCodec {
  public const long MaxSeq=9007199254740991L;
  public static readonly string[] Phases={"cold-dark","boarding","pushback","taxi-out","takeoff","climb","cruise","descent","approach","landing","taxi-in","parked","turnaround"};
  public static JavaScriptSerializer Json(){return new JavaScriptSerializer {MaxJsonLength=65536,RecursionLimit=32};}
  public static bool Id(string s){if(String.IsNullOrEmpty(s)||s.Length>64)return false;foreach(char c in s)if(!(c>='A'&&c<='Z'||c>='a'&&c<='z'||c>='0'&&c<='9'||c=='_'||c=='-'))return false;return true;}
  static int Chars(string s){int count=0;for(int i=0;i<s.Length;i++){if(Char.IsHighSurrogate(s[i])){if(i+1>=s.Length||!Char.IsLowSurrogate(s[++i]))throw new FormatException("invalid Unicode");}else if(Char.IsLowSurrogate(s[i]))throw new FormatException("invalid Unicode");count++;}return count;}
  public static string Text(IDictionary<string,object> d,string k){object v;return d.TryGetValue(k,out v)?v as string:null;}
  public static long Integer(IDictionary<string,object> d,string k){object v;if(!d.TryGetValue(k,out v)||v==null||v is bool||v is string)throw new FormatException("integer required");decimal n=Convert.ToDecimal(v,CultureInfo.InvariantCulture);if(n<0||n!=Math.Truncate(n)||n>MaxSeq)throw new FormatException("integer bounds");return (long)n;}
  static void TextField(IDictionary<string,object>d,string k,int max){string v=Text(d,k);if(String.IsNullOrEmpty(v)||Chars(v)>max)throw new FormatException("text field");}
  static void Number(IDictionary<string,object>d,string k,bool positive){object v;if(!d.TryGetValue(k,out v)||v is string||v is bool||v==null)throw new FormatException("number field");double n=Convert.ToDouble(v,CultureInfo.InvariantCulture);if(Double.IsNaN(n)||Double.IsInfinity(n)||positive&&n<0)throw new FormatException("number bounds");}
  static bool Suffix(string k,string prefix){if(!k.StartsWith(prefix,StringComparison.Ordinal))return false;string s=k.Substring(prefix.Length);if(s.Length<1||s.Length>48||s[0]<'a'||s[0]>'z')return false;foreach(char c in s)if(!(c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-'||c=='_'))return false;return true;}
  static bool NoAudio(object o){var d=o as IDictionary<string,object>;if(d!=null){foreach(var kv in d){string k=kv.Key.ToLowerInvariant();if(k=="audio"||k=="audio_url"||k=="audio_base64"||k=="pcm"||k=="wav"||k=="bytes"||!NoAudio(kv.Value))return false;}}else{var a=o as object[];if(a!=null)foreach(var v in a)if(!NoAudio(v))return false;}return true;}
  public static bool Edge(string a,string b){if(a==b)return true;for(int i=0;i<Phases.Length-1;i++)if(Phases[i]==a&&Phases[i+1]==b)return true;return a=="turnaround"&&b=="boarding"||(a=="approach"||a=="landing")&&b=="climb"||(a=="boarding"||a=="pushback"||a=="taxi-out")&&b=="parked"||a=="takeoff"&&b=="taxi-out";}
  public static void Session(IDictionary<string,object>d){if(d==null||d.Count!=8||!Id(Text(d,"id")))throw new FormatException("session identity");foreach(var pair in new[]{new[]{"aircraft","128"},new[]{"tail","64"},new[]{"callsign","64"},new[]{"flight_no","32"}}){string s=Text(d,pair[0]);if(s==null||Chars(s)>Int32.Parse(pair[1]))throw new FormatException("session text");}object plan;if(!d.TryGetValue("plan_ref",out plan)||plan!=null&&(!(plan is string)||Chars((string)plan)>256))throw new FormatException("plan reference");object route;if(!d.TryGetValue("route",out route)||!(route is object[])||((object[])route).Length>256)throw new FormatException("route");foreach(var v in (object[])route)if(!(v is string)||Chars((string)v)>16)throw new FormatException("route item");if(Array.IndexOf(Phases,Text(d,"phase"))<0)throw new FormatException("phase");}
  public static Dictionary<string,object> Decode(string line){if(Encoding.UTF8.GetByteCount(line)>65536)throw new FormatException("event size");var e=(Dictionary<string,object>)Json().DeserializeObject(line);Validate(e);return e;}
  public static void Validate(IDictionary<string,object>e){
   if(e==null||e.Count!=7||Integer(e,"schema_version")!=1||!Id(Text(e,"session"))||Integer(e,"seq")==0)throw new FormatException("envelope");
   DateTimeOffset ts;string time=Text(e,"ts");if(time==null||!System.Text.RegularExpressions.Regex.IsMatch(time,@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,9})?Z$")||!DateTimeOffset.TryParse(time,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out ts)||ts.Year<2000||ts.Year>2100)throw new FormatException("timestamp");
   string src=Text(e,"source");if(src==null||!src.StartsWith("meridian.",StringComparison.Ordinal)||src.Length<10||src.Length>72||src[9]<'a'||src[9]>'z')throw new FormatException("source");for(int i=9;i<src.Length;i++){char c=src[i];if(!(c>='a'&&c<='z'||c>='0'&&c<='9'||c=='.'||c=='-'))throw new FormatException("source");}
   var d=e["data"] as IDictionary<string,object>;string k=Text(e,"type");if(d==null||k==null||!NoAudio(d))throw new FormatException("event data");
   if(k=="session.started"){Session(d);if(Text(d,"id")!=Text(e,"session")||Integer(e,"seq")!=1||Text(d,"phase")!="cold-dark")throw new FormatException("start");}
   else if(k=="session.phase"){if(d.Count!=1||Array.IndexOf(Phases,Text(d,"phase"))<0)throw new FormatException("phase");}
   else if(Suffix(k,"ground.job.")){TextField(d,"job_id",4096);TextField(d,"status",4096);}
   else if(Suffix(k,"fuel."))Number(d,"quantity_kg",true);
   else if(Suffix(k,"pax."))Integer(d,"count");
   else if(Suffix(k,"cabin.")||Suffix(k,"broadcast."))TextField(d,"action",4096);
   else if(k=="tower.instruction"||k=="tower.readback"){TextField(d,"instruction_id",4096);TextField(d,"text",4096);}
   else if(Suffix(k,"traffic.")){TextField(d,"track_id",4096);TextField(d,"action",4096);}
   else if(k=="voice.utterance"){TextField(d,"utterance_id",4096);TextField(d,"text",4096);TextField(d,"channel",4096);if(!NoAudio(d))throw new FormatException("audio forbidden");}
   else if(Suffix(k,"crew.")){TextField(d,"member_ref",4096);TextField(d,"action",4096);}
   else if(k=="core.health"){TextField(d,"component",4096);TextField(d,"status",4096);if(Array.IndexOf(new[]{"online","offline","degraded","unknown"},Text(d,"status"))<0)throw new FormatException("health status");}
   else if(k=="pace.level"){TextField(d,"level",4096);object v;if(!d.TryGetValue("budgets",out v)||!(v is IDictionary<string,object>))throw new FormatException("budgets");}
   else if(k=="lens.shot"){TextField(d,"shot_id",4096);TextField(d,"mode",4096);}
   else if(k=="cockpit.input"){TextField(d,"binding",4096);Number(d,"value",false);}
   else if(Suffix(k,"irregular.")){TextField(d,"incident_id",4096);TextField(d,"status",4096);}
   else throw new FormatException("unknown event");
  }
 }
 public interface ISessionJournal {IEnumerable<string> Recover();void Append(string line);void Snapshot(string json);}
 public sealed class FileSessionJournal:ISessionJournal,IDisposable {
  readonly string path,current;readonly FileStream ownership;
  public FileSessionJournal(string stateRoot,string id){if(!SessionCodec.Id(id))throw new ArgumentException("session id");string root=Path.GetFullPath(Path.Combine(stateRoot,"meridian"));string folder=Path.Combine(root,"sessions",id);Directory.CreateDirectory(folder);path=Path.Combine(folder,"events.jsonl");current=Path.Combine(root,"current.json");ownership=new FileStream(Path.Combine(root,"writer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
  public void Dispose(){ownership.Dispose();}
  public IEnumerable<string> Recover(){
   if(!File.Exists(path))yield break;
   // Complete newline-delimited rows only. A torn final append is truncated, never interpreted.
   using(var file=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){
    var row=new List<byte>();long complete=0;int b;while((b=file.ReadByte())>=0){if(b==10){complete=file.Position;string line=new UTF8Encoding(false,true).GetString(row.ToArray()).TrimEnd('\r');row.Clear();yield return line;}else{row.Add((byte)b);if(row.Count>65536)throw new InvalidDataException("journal row bound");}}
    if(row.Count>0){file.SetLength(complete);file.Flush(true);}
   }
  }
  public IEnumerable<string> ReadCommitted(long after,int limit){
   if(after<0||limit<1||limit>256)throw new ArgumentOutOfRangeException("replay");
   if(!File.Exists(path))yield break;int count=0;
   using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
    var row=new List<byte>();int b;while((b=file.ReadByte())>=0){if(b==10){string line=new UTF8Encoding(false,true).GetString(row.ToArray()).TrimEnd('\r');row.Clear();var e=SessionCodec.Decode(line);if(SessionCodec.Integer(e,"seq")>after){yield return line;if(++count==limit)yield break;}}else{row.Add((byte)b);if(row.Count>65536)throw new InvalidDataException("journal bound");}}
   }
  }
  public void Append(string line){byte[] b=new UTF8Encoding(false,true).GetBytes(line+"\n");using(var f=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read)){f.Write(b,0,b.Length);f.Flush(true);}}
  public void Snapshot(string json){string temp=current+"."+Guid.NewGuid().ToString("N")+".tmp";try{byte[] b=new UTF8Encoding(false,true).GetBytes(json);using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(b,0,b.Length);f.Flush(true);}if(File.Exists(current))File.Replace(temp,current,null);else File.Move(temp,current);}finally{if(File.Exists(temp))File.Delete(temp);}}
 }
 public sealed class SessionSubscription:IDisposable {
  readonly BlockingCollection<string> queue;int failed;long bytes;
  internal SessionSubscription(int capacity){queue=new BlockingCollection<string>(capacity);}
  internal bool Send(string line){long n=Encoding.UTF8.GetByteCount(line);if(Interlocked.Add(ref bytes,n)>1048576){Interlocked.Add(ref bytes,-n);Interlocked.Exchange(ref failed,1);queue.CompleteAdding();return false;}try{if(queue.TryAdd(line))return true;}catch(InvalidOperationException){}Interlocked.Add(ref bytes,-n);Interlocked.Exchange(ref failed,1);queue.CompleteAdding();return false;}
  public bool ResyncRequired {get{return Volatile.Read(ref failed)!=0;}}
  public bool TryRead(out string line,int timeout){if(!queue.TryTake(out line,timeout))return false;Interlocked.Add(ref bytes,-Encoding.UTF8.GetByteCount(line));return true;}
  public void Dispose(){Interlocked.Exchange(ref failed,1);queue.CompleteAdding();}
 }
 public sealed class SessionBus:IDisposable {
  readonly ISessionJournal journal;readonly BlockingCollection<string> drafts;readonly Thread worker;readonly object gate=new object();readonly List<SessionSubscription> subscribers=new List<SessionSubscription>();
  readonly string id;long durable,admitted,draftBytes;string phase,admissionPhase;Dictionary<string,object> metadata;int stopped;string failure="",startedEnvelope;
  public SessionBus(ISessionJournal store,Dictionary<string,object> session,int capacity){
   if(capacity<1||capacity>65536)throw new ArgumentOutOfRangeException("capacity");journal=store;SessionCodec.Session(session);id=SessionCodec.Text(session,"id");phase=admissionPhase="cold-dark";metadata=session;drafts=new BlockingCollection<string>(capacity);
   foreach(string line in journal.Recover()){var e=SessionCodec.Decode(line);Apply(e);}
   admitted=durable;admissionPhase=phase;
   if(durable==0){if(SessionCodec.Text(session,"phase")!="cold-dark")throw new FormatException("cold start required");string first=Envelope("meridian.core","session.started",session,DateTime.UtcNow.ToString("o"),1);journal.Append(first);Apply(SessionCodec.Decode(first));admitted=1;}
   journal.Snapshot(Current());
   worker=new Thread(Run);worker.IsBackground=true;worker.Name="Meridian session journal";worker.Start();
  }
  string Envelope(string source,string type,Dictionary<string,object> data,string ts,long seq){return SessionCodec.Json().Serialize(new Dictionary<string,object>{{"schema_version",1},{"ts",ts},{"session",id},{"seq",seq},{"source",source},{"type",type},{"data",data}});}
  void Apply(IDictionary<string,object>e){long seq=SessionCodec.Integer(e,"seq");if(seq!=durable+1||SessionCodec.Text(e,"session")!=id)throw new InvalidDataException("journal gap or session");string k=SessionCodec.Text(e,"type");var d=(Dictionary<string,object>)e["data"];if(durable==0){startedEnvelope=SessionCodec.Json().Serialize(e);if(k!="session.started")throw new InvalidDataException("start required");metadata=d;phase=SessionCodec.Text(d,"phase");}else if(k=="session.started")throw new InvalidDataException("duplicate start");else if(k=="session.phase"){string to=SessionCodec.Text(d,"phase");if(!SessionCodec.Edge(phase,to))throw new InvalidDataException("phase edge");phase=to;metadata["phase"]=to;}durable=seq;}
  string Current(){return SessionCodec.Json().Serialize(new Dictionary<string,object>{{"session",metadata},{"last_seq",durable}});}
  public string StartedEnvelope{get{return startedEnvelope;}}
  public string SessionId{get{return id;}}
  public long DurableSeq{get{return Interlocked.Read(ref durable);}}
  public string Failure{get{return failure;}}
  // Returns immediately on contention/full/stopped. Accepted is admission only, never a durable acknowledgement.
  public string TryPublish(string source,string type,Dictionary<string,object>data,string ts){return TryPublishExpected(null,null,source,type,data,ts);}
  // Atomic compare against admission cursor; admission is never a durable acknowledgement.
  public string TryPublishExpected(string expectedSession,long? expectedSequence,string source,string type,Dictionary<string,object>data,string ts){
   if(Volatile.Read(ref stopped)!=0)return "stopped";
   if(!Monitor.TryEnter(gate))return "busy";
   try{
    if(Volatile.Read(ref stopped)!=0)return "stopped";if(expectedSession!=null&&expectedSession!=id)return "wrong-session";if(expectedSequence.HasValue&&expectedSequence.Value!=admitted)return "sequence-conflict";if(admitted==SessionCodec.MaxSeq)return "sequence-exhausted";
    string line;try{line=Envelope(source,type,data,ts,admitted+1);var e=SessionCodec.Decode(line);if(type=="session.started")return "invalid";if(type=="session.phase"&&!SessionCodec.Edge(admissionPhase,SessionCodec.Text((Dictionary<string,object>)e["data"],"phase")))return "invalid-phase";}catch(OverflowException){return "invalid";}catch(ArgumentException){return "invalid";}catch(FormatException){return "invalid";}catch(InvalidOperationException){return "invalid";}
    long size=Encoding.UTF8.GetByteCount(line);if(draftBytes+size>16777216||!drafts.TryAdd(line))return "queue-full";draftBytes+=size;
    admitted++;if(type=="session.phase")admissionPhase=SessionCodec.Text(data,"phase");return "accepted";
   }finally{Monitor.Exit(gate);}
  }
  void Run(){try{foreach(string line in drafts.GetConsumingEnumerable()){
    journal.Append(line);var e=SessionCodec.Decode(line);
    lock(gate){draftBytes-=Encoding.UTF8.GetByteCount(line);Apply(e);journal.Snapshot(Current());for(int i=subscribers.Count-1;i>=0;i--)if(!subscribers[i].Send(line))subscribers.RemoveAt(i);}
   }}catch(Exception){failure="journal-failed; restart and replay required";Interlocked.Exchange(ref stopped,1);drafts.CompleteAdding();lock(gate){foreach(var s in subscribers)s.Dispose();subscribers.Clear();}}}
  public SessionSubscription Subscribe(int capacity){if(capacity<1||capacity>4096)throw new ArgumentOutOfRangeException("capacity");lock(gate){if(stopped!=0)throw new InvalidOperationException("stopped");subscribers.RemoveAll(s=>s.ResyncRequired);if(subscribers.Count>=32)throw new InvalidOperationException("subscriber limit");var sub=new SessionSubscription(capacity);subscribers.Add(sub);return sub;}}
  public string Snapshot(){lock(gate){return Current();}}
  public string Snapshot(out long sequence){lock(gate){sequence=durable;return Current();}}
  public void Dispose(){if(Interlocked.Exchange(ref stopped,1)==0)drafts.CompleteAdding();if(Thread.CurrentThread!=worker&&!worker.Join(5000))throw new TimeoutException("journal drain not complete; preserve writer ownership");lock(gate){foreach(var s in subscribers)s.Dispose();subscribers.Clear();}}
 }
}
