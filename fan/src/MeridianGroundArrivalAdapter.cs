// Core event/command adapter. No private status file; native wiring is opt-in.
using System;
using System.Collections.Generic;
namespace MooseNet.Meridian.Ground {
    public enum Admission { Queued, Full, Stopped, Invalid }
    public enum StartResult { Started, RefusedNoEffect, Uncertain }
    public interface IArrivalBus {
        Admission TryPublish(Draft draft);
        // Nonblocking event draft only. Core owns schema/session/sequence and
        // durable commit; phone bridge consumes the canonical Core stream.
        void Report(string session,string type,Dictionary<string,object> data,DateTimeOffset at);
    }
    public interface IArrivalEffects { StartResult Start(Command command); }
    public sealed class ArrivalDriver {
        readonly Coordinator model; readonly IArrivalBus bus; readonly IArrivalEffects effects;
        readonly HashSet<string> queued = new HashSet<string>();
        readonly Dictionary<string,DateTimeOffset> waitingSince=new Dictionary<string,DateTimeOffset>();
        public bool Enabled; bool overdue;
        public ArrivalDriver(Coordinator coordinator,IArrivalBus core,IArrivalEffects actuator) { if(coordinator==null||core==null||actuator==null)throw new ArgumentNullException();model=coordinator;bus=core;effects=actuator; }
        public void Tick(Observation sample,DateTimeOffset now) {
            if(!Enabled)return;
            if(model.OverTarget(now)&&!overdue){bus.Report(model.ArrivalSession,"ground.job.progress",new Dictionary<string,object>{{"job_id",model.ArrivalSession+"-arrival-budget"},{"status","overdue"},{"target_seconds",1800}},now);overdue=true;}
            foreach(var d in model.Propose(sample,now)) {
                if(queued.Contains(d.JobId))continue;
                Admission admission;
                try { admission=bus.TryPublish(d); }
                catch(Exception) { queued.Add(d.JobId);waitingSince[d.JobId]=now;throw; }
                if(admission==Admission.Queued){queued.Add(d.JobId);waitingSince[d.JobId]=now;}
                // Queue-full is safe to try later: no command was issued. A
                // queued-but-uncommitted request is never silently resubmitted.
            }
        }
        public void Committed(Draft request,long coreSeq,bool replay,Observation sample,DateTimeOffset now) {
            queued.Remove(request.JobId);waitingSince.Remove(request.JobId);
            var command=model.CommittedRequest(request,coreSeq,replay,sample,now);
            if(command==null)return;
            // Never actuate while disabled, even if a prior queue entry commits.
            if(!Enabled){model.Uncertain(command);return;}
            try {
                var result=effects.Start(command);
                if(result==StartResult.RefusedNoEffect)model.ObserveResult(command.Session,command.JobId,command.Step,"failed",now);
                if(result==StartResult.Uncertain)model.Uncertain(command);
            }catch(Exception){model.Uncertain(command);}
        }
        public void Started(Command command,DateTimeOffset at) {
            model.BeginEffect(command,at);
            bus.Report(command.Session,"ground.job.started",new Dictionary<string,object>{{"job_id",command.JobId},{"status","running"},{"service",command.Step.ToString().ToLowerInvariant()},{"started_at",at.ToString("o")}},at);
        }
        public void Result(string session,string jobId,Step step,string status,DateTimeOffset at) {
            if(!model.ObserveResult(session,jobId,step,status,at))return; var timing=model.Snapshot(step);
            bus.Report(session,status=="completed"?"ground.job.completed":"ground.job.progress",new Dictionary<string,object>{{"job_id",jobId},{"status",status},{"service",step.ToString().ToLowerInvariant()},{"started_at",timing.Started.ToString("o")},{"elapsed_seconds",Math.Max(0,(at-timing.Started).TotalSeconds)},{"minimum_seconds",timing.MinimumSeconds}},at);
            if(status=="completed"&&(step==Step.Deboard||step==Step.Board))bus.Report(session,"cabin.announcement",new Dictionary<string,object>{{"action",step==Step.Deboard?"arrival_deboarding_complete":"boarding_complete"},{"job_id",jobId}},at);
            // Existing ground.job.* feed powers cabin games/announcements; no
            // audio or new private status channel is introduced by this module.
        }
        public bool WaitingForDurability(string jobId){return waitingSince.ContainsKey(jobId);}
        public void Cancel(){model.Cancel();Enabled=false;}
    }
    // A narrow bridge for FlightLink's sim-thread command queue. Implementers
    // enqueue typed requests and acknowledge confirmed job/session facts. They
    // must NOT publish 'completed' merely because a legacy toggle was sent.
    public sealed class GroundCommandAdapter : IArrivalEffects {
        readonly Func<Command,StartResult> submit;
        public GroundCommandAdapter(Func<Command,StartResult> simThreadQueue){if(simThreadQueue==null)throw new ArgumentNullException();submit=simThreadQueue;}
        public StartResult Start(Command command){return submit(command);}
    }
    // Concrete mapping seam to SessionBus draft admission. Callback checks the
    // supplied active session and stamps durable sequence on the Core worker.
    public sealed class CoreBusAdapter : IArrivalBus {
        readonly Func<string,string,string,Dictionary<string,object>,DateTimeOffset,Admission> publish;
        sealed class Pending {public string Session,Type;public Dictionary<string,object> Data;public DateTimeOffset At;}
        readonly Queue<Pending> reports=new Queue<Pending>();
        public bool ResyncRequired { get; private set; }
        public CoreBusAdapter(Func<string,string,string,Dictionary<string,object>,DateTimeOffset,Admission> tryPublish){if(tryPublish==null)throw new ArgumentNullException();publish=tryPublish;}
        public Admission TryPublish(Draft d) {
            return publish(d.Session,d.Source,d.Type,new Dictionary<string,object>{{"job_id",d.JobId},{"status","requested"},{"service",d.Step.ToString().ToLowerInvariant()},{"plan_ref",d.PlanReference},{"stand",d.Stand},{"minimum_seconds",d.MinimumSeconds},{"passengers",d.Passengers},{"quantity_kg",d.FuelKg}},d.At);
        }
        public void Report(string session,string type,Dictionary<string,object> data,DateTimeOffset at) {
            Flush();if(reports.Count==64){ResyncRequired=true;throw new InvalidOperationException("Core ground observation queue full; resync required");}
            reports.Enqueue(new Pending{Session=session,Type=type,Data=new Dictionary<string,object>(data),At=at});Flush();
        }
        public void Flush() {
            while(reports.Count>0) {var p=reports.Peek();var result=publish(p.Session,"meridian.ground",p.Type,p.Data,p.At);if(result==Admission.Full)return;if(result!=Admission.Queued){ResyncRequired=true;return;}reports.Dequeue();}
        }
    }
}
