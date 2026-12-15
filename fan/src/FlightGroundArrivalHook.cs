// Source-only FlightLink hook. cc compiles with MERIDIAN_GROUND_ARRIVAL after
// installing the Core committed-event and authoritative facilities adapters.
#if MERIDIAN_GROUND_ARRIVAL
using System;using System.Collections.Generic;using System.Collections.Concurrent;
using System.Threading;using Microsoft.FlightSimulator.SimConnect;
using ArrivalDomain=MooseNet.Meridian.Ground;
static partial class FlightLink {
    static partial class Ground {
        static ArrivalDomain.Coordinator arrivalModel;
        static ArrivalDomain.ArrivalDriver arrivalDriver;
        static ArrivalDomain.IArrivalBus arrivalBus;
        static Func<ArrivalDomain.Observation> arrivalFacts;
        static Func<ArrivalDomain.Command,ArrivalDomain.StartResult> arrivalFacilities;
        static Func<ArrivalDomain.Plan,ArrivalDomain.StartResult> arrivalFuelOrder,arrivalNextSession;
        static readonly ConcurrentQueue<ArrivalDomain.Command> arrivalCommands=new ConcurrentQueue<ArrivalDomain.Command>();
        static readonly Dictionary<ArrivalDomain.Step,long> arrivalOwnedRevision=new Dictionary<ArrivalDomain.Step,long>();
        static Func<DateTimeOffset,bool> arrivalSpawnBudget; static DateTimeOffset arrivalCostAt;
        static int arrivalQueued;
        static DateTimeOffset arrivalObservedAt;
        static double arrivalBeacon;
        static DateTimeOffset arrivalGuideAt; static string arrivalGuideKey;
        static readonly Dictionary<ArrivalDomain.Step,string> arrivalKinds=new Dictionary<ArrivalDomain.Step,string>{
            {ArrivalDomain.Step.Deboard,"deboard"},{ArrivalDomain.Step.Unload,"unload"},{ArrivalDomain.Step.Cleaning,"cleaning"},
            {ArrivalDomain.Step.Lavatory,"lavatory"},{ArrivalDomain.Step.Water,"water"},{ArrivalDomain.Step.Catering,"catering"},
            {ArrivalDomain.Step.Refuel,"refuel"},{ArrivalDomain.Step.Board,"board"},{ArrivalDomain.Step.Walkaround,"walkaround"}};
        static readonly Dictionary<ArrivalDomain.Step,ArrivalDomain.Command> arrivalActive=new Dictionary<ArrivalDomain.Step,ArrivalDomain.Command>();
        // Called by cc's Core startup on the sim thread, default absent/off.
        // Facilities must report chocks/access/buses from actual aircraft/props
        // state, not infer readiness from a legacy toggle having been sent.
        public static void InstallArrival(ArrivalDomain.Coordinator model,ArrivalDomain.IArrivalBus bus,
            Func<ArrivalDomain.Observation> facts,Func<ArrivalDomain.Command,ArrivalDomain.StartResult> facilities,
            Func<ArrivalDomain.Plan,ArrivalDomain.StartResult> fuelOrder,Func<ArrivalDomain.Plan,ArrivalDomain.StartResult> nextSession,Func<DateTimeOffset,bool> paceSpawnBudget,bool enabled) {
            if(model==null||bus==null||facts==null||facilities==null||fuelOrder==null||nextSession==null||paceSpawnBudget==null)throw new ArgumentNullException();
            if(arrivalDriver!=null)throw new InvalidOperationException("Arrival driver already installed");
            arrivalModel=model;arrivalBus=bus;arrivalFacts=facts;arrivalFacilities=facilities;arrivalFuelOrder=fuelOrder;arrivalNextSession=nextSession;arrivalSpawnBudget=paceSpawnBudget;
            arrivalDriver=new ArrivalDomain.ArrivalDriver(model,bus,new ArrivalDomain.GroundCommandAdapter(QueueArrival)){Enabled=enabled};
        }
        static ArrivalDomain.StartResult QueueArrival(ArrivalDomain.Command command) {
            if(Interlocked.Increment(ref arrivalQueued)>32){Interlocked.Decrement(ref arrivalQueued);return ArrivalDomain.StartResult.RefusedNoEffect;}
            arrivalCommands.Enqueue(command);return ArrivalDomain.StartResult.Started;
        }
        static ArrivalDomain.Observation ArrivalSnapshot() {
            var o=arrivalFacts();if(o==null)return null;
            // Never stamp fresh if either physical sample or Core facts are old.
            o.At=o.At<arrivalObservedAt?o.At:arrivalObservedAt;
            o.Latitude=lat;o.Longitude=lon;o.Heading=hdg;o.SpeedKnots=gs;
            o.OnGround=haveIn?(bool?)(onGround>0.5):null;o.ParkingBrake=haveIn?(bool?)(brake>0.5):null;
            o.EnginesOff=haveIn?(bool?)!EnginesOn():null;o.BeaconOff=haveIn?(bool?)(arrivalBeacon<0.5):null;o.DoorOpen=haveIn?(bool?)DoorOpen():null;
            return o;
        }
        // Core calls on the sim thread after DURABLE commit. Replay=true never
        // creates a command; Core queued admission alone must not call this.
        public static void ArrivalCommitted(ArrivalDomain.Draft request,long sequence,bool replay) {
            if(arrivalDriver==null)return;arrivalDriver.Committed(request,sequence,replay,ArrivalSnapshot(),DateTimeOffset.UtcNow);
        }
        public static void ArrivalResult(string session,string jobId,ArrivalDomain.Step step,string state,DateTimeOffset at) {
            if(arrivalDriver!=null)arrivalDriver.Result(session,jobId,step,state,at);
        }
        public static void ArrivalPlan(ArrivalDomain.Plan plan){if(arrivalModel==null)throw new InvalidOperationException("Arrival unavailable");arrivalModel.SetNextPlan(plan);}
        internal static bool ArrivalCanSpawn() { return arrivalDriver==null || arrivalSpawnBudget!=null && arrivalSpawnBudget(DateTimeOffset.UtcNow); }
        static bool ArrivalVisualActive(string kind) {
            if(arrivalModel==null||arrivalDriver==null||!arrivalDriver.Enabled)return false;
            foreach(var pair in arrivalKinds)if(pair.Value==kind&&arrivalActive.ContainsKey(pair.Key)) {
                var state=arrivalModel.State(pair.Key);return state==ArrivalDomain.JobState.Requested||state==ArrivalDomain.JobState.Running;
            }
            return false;
        }
        static void TickArrival(SimConnect sc) {
            if(arrivalDriver==null)return;
            var cost=System.Diagnostics.Stopwatch.StartNew();var now=DateTimeOffset.UtcNow;var buffered=arrivalBus as ArrivalDomain.CoreBusAdapter;if(buffered!=null)buffered.Flush();var observed=ArrivalSnapshot();
            if(observed!=null&&observed.Fresh(now)&&(now-arrivalGuideAt).TotalSeconds>=1) {
                var guide=ArrivalDomain.Stands.Guide(arrivalModel.SelectedStand,observed);
                string key=guide.Stand+"|"+guide.Instruction+"|"+Math.Floor(guide.DistanceM/5);
                if(key!=arrivalGuideKey) {
                    arrivalBus.Report(arrivalModel.ArrivalSession,"ground.job.progress",new Dictionary<string,object>{{"job_id",arrivalModel.ArrivalSession+"-arrival-guidance"},{"status","guidance"},{"stand",guide.Stand},{"instruction",guide.Instruction},{"distance_m",guide.DistanceM},{"along_m",guide.AlongM},{"lateral_m",guide.LateralM},{"stop_mark",guide.StopMark}},now);
                    arrivalGuideKey=key;
                }
                arrivalGuideAt=now;
            }
            arrivalDriver.Tick(observed,now);
            ArrivalDomain.Command command;int count=0;
            while(count++<4&&arrivalCommands.TryDequeue(out command)) {
                Interlocked.Decrement(ref arrivalQueued);
                if(!arrivalDriver.Enabled||!on||couatl||!arrivalModel.CanExecute(ArrivalSnapshot(),now)){arrivalModel.Uncertain(command);continue;}
                try {
                    ArrivalDomain.StartResult outcome;
                    if(command.Step==ArrivalDomain.Step.FuelOrder)outcome=arrivalFuelOrder(arrivalModel.NextPlan);
                    else if(command.Step==ArrivalDomain.Step.NextSession)outcome=arrivalNextSession(arrivalModel.NextPlan);
                    else if(command.Step==ArrivalDomain.Step.Chocks||command.Step==ArrivalDomain.Step.Access||command.Step==ArrivalDomain.Step.Buses)outcome=arrivalFacilities(command);
                    else {
                        string kind;if(!arrivalKinds.TryGetValue(command.Step,out kind))throw new InvalidOperationException("Unknown arrival service");
                        Job prior=J(kind);if(prior.state=="requested"||prior.state=="in_progress"||prior.state=="waiting"||prior.state=="connected")throw new InvalidOperationException("Unmatched ground job already active");
                        string arg=command.Step==ArrivalDomain.Step.Board?command.Passengers.ToString(System.Globalization.CultureInfo.InvariantCulture):command.Step==ArrivalDomain.Step.Refuel?command.FuelKg.ToString(System.Globalization.CultureInfo.InvariantCulture):"";
                        Start(sc,kind,arg,command.Step==ArrivalDomain.Step.Board?command.Passengers:command.Step==ArrivalDomain.Step.Refuel?command.FuelKg:0);
                        arrivalActive[command.Step]=command;arrivalOwnedRevision[command.Step]=J(kind).revision;outcome=ArrivalDomain.StartResult.Started;
                    }
                    if(outcome!=ArrivalDomain.StartResult.Started)arrivalModel.Uncertain(command); else arrivalDriver.Started(command,now);
                }catch(Exception e){arrivalModel.Uncertain(command);Log("meridian ground effect unavailable: "+e.GetType().Name);}
            }
            foreach(var pair in arrivalActive) {
                var job=J(arrivalKinds[pair.Key]);
                var logical=arrivalModel.State(pair.Key);
                if(logical!=ArrivalDomain.JobState.Requested&&logical!=ArrivalDomain.JobState.Running)continue;
                if(job.revision!=arrivalOwnedRevision[pair.Key]){arrivalModel.Uncertain(pair.Value);continue;}
                if(!arrivalDriver.Enabled||!arrivalModel.CanExecute(ArrivalSnapshot(),now)) {
                    Cancel(sc,arrivalKinds[pair.Key]);arrivalModel.Uncertain(pair.Value);continue;
                }
                string state=job.state=="done"?"completed":job.state=="in_progress"||job.state=="requested"||job.state=="waiting"?"running":null;
                if(state!=null)arrivalDriver.Result(pair.Value.Session,pair.Value.JobId,pair.Key,state,now);
            }
            if((now-arrivalCostAt).TotalSeconds>=5) {
                arrivalBus.Report(arrivalModel.ArrivalSession,"ground.job.progress",new Dictionary<string,object>{{"job_id",arrivalModel.ArrivalSession+"-arrival-cost"},{"status","cost"},{"duration_ms",cost.Elapsed.TotalMilliseconds},{"queued_commands",arrivalQueued},{"pace_gated_spawns",true}},now);
                arrivalCostAt=now;
            }
        }
    }
}
#endif
