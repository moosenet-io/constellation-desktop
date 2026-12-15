using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
namespace MooseNet.Meridian.Core {
 // Owns the one PC writer. Construct/dispose on a host worker, never inside a sim callback.
 public sealed class SessionRuntime:IDisposable {
  readonly string root;readonly Func<bool> enabled;readonly LegacySessionAdapters adapters;readonly Timer timer;readonly FileSessionJournal journal;readonly SessionPipe pipe;readonly SessionBus bus;int polling,stopped;
  public SessionBus Bus{get{return bus;}}
  public SessionRuntime(string stateRoot,Func<bool> flag,Dictionary<string,object> metadata,bool newLeg){
   root=Path.GetFullPath(stateRoot);enabled=flag;if(!flag())throw new InvalidOperationException("Meridian Core disabled");
   string current=Path.Combine(root,"meridian","current.json");
   if(!newLeg&&File.Exists(current)){var info=new FileInfo(current);if(info.Length>65536)throw new InvalidDataException("snapshot bound");var saved=SessionCodec.Json().DeserializeObject(File.ReadAllText(current)) as Dictionary<string,object>;if(saved==null||!saved.ContainsKey("session"))throw new InvalidDataException("snapshot");metadata=saved["session"] as Dictionary<string,object>;}
   SessionCodec.Session(metadata);string id=SessionCodec.Text(metadata,"id");if(newLeg&&File.Exists(Path.Combine(root,"meridian","sessions",id,"events.jsonl")))throw new InvalidOperationException("new session id required");
   journal=new FileSessionJournal(root,id);
   try{bus=new SessionBus(journal,metadata,4096);pipe=new SessionPipe(bus,journal.ReadCommitted);adapters=new LegacySessionAdapters(bus.TryPublish);timer=new Timer(Tick,null,1000,1000);}
   catch{if(pipe!=null)pipe.Dispose();if(bus!=null)bus.Dispose();journal.Dispose();throw;}
  }
  void Tick(object ignored){if(Interlocked.Exchange(ref polling,1)!=0)return;try{if(!enabled()){Dispose();return;}adapters.Poll(root);}catch(Exception){/* health remains unavailable; never execute sim effects */}finally{Interlocked.Exchange(ref polling,0);}}
  public void Dispose(){if(Interlocked.Exchange(ref stopped,1)!=0)return;if(timer!=null)timer.Dispose();if(pipe!=null)pipe.Dispose();if(bus!=null)bus.Dispose();journal.Dispose();}
 }
 public sealed class SessionRuntimeOwner:IDisposable {
  readonly string root;readonly Func<bool> flag;SessionRuntime active;int transitioning,stopped;
  public SessionRuntimeOwner(string stateRoot,Func<bool> enabled){root=stateRoot;flag=enabled;}
  // Explicit session rotation for the host's new-leg action. Admission is nonblocking; initialization is off-thread.
  public bool TryBeginLeg(Dictionary<string,object> metadata,bool newLeg){
   if(Volatile.Read(ref stopped)!=0||Interlocked.CompareExchange(ref transitioning,1,0)!=0)return false;
   Dictionary<string,object> copy;try{copy=(Dictionary<string,object>)SessionCodec.Json().DeserializeObject(SessionCodec.Json().Serialize(metadata));SessionCodec.Session(copy);if(newLeg&&SessionCodec.Text(copy,"phase")!="cold-dark")throw new FormatException("new leg phase");}catch(Exception){Interlocked.Exchange(ref transitioning,0);return false;}
   ThreadPool.QueueUserWorkItem(_=>{try{var old=Interlocked.Exchange(ref active,null);if(old!=null)old.Dispose();if(stopped==0&&flag()){var next=new SessionRuntime(root,flag,copy,newLeg);if(stopped!=0)next.Dispose();else {var replaced=Interlocked.Exchange(ref active,next);if(replaced!=null)replaced.Dispose();if(stopped!=0){var late=Interlocked.Exchange(ref active,null);if(late!=null)late.Dispose();}}}}catch(Exception){LastHealth="session-start-failed";}finally{Interlocked.Exchange(ref transitioning,0);}});return true;
  }
  public SessionBus CurrentBus {get{var runtime=Volatile.Read(ref active);return runtime==null?null:runtime.Bus;}}
  public string LastHealth{get;private set;}
  public void Dispose(){Interlocked.Exchange(ref stopped,1);var old=Interlocked.Exchange(ref active,null);if(old!=null)old.Dispose();}
 }
}
