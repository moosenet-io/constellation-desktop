// MooseNet Flight link: reads MSFS 2020/2024 over SimConnect, works out the flight phase, keeps a flight log.
// Output: fan\state\flight.json (1 Hz) and fan\state\flight-log.jsonl (one line per completed flight).
// Runs as its own small process (MooseNetFlight.exe) so a SimConnect fault can never take the deck down.
using System; using System.IO; using System.Linq; using System.Text; using System.Threading; using System.Diagnostics; using System.Globalization;
using System.Collections.Generic; using System.Runtime.InteropServices; using System.Web.Script.Serialization;
using Microsoft.FlightSimulator.SimConnect;

static class FlightLink {
    enum DEF { Main, Gsx } enum REQ { Main, Gsx } enum EVT : uint { None } enum GRP : uint { None }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
    struct Data { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string title;
        public double lat, lon, alt, agl, ias, tas, gs, mach, vs, hdg, oat, fuelLb, onGround, e1, e2, e3, e4, pbrake, gear, tdVel,
            lLanding, lTaxi, lBeacon, lStrobe, lNav, apMaster, flapsIdx, seatbelt, door; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Gsx { public double boarding, deboarding, departure, refuel, catering, paxBoarding, paxTotal, couatl, menuOpen; }
    public static Gsx GsxNow; public static bool GsxSeen;
    static string Root = @"B:\MooseNet\fan"; static string State { get { return Path.Combine(Root, "state"); } }
    static JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
    static void Log(string m) { try { File.AppendAllText(Path.Combine(Root, "logs", "flight.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch (Exception) { } }

    [STAThread] static void Main(string[] args) {
        bool mine; using (Mutex mx = new Mutex(true, @"Local\MooseNetFlight", out mine)) {
            if (!mine) return;
            string exeDir = AppDomain.CurrentDomain.BaseDirectory; DirectoryInfo di = new DirectoryInfo(exeDir);
            for (DirectoryInfo d = di; d != null; d = d.Parent) if (Directory.Exists(Path.Combine(d.FullName, "state")) && Directory.Exists(Path.Combine(d.FullName, "src"))) { Root = d.FullName; break; }
            Log("flight link start, root " + Root);
            string quit = Path.Combine(State, "flight-quit");
            while (true) {
                if (File.Exists(quit)) { try { File.Delete(quit); } catch (Exception) { } Log("quit"); return; }
                string sim = SimRunning();
                if (sim == null) { Engine.Disconnected(); WriteState(); Thread.Sleep(3000); continue; }
                try { RunSession(sim, quit); } catch (Exception e) { Log("session: " + e.GetType().Name + " " + e.Message); }
                Engine.Disconnected(); WriteState(); Thread.Sleep(5000);
            }
        }
    }
    static string SimRunning() {
        if (Process.GetProcessesByName("FlightSimulator2024").Length > 0) return "MSFS 2024";
        if (Process.GetProcessesByName("FlightSimulator").Length > 0) return "MSFS 2020"; return null;
    }
    static void RunSession(string sim, string quit) {
        using (AutoResetEvent ev = new AutoResetEvent(false)) {
            SimConnect sc;
            try { sc = new SimConnect("MooseNet Flight", IntPtr.Zero, 0, ev, 0); } catch (COMException) { return; }   // sim still loading: try again later
            using (sc) {
                bool quitFlag = false;
                sc.OnRecvQuit += delegate { quitFlag = true; };
                sc.OnRecvException += delegate (SimConnect s, SIMCONNECT_RECV_EXCEPTION e) { Log("simconnect exception " + e.dwException); };
                sc.OnRecvSimobjectData += delegate (SimConnect s, SIMCONNECT_RECV_SIMOBJECT_DATA d) { if (d.dwRequestID == (uint)REQ.Main) { Engine.Update((Data)d.dwData[0], sim); WriteState(); } else if (d.dwRequestID == (uint)REQ.Gsx) { GsxNow = (Gsx)d.dwData[0]; GsxSeen = true; } };
                string[][] vars = { new[] { "TITLE", "" }, new[] { "PLANE LATITUDE", "degrees" }, new[] { "PLANE LONGITUDE", "degrees" }, new[] { "PLANE ALTITUDE", "feet" }, new[] { "PLANE ALT ABOVE GROUND", "feet" },
                    new[] { "AIRSPEED INDICATED", "knots" }, new[] { "AIRSPEED TRUE", "knots" }, new[] { "GROUND VELOCITY", "knots" }, new[] { "AIRSPEED MACH", "mach" }, new[] { "VERTICAL SPEED", "feet per minute" },
                    new[] { "PLANE HEADING DEGREES TRUE", "degrees" }, new[] { "AMBIENT TEMPERATURE", "celsius" }, new[] { "FUEL TOTAL QUANTITY WEIGHT", "pounds" }, new[] { "SIM ON GROUND", "bool" },
                    new[] { "GENERAL ENG COMBUSTION:1", "bool" }, new[] { "GENERAL ENG COMBUSTION:2", "bool" }, new[] { "GENERAL ENG COMBUSTION:3", "bool" }, new[] { "GENERAL ENG COMBUSTION:4", "bool" },
                    new[] { "BRAKE PARKING POSITION", "bool" }, new[] { "GEAR HANDLE POSITION", "bool" }, new[] { "PLANE TOUCHDOWN NORMAL VELOCITY", "feet per second" },
                    new[] { "LIGHT LANDING", "bool" }, new[] { "LIGHT TAXI", "bool" }, new[] { "LIGHT BEACON", "bool" }, new[] { "LIGHT STROBE", "bool" }, new[] { "LIGHT NAV", "bool" },
                    new[] { "AUTOPILOT MASTER", "bool" }, new[] { "FLAPS HANDLE INDEX", "number" }, new[] { "CABIN SEATBELTS ALERT SWITCH", "bool" }, new[] { "EXIT OPEN:0", "percent" } };
                foreach (string[] v in vars) sc.AddToDataDefinition(DEF.Main, v[0], v[1] == "" ? null : v[1], v[1] == "" ? SIMCONNECT_DATATYPE.STRING256 : SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
                sc.RegisterDataDefineStruct<Data>(DEF.Main);
                sc.RequestDataOnSimObject(REQ.Main, DEF.Main, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0);
                // GSX Pro state (couatl L:vars; all zero when GSX is not running)
                foreach (string lv in new[] { "FSDT_GSX_BOARDING_STATE", "FSDT_GSX_DEBOARDING_STATE", "FSDT_GSX_DEPARTURE_STATE", "FSDT_GSX_REFUELING_STATE", "FSDT_GSX_CATERING_STATE", "FSDT_GSX_NUMPASSENGERS_BOARDING_TOTAL", "FSDT_GSX_NUMPASSENGERS", "FSDT_GSX_COUATL_STARTED", "FSDT_GSX_MENU_OPEN" })
                    sc.AddToDataDefinition(DEF.Gsx, "L:" + lv, "number", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
                sc.RegisterDataDefineStruct<Gsx>(DEF.Gsx);
                sc.RequestDataOnSimObject(REQ.Gsx, DEF.Gsx, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0);
                Dictionary<string, uint> evIds = new Dictionary<string, uint>(); Dictionary<string, uint> lvDefs = new Dictionary<string, uint>(); uint nextEv = 100, nextDef = 100;
                Action<string> command = delegate (string line) {
                    string[] p = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2) return;
                    double val = 0; if (p.Length > 2) double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out val);
                    if (p[0] == "event") { string name = p[1].ToUpperInvariant(); if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Z0-9_]{2,64}$")) return; uint id;
                        if (!evIds.TryGetValue(name, out id)) { id = nextEv++; sc.MapClientEventToSimEvent((EVT)id, name); evIds[name] = id; }
                        sc.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, (EVT)id, (uint)(int)val, (GRP)SimConnect.SIMCONNECT_GROUP_PRIORITY_HIGHEST, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY); Log("cmd event " + name + " " + val); }
                    else if (p[0] == "lvar") { string name = p[1]; if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9_]{2,80}$")) return; uint d;
                        if (!lvDefs.TryGetValue(name, out d)) { d = nextDef++; sc.AddToDataDefinition((DEF)d, "L:" + name, "number", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED); sc.RegisterDataDefineStruct<double>((DEF)d); lvDefs[name] = d; }
                        sc.SetDataOnSimObject((DEF)d, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_DATA_SET_FLAG.DEFAULT, val); Log("cmd lvar " + name + " " + val); }
                };
                string cmdFile = Path.Combine(State, "flight-cmd.txt");
                Log("connected to " + sim);
                DateTime last = DateTime.Now;
                while (!quitFlag) {
                    if (ev.WaitOne(200)) { try { sc.ReceiveMessage(); last = DateTime.Now; } catch (COMException) { break; } }
                    try { if (File.Exists(cmdFile)) { string[] lines = File.ReadAllLines(cmdFile); File.Delete(cmdFile); foreach (string l in lines) { try { command(l); } catch (Exception e) { Log("cmd " + l + ": " + e.Message); } } } } catch (IOException) { }
                    if (File.Exists(quit) || SimRunning() == null) break;
                    if ((DateTime.Now - last).TotalSeconds > 20) { Log("no data for 20 s - reconnecting"); break; }
                }
                Log("disconnected from " + sim);
            }
        }
    }
    static void WriteState() {
        try { string tmp = Path.Combine(State, "flight.json.tmp"), f = Path.Combine(State, "flight.json");
            File.WriteAllText(tmp, Js.Serialize(Engine.Snapshot())); if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); } catch (Exception) { }
    }

