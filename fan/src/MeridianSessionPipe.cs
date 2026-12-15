using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
namespace MooseNet.Meridian.Core {
 public sealed class SessionPipe:IDisposable {
  readonly SessionBus bus;readonly Func<long,int,IEnumerable<string>> replay;readonly List<NamedPipeServerStream> pipes=new List<NamedPipeServerStream>();int stopped;
  public SessionPipe(SessionBus b,Func<long,int,IEnumerable<string>> read){bus=b;replay=read;for(int i=0;i<4;i++){Start(false);Start(true);}}
  void Start(bool publish){var t=new Thread(()=>Listen(publish));t.IsBackground=true;t.Name="Meridian local pipe";t.Start();}
  static PipeSecurity Security(){var s=new PipeSecurity();s.SetAccessRuleProtection(true,false);var user=WindowsIdentity.GetCurrent().User;s.SetOwner(user);s.AddAccessRule(new PipeAccessRule(user,PipeAccessRights.FullControl,AccessControlType.Allow));s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.ReadWrite,AccessControlType.Deny));return s;}
  static string Line(Stream s){var bytes=new List<byte>();int b;while((b=s.ReadByte())>=0){if(b==10)return new UTF8Encoding(false,true).GetString(bytes.ToArray()).TrimEnd('\r');if(bytes.Count>=65536)throw new InvalidDataException("pipe line limit");bytes.Add((byte)b);}return null;}
  static void Write(StreamWriter w,string value){w.WriteLine(value);w.Flush();}
  void Listen(bool publish){while(Volatile.Read(ref stopped)==0){NamedPipeServerStream pipe=null;try{
   pipe=new NamedPipeServerStream("MooseNet.Meridian.Session.v1"+(publish?".publish":".events"),PipeDirection.InOut,4,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,65536,65536,Security());lock(pipes){if(stopped!=0){pipe.Dispose();return;}pipes.Add(pipe);}pipe.WaitForConnection();
   using(var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,true)){
    if(publish){string line;while(stopped==0&&(line=Line(pipe))!=null){string status="invalid";try{var d=SessionCodec.Json().DeserializeObject(line) as Dictionary<string,object>;if(d!=null&&d.Count==5&&SessionCodec.Text(d,"session")==bus.SessionId)status=bus.TryPublish(SessionCodec.Text(d,"source"),SessionCodec.Text(d,"type"),d["data"] as Dictionary<string,object>,SessionCodec.Text(d,"ts"));}catch(ArgumentException){}catch(FormatException){}catch(InvalidOperationException){}Write(writer,SessionCodec.Json().Serialize(new{status=status,durable_seq=bus.DurableSeq}));}}
    else {
     string line=Line(pipe);if(line==null)continue;var hello=SessionCodec.Json().DeserializeObject(line) as Dictionary<string,object>;if(hello==null||hello.Count!=1)throw new FormatException("cursor");long after=SessionCodec.Integer(hello,"after");
     using(var sub=bus.Subscribe(4096)){
      long boundary;string snapshot=bus.Snapshot(out boundary);if(after>boundary)throw new FormatException("cursor ahead");Write(writer,SessionCodec.Json().Serialize(new{schema_version=1,last_seq=boundary,snapshot=SessionCodec.Json().DeserializeObject(snapshot)}));
      long cursor=after;while(cursor<boundary){int count=0;foreach(string e in replay(cursor,256)){var v=SessionCodec.Decode(e);long seq=SessionCodec.Integer(v,"seq");if(seq>boundary)break;if(seq!=cursor+1)throw new InvalidDataException("replay gap");Write(writer,e);cursor=seq;count++;}if(count==0)throw new InvalidDataException("replay unavailable");if(sub.ResyncRequired)break;}
      while(stopped==0&&!sub.ResyncRequired){string e;if(!sub.TryRead(out e,1000))continue;long seq=SessionCodec.Integer(SessionCodec.Decode(e),"seq");if(seq<=cursor)continue;if(seq!=cursor+1)break;Write(writer,e);cursor=seq;}
      Write(writer,"{\"error\":\"resync-required\"}");
     }
    }
   }
  }catch(IOException){}catch(ObjectDisposedException){}catch(InvalidOperationException){}catch(ArgumentException){}catch(FormatException){}catch(System.Security.SecurityException){}
  finally{if(pipe!=null){lock(pipes)pipes.Remove(pipe);pipe.Dispose();}}}}
  public void Dispose(){Interlocked.Exchange(ref stopped,1);lock(pipes){foreach(var pipe in pipes)pipe.Dispose();pipes.Clear();}}
 }
}
