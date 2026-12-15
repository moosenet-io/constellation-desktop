using System;using System.Threading;using System.Threading.Tasks;
using MooseNet.Meridian.Core.Offline;
namespace MooseNet.Meridian.FlightIntegration {
 // Owned by the Core worker, not a SimConnect callback. No new writer, journal or private state file.
 public sealed class FlightOfflineRegistration:IDisposable {
  readonly FlightModules modules;readonly object gate=new object();CancellationTokenSource stop;Task healthTask,replayTask;bool disposed;
  public FlightOfflineRegistration(FlightModules modules){if(modules==null)throw new ArgumentNullException("modules");this.modules=modules;}
  public bool Start(HealthService health,OfflineWorker replay,bool canonicalCommittedCoreReady){
   lock(gate){
   if(disposed||stop!=null)return false;
   if(!modules.Enabled("meridian.core.offline.pc")||!canonicalCommittedCoreReady)return false;
   if(health==null||replay==null)throw new ArgumentNullException("committed Core adapters");
   stop=new CancellationTokenSource();CancellationToken token=stop.Token;
   // Tasks run away from SimConnect. Their dependencies retain real commit receipts, not queued admission.
   healthTask=Task.Run(()=>health.Run(token));replayTask=Task.Run(()=>replay.Run(token));return true;}
  }
  public void CheckFlag(){if(!modules.Enabled("meridian.core.offline.pc"))Dispose();}
  public Task Completion{get{lock(gate)return Task.WhenAll(healthTask??Task.FromResult(0),replayTask??Task.FromResult(0));}}
  public void Dispose(){CancellationTokenSource cancellation;lock(gate){disposed=true;cancellation=stop;stop=null;}if(cancellation==null)return;
   cancellation.Cancel();Completion.ContinueWith(t=>{var ignored=t.Exception;cancellation.Dispose();});}
 }
}
