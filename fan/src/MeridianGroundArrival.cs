// Meridian Ground arrival/turnaround policy. C# 5; no SimConnect, files or native calls.
using System;
using System.Collections.Generic;
using System.Linq;
namespace MooseNet.Meridian.Ground {
    public enum Step { Chocks, Access, Buses, Deboard, Unload, Cleaning, Lavatory, Water, Catering, FuelOrder, Refuel, NextSession, Board, Walkaround }
    public enum JobState { Pending, Requested, Running, Completed, Uncertain, Failed }
    public sealed class Stand {
        public string Id; public double Latitude, Longitude, Heading; public bool Company, Occupied, Jetway, Remote;
    }
    public sealed class Plan {
        public string Reference, Session, Aircraft; public int Passengers; public double FuelKg;
        public void Validate(string arrival) {
            if (!Ids.Valid(Reference) || !Ids.Valid(Session) || Session == arrival || !Ids.Valid(Aircraft) || Passengers < 0 || Passengers > 1000 || !Ids.Finite(FuelKg) || FuelKg <= 0 || FuelKg > 500000) throw new ArgumentException("Invalid next-leg plan");
        }
    }
    public static class Ids {
        public static bool Valid(string s) { return !string.IsNullOrEmpty(s) && s.Length <= 64 && s.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_'); }
        public static bool Finite(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
    }
    public sealed class Observation {
        public DateTimeOffset At; public bool? OnGround, ParkingBrake, EnginesOff, BeaconOff, ChocksSet, DoorOpen, AccessReady, BusesReady;
        public double Latitude, Longitude, Heading, SpeedKnots;
        public int ArrivingPassengers;
        public string Aircraft, ActiveSession, ConfirmedFuelPlan;
        public double? ConfirmedFuelKg;
        public bool Fresh(DateTimeOffset now) { return At <= now && (now - At).TotalSeconds <= 5 && Ids.Finite(Latitude) && Math.Abs(Latitude) <= 90 && Ids.Finite(Longitude) && Math.Abs(Longitude) <= 180 && Ids.Finite(Heading) && Ids.Finite(SpeedKnots) && SpeedKnots >= 0 && ArrivingPassengers >= 0 && ArrivingPassengers <= 1000; }
    }
    public sealed class Guidance {
        public string Stand, Instruction; public double DistanceM, AlongM, LateralM; public bool StopMark;
    }
    public static class Stands {
        public static Stand Select(IEnumerable<Stand> source, string assigned, double lat, double lon) {
            var list = source == null ? new List<Stand>() : source.Where(s => s != null && Ids.Valid(s.Id) && !s.Occupied && Ids.Finite(s.Latitude) && Math.Abs(s.Latitude) <= 90 && Ids.Finite(s.Longitude) && Math.Abs(s.Longitude) <= 180 && Ids.Finite(s.Heading)).ToList();
            if (list.GroupBy(s => s.Id).Any(g => g.Count() != 1)) return null;
            if (!string.IsNullOrEmpty(assigned)) return list.SingleOrDefault(s => s.Id == assigned);
            return list.Where(s => s.Company).OrderBy(s => GroundLogic.Metres(lat, lon, s.Latitude, s.Longitude)).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault();
        }
        public static Guidance Guide(Stand s, Observation o) {
            if (s == null || !o.Fresh(o.At)) return new Guidance { Instruction = "Stand or position unavailable" };
            double north = (s.Latitude - o.Latitude) * GroundLogic.D2R * GroundLogic.EarthR;
            double east = (s.Longitude - o.Longitude) * GroundLogic.D2R * GroundLogic.EarthR * Math.Cos(o.Latitude * GroundLogic.D2R);
            double h = s.Heading * GroundLogic.D2R, along = north * Math.Cos(h) + east * Math.Sin(h), lateral = east * Math.Cos(h) - north * Math.Sin(h);
            double delta = Math.Abs(GroundLogic.Norm360(o.Heading - s.Heading + 180) - 180);
            bool mark = Math.Abs(along) <= 2 && Math.Abs(lateral) <= 2 && delta <= 10 && o.OnGround == true && o.SpeedKnots <= 0.2;
            return new Guidance { Stand = s.Id, AlongM = along, LateralM = lateral, DistanceM = Math.Sqrt(north * north + east * east), StopMark = mark,
                Instruction = mark ? "STOP - set parking brake, shut down, beacon off" : along < -2 ? "Past stop mark - hold for marshaller" : Math.Abs(lateral) > 2 ? "Align with stand centreline" : "Continue slowly to stop mark" };
        }
    }
    public sealed class Draft {
        public string Session, Type = "ground.job.requested", Source = "meridian.ground", JobId, PlanReference, Stand;
        public Step Step; public DateTimeOffset At; public double MinimumSeconds, FuelKg; public int Passengers;
    }
    public sealed class Command {
        public string Session, JobId, PlanReference, Stand; public Step Step; public int Passengers; public double FuelKg;
    }
    public sealed class Job {
        public Step Step; public JobState State; public string Id, Session; public DateTimeOffset Started; public double MinimumSeconds;
    }
    public sealed class Coordinator {
        readonly Dictionary<Step,Job> jobs = new Dictionary<Step,Job>();
        readonly HashSet<string> consumed = new HashSet<string>();
        readonly Dictionary<string,Draft> proposals = new Dictionary<string,Draft>();
        readonly Dictionary<string,long> lastSequence = new Dictionary<string,long>();
        readonly string arrival, aircraft; readonly int arrivingPax;
        Stand stand; Plan next; DateTimeOffset began; DateTimeOffset lastAt;
        public bool Cancelled { get; private set; }
        public string ArrivalSession { get { return arrival; } }
        public Stand SelectedStand { get { return stand; } }
        public Plan NextPlan { get { return next; } }
        public Coordinator(string session, string aircraftId, int passengers, DateTimeOffset started) {
            if (!Ids.Valid(session) || !Ids.Valid(aircraftId) || passengers < 0 || passengers > 1000) throw new ArgumentException("Invalid arrival identity");
            arrival = session; aircraft = aircraftId; arrivingPax = passengers; began = lastAt = started;
            foreach (Step s in Enum.GetValues(typeof(Step))) jobs[s] = new Job { Step = s, State = JobState.Pending };
        }
        public JobState State(Step s) { return jobs[s].State; }
        public bool Ready { get { return !Cancelled && Done(Step.Board) && Done(Step.Walkaround); } }
        public bool OverTarget(DateTimeOffset now) { return !Ready && (now - began).TotalMinutes > 30; }
        public void ChooseStand(IEnumerable<Stand> candidates, string assigned, Observation o) {
            if (jobs.Values.Any(j => j.State != JobState.Pending)) throw new InvalidOperationException("Stand locked after first admitted service");
            var selected = Stands.Select(candidates, assigned, o.Latitude, o.Longitude);
            stand = selected == null ? null : new Stand { Id = selected.Id, Latitude = selected.Latitude, Longitude = selected.Longitude, Heading = selected.Heading, Company = selected.Company, Occupied = selected.Occupied, Jetway = selected.Jetway, Remote = selected.Remote };
        }
        public void SetNextPlan(Plan p) {
            if (p == null) throw new ArgumentNullException("p"); p.Validate(arrival);
            if (p.Aircraft != aircraft) throw new InvalidOperationException("Next leg must match the aircraft");
            if (next != null) { if (next.Reference != p.Reference || next.Session != p.Session || next.Passengers != p.Passengers || next.FuelKg != p.FuelKg) throw new InvalidOperationException("Next plan already fixed; explicit cancellation required"); return; }
            next = new Plan { Reference = p.Reference, Session = p.Session, Aircraft = p.Aircraft, Passengers = p.Passengers, FuelKg = p.FuelKg };
        }
        bool Done(Step s) { return jobs[s].State == JobState.Completed; }
        bool Cold(Observation o, DateTimeOffset now) { return !Cancelled && o != null && o.Fresh(now) && o.Aircraft == aircraft && (o.ActiveSession == arrival || next != null && Done(Step.NextSession) && o.ActiveSession == next.Session) && o.OnGround == true && o.ParkingBrake == true && o.EnginesOff == true && o.BeaconOff == true && o.SpeedKnots <= 0.2 && stand != null && Stands.Guide(stand,o).StopMark; }
        public bool CanExecute(Observation observation, DateTimeOffset now) { return Cold(observation,now); }
        Draft DraftFor(Step step, DateTimeOffset now) {
            string session = step == Step.Board || step == Step.Walkaround ? next.Session : arrival;
            double seconds = step == Step.Deboard ? Math.Max(20, arrivingPax / 21.6 * 60) : step == Step.Board ? Math.Max(20,next.Passengers / 18.0 * 60) : step == Step.Unload ? 120 : step == Step.Cleaning ? 300 : step == Step.Lavatory || step == Step.Water ? 240 : step == Step.Catering ? 90 : step == Step.Walkaround ? 180 : 0;
            return new Draft { Session = session, JobId = session + "-arrival-" + step.ToString().ToLowerInvariant(), Step = step, At = now, MinimumSeconds = seconds, Stand = stand.Id, PlanReference = next == null ? null : next.Reference, FuelKg = next == null ? 0 : next.FuelKg, Passengers = step == Step.Deboard ? arrivingPax : next == null ? 0 : next.Passengers };
        }
        static Draft Copy(Draft d) { return new Draft { Session=d.Session, Type=d.Type, Source=d.Source, JobId=d.JobId, PlanReference=d.PlanReference, Stand=d.Stand, Step=d.Step, At=d.At, MinimumSeconds=d.MinimumSeconds, FuelKg=d.FuelKg, Passengers=d.Passengers }; }
        Draft Stage(Draft d) { Draft existing; if (!proposals.TryGetValue(d.JobId,out existing)) { existing=Copy(d); proposals.Add(d.JobId,existing); } return Copy(existing); }
        static bool Same(Draft a,Draft b) { return a.Session==b.Session && a.JobId==b.JobId && a.Type==b.Type && a.Source==b.Source && a.PlanReference==b.PlanReference && a.Stand==b.Stand && a.Step==b.Step && a.At==b.At && a.MinimumSeconds==b.MinimumSeconds && a.FuelKg==b.FuelKg && a.Passengers==b.Passengers; }
        public IList<Draft> Propose(Observation o, DateTimeOffset now) {
            var result = new List<Draft>(); if (now < lastAt) return result; lastAt = now;
            if (!Cold(o,now)) return result;
            Action<Step,bool> add = (s,ok) => { if (ok && jobs[s].State == JobState.Pending) result.Add(Stage(DraftFor(s,now))); };
            add(Step.Chocks, true);
            bool chocks = Done(Step.Chocks) && o.ChocksSet == true;
            add(Step.Access,chocks); add(Step.Buses,chocks && stand.Remote);
            bool access = Done(Step.Access) && o.AccessReady == true && (!stand.Remote || Done(Step.Buses) && o.BusesReady == true);
            add(Step.Deboard,access && o.DoorOpen == true);
            add(Step.Unload,access);
            add(Step.Cleaning,Done(Step.Deboard)); add(Step.Lavatory,Done(Step.Deboard)); add(Step.Water,Done(Step.Deboard)); add(Step.Catering,Done(Step.Deboard) && next != null);
            add(Step.FuelOrder,next != null && chocks);
            bool order = next != null && Done(Step.FuelOrder) && o.ConfirmedFuelPlan == next.Reference && o.ConfirmedFuelKg.HasValue && Ids.Finite(o.ConfirmedFuelKg.Value) && o.ConfirmedFuelKg.Value > 0 && Math.Abs(o.ConfirmedFuelKg.Value - next.FuelKg) <= 1;
            add(Step.Refuel,order && Done(Step.Deboard));
            bool serviced = Done(Step.Deboard) && Done(Step.Unload) && Done(Step.Cleaning) && Done(Step.Lavatory) && Done(Step.Water) && Done(Step.Catering) && Done(Step.Refuel);
            add(Step.NextSession,serviced && next != null);
            bool leg = serviced && Done(Step.NextSession) && next != null && o.ActiveSession == next.Session;
            add(Step.Board,leg && access && o.DoorOpen == true); add(Step.Walkaround,leg);
            return result;
        }
        // Called ONLY after the Core bus reports the request durably committed.
        // A queued draft is not authority. Replay restores a pending effect as
        // uncertain; it never recreates a SimConnect command.
        public Command CommittedRequest(Draft d, long seq, bool replay, Observation observation, DateTimeOffset now) {
            if (d == null || seq <= 0 || seq > 9007199254740991L || !jobs.ContainsKey(d.Step)) throw new ArgumentException("Invalid committed job");
            var expectedSession = d.Step == Step.Board || d.Step == Step.Walkaround ? next == null ? null : next.Session : arrival;
            if (d.Session != expectedSession || d.JobId != d.Session + "-arrival-" + d.Step.ToString().ToLowerInvariant()) throw new InvalidOperationException("Foreign job identity");
            if (d.Type!="ground.job.requested" || d.Source!="meridian.ground" || !Ids.Valid(d.Stand) || !Ids.Finite(d.MinimumSeconds) || d.MinimumSeconds<0 || d.MinimumSeconds>7200 || d.Passengers<0 || d.Passengers>1000 || !Ids.Finite(d.FuelKg)) throw new InvalidOperationException("Invalid job payload");
            Draft proposed;
            if (!replay && (!proposals.TryGetValue(d.JobId,out proposed) || !Same(d,proposed))) throw new InvalidOperationException("Committed request does not match proposed intent");
            bool permitted = !replay && Propose(observation,now).Any(p => p.JobId==d.JobId);
            long last; if (lastSequence.TryGetValue(d.Session,out last) && seq <= last) return null;
            if (jobs[d.Step].State != JobState.Pending) return null;
            lastSequence[d.Session] = seq; var j = jobs[d.Step]; j.State = replay || !permitted ? JobState.Uncertain : JobState.Requested; j.Id = d.JobId; j.Session = d.Session; j.Started = replay ? d.At : now; j.MinimumSeconds = d.MinimumSeconds;
            if (replay || !permitted || !consumed.Add(d.JobId)) return null;
            return new Command { Session = d.Session, JobId = d.JobId, Step = d.Step, Stand = d.Stand, PlanReference = d.PlanReference, Passengers = d.Passengers, FuelKg = d.FuelKg };
        }
        public void BeginEffect(Command c,DateTimeOffset at) { var j=jobs[c.Step]; if(j.Id!=c.JobId || j.Session!=c.Session || at<j.Started || j.State==JobState.Completed)throw new InvalidOperationException("Invalid effect start"); j.Started=at; j.State=JobState.Running; }
        public Job Snapshot(Step step) { var j=jobs[step]; return new Job {Step=j.Step,State=j.State,Id=j.Id,Session=j.Session,Started=j.Started,MinimumSeconds=j.MinimumSeconds}; }
        public bool ObserveResult(string session, string id, Step step, string status, DateTimeOffset at) {
            var j = jobs[step]; if (j.Session != session || j.Id != id || at < j.Started || j.State == JobState.Pending || j.State == JobState.Completed) return false;
            if (status == "running") { if(j.State==JobState.Running)return false; j.State = JobState.Running; return true; }
            if (status == "completed" && (at-j.Started).TotalSeconds >= j.MinimumSeconds) { j.State=JobState.Completed; return true; }
            if (status == "failed") { j.State=JobState.Failed; return true; }
            return false;
        }
        public void Uncertain(Command command) { var j=jobs[command.Step]; if (j.Id==command.JobId && j.State != JobState.Completed) j.State=JobState.Uncertain; }
        public void Cancel() { Cancelled=true; }
    }
}