    // ================= phase engine =================
    static class Engine {
        static bool connected; static string sim = "", aircraft = "", phase = "preshow", cand = ""; static DateTime phaseSince = DateTime.UtcNow, candSince = DateTime.UtcNow;
        static Data d; static bool airborneOnce, landed, logged; static DateTime takeoffAt, touchdownAt, blockStart = DateTime.MinValue, lastSample = DateTime.MinValue, lastTrack = DateTime.MinValue, parkedAt = DateTime.MinValue;
        static double maxMach, maxAlt, distNm, fuelStartKg = -1, landingFpm = double.NaN, prevLat = double.NaN, prevLon = double.NaN, origLat, origLon;
        static bool mach2Done, tocDone, todDone; static List<object> events = new List<object>(); static List<double[]> track = new List<double[]>();
        static Dictionary<string, object> plan; static DateTime planAt = DateTime.MinValue;
        static int Engines { get { return (d.e1 > 0.5 ? 1 : 0) + (d.e2 > 0.5 ? 1 : 0) + (d.e3 > 0.5 ? 1 : 0) + (d.e4 > 0.5 ? 1 : 0); } }

        public static void Disconnected() { if (connected) Log("sim gone"); connected = false; if (phase != "parked") SetPhase("preshow"); }
        static void ResetFlight() { airborneOnce = landed = logged = false; maxMach = maxAlt = distNm = 0; fuelStartKg = -1; landingFpm = double.NaN; mach2Done = tocDone = todDone = false;
            events.Clear(); track.Clear(); blockStart = DateTime.MinValue; parkedAt = DateTime.MinValue; prevLat = prevLon = double.NaN; }
        static void Event(string type, double value) { events.Add(new Dictionary<string, object> { { "t", DateTime.UtcNow.ToString("o") }, { "type", type }, { "value", Math.Round(value, 2) } }); Log("event " + type + " " + value.ToString("0.##")); }
        static void SetPhase(string p) { if (p == phase) return; Log("phase " + phase + " -> " + p); phase = p; phaseSince = DateTime.UtcNow; cand = p; candSince = DateTime.UtcNow; }

