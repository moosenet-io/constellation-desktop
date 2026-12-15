// ================= ground services (GSX replacement; operator 2026-12-11 15:09 PT "build me the GSX replacement", GSX retired 15:12 PT) =================
// Part of MooseNetFlight.exe (FlightLink is a partial class). Runs our own turnaround jobs in the sim and plays the GSX-provider role so
// the DeckHost MSFS panel's existing GSX menu, BeyondATC and GSX-aware aircraft keep working without GSX:
//  - publishes the documented FSDT_GSX_* state L:vars from our job states (codes 1..6), counters, the pushback freeze flag;
//  - answers the menu protocol: L:FSDT_GSX_MENU_OPEN / _MENU_CHOICE, the menu + tooltip text files under the FSDT root from the
//    registry, events EXTERNAL_SYSTEM_TOGGLE / EXTERNAL_SYSTEM_SET; every menu event is logged (first BeyondATC flight shows its wording);
//  - jobs: refuel (real tank quantities at a pump rate), board/deboard (payload stations, bags to cargo stations, door wait),
//    pushback (frozen lat/lon/attitude, our path at frame rate, brake prompts), jetway (TOGGLE_JETWAY), GPU (TOGGLE_EXTERNAL_POWER),
//    catering and de-icing (timed, state only until the galley/holdover models land).
// Never runs while a Couatl process is up. Settings in state\constellation.ini: msfs.ground=off disables it; msfs.ground.pax_kg (84),
// .bag_kg (20), .board_ppm (18), .fuel_kgmin (1500), .push_speed (1.3 m/s), .push_radius_m (30), .push_straight_m (15),
// .push_after_m (10), .pax_default (100). Status: state\msfs\ground.json. Commands (flight-cmd.txt): "ground <board N|deboard|refuel KG|
// push tail-left|tail-right|straight|jetway|gpu|catering|deice|cancel KIND|menu open|menu choose N>".
using System; using System.IO; using System.Linq; using System.Text; using System.Diagnostics; using System.Globalization;
using System.Collections.Generic; using System.Runtime.InteropServices; using Microsoft.FlightSimulator.SimConnect;

static partial class FlightLink {
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct GrIn { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public double[] v; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct GrPos { public double lat, lon, hdg; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct GrFuel { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 11)] public double[] q; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct GrGsx { public double open, choice, remote, numPax; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)] internal struct GrName { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string n; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct GrDbl { public double v; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct GrPark { public int name, suffix; public uint number; public int type; public float hdg, radius, biasX, biasZ; }

    static partial class Ground {
        const int DIn = 8000, DPos = 8002, DFuel = 8003, DGsx = 8004, DName0 = 8010, DWt0 = 8040, DSet0 = 8070, DFac = 8090, DAptList = 8091, DLv0 = 8200; const uint EvBase = 9100;
        // airport + stands (facility API): request ids 7950..7999 (FlightLink.Fac uses 7000..7900 and ignores ours)
        static List<GroundLogic.Stand> stands = new List<GroundLogic.Stand>(), standsTmp = new List<GroundLogic.Stand>(); static List<int> standOrder = new List<int>();
        static string aptIcao = "", aptAsked = "", aptBest = ""; static double aptLat, aptLon, aptBestD = double.MaxValue; static uint facReq = 7950; static DateTime aptAskAt = DateTime.MinValue;
        static int curStand = -1, selStand = -1, standPending = -2; static DateTime standPendingAt = DateTime.MinValue; static bool wasAir;
        static readonly string[] Tanks = { "CENTER", "CENTER2", "CENTER3", "LEFT MAIN", "RIGHT MAIN", "LEFT AUX", "RIGHT AUX", "LEFT TIP", "RIGHT TIP", "EXTERNAL1", "EXTERNAL2" };
        const int MaxSt = 20;
        // live aircraft data (index map of GrIn.v)
        static double lat, lon, hdg, onGround, gs, brake, lbPerGal = 6.7, wingspanFt, stCount, cabinDoor, exit0; static double[] eng = new double[4], cap = new double[11], qty = new double[11];
        static string[] stNames = new string[0]; static double[] stWt = new double[MaxSt]; static int namesGot; static bool haveIn, defined, frameRate;
        static GrGsx gsxIn; static bool gsxSeen; static double lastOpen, lastChoice = -2;
        // provider
        static bool on = true, couatl, published; static DateTime cfgAt = DateTime.MinValue, couatlAt = DateTime.MinValue, statAt = DateTime.MinValue, aliveAt = DateTime.MinValue, namesAt = DateTime.MinValue;
        static Dictionary<string, string> cfg = new Dictionary<string, string>();
        static Dictionary<string, int> lvDef = new Dictionary<string, int>(); static Dictionary<string, double> lvLast = new Dictionary<string, double>(); static int nextLv = DLv0;
        static Dictionary<string, uint> evId = new Dictionary<string, uint>(); static uint nextEv = EvBase;
        static List<string> events = new List<string>(); static string tooltip = "";
        static GroundLogic.Menu menu; static string menuDir;
        // jobs
        class Job { public string kind, state = "available", note = ""; public double target, done, total; public DateTime at = DateTime.Now; public long revision; }
        static Dictionary<string, Job> jobs = new Dictionary<string, Job>();
        static readonly string[] Kinds = { "deboard", "catering", "refuel", "board", "push", "deice", "jetway", "stairs", "gpu", "cleaning", "lavatory", "water", "walkaround", "unload" };
        // timed services (operator 2026-12-11 23:55): seconds from msfs.ground.<kind>_s; vehicles from config\msfs\concorde-services.json
        static readonly Dictionary<string, double> TimedDefault = new Dictionary<string, double> { { "catering", 90 }, { "deice", 120 }, { "cleaning", 300 }, { "lavatory", 240 }, { "water", 240 }, { "walkaround", 180 }, { "unload", 120 } };
        static readonly Dictionary<string, string> TimedName = new Dictionary<string, string> { { "catering", "Catering" }, { "deice", "De-icing" }, { "cleaning", "Cabin cleaning" }, { "lavatory", "Lavatory service" }, { "water", "Potable water" }, { "walkaround", "Pilot walk-around" }, { "unload", "Baggage unload" } };
        static double[] fuelTarget; static double fuelPumpedGal; static int boarded, boardTarget; static bool gpuOn;
        static GroundLogic.PushPath path; static double pushS, pushLat0, pushLon0, pushHdg0; static string pushPhase = ""; static Stopwatch pushSw = new Stopwatch();

        static double C(string k, double d) { string v; double r; return cfg.TryGetValue("msfs.ground." + k, out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : d; }
        static void Ev(string m) { string l = DateTime.Now.ToString("HH:mm:ss") + " " + m; lock (events) { events.Add(l); if (events.Count > 50) events.RemoveAt(0); } Log("ground: " + m); }
        public static bool Owns(uint req) { return req >= DIn && req < DLv0; }
        static Job J(string k) { Job j; if (!jobs.TryGetValue(k, out j)) { j = new Job { kind = k }; jobs[k] = j; } return j; }

        public static void Define(SimConnect sc) {
            Props.Define(sc);
            defined = haveIn = frameRate = gsxSeen = published = false; namesGot = 0; stNames = new string[0]; lvDef.Clear(); lvLast.Clear(); nextLv = DLv0; evId.Clear(); nextEv = EvBase; menu = null;
            var names = new List<string[]> { new[] { "PLANE LATITUDE", "degrees" }, new[] { "PLANE LONGITUDE", "degrees" }, new[] { "PLANE HEADING DEGREES TRUE", "degrees" }, new[] { "SIM ON GROUND", "bool" },
                new[] { "GROUND VELOCITY", "knots" }, new[] { "BRAKE PARKING POSITION", "bool" } };
            for (int i = 1; i <= 4; i++) names.Add(new[] { "GENERAL ENG COMBUSTION:" + i, "bool" });
            names.Add(new[] { "FUEL WEIGHT PER GALLON", "pounds" });
            foreach (string t in Tanks) names.Add(new[] { "FUEL TANK " + t + " CAPACITY", "gallons" });
            foreach (string t in Tanks) names.Add(new[] { "FUEL TANK " + t + " QUANTITY", "gallons" });
            names.Add(new[] { "EXIT OPEN:0", "percent" }); names.Add(new[] { "WING SPAN", "feet" }); names.Add(new[] { "PAYLOAD STATION COUNT", "number" }); names.Add(new[] { "L:Cabin_Door_Switch", "number" });
#if MERIDIAN_GROUND_ARRIVAL
            names.Add(new[] { "LIGHT BEACON", "bool" });
#endif
            while (names.Count < 64) names.Add(new[] { "SIM ON GROUND", "bool" });
            foreach (string[] n in names) sc.AddToDataDefinition((DEF)DIn, n[0], n[1], SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<GrIn>((DEF)DIn);
            sc.RequestDataOnSimObject((REQ)DIn, (DEF)DIn, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0);
            foreach (string n in new[] { "PLANE LATITUDE", "PLANE LONGITUDE", "PLANE HEADING DEGREES TRUE" }) sc.AddToDataDefinition((DEF)DPos, n, "degrees", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<GrPos>((DEF)DPos);
            foreach (string t in Tanks) sc.AddToDataDefinition((DEF)DFuel, "FUEL TANK " + t + " QUANTITY", "gallons", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<GrFuel>((DEF)DFuel);
            foreach (string n in new[] { "L:FSDT_GSX_MENU_OPEN", "L:FSDT_GSX_MENU_CHOICE", "L:FSDT_GSX_SET_REMOTECONTROL", "L:FSDT_GSX_NUMPASSENGERS" }) sc.AddToDataDefinition((DEF)DGsx, n, "number", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<GrGsx>((DEF)DGsx);
            sc.RequestDataOnSimObject((REQ)DGsx, (DEF)DGsx, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.VISUAL_FRAME, SIMCONNECT_DATA_REQUEST_FLAG.CHANGED, 0, 0, 0);
            foreach (string k in Kinds) J(k);
            // airport + parking spots; the AIRPORT record must keep FlightLink.Fac's FApt layout (registered per type, shared)
            foreach (string f in new[] { "OPEN AIRPORT", "LATITUDE", "LONGITUDE", "ALTITUDE", "N_RUNWAYS", "N_APPROACHES", "N_DEPARTURES", "N_ARRIVALS",
                "OPEN TAXI_PARKING", "NAME", "SUFFIX", "NUMBER", "TYPE", "HEADING", "RADIUS", "BIAS_X", "BIAS_Z", "CLOSE TAXI_PARKING", "CLOSE AIRPORT" }) sc.AddToFacilityDefinition((DEF)DFac, f);
            sc.RegisterFacilityDataDefineStruct<GrPark>(SIMCONNECT_FACILITY_DATA_TYPE.TAXI_PARKING);
            sc.OnRecvAirportList += delegate (SimConnect s2, SIMCONNECT_RECV_AIRPORT_LIST d) { try { AptList(d); } catch (Exception e) { Log("ground: airport list " + e.Message); } };
            sc.OnRecvFacilityData += delegate (SimConnect s2, SIMCONNECT_RECV_FACILITY_DATA d) { try { FacData(d); } catch (Exception e) { Log("ground: facility " + e.Message); } };
            sc.OnRecvFacilityDataEnd += delegate (SimConnect s2, SIMCONNECT_RECV_FACILITY_DATA_END d) { if (d.RequestId == facReq) { stands = standsTmp; standsTmp = new List<GroundLogic.Stand>(); standOrder = GroundLogic.StandOrder(stands); aptIcao = aptAsked; Ev(aptIcao + ": " + stands.Count + " parking positions"); } };
            stands = new List<GroundLogic.Stand>(); standOrder = new List<int>(); aptIcao = aptAsked = ""; curStand = selStand = -1; aptAskAt = DateTime.MinValue;
            menuDir = MenuDir(); defined = true; Ev("defined; menu files " + (menuDir ?? "unavailable"));
        }
        static object Fld(object o, params string[] names) { foreach (string n in names) { var f = o.GetType().GetField(n); if (f != null) return f.GetValue(o); var p = o.GetType().GetProperty(n); if (p != null) return p.GetValue(o, null); } return null; }
        static void AptList(SIMCONNECT_RECV_AIRPORT_LIST d) {
            if (d.dwEntryNumber == 0) { aptBest = ""; aptBestD = double.MaxValue; }
            if (d.dwEntryNumber == 0 && d.rgData != null && d.rgData.Length > 0 && aptDiag < 3) { aptDiag++; object o0 = d.rgData[0]; Ev("airport list: " + d.dwArraySize + " in packet " + (d.dwEntryNumber + 1) + "/" + d.dwOutOf + ", type " + o0.GetType().Name + ", fields " + string.Join(",", o0.GetType().GetFields().Select(f => f.Name).ToArray()) + ", us " + lat.ToString("F4") + "," + lon.ToString("F4")); }
            foreach (object o in d.rgData) { string id = Convert.ToString(Fld(o, "Ident", "Icao", "ICAO")); double la = Convert.ToDouble(Fld(o, "Latitude")), lo = Convert.ToDouble(Fld(o, "Longitude"));
                double m = GroundLogic.Metres(lat, lon, la, lo); if (!string.IsNullOrEmpty(id) && m < aptBestD) { aptBestD = m; aptBest = id.Trim(); } }
            if (d.dwEntryNumber + 1 >= d.dwOutOf && aptDiag < 6) { aptDiag++; Ev("airport list done: nearest " + (aptBest == "" ? "none" : aptBest) + " at " + (aptBestD == double.MaxValue ? "-" : Math.Round(aptBestD) + " m")); }
            if (d.dwEntryNumber + 1 >= d.dwOutOf && aptBest != "" && aptBestD < 8000 && aptBest != aptIcao && aptBest != aptAsked) AskAirport = aptBest;
        }
        static string AskAirport; static int aptDiag, aptReqs, ignoredChoices;
        static void FacData(SIMCONNECT_RECV_FACILITY_DATA d) {
            if (d.UserRequestId != facReq || d.Data == null || d.Data.Length == 0) return; var t = (SIMCONNECT_FACILITY_DATA_TYPE)d.Type;
            if (t == SIMCONNECT_FACILITY_DATA_TYPE.AIRPORT) { var a = (FApt)d.Data[0]; aptLat = a.lat; aptLon = a.lon; }
            else if (t == SIMCONNECT_FACILITY_DATA_TYPE.TAXI_PARKING) { var p = (GrPark)d.Data[0]; double la, lo; GroundLogic.StandPos(aptLat, aptLon, p.biasX, p.biasZ, out la, out lo);
                standsTmp.Add(new GroundLogic.Stand { name = p.name, suffix = p.suffix, number = p.number, type = p.type, hdg = p.hdg, radius = Math.Max(8, p.radius), lat = la, lon = lo }); }
        }
        static string StandLabel(int i) { if (i < 0 || i >= stands.Count) return ""; var s = stands[i]; return GroundLogic.StandName(s.name, s.number, s.suffix); }
        static void PublishGate(SimConnect sc) {
            int i = selStand >= 0 ? selStand : curStand;
            if (i < 0 || i >= stands.Count) { SetL(sc, "FSDT_GSX_SetGate_Name", -1); SetL(sc, "FSDT_GSX_SetGate_Number", -1); SetL(sc, "FSDT_GSX_SetGate_Suffix", -1); return; }
            SetL(sc, "FSDT_GSX_SetGate_Name", stands[i].name); SetL(sc, "FSDT_GSX_SetGate_Number", stands[i].number); SetL(sc, "FSDT_GSX_SetGate_Suffix", stands[i].suffix);
        }
        static string MenuDir() {
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Fsdreamteam")) { string r = k == null ? null : k.GetValue("root") as string;
                if (string.IsNullOrEmpty(r)) return null; string d = Path.Combine(r, @"MSFS\fsdreamteam-gsx-pro\html_ui\InGamePanels\FSDT_GSX_Panel"); Directory.CreateDirectory(d); return d; } }
            catch (Exception e) { Log("ground: menu dir " + e.Message); return null; }
        }
        static void DefineStations(SimConnect sc, int n) {
            n = Math.Min(n, MaxSt); stNames = new string[n];
            for (int i = 0; i < n; i++) {
                int dn = DName0 + i, dw = DWt0 + i;
                try { sc.ClearDataDefinition((DEF)dn); sc.ClearDataDefinition((DEF)dw); } catch (Exception) { }
                sc.AddToDataDefinition((DEF)dn, "PAYLOAD STATION NAME:" + (i + 1), null, SIMCONNECT_DATATYPE.STRING64, 0, SimConnect.SIMCONNECT_UNUSED); sc.RegisterDataDefineStruct<GrName>((DEF)dn);
                sc.RequestDataOnSimObject((REQ)dn, (DEF)dn, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.ONCE, 0, 0, 0, 0);
                sc.AddToDataDefinition((DEF)dw, "PAYLOAD STATION WEIGHT:" + (i + 1), "pounds", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED); sc.RegisterDataDefineStruct<GrDbl>((DEF)dw);
                sc.RequestDataOnSimObject((REQ)dw, (DEF)dw, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0);
            }
            namesGot = 0; namesAt = DateTime.Now; Ev("payload stations: " + n);
        }
        public static void Data(SIMCONNECT_RECV_SIMOBJECT_DATA d) {
            uint r = d.dwRequestID;
            if (r == DIn) { double[] v = ((GrIn)d.dwData[0]).v; lat = v[0]; lon = v[1]; hdg = v[2]; onGround = v[3]; gs = v[4]; brake = v[5]; for (int i = 0; i < 4; i++) eng[i] = v[6 + i];
                lbPerGal = v[10] > 0 ? v[10] : 6.7; for (int i = 0; i < 11; i++) { cap[i] = v[11 + i]; qty[i] = v[22 + i]; } exit0 = v[33]; wingspanFt = v[34]; stCount = v[35]; cabinDoor = v[36]; haveIn = true;
#if MERIDIAN_GROUND_ARRIVAL
                arrivalBeacon=v[37]; arrivalObservedAt=DateTimeOffset.UtcNow;
#endif
            }
            #if MERIDIAN_SST_GROUND
            else if(r==DSst)SstPhysicalData(d);
#endif
            else if (r == DGsx) { gsxIn = (GrGsx)d.dwData[0]; gsxSeen = true; }
            else if (r >= DName0 && r < DName0 + MaxSt) { int i = (int)(r - DName0); if (i < stNames.Length) { stNames[i] = ((GrName)d.dwData[0]).n ?? ""; namesGot++; } }
            else if (r >= DWt0 && r < DWt0 + MaxSt) { int i = (int)(r - DWt0); stWt[i] = ((GrDbl)d.dwData[0]).v; }
        }
        static void SetL(SimConnect sc, string name, double v) {
            double last; if (lvLast.TryGetValue(name, out last) && last == v) return; int dn;
            if (!lvDef.TryGetValue(name, out dn)) { dn = nextLv++; sc.AddToDataDefinition((DEF)dn, "L:" + name, "number", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED); sc.RegisterDataDefineStruct<GrDbl>((DEF)dn); lvDef[name] = dn; }
            sc.SetDataOnSimObject((DEF)dn, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_DATA_SET_FLAG.DEFAULT, new GrDbl { v = v }); lvLast[name] = v;
        }
        static void Send(SimConnect sc, string ev, uint data) {
            uint id; if (!evId.TryGetValue(ev, out id)) { id = nextEv++; sc.MapClientEventToSimEvent((EVT)id, ev); evId[ev] = id; }
            sc.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, (EVT)id, data, (GRP)SimConnect.SIMCONNECT_GROUP_PRIORITY_HIGHEST, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        }
        static void WriteAtomic(string f, string text) { string tmp = f + ".tmp"; File.WriteAllText(tmp, text, new UTF8Encoding(false)); if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); }
        static void Tip(SimConnect sc, string text) { tooltip = text; Ev("tip: " + text); if (menuDir == null || !on || couatl) return; try { WriteAtomic(Path.Combine(menuDir, "tooltip"), text); Send(sc, "EXTERNAL_SYSTEM_SET", 0); } catch (Exception e) { Log("ground: tooltip " + e.Message); } }
        static void ShowMenu(SimConnect sc, GroundLogic.Menu m) {
            menu = m; Ev("menu " + m.Id + ": " + string.Join(" | ", m.Options));
            if (menuDir == null) return; try { WriteAtomic(Path.Combine(menuDir, "menu"), string.Join("\r\n", GroundLogic.MenuLines(m))); Send(sc, "EXTERNAL_SYSTEM_TOGGLE", 1); } catch (Exception e) { Log("ground: menu " + e.Message); }
        }
        static void HideMenu(SimConnect sc) { menu = null; try { Send(sc, "EXTERNAL_SYSTEM_TOGGLE", 2); } catch (Exception) { } }
        static double FuelKg() { double g = 0; for (int i = 0; i < 11; i++) g += qty[i]; return g * lbPerGal * 0.45359237; }
        static double FullKg() { double g = 0; for (int i = 0; i < 11; i++) g += cap[i]; return g * lbPerGal * 0.45359237; }
        // The MooseNet Concorde fuel engine (DeckHost FuelTick) is authoritative for the fuel order: state\\msfs\\fuel.json order.block_kg.
        static double FuelOrderKg() { try { string t = File.ReadAllText(Path.Combine(FlightLink.State, "msfs", "fuel.json")); var m = System.Text.RegularExpressions.Regex.Match(t, "\"block_kg\"\\s*:\\s*([0-9.]+)"); return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0; } catch (Exception) { return 0; } }
        static bool DoorOpen() { return exit0 > 50 || cabinDoor > 0.5; }
        // Like GSX, the ground crew opens the main door for (de)boarding; msfs.ground.auto_doors=0 turns it off. The pilot closes it.
        static void AutoDoor(SimConnect sc, string why) { if (DoorOpen() || C("auto_doors", 1) < 0.5) return; Send(sc, "TOGGLE_AIRCRAFT_EXIT", 0); Ev("main door opened for " + why); }
        static bool EnginesOn() { return eng.Any(e => e > 0.5); }
        static bool Stock() { string v; return !(cfg.TryGetValue("msfs.ground.stock_vehicles", out v) && v == "off"); }   // the sim's own catering / baggage visuals until ours exist
        static void PaxStations(out List<int> pax, out List<int> cargo) { GroundLogic.SplitStations(stNames.Select(s => s ?? "").ToArray(), out pax, out cargo); }
        static int PaxNow() { List<int> pax, cargo; PaxStations(out pax, out cargo); double lb = pax.Sum(i => stWt[i]); return (int)Math.Round(lb / (C("pax_kg", 84) / 0.45359237)); }

        // ---------------- commands ----------------
        public static void Cmd(SimConnect sc, string c) {
#if MERIDIAN_SST_GROUND
            if (SstOwnsTurn) return;
#endif
            string[] p = c.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length == 0) return; Ev("cmd " + c);
            double n = 0; if (p.Length > 1) double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out n);
            if (p[0] == "props") { Props.Cmd(sc, p.Length > 1 ? p[1] : "show"); return; }
            switch (p[0]) {
                case "menu": if (p.Length > 1 && p[1] == "open") ShowMenu(sc, Main()); else if (p.Length > 2 && p[1] == "choose") { int ch; if (int.TryParse(p[2], out ch)) Choose(sc, ch); } break;
                case "cancel": if (p.Length > 1) Cancel(sc, p[1]); break;
                case "door": Send(sc, "TOGGLE_AIRCRAFT_EXIT", 0); Ev("main door toggled by command"); break;
                default: Start(sc, p[0], p.Length > 1 ? p[1] : "", n); break;
            }
        }
        static GroundLogic.Menu Main() { string st = StandLabel(selStand >= 0 ? selStand : curStand); return GroundLogic.MainMenu((aptIcao != "" ? aptIcao + (st != "" ? " " : "") : "") + st, onGround > 0.5, !EnginesOn()); }
        static GroundLogic.Menu Park(int page) { return GroundLogic.ParkMenu(stands, standOrder, page, aptIcao); }
        static void Choose(SimConnect sc, int choice) {
#if MERIDIAN_SST_GROUND
            if (SstOwnsTurn) return;
#endif
            string a = GroundLogic.ChoiceAction(menu, choice); Ev("choice " + choice + " on " + (menu == null ? "no menu" : menu.Id) + " -> " + (a ?? "none"));
            if (a == null) return;
            if (a == "close") { HideMenu(sc); return; }
            if (a == "menu:push") { ShowMenu(sc, GroundLogic.PushMenu()); return; }
            if (a == "menu:refuel") { ShowMenu(sc, GroundLogic.FuelMenu(0, FullKg(), FuelKg())); return; }
            if (a == "menu:board") { ShowMenu(sc, GroundLogic.BoardMenu(0, (int)C("pax_default", 100))); return; }
            if (a == "menu:deice") { ShowMenu(sc, GroundLogic.DeiceMenu()); return; }
            if (a.StartsWith("menu:park:")) { int pg; int.TryParse(a.Substring(10), out pg); if (stands.Count == 0) { Tip(sc, "No parking positions loaded for this airport yet."); HideMenu(sc); return; } ShowMenu(sc, Park(pg)); return; }
            if (a.StartsWith("park ")) { int si; if (int.TryParse(a.Substring(5), out si) && si >= 0 && si < stands.Count) { selStand = si; PublishGate(sc); Tip(sc, "Parking " + StandLabel(si) + " selected."); } HideMenu(sc); return; }
            HideMenu(sc); string[] p = a.Split(' '); double n = 0; if (p.Length > 1) double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out n);
            Start(sc, p[0], p.Length > 1 ? p[1] : "", n);
        }
        static void Start(SimConnect sc, string kind, string arg, double n) {
#if MERIDIAN_SST_GROUND
            if (SstOwnsTurn) { Ev("SST turn owns service requests; use durable Core jobs"); return; }
#endif
            if (!on || couatl) { Ev("ignored " + kind + ": provider " + (couatl ? "yields to Couatl" : "off")); return; }
            Job j; if (!jobs.TryGetValue(kind, out j)) { Ev("unknown job " + kind); return; }
            if (j.state == "in_progress" || j.state == "requested" || j.state == "connected" || j.state == "waiting") { Ev(kind + " already running"); return; }
            j.revision = checked(j.revision + 1); j.at = DateTime.Now; j.note = ""; j.done = 0;
            switch (kind) {
                case "refuel":
                    if (EnginesOn()) { Tip(sc, "Refuelling needs the engines shut down."); return; }
                    double ord = FuelOrderKg(); double kg = n > 0 ? n : (ord > 0 ? ord : Math.Max(FuelKg(), FullKg() * 0.6)); if (n <= 0 && ord > 0) Ev("fuel order from the MooseNet fuel engine: " + Math.Round(ord) + " kg");
                    if (kg > FullKg() * 0.995) { Ev("refuel: order " + Math.Round(kg) + " kg is above the " + Math.Round(FullKg()) + " kg this aircraft reports through the sim tanks - filling to full"); kg = FullKg() * 0.995; }
                    if (kg <= FuelKg() + 50) { j.state = "done"; j.note = "already fuelled (" + Math.Round(FuelKg()) + " kg)"; Tip(sc, "Fuel already at " + Math.Round(FuelKg()) + " kg: no fuel needed."); Ev("refuel skipped: order " + Math.Round(kg) + " kg <= on board " + Math.Round(FuelKg()) + " kg"); break; } double kgPerGal = lbPerGal * 0.45359237; fuelTarget = GroundLogic.FuelTargets(cap, kg / kgPerGal); fuelPumpedGal = 0;
                    j.target = kg; j.total = Math.Abs(kg - FuelKg()); j.state = "requested"; Tip(sc, "Fuel truck on its way: " + Math.Round(kg) + " kg ordered."); break;
                case "board":
                    { List<int> pax, cargo; PaxStations(out pax, out cargo); if (pax.Count == 0) { Tip(sc, "No passenger stations found on this aircraft."); return; }
                      boardTarget = arg == "0" ? 0 : n > 0 ? (int)n : (int)C("pax_default", 100); boarded = PaxNow();
                      // operator 2026-12-11 23:07: boarding is part of the passenger experience - always simulate it. A saved flight carries the last
                      // load over; at the gate before departure (on the ground, engines off) the cabin starts empty and fills at the boarding rate.
                      bool atGateCold = onGround > 0.5 && gs < 1 && !EnginesOn();
                      if (boardTarget <= boarded && !(atGateCold && C("board_from_empty", 1) > 0)) { j.state = "done"; j.target = boarded; j.done = boarded; j.note = "already boarded (" + boarded + ")"; Tip(sc, boarded + " passengers already on board."); Ev("board skipped: target " + boardTarget + " <= on board " + boarded); break; }
                      if (atGateCold && C("board_from_empty", 1) > 0 && boarded > 0) { Ev("board: cabin emptied for a real boarding (" + boarded + " carried over from the saved flight)"); boarded = 0; }
                      AutoDoor(sc, "boarding"); j.target = boardTarget; j.done = Math.Min(boarded, boardTarget); lastApplied = -1; j.state = "requested"; if (Stock()) Send(sc, "REQUEST_LUGGAGE", 0); Tip(sc, "Boarding " + boardTarget + " passengers requested."); } break;
                case "deboard": boardTarget = 0; boarded = PaxNow(); AutoDoor(sc, "deboarding"); j.target = boarded; lastApplied = -1; j.state = "requested"; if (Stock()) Send(sc, "REQUEST_LUGGAGE", 0); Tip(sc, "Deboarding " + boarded + " passengers requested."); break;
                case "push":
                    if (onGround < 0.5 || gs > 1) { Tip(sc, "Pushback needs the aircraft stopped on the ground."); return; }
                    string dir = arg == "tail-left" || arg == "tail-right" ? arg : "straight";
                    path = GroundLogic.PlanPush(dir, C("push_straight_m", 15), C("push_radius_m", 30), 90, C("push_after_m", 10), 0.1);
                    pushLat0 = lat; pushLon0 = lon; pushHdg0 = hdg; pushS = 0; pushPhase = "tug"; j.note = dir; j.target = path.Length; j.state = "connected";
                    Tip(sc, "Tug connected (" + dir + "). Release the parking brake to start the push."); break;
                case "jetway": Send(sc, "TOGGLE_JETWAY", 0); j.state = "done"; Tip(sc, "Jetway operated."); break;
                case "stairs": if (Stock()) Send(sc, "TOGGLE_RAMPTRUCK", 0); j.state = j.state == "done" && arg == "" ? "available" : "done"; Tip(sc, j.state == "done" ? "Boarding stairs in position." : "Boarding stairs removed."); break;
                case "gpu": Send(sc, "TOGGLE_EXTERNAL_POWER", 0); gpuOn = !gpuOn; j.state = "done"; j.note = gpuOn ? "connected" : "disconnected"; Tip(sc, "Ground power " + j.note + "."); break;
                case "cleaning": case "lavatory": case "water": case "walkaround": case "unload":
                    j.state = "requested"; j.at = DateTime.Now; j.done = 0; j.target = C(kind + "_s", TimedDefault[kind]); Tip(sc, TimedName[kind] + " requested."); break;
                case "catering": case "deice": j.state = "requested"; j.target = C(kind + "_s", TimedDefault[kind]);
                    if (kind == "deice") { int fluid = n >= 1 && n <= 4 ? (int)n : 1; j.note = "type " + fluid; SetL(sc, "FSDT_GSX_DEICING_TYPE", fluid); }
                    if (kind == "catering" && Stock()) Send(sc, "REQUEST_CATERING", 0);
                    Tip(sc, (kind == "catering" ? "Catering" : "De-icing (" + j.note + ")") + " requested."); break;
            }
        }
        static void Cancel(SimConnect sc, string kind) {
#if MERIDIAN_SST_GROUND
            if (SstOwnsTurn) return;
#endif
            Job j; if (!jobs.TryGetValue(kind, out j)) return;
            if (kind == "push") EndPush(sc, false);
            j.state = "available"; j.note = "cancelled"; Ev("cancelled " + kind);
            if (kind == "board" || kind == "deboard") SetL(sc, "FSDT_GSX_AIRCRAFT_EXIT_1_TOGGLE", 0);
        }
        static void EndPush(SimConnect sc, bool completed) {
            if (pushPhase == "") return;
            try { Send(sc, "FREEZE_LATITUDE_LONGITUDE_SET", 0); Send(sc, "FREEZE_ATTITUDE_SET", 0); } catch (Exception) { }
            SetL(sc, "FSDT_VAR_Frozen", 0); pushPhase = ""; pushSw.Reset();
            if (frameRate) { sc.RequestDataOnSimObject((REQ)DIn, (DEF)DIn, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0); frameRate = false; }
            Job j = J("push"); if (completed) { j.state = "done"; j.done = j.target; Tip(sc, "Pushback complete. Tug disconnected."); }
        }

        // ---------------- every loop pass: menu protocol + pushback motion ----------------
        public static void Fast(SimConnect sc) {
#if MERIDIAN_SST_GROUND
            if (SstOwnsTurn) return;
#endif
            if (!defined || !on || couatl) return;
            if (gsxSeen) {
                if (gsxIn.open >= 0.5 && lastOpen < 0.5) { Ev("MENU_OPEN 1 written by a client (remote " + gsxIn.remote + ")"); ShowMenu(sc, stands.Count > 0 && curStand < 0 && selStand < 0 ? Park(0) : Main()); SetL(sc, "FSDT_GSX_MENU_OPEN", 0); lvLast.Remove("FSDT_GSX_MENU_OPEN"); }
                lastOpen = gsxIn.open;
                if (gsxIn.choice != lastChoice) { lastChoice = gsxIn.choice; if (gsxIn.choice >= 0 && menu == null) { if (ignoredChoices++ < 3) Ev("MENU_CHOICE " + gsxIn.choice + " ignored (no menu open; the sim initialises the variable at load)"); } else if (gsxIn.choice >= 0) { Ev("MENU_CHOICE " + gsxIn.choice + " written by a client"); Choose(sc, (int)gsxIn.choice); SetL(sc, "FSDT_GSX_MENU_CHOICE", -2); lvLast.Remove("FSDT_GSX_MENU_CHOICE"); lastChoice = -2; }
                    else if (gsxIn.choice == -1) { Ev("MENU_CHOICE -1 (closed without a choice)"); menu = null; } }
            }
            if (pushPhase == "move" || pushPhase == "hold") {
                double dt = pushSw.Elapsed.TotalSeconds; pushSw.Restart(); if (dt > 0.5) dt = 0.05;
                if (pushPhase == "move") { pushS = Math.Min(path.Length, pushS + GroundLogic.PushSpeed(pushS, path.Length, C("push_speed", 1.3), 0.25) * dt); J("push").done = pushS;
                    if (pushS >= path.Length - 0.01) { pushPhase = "hold"; Tip(sc, "Push complete. Set the parking brake."); } }
                double la, lo, h; GroundLogic.PushAt(path, pushS, pushLat0, pushLon0, pushHdg0, out la, out lo, out h);
                sc.SetDataOnSimObject((DEF)DPos, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_DATA_SET_FLAG.DEFAULT, new GrPos { lat = la, lon = lo, hdg = h });
                if (pushPhase == "hold" && brake > 0.5) EndPush(sc, true);
            }
        }

        // ---------------- housekeeping (~6 Hz): settings, jobs, published state ----------------
        public static void Tick(SimConnect sc) {
            if (!defined) return;
#if MERIDIAN_SST_GROUND
            if (!SstOwnsTurn)
#endif
            try { Func<string, bool> act = null; act = k => { Job jx; if (k == "gpu") return gpuOn; if (k == "stairs") return jobs.TryGetValue("stairs", out jx) && jx.state == "done";
                    if (k == "remote_board") return !(curStand >= 0 && StandLabel(curStand).StartsWith("Gate")) && (act("board") || act("deboard"));
                    #if MERIDIAN_GROUND_ARRIVAL
                    if (ArrivalVisualActive(k)) return true;
#endif
                    return jobs.TryGetValue(k, out jx) && (jx.state == "requested" || jx.state == "in_progress" || jx.state == "waiting" || jx.state == "connected"); };
                Job wk; double walkFrac = jobs.TryGetValue("walkaround", out wk) && wk.state == "in_progress" && wk.target > 0 ? wk.done / wk.target : -1;
                Props.Tick(sc, lat, lon, hdg, gs, onGround, act, walkFrac); } catch (Exception pe) { Log("props: " + pe.Message); }
            if ((DateTime.Now - cfgAt).TotalSeconds >= 2) { cfgAt = DateTime.Now; var c = new Dictionary<string, string>();
#if MERIDIAN_SST_GROUND
                try { foreach (string l in File.ReadAllLines(Path.Combine(FlightLink.State, "constellation.ini"))) { int e = l.IndexOf('='); if (e > 0 && (l.StartsWith("msfs.ground") || l.Substring(0, e).Trim() == "meridian.ground.sst")) c[l.Substring(0, e).Trim()] = l.Substring(e + 1).Trim(); } } catch (Exception) { }
#else
                try { foreach (string l in File.ReadAllLines(Path.Combine(FlightLink.State, "constellation.ini"))) { int e = l.IndexOf('='); if (e > 0 && l.StartsWith("msfs.ground")) c[l.Substring(0, e).Trim()] = l.Substring(e + 1).Trim(); } } catch (Exception) { }
#endif
                cfg = c; string v; bool was = on; on = !(cfg.TryGetValue("msfs.ground", out v) && v == "off"); if (was != on) Ev(on ? "enabled" : "disabled (msfs.ground=off)"); }
            if ((DateTime.Now - couatlAt).TotalSeconds >= 5) { couatlAt = DateTime.Now; bool was = couatl;
                couatl = Process.GetProcessesByName("Couatl64").Length > 0 || Process.GetProcessesByName("couatl64").Length > 0 || Process.GetProcessesByName("Couatl").Length > 0;
                if (couatl != was) Ev(couatl ? "Couatl is running: provider yields" : "Couatl gone: provider active"); }
#if MERIDIAN_SST_GROUND
            ComposeSst(sc);
            if (SstOwnsTurn) { TickSst(); return; }
#endif
            if (haveIn && stCount > 0 && stNames.Length != (int)Math.Min(stCount, MaxSt)) DefineStations(sc, (int)stCount);
            if (!on || couatl) { if (published) { SetL(sc, "FSDT_GSX_COUATL_STARTED", 0); published = false; } Status(false); return; }
            if (!published || (DateTime.Now - aliveAt).TotalSeconds >= 5) { aliveAt = DateTime.Now; lvLast.Remove("FSDT_GSX_COUATL_STARTED"); SetL(sc, "FSDT_GSX_COUATL_STARTED", 1); published = true;
}
            double dt = 0.15;
            // airport + stand
            if (haveIn && (DateTime.Now - aptAskAt).TotalSeconds >= 20 && (onGround > 0.5 || gs < 60)) { aptAskAt = DateTime.Now; sc.RequestFacilitiesList(SIMCONNECT_FACILITY_LIST_TYPE.AIRPORT, (REQ)DAptList); if (aptReqs++ < 3) Ev("requesting airport list (near " + lat.ToString("F4") + "," + lon.ToString("F4") + ")"); }
            if (AskAirport != null) { string icao = AskAirport; AskAirport = null; facReq = facReq >= 7999 ? 7950 : facReq + 1; aptAsked = icao; standsTmp = new List<GroundLogic.Stand>();
                sc.RequestFacilityData((DEF)DFac, (REQ)facReq, icao, ""); Ev("requesting parking positions for " + icao); }
            if (haveIn && stands.Count > 0) { int ns = onGround > 0.5 && gs < 3 ? GroundLogic.StandHold(stands, curStand, lat, lon, 12, C("stand_hold_m", 15)) : (curStand >= 0 && gs < 3 ? curStand : -1);
                // debounce: a change must hold for stand_debounce_s (default 8 s) before it is reported
                if (ns == curStand) standPending = -2; else if (ns != standPending) { standPending = ns; standPendingAt = DateTime.Now; }
                else if ((DateTime.Now - standPendingAt).TotalSeconds >= C("stand_debounce_s", 8)) { curStand = ns; standPending = -2; Ev(ns >= 0 ? "at stand " + StandLabel(ns) : "left the stand"); } }
            if (haveIn) { bool air = onGround < 0.5; if (air && !wasAir && selStand >= 0) { Ev("airborne: selected parking cleared"); selStand = -1; } wasAir = air; }
            PublishGate(sc);
#if MERIDIAN_GROUND_ARRIVAL
            try { TickArrival(sc); } catch(Exception e) { Log("meridian arrival unavailable: "+e.GetType().Name); }
#endif
            // refuel
            Job f = J("refuel");
            if (f.state == "requested" && (DateTime.Now - f.at).TotalSeconds > 8) { f.state = "in_progress"; Tip(sc, "Refuelling started."); }
            if (f.state == "in_progress" && haveIn && fuelTarget != null) {
                double kgPerGal = lbPerGal * 0.45359237, vol = C("fuel_kgmin", 1500) / 60.0 * dt / kgPerGal;
                double before = qty.Sum(); var nq = GroundLogic.FuelStep(qty, fuelTarget, vol); fuelPumpedGal += Math.Abs(nq.Sum() - before);
                sc.SetDataOnSimObject((DEF)DFuel, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_DATA_SET_FLAG.DEFAULT, new GrFuel { q = nq }); qty = nq;
                f.done = f.total - Math.Abs(f.target - FuelKg());
                if (Math.Abs(nq.Sum() - fuelTarget.Sum()) < 0.5) { f.state = "done"; Tip(sc, "Refuelling complete: " + Math.Round(FuelKg()) + " kg."); }
            }
            SetL(sc, "FSDT_GSX_FUEL_COUNTER", Math.Round(fuelPumpedGal)); SetL(sc, "FSDT_GSX_FUEL_COUNTER_MAX", Math.Round(cap.Sum()));
            // boarding / deboarding
            foreach (string k in new[] { "board", "deboard" }) {
                Job b = J(k); if (b.state != "requested" && b.state != "waiting" && b.state != "in_progress") continue;
                if (!DoorOpen()) { if (b.state != "waiting") { b.state = "waiting"; b.at = DateTime.Now; Tip(sc, "Open the main cabin door for " + (k == "board" ? "boarding" : "deboarding") + "."); Ev(k + ": waiting for the door (EXIT OPEN:0 = " + Math.Round(exit0) + " %, cabin door " + cabinDoor + ")"); } SetL(sc, "FSDT_GSX_AIRCRAFT_EXIT_1_TOGGLE", 1);
                    // the DC Designs Concorde does not report its main door to the sim: with the jetway or stairs on, board after door_wait_s anyway
                    Job jw; bool bridged = (jobs.TryGetValue("jetway", out jw) && jw.state == "done") || (jobs.TryGetValue("stairs", out jw) && jw.state == "done");
                    if (!(bridged && (DateTime.Now - b.at).TotalSeconds >= C("door_wait_s", 20))) continue;
                    if (b.note == "") { b.note = "door state not reported by the aircraft - boarding over the " + (jobs["jetway"].state == "done" ? "jetway" : "stairs"); Ev(k + ": " + b.note); } }
                SetL(sc, "FSDT_GSX_AIRCRAFT_EXIT_1_TOGGLE", 0);
                if (b.state != "in_progress") { b.state = "in_progress"; b.at = DateTime.Now; Tip(sc, (k == "board" ? "Boarding" : "Deboarding") + " started."); }
                double rate = C("board_ppm", 18) / 60.0 * dt; b.done = Math.Min(b.target, b.done + rate * (k == "deboard" ? 1.2 : 1));
                // board: done runs from the passengers already aboard up to the target; deboard: done counts passengers off, from 0 to target
                int now = k == "board" ? (int)Math.Floor(b.done) : (int)Math.Max(0, b.target - Math.Floor(b.done));
                ApplyPayload(sc, now);
                SetL(sc, k == "board" ? "FSDT_GSX_NUMPASSENGERS_BOARDING" : "FSDT_GSX_NUMPASSENGERS_DEBOARDING", k == "board" ? now : Math.Floor(b.done));
                SetL(sc, k == "board" ? "FSDT_GSX_BOARDING_CARGO" : "FSDT_GSX_DEBOARDING_CARGO", 1);
                SetL(sc, k == "board" ? "FSDT_GSX_BOARDING_CARGO_PERCENT" : "FSDT_GSX_DEBOARDING_CARGO_PERCENT", b.target > 0 ? Math.Round(100 * b.done / b.target) : 100);
                SetL(sc, "FSDT_GSX_PASSENGERGATE", 1);
                if (b.done >= b.target - 1e-6) { b.state = "done"; SetL(sc, k == "board" ? "FSDT_GSX_BOARDING_CARGO" : "FSDT_GSX_DEBOARDING_CARGO", 0); SetL(sc, "FSDT_GSX_PASSENGERGATE", 0); Tip(sc, (k == "board" ? "Boarding" : "Deboarding") + " complete. You can close the door."); }
            }
            // pushback start: tug connected, waiting for the brake release
            Job pj = J("push");
            if (pj.state == "connected" && pushPhase == "tug" && brake < 0.5) {
                Send(sc, "FREEZE_LATITUDE_LONGITUDE_SET", 1); Send(sc, "FREEZE_ATTITUDE_SET", 1); SetL(sc, "FSDT_VAR_Frozen", 1);
                sc.RequestDataOnSimObject((REQ)DIn, (DEF)DIn, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.VISUAL_FRAME, 0, 0, 0, 0); frameRate = true;
                pushPhase = "move"; pushSw.Restart(); pj.state = "in_progress"; Tip(sc, "Pushing back.");
            }
            // timed services
            foreach (string k in TimedDefault.Keys) { Job t = J(k);
                if (t.state == "requested" && (DateTime.Now - t.at).TotalSeconds > 10) { t.state = "in_progress"; t.at = DateTime.Now; }
                if (t.state == "in_progress") { t.done = (DateTime.Now - t.at).TotalSeconds; if (t.done >= t.target) { t.state = "done"; Tip(sc, TimedName[k] + " complete."); } } }
            // published service states
            SetL(sc, "FSDT_GSX_DEBOARDING_STATE", GroundLogic.GsxCode(J("deboard").state)); SetL(sc, "FSDT_GSX_CATERING_STATE", GroundLogic.GsxCode(J("catering").state));
            SetL(sc, "FSDT_GSX_REFUELING_STATE", GroundLogic.GsxCode(J("refuel").state)); SetL(sc, "FSDT_GSX_BOARDING_STATE", GroundLogic.GsxCode(J("board").state));
            SetL(sc, "FSDT_GSX_DEPARTURE_STATE", GroundLogic.GsxCode(pj.state)); SetL(sc, "FSDT_GSX_DEICE_STATE", GroundLogic.GsxCode(J("deice").state));
            SetL(sc, "FSDT_GSX_MAX_NUMPASSENGERS", C("pax_default", 100));
            Status(false);
        }
        static int lastApplied = -1;
        static void ApplyPayload(SimConnect sc, int pax) {
            if (pax == lastApplied) return; lastApplied = pax; List<int> paxSt, cargoSt; PaxStations(out paxSt, out cargoSt);
            double paxLb = C("pax_kg", 84) / 0.45359237, bagLb = C("bag_kg", 20) / 0.45359237;
            var w = GroundLogic.Spread(pax, paxSt.Count, paxLb); for (int i = 0; i < paxSt.Count; i++) SetStation(sc, paxSt[i], w[i]);
            if (cargoSt.Count > 0) { double each = pax * bagLb / cargoSt.Count; foreach (int i in cargoSt) SetStation(sc, i, each); }
        }
        static void SetStation(SimConnect sc, int i, double lb) {
            int dn = DSet0 + i; if (!lvDef.ContainsKey("#st" + i)) { sc.AddToDataDefinition((DEF)dn, "PAYLOAD STATION WEIGHT:" + (i + 1), "pounds", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED); sc.RegisterDataDefineStruct<GrDbl>((DEF)dn); lvDef["#st" + i] = dn; }
            sc.SetDataOnSimObject((DEF)dn, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_DATA_SET_FLAG.DEFAULT, new GrDbl { v = lb }); stWt[i] = lb;
        }
        static void Status(bool force) {
            if (!force && (DateTime.Now - statAt).TotalSeconds < 1) return; statAt = DateTime.Now;
            try {
                List<int> paxSt, cargoSt; PaxStations(out paxSt, out cargoSt);
                var o = new Dictionary<string, object> {
                    { "provider", !on ? "off" : couatl ? "yields-to-couatl" : "active" }, { "airport", aptIcao }, { "stands", stands.Count }, { "stand", StandLabel(curStand) }, { "selected_stand", StandLabel(selStand) }, { "menu_files", menuDir ?? "" }, { "updated", DateTime.UtcNow.ToString("o") },
                    { "aircraft", new Dictionary<string, object> { { "on_ground", onGround > 0.5 }, { "parking_brake", brake > 0.5 }, { "engines_on", EnginesOn() }, { "door_open", DoorOpen() },
                        { "fuel_kg", Math.Round(FuelKg()) }, { "fuel_capacity_kg", Math.Round(FullKg()) }, { "pax", PaxNow() }, { "stations", stNames }, { "pax_stations", paxSt }, { "cargo_stations", cargoSt }, { "wingspan_ft", Math.Round(wingspanFt, 1) } } },
                    { "jobs", Kinds.Select(k => { Job j = J(k); return (object)new Dictionary<string, object> { { "kind", k }, { "state", j.state }, { "gsx_code", GroundLogic.GsxCode(j.state) }, { "done", Math.Round(j.done, 1) }, { "target", Math.Round(j.target, 1) }, { "note", j.note } }; }).ToList() },
                    { "push", new Dictionary<string, object> { { "phase", pushPhase }, { "s", Math.Round(pushS, 1) }, { "length", path == null ? 0 : Math.Round(path.Length, 1) } } },
                    { "menu", menu == null ? null : new Dictionary<string, object> { { "id", menu.Id }, { "title", menu.Title }, { "options", menu.Options } } },
                    { "tooltip", tooltip }, { "log", events.ToList() } };
                string dir = Path.Combine(FlightLink.State, "msfs"); Directory.CreateDirectory(dir); WriteAtomic(Path.Combine(dir, "ground.json"), Js.Serialize(o));
            } catch (Exception e) { Log("ground: status " + e.Message); }
        }
        public static void Disconnected() {
#if MERIDIAN_SST_GROUND
            DisconnectSstHost();
            if (sstDriver != null) sstDriver.Disable();
#endif
            Props.Disconnected(); defined = false; haveIn = false; pushPhase = ""; pushSw.Reset(); foreach (Job j in jobs.Values) if (j.state != "done") j.state = "available"; Ev("disconnected"); Status(true); }
    }
}