        public static void Update(Data n, string simName) {
            DateTime now = DateTime.UtcNow; bool wasGround = d.onGround > 0.5; double pLat = d.lat, pLon = d.lon; bool first = !connected;
            connected = true; sim = simName; d = n; aircraft = (n.title ?? "").Trim();
            bool ground = n.onGround > 0.5, inMenu = Math.Abs(n.lat) < 0.01 && Math.Abs(n.lon) < 0.01;
            if (inMenu) { if (phase != "parked") SetPhase("preshow"); return; }
            if (!first && ground && Nm(pLat, pLon, n.lat, n.lon) > 30) { Log("relocated - new flight"); ResetFlight(); SetPhase("prep"); }   // flight loaded somewhere else
            if (phase == "parked" && Engines > 0) { ResetFlight(); SetPhase("taxi"); }   // next leg from the same gate
            if (blockStart == DateTime.MinValue && (Engines > 0 || n.gs > 3)) { blockStart = now; fuelStartKg = n.fuelLb * 0.45359237; }
            // edges: takeoff / touchdown switch at once
            if (!first && wasGround && !ground) { airborneOnce = true; takeoffAt = now; origLat = n.lat; origLon = n.lon; Event("takeoff", n.ias); SetPhase("takeoff"); }
            if (!first && !wasGround && ground && airborneOnce && !landed) { landed = true; touchdownAt = now; landingFpm = -Math.Abs(n.tdVel) * 60; if (Math.Abs(landingFpm) < 1) landingFpm = Math.Min(0, n.vs); Event("touchdown", landingFpm); SetPhase("landed"); }
            // stats
            if (!ground) { maxMach = Math.Max(maxMach, n.mach); maxAlt = Math.Max(maxAlt, n.alt); }
            if (!mach2Done && n.mach >= 2.0) { mach2Done = true; Event("mach2", n.mach); }
            if (!double.IsNaN(prevLat) && (n.gs > 3)) distNm += Nm(prevLat, prevLon, n.lat, n.lon); prevLat = n.lat; prevLon = n.lon;
            if (!ground && (now - lastTrack).TotalSeconds >= 20) { lastTrack = now; track.Add(new[] { Math.Round(n.lat, 4), Math.Round(n.lon, 4), Math.Round(n.alt) }); if (track.Count > 600) track = track.Where((x, i) => i % 2 == 0).ToList(); }
            // classify with hysteresis (8 s)
            string c = Classify(n, ground);
            if (c != phase) { if (c != cand) { cand = c; candSince = now; } else if ((now - candSince).TotalSeconds >= 8) SetPhase(c); } else cand = c;
            if (phase == "cruise" && !tocDone) { tocDone = true; Event("topofclimb", n.alt); }
            if (phase == "descent" && !todDone) { todDone = true; Event("topofdescent", n.alt); }
            if (phase == "parked") { if (parkedAt == DateTime.MinValue) parkedAt = now; if (!logged && airborneOnce && landed) { logged = true; WriteLog(n); } } else parkedAt = DateTime.MinValue;
        }
        static string Classify(Data n, bool ground) {
            int eng = Engines;
            if (ground) {
                if (!airborneOnce) return eng == 0 ? "prep" : (n.gs > 40 ? "takeoff" : "taxi");
                return (n.gs < 2 && eng == 0) ? "parked" : "landed";
            }
            double sinceTo = (DateTime.UtcNow - takeoffAt).TotalSeconds;
            if (n.vs > 1000 || (n.vs > 300 && n.alt < 25000)) return (n.agl < 2500 && sinceTo < 300) ? "takeoff" : "climb";
            if (n.vs < -1000 || (n.vs < -500 && n.alt < 25000)) return n.agl < 4000 ? "approach" : "descent";
            if (n.alt > 10000 && n.agl > 4000) return "cruise";
            if (n.agl < 4000 && (phase == "descent" || phase == "approach")) return "approach";
            return phase == "preshow" || phase == "prep" ? "climb" : phase;
        }
        static void WriteLog(Data n) {
            try {
                Dictionary<string, object> p = Plan(); string orig = "", dest = ""; double[] ol = { origLat, origLon }, dl = { n.lat, n.lon };
                if (p != null) { object o, de; if (p.TryGetValue("orig", out o) && Near(o, origLat, origLon)) { orig = S(o, "icao"); ol = LL(o, ol); } if (p.TryGetValue("dest", out de) && Near(de, n.lat, n.lon)) { dest = S(de, "icao"); dl = LL(de, dl); } }
                var rec = new Dictionary<string, object> { { "date", takeoffAt.ToString("o") }, { "orig", orig }, { "dest", dest }, { "orig_ll", new[] { Math.Round(ol[0], 4), Math.Round(ol[1], 4) } }, { "dest_ll", new[] { Math.Round(dl[0], 4), Math.Round(dl[1], 4) } },
                    { "dist_nm", Math.Round(distNm) }, { "air_s", (int)(touchdownAt - takeoffAt).TotalSeconds }, { "block_s", blockStart == DateTime.MinValue ? 0 : (int)(DateTime.UtcNow - blockStart).TotalSeconds },
                    { "max_mach", Math.Round(maxMach, 2) }, { "max_alt_ft", Math.Round(maxAlt) }, { "landing_fpm", double.IsNaN(landingFpm) ? 0 : Math.Round(landingFpm) },
                    { "fuel_used_kg", fuelStartKg < 0 ? 0 : Math.Round(fuelStartKg - n.fuelLb * 0.45359237) }, { "sim", sim }, { "aircraft", aircraft }, { "source", "moosenet" } };
                File.AppendAllText(Path.Combine(State, "flight-log.jsonl"), Js.Serialize(rec) + "\n"); Log("flight logged " + orig + "-" + dest + " " + Math.Round(distNm) + " nm");
            } catch (Exception e) { Log("log: " + e.Message); }
        }
        static Dictionary<string, object> Plan() {
            if ((DateTime.Now - planAt).TotalSeconds > 30) { planAt = DateTime.Now; try { var p = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(State, "simbrief.json"))); plan = p != null && S(p, "ok") == "True" ? p : null; } catch (Exception) { plan = null; } }
            return plan;
        }
        static bool Near(object apt, double lat, double lon) { double[] ll = LL(apt, null); return ll != null && Nm(ll[0], ll[1], lat, lon) < 40; }
        static double[] LL(object apt, double[] dflt) { double a, b; return double.TryParse(S(apt, "lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out a) && double.TryParse(S(apt, "lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out b) && (a != 0 || b != 0) ? new[] { a, b } : dflt; }
        static string S(object o, string k) { var dd = o as Dictionary<string, object>; return dd != null && dd.ContainsKey(k) && dd[k] != null ? Convert.ToString(dd[k], CultureInfo.InvariantCulture) : ""; }

        public static Dictionary<string, object> Snapshot() {
            var r = new Dictionary<string, object> { { "connected", connected }, { "sim", connected ? sim : null }, { "aircraft", aircraft }, { "phase", phase }, { "phase_since", phaseSince.ToString("o") }, { "updated", DateTime.UtcNow.ToString("o") } };
            if (connected) {
                r["lat"] = Math.Round(d.lat, 5); r["lon"] = Math.Round(d.lon, 5); r["alt_ft"] = Math.Round(d.alt); r["agl_ft"] = Math.Round(d.agl); r["ias_kt"] = Math.Round(d.ias); r["tas_kt"] = Math.Round(d.tas); r["gs_kt"] = Math.Round(d.gs);
                r["mach"] = Math.Round(d.mach, 3); r["vs_fpm"] = Math.Round(d.vs); r["hdg"] = Math.Round(d.hdg); r["oat_c"] = Math.Round(d.oat, 1); r["fuel_kg"] = Math.Round(d.fuelLb * 0.45359237);
                r["lights"] = new Dictionary<string, object> { { "landing", d.lLanding > 0.5 }, { "taxi", d.lTaxi > 0.5 }, { "beacon", d.lBeacon > 0.5 }, { "strobe", d.lStrobe > 0.5 }, { "nav", d.lNav > 0.5 } };
                r["ap_master"] = d.apMaster > 0.5; r["flaps_index"] = (int)Math.Round(d.flapsIdx); r["seatbelts"] = d.seatbelt > 0.5; r["door_pct"] = Math.Round(d.door);
                if (GsxSeen) r["gsx"] = new Dictionary<string, object> { { "running", GsxNow.couatl > 0.5 }, { "boarding", (int)GsxNow.boarding }, { "deboarding", (int)GsxNow.deboarding }, { "departure", (int)GsxNow.departure },
                    { "refuel", (int)GsxNow.refuel }, { "catering", (int)GsxNow.catering }, { "pax_boarded", (int)GsxNow.paxBoarding }, { "pax_total", (int)GsxNow.paxTotal }, { "menu_open", GsxNow.menuOpen > 0.5 } };
                r["on_ground"] = d.onGround > 0.5; r["engines_running"] = Engines; r["parking_brake"] = d.pbrake > 0.5; r["gear_down"] = d.gear > 0.5;
            }
            r["max"] = new Dictionary<string, object> { { "mach", Math.Round(maxMach, 2) }, { "alt_ft", Math.Round(maxAlt) } };
            r["landing_fpm"] = double.IsNaN(landingFpm) ? null : (object)Math.Round(landingFpm);
            r["block_s"] = blockStart == DateTime.MinValue ? 0 : (int)(DateTime.UtcNow - blockStart).TotalSeconds;
            r["air_s"] = !airborneOnce ? 0 : (int)((landed ? touchdownAt : DateTime.UtcNow) - takeoffAt).TotalSeconds;
            r["dist_flown_nm"] = Math.Round(distNm); r["dist_to_go_nm"] = null; r["eta_utc"] = null;
            Dictionary<string, object> p = Plan(); object de;
            if (connected && p != null && p.TryGetValue("dest", out de)) { double[] dl = LL(de, null); if (dl != null) { double dtg = Nm(d.lat, d.lon, dl[0], dl[1]); r["dist_to_go_nm"] = Math.Round(dtg); if (d.gs > 80 && d.onGround < 0.5) r["eta_utc"] = DateTime.UtcNow.AddHours(dtg / d.gs).ToString("o"); } }
            r["events"] = events.ToList(); r["track"] = track.ToList();
            return r;
        }
    }
    static double Nm(double la1, double lo1, double la2, double lo2) {
        double r = Math.PI / 180, dla = (la2 - la1) * r, dlo = (lo2 - lo1) * r;
        double a = Math.Sin(dla / 2) * Math.Sin(dla / 2) + Math.Cos(la1 * r) * Math.Cos(la2 * r) * Math.Sin(dlo / 2) * Math.Sin(dlo / 2);
        return 3440.065 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
