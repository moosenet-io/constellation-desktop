// MooseNet Flight link: reads MSFS 2020/2024 over SimConnect, works out the flight phase, keeps a flight log.
// Output: fan\state\flight.json (1 Hz) and fan\state\flight-log.jsonl (one line per completed flight).
// Runs as its own small process (MooseNetFlight.exe) so a SimConnect fault can never take the deck down.
// Sim bridge (replaces Lorby AAO, runs unelevated): state\sim-watch.txt lists read expressions (one per line); plain (A:..)/(L:..)
// are read natively, anything else through the MobiFlight WASM module's calculator code. Values -> state\sim-vars.json (1 Hz).
// Commands (state\flight-cmd.txt, one per line): "event NAME v" | "lvar NAME v" | "code <calculator code>" (needs the WASM module).
using System; using System.IO; using System.Linq; using System.Text; using System.Threading; using System.Diagnostics; using System.Globalization;
using System.Collections.Generic; using System.Runtime.InteropServices; using System.Web.Script.Serialization;
using Microsoft.FlightSimulator.SimConnect;


static partial class FlightLink {
    // Meridian Pace: the governor lives in the separate signed helper bin\pace\MooseNetPace.exe (no process-memory APIs in this exe).
    // We only keep it running (unelevated, same user); state\pace-off disables. Checked at most every 15 s.
    static DateTime paceCheck = DateTime.MinValue;
    static void PaceSupervise() {
        try {
            if ((DateTime.Now - paceCheck).TotalSeconds < 15) return; paceCheck = DateTime.Now;
            string px = Path.Combine(Root, "bin", "pace", "MooseNetPace.exe");
            if (!File.Exists(px) || File.Exists(Path.Combine(State, "pace-off"))) return;
            if (Process.GetProcessesByName("MooseNetPace").Length > 0) return;
            Process.Start(new ProcessStartInfo(px, "--root \"" + Root + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(px) });
            Log("pace helper started");
        } catch (Exception e) { Log("pace helper: " + e.Message); }
    }

    enum DEF { Main, Gsx, Life, Nav, Fac, Rec, Vnav } enum REQ { Main, Gsx, Life, Nav, Rec, Vnav } enum EVT : uint { None } enum GRP : uint { None } enum CD : uint { MfCmd = 1, MfResp = 2, MyCmd = 3, MyResp = 4, MyVars = 5 }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)] struct MfStr { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)] public string s; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct MfF { public float v; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Dbl { public double v; }
    // ---- bridge state (one sim session at a time) ----
    static readonly object bl = new object(); static Dictionary<string, double> vals = new Dictionary<string, double>();
    static Dictionary<string, uint> natDef = new Dictionary<string, uint>(); static Dictionary<uint, string> natByReq = new Dictionary<uint, string>();
    static List<string> codeVars = new List<string>(); static int codeDefined; static bool wasmPong, wasmReady, myMapped; static string wasmVer = ""; static DateTime pongAt = DateTime.MinValue, watchStamp = DateTime.MinValue, varsAt = DateTime.MinValue;
    static List<string> watch = new List<string>();
    static readonly System.Text.RegularExpressions.Regex Plain = new System.Text.RegularExpressions.Regex(@"^\((A|L):([A-Za-z0-9_ ]+(?::\d+)?)(?:,\s*([A-Za-z0-9 ]+))?\)$");
    static void MfSend(SimConnect sc, CD area, string cmd) { sc.SetClientData(area, (DEF)5000, SIMCONNECT_CLIENT_DATA_SET_FLAG.DEFAULT, 0, new MfStr { s = cmd }); }
    static void BridgeReset() { lock (bl) { vals.Clear(); natDef.Clear(); natByReq.Clear(); codeVars.Clear(); codeDefined = 0; wasmPong = wasmReady = myMapped = false; wasmVer = ""; watchStamp = DateTime.MinValue; } }
    static void ReadWatch() {
        string f = Path.Combine(State, "sim-watch.txt"); try { if (!File.Exists(f)) return; DateTime t = File.GetLastWriteTimeUtc(f); if (t == watchStamp) return; watchStamp = t;
            watch = File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l != "" && l.Length < 900).Distinct().Take(400).ToList(); } catch (Exception) { }
    }
    static void ApplyWatch(SimConnect sc, bool force) {
        DateTime before = watchStamp; ReadWatch(); if (!force && before == watchStamp) return;
        uint nd = (uint)(3000 + natDef.Count); List<string> code = new List<string>();
        foreach (string w in watch) {
            var m = Plain.Match(w);
            if (m.Success) { if (natDef.ContainsKey(w)) continue; string name = m.Groups[1].Value == "L" ? "L:" + m.Groups[2].Value.Trim() : m.Groups[2].Value.Trim(); string unit = m.Groups[1].Value == "L" ? "number" : (m.Groups[3].Success ? m.Groups[3].Value.Trim() : "number");
                if (unit.Equals("bool", StringComparison.OrdinalIgnoreCase)) unit = "Bool";
                if (nd >= 3900) continue; sc.AddToDataDefinition((DEF)nd, name, unit, SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED); sc.RegisterDataDefineStruct<Dbl>((DEF)nd);
                sc.RequestDataOnSimObject((REQ)nd, (DEF)nd, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, SIMCONNECT_DATA_REQUEST_FLAG.CHANGED, 0, 0, 0); natDef[w] = nd; natByReq[nd] = w; nd++; }
            else code.Add(w);
        }
        lock (bl) codeVars = code;
        if (wasmReady) PushCodeVars(sc);
        Log("watch: " + natDef.Count + " native, " + code.Count + " code" + (wasmReady ? "" : " (waiting for WASM module)"));
    }
    static void PushCodeVars(SimConnect sc) {
        MfSend(sc, CD.MyCmd, "MF.SimVars.Clear"); lock (bl) foreach (string k in vals.Keys.Where(k => !natDef.ContainsKey(k)).ToList()) vals.Remove(k);
        for (int i = 0; i < codeVars.Count && i < 800; i++) {
            if (i >= codeDefined) { uint id = (uint)(6000 + i); sc.AddToClientDataDefinition((DEF)id, (uint)(i * 4), 4, 0, 0); sc.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, MfF>((DEF)id);
                sc.RequestClientData(CD.MyVars, (REQ)id, (DEF)id, SIMCONNECT_CLIENT_DATA_PERIOD.ON_SET, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.CHANGED, 0, 0, 0); codeDefined = i + 1; }
            MfSend(sc, CD.MyCmd, "MF.SimVars.Add." + codeVars[i]);
        }
    }
    static void MapMine(SimConnect sc) {
        if (myMapped) return; myMapped = true;
        sc.MapClientDataNameToID("MooseNet.Command", CD.MyCmd); sc.MapClientDataNameToID("MooseNet.Response", CD.MyResp); sc.MapClientDataNameToID("MooseNet.LVars", CD.MyVars);
        sc.RequestClientData(CD.MyResp, (REQ)5001, (DEF)5000, SIMCONNECT_CLIENT_DATA_PERIOD.ON_SET, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
        MfSend(sc, CD.MyCmd, "MF.DummyCmd"); MfSend(sc, CD.MyCmd, "MF.Config.MAX_VARS_PER_FRAME.Set.60"); wasmReady = true; Log("wasm bridge ready " + wasmVer); PushCodeVars(sc);
    }
    static void WriteVars() {
        if ((DateTime.Now - varsAt).TotalMilliseconds < 900) return; varsAt = DateTime.Now;
        try { Dictionary<string, object> o; lock (bl) o = new Dictionary<string, object> { { "updated", DateTime.UtcNow.ToString("o") }, { "connected", true }, { "wasm", wasmReady }, { "wasm_seen", wasmPong }, { "wasm_version", wasmVer },
                { "native", natDef.Count }, { "code", codeVars.Count }, { "values", vals.ToDictionary(k => k.Key, k => (object)Math.Round(k.Value, 4)) } };
            string tmp = Path.Combine(State, "sim-vars.json.tmp"), f = Path.Combine(State, "sim-vars.json"); File.WriteAllText(tmp, Js.Serialize(o)); if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); } catch (Exception) { }
    }
    static void WriteVarsGone() { try { File.WriteAllText(Path.Combine(State, "sim-vars.json"), "{\"connected\":false,\"wasm\":false,\"values\":{},\"updated\":\"" + DateTime.UtcNow.ToString("o") + "\"}"); } catch (Exception) { } }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
    internal struct Data { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string title;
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
            MeridianSessionInit();
            PaceSupervise();
            AppDomain.CurrentDomain.ProcessExit += (sender, e) => MeridianSessionStop();
            string quit = Path.Combine(State, "flight-quit");
            while (true) {
                if (File.Exists(quit)) { try { File.Delete(quit); } catch (Exception) { } Log("quit"); MeridianSessionStop(); return; }
                PaceSupervise();
                string sim = SimRunning();
                if (sim == null) { Engine.Disconnected(); WriteState(); WriteVarsGone(); Thread.Sleep(3000); continue; }
                try { RunSession(sim, quit); } catch (Exception e) { Log("session: " + e.GetType().Name + " " + e.Message); }
                Engine.Disconnected(); WriteState(); WriteVarsGone(); Atc.Disconnected(); Thread.Sleep(5000);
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
                sc.OnRecvSimobjectData += delegate (SimConnect s, SIMCONNECT_RECV_SIMOBJECT_DATA d) { if (Atc.Owns(d.dwRequestID)) { Atc.Data(d); return; } if (Ground.Owns(d.dwRequestID)) { try { Ground.Data(d); } catch (Exception ge) { Log("ground data: " + ge.Message); } return; } if (d.dwRequestID == (uint)REQ.Main) { Engine.Update((Data)d.dwData[0], sim); WriteState(); } else if (d.dwRequestID == (uint)REQ.Gsx) { GsxNow = (Gsx)d.dwData[0]; GsxSeen = true; } else if (d.dwRequestID == (uint)REQ.Life) { Life.Frame((LifeIn)d.dwData[0]); } else if (d.dwRequestID == (uint)REQ.Nav) { Lnav.Data((NavIn)d.dwData[0]); } else if (d.dwRequestID == (uint)REQ.Rec) { Rec.Sample((RecIn)d.dwData[0]); } else if (d.dwRequestID == (uint)REQ.Vnav) { Vnav.Data((VnavIn)d.dwData[0]); } else { string w; if (natByReq.TryGetValue(d.dwRequestID, out w)) lock (bl) vals[w] = ((Dbl)d.dwData[0]).v; } };
                BridgeReset();
                sc.OnRecvFacilityData += delegate (SimConnect s, SIMCONNECT_RECV_FACILITY_DATA d) { try { Fac.Data(d); } catch (Exception e) { Log("facility data: " + e.Message); } };
                sc.OnRecvFacilityDataEnd += delegate (SimConnect s, SIMCONNECT_RECV_FACILITY_DATA_END d) { try { Fac.End(d.RequestId); } catch (Exception e) { Log("facility end: " + e.Message); } };
                sc.OnRecvClientData += delegate (SimConnect s, SIMCONNECT_RECV_CLIENT_DATA d) {
                    uint r = d.dwRequestID;
                    if (r == 5000 || r == 5001) { string m = ((MfStr)d.dwData[0]).s ?? "";
                        if (LvCap != null) { if (m.StartsWith("MF.LVars.List.End")) { try { File.WriteAllLines(Path.Combine(State, "msfs", "lvars.txt"), LvCap.Distinct().OrderBy(x => x).ToArray()); } catch (Exception) { } Log("lvar list: " + LvCap.Count + " names"); LvCap = null; } else if (!m.StartsWith("MF.LVars.List.Start") && !m.StartsWith("MF.")) LvCap.Add(m.Trim()); }
                        if (m.StartsWith("MF.Pong")) { if (!wasmPong) Log("wasm module answered"); wasmPong = true; pongAt = DateTime.Now; }
                        else if (m.StartsWith("MF.Version.")) wasmVer = m.Substring(11);
                        else if (m.StartsWith("MF.Clients.Add.MooseNet.Finished")) MapMine(sc); }
                    else if (r >= 6000 && r < 6800) { int i = (int)(r - 6000); lock (bl) if (i < codeVars.Count) vals[codeVars[i]] = ((MfF)d.dwData[0]).v; }
                };
                sc.MapClientDataNameToID("MobiFlight.Command", CD.MfCmd); sc.MapClientDataNameToID("MobiFlight.Response", CD.MfResp);
                sc.AddToClientDataDefinition((DEF)5000, 0, 1024, 0, 0); sc.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, MfStr>((DEF)5000);
                sc.RequestClientData(CD.MfResp, (REQ)5000, (DEF)5000, SIMCONNECT_CLIENT_DATA_PERIOD.ON_SET, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
                MfSend(sc, CD.MfCmd, "MF.DummyCmd"); MfSend(sc, CD.MfCmd, "MF.Ping"); MfSend(sc, CD.MfCmd, "MF.Version.Get"); MfSend(sc, CD.MfCmd, "MF.Clients.Add.MooseNet");
                DateTime mfAsked = DateTime.Now; int mfTries = 1;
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
                Life.Define(sc); Lnav.Define(sc); Fac.Define(sc); Rec.Define(sc); Vnav.Define(sc); Ground.Define(sc); Atc.Define(sc);
                Dictionary<string, uint> evIds = new Dictionary<string, uint>(); Dictionary<string, uint> lvDefs = new Dictionary<string, uint>(); uint nextEv = 100, nextDef = 100;
                Action<string> command = null; command = delegate (string line) {
                    string tl = line.Trim();
                    if (tl == "lvarlist") { if (!wasmPong) { Log("lvarlist: WASM module not answering"); return; } LvCap = new List<string>(); MfSend(sc, CD.MfCmd, "MF.LVars.List"); Log("cmd lvarlist"); return; }
                    if (tl.StartsWith("planload ")) { string pth = tl.Substring(9).Trim(); var mi = typeof(SimConnect).GetMethod("FlightPlanLoad");
                        if (mi == null) { Log("planload: this SimConnect build has no FlightPlanLoad"); Lnav.Note("planload: not supported by this SimConnect"); return; }
                        mi.Invoke(sc, new object[] { pth }); Log("cmd planload " + pth); Lnav.Note("plan pushed to sim: " + Path.GetFileName(pth)); return; }
                    // flightload <path.FLT>: load a saved flight (e2e startup: from the main menu straight to the gate). Logged both ways.
                    if (tl.StartsWith("flightload ")) { string pth = tl.Substring(11).Trim(); if (!File.Exists(pth)) { Log("flightload: no such file " + pth); return; }
                        try { if (FlightIntegrationEnabled("meridian.preflight.takeoff_gate")) Engine.PreflightLoading(); sc.FlightLoad(pth); Log("cmd flightload " + pth); } catch (Exception fe) { Log("flightload failed: " + fe.Message); } return; }
                    if (tl.StartsWith("facility ")) { Fac.Request(sc, tl.Substring(9).Trim().ToUpperInvariant()); return; }
                    if (tl.StartsWith("vnav ")) { Vnav.Cmd(tl.Substring(5).Trim(), command); return; }
                    if (tl.StartsWith("ground ")) { Ground.Cmd(sc, tl.Substring(7).Trim()); return; }
                    if (tl.StartsWith("lnav ")) { Lnav.Cmd(sc, tl.Substring(5).Trim(), command); return; }
                    string[] p = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2) return;
                    double val = 0; if (p.Length > 2) double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out val);
                    if (p[0] == "event") { string name = p[1].ToUpperInvariant(); if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Z0-9_]{2,64}$")) return; uint id;
                        if (!evIds.TryGetValue(name, out id)) { id = nextEv++; sc.MapClientEventToSimEvent((EVT)id, name); evIds[name] = id; }
                        sc.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, (EVT)id, (uint)(int)val, (GRP)SimConnect.SIMCONNECT_GROUP_PRIORITY_HIGHEST, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY); Log("cmd event " + name + " " + val); }
                    else if (p[0] == "lvar") { string name = p[1]; if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9_]{2,80}$")) return; uint d;
                        if (!lvDefs.TryGetValue(name, out d)) { d = nextDef++; sc.AddToDataDefinition((DEF)d, "L:" + name, "number", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED); sc.RegisterDataDefineStruct<double>((DEF)d); lvDefs[name] = d; }
                        sc.SetDataOnSimObject((DEF)d, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_DATA_SET_FLAG.DEFAULT, val); Log("cmd lvar " + name + " " + val); }
                    else if (p[0] == "code") { string code = line.Trim().Substring(4).Trim(); if (code.Length == 0 || code.Length > 1000) return;
                        if (!wasmReady) { Log("cmd code skipped (WASM module not ready): " + code.Substring(0, Math.Min(60, code.Length))); return; }
                        MfSend(sc, CD.MyCmd, "MF.SimVars.Set." + code); Log("cmd code " + code.Substring(0, Math.Min(80, code.Length))); }
                };
                string cmdFile = Path.Combine(State, "flight-cmd.txt"), cmdProc = Path.Combine(State, "flight-cmd.proc");
                ApplyWatch(sc, true);
                Log("connected to " + sim);
                DateTime last = DateTime.Now, hk = DateTime.MinValue;
                while (!quitFlag) {
                    if (ev.WaitOne(200)) { try { sc.ReceiveMessage(); last = DateTime.Now; } catch (COMException) { break; } }
                    try { Ground.Fast(sc); } catch (Exception e) { Log("ground fast: " + e.Message); }
                    try { if (File.Exists(cmdFile)) { if (File.Exists(cmdProc)) File.Delete(cmdProc); File.Move(cmdFile, cmdProc); string[] lines = File.ReadAllLines(cmdProc); File.Delete(cmdProc); foreach (string l in lines) { try { command(l); } catch (Exception e) { Log("cmd " + l + ": " + e.Message); } } } } catch (IOException) { }
                    if ((DateTime.Now - hk).TotalMilliseconds < 150) continue; hk = DateTime.Now;   // frame-rate data (cockpit life) must not drive the housekeeping below
                    try { Life.Tick(sc); } catch (Exception e) { Log("life: " + e.Message); }
                    try { Lnav.Tick(sc, command); } catch (Exception e) { Log("lnav: " + e.Message); }
                    try { Vnav.Tick(sc, command); } catch (Exception e) { Log("vnav: " + e.Message); }
                    try { Ground.Tick(sc); } catch (Exception e) { Log("ground: " + e.Message); }
                    try { Atc.Tick(sc); } catch (Exception e) { Log("ATC: " + e.GetType().Name); }
                    try { Governor.Tick(); } catch (Exception e) { Log("governor: " + e.Message); }
                    try { ApplyWatch(sc, false); WriteVars();
                        if (!wasmReady && (DateTime.Now - mfAsked).TotalSeconds > 4 && mfTries < 8) { mfAsked = DateTime.Now; mfTries++;
                            if (wasmPong) { MfSend(sc, CD.MfCmd, "MF.Clients.Add.MooseNet"); if (mfTries >= 4) MapMine(sc); } else { MfSend(sc, CD.MfCmd, "MF.Ping"); MfSend(sc, CD.MfCmd, "MF.Clients.Add.MooseNet"); } } } catch (Exception e) { Log("bridge: " + e.Message); }
                    if (File.Exists(quit) || SimRunning() == null) break;
                    if ((DateTime.Now - last).TotalSeconds > 20) { Log("no data for 20 s - reconnecting"); break; }
                }
                Governor.Release(!quitFlag && SimRunning() != null); Life.Stop(); Lnav.Disconnected(); Rec.Close(); Vnav.Disconnected(); Ground.Disconnected(); Atc.Disconnected();
                Log("disconnected from " + sim);
            }
        }
    }
    static void WriteState() {
        try { string tmp = Path.Combine(State, "flight.json.tmp"), f = Path.Combine(State, "flight.json");
            File.WriteAllText(tmp, Js.Serialize(Engine.Snapshot())); if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); } catch (Exception) { }
    }

    static List<string> LvCap;
    // ================= AUTO DESCENT (operator 2026-12-11 00:43 PT; ships OFF behind msfs.route.vnav, then ARM) =================
    // Flies the Concorde down the energy profile computed by DeckHost's descent computer (state\msfs\descent.json):
    //  armed -> at the top of descent: altitude selector = gate A (STAR entry), VERT SPEED mode on, thrust idle (THROTTLE_CUT)
    //  unless the autothrottle is armed (then IAS ACQ target = the gate speed), V/S = idle-descent rate corrected for energy
    //  (high -> steeper, low -> shallower), shallower if IAS > 375 kt; gate A reached -> gate B (ILS entry altitude and speed);
    //  near gate B -> done, the pilot arms LOC/GLIDE. Uses the DC Concorde's own AFCS variables (L:ALT_AP_VALUE, L:IAS_AP_VALUE,
    //  the VERT SPEED / IAS ACQ mode logic from its panel). Stands down at once if the pilot changes vertical mode or drops the AP.
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct VnavIn { public double apMaster, vertHold, altLock, atArm, iasHold, ias, alt, vs, mach; }
    static class Vnav {
        static bool on, armed, defined, requesting, weEngagedVs, have; static string mode = "off", note = "", gate = ""; static DateTime cfgAt = DateTime.MinValue, dataAt = DateTime.MinValue, sentAt = DateTime.MinValue, statAt = DateTime.MinValue;
        static VnavIn v; static double lastVs = double.NaN, lastAlt = double.NaN, lastSpd = double.NaN; static int stage;   // 0 armed, 1 to gate A, 2 to gate B, 3 done
        static void Note(string n) { note = DateTime.Now.ToString("HH:mm:ss") + " " + n; Log("vnav: " + n); }
        public static void Define(SimConnect sc) { requesting = false;
            foreach (string[] x in new[] { new[] { "AUTOPILOT MASTER", "bool" }, new[] { "AUTOPILOT VERTICAL HOLD", "bool" }, new[] { "AUTOPILOT ALTITUDE LOCK", "bool" }, new[] { "AUTOPILOT THROTTLE ARM", "bool" }, new[] { "AUTOPILOT AIRSPEED HOLD", "bool" }, new[] { "AIRSPEED INDICATED", "knots" }, new[] { "PLANE ALTITUDE", "feet" }, new[] { "VERTICAL SPEED", "feet per minute" }, new[] { "AIRSPEED MACH", "mach" } })
                sc.AddToDataDefinition(DEF.Vnav, x[0], x[1], SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<VnavIn>(DEF.Vnav); defined = true; }
        public static void Data(VnavIn d) { v = d; have = true; dataAt = DateTime.Now; }
        public static void Disconnected() { armed = false; requesting = false; defined = false; have = false; mode = "off"; stage = 0; Status(true); }
        public static void Cmd(string c, Action<string> send) {
            if (!on) { Note("refused (auto descent is switched off): " + c); return; }
            if (c == "arm") { armed = true; stage = 0; weEngagedVs = false; lastVs = lastAlt = lastSpd = double.NaN; mode = "armed"; Note("armed - descends by itself at the top of descent"); }
            else if (c == "now") { armed = true; stage = 1; weEngagedVs = false; lastVs = lastAlt = lastSpd = double.NaN; mode = "descending"; Note("descent started by pilot"); }
            else if (c == "off") { armed = false; mode = "off"; Note("disarmed (AP left in its current mode)"); }
            Status(true);
        }
        static Dictionary<string, object> Desc() {
            try { string f = Path.Combine(FlightLink.State, "msfs", "descent.json"); if (!File.Exists(f) || (DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalSeconds > 8) return null; return Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); } catch (Exception) { return null; }
        }
        static double N(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToDouble(o, CultureInfo.InvariantCulture) : double.NaN; }
        static Dictionary<string, object> G(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) ? o as Dictionary<string, object> : null; }
        static void SetAlt(Action<string> send, double ft) { ft = Math.Round(ft / 100) * 100; if (ft == lastAlt) return; lastAlt = ft; send("code " + ft + " (>L:ALT_AP_VALUE, feet) " + ft + " (>K:AP_ALT_VAR_SET_ENGLISH)"); }
        static void SetSpd(Action<string> send, double kt) { kt = Math.Round(kt); if (kt == lastSpd) return; lastSpd = kt; send("code " + kt + " (>L:IAS_AP_VALUE) " + kt + " (>K:AP_SPD_VAR_SET)"); }
        public static void Tick(SimConnect sc, Action<string> send) {
            if ((DateTime.Now - cfgAt).TotalSeconds >= 2) { cfgAt = DateTime.Now; bool was = on; on = false;
                try { foreach (string l in File.ReadAllLines(Path.Combine(FlightLink.State, "constellation.ini"))) if (l.Trim() == "msfs.route.vnav=on") on = true; } catch (Exception) { }
                if (was && !on && armed) { armed = false; mode = "off"; Note("switched off - disarmed"); } }
            bool want = armed && defined;
            if (want && !requesting) { sc.RequestDataOnSimObject(REQ.Vnav, DEF.Vnav, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0); requesting = true; }
            if (!want && requesting) { sc.RequestDataOnSimObject(REQ.Vnav, DEF.Vnav, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.NEVER, 0, 0, 0, 0); requesting = false; }
            if (armed && have && (DateTime.Now - dataAt).TotalSeconds < 3 && (DateTime.Now - sentAt).TotalSeconds >= 2) Step(send);
            Status(false);
        }
        static void Step(Action<string> send) {
            if (v.apMaster < 0.5) { if (stage > 0) { armed = false; mode = "off"; Note("autopilot is off - auto descent stood down"); } return; }
            var d = Desc(); if (d == null) { mode = stage == 0 ? "armed (waiting for the descent computer)" : "holding (descent computer silent)"; return; }
            var ga = G(d, "gate_a"); var gb = G(d, "gate_b"); if (ga == null || gb == null) return;
            double tod = N(d, "tod_in_nm"), dev = N(d, "dev_ft"), idle = N(d, "idle_vs_fpm"), dtg = N(d, "dtg_nm"), aA = N(ga, "alt_ft"), sA = N(ga, "kias"), dA = N(ga, "dtg_nm"), aB = N(gb, "alt_ft"), sB = N(gb, "kias");
            if (stage == 0) { if (double.IsNaN(tod) || tod > 1) { mode = "armed: top of descent in " + Math.Round(tod) + " nm"; return; } stage = 1; Note("top of descent - descending to " + ga["name"]); }
            if (weEngagedVs && v.vertHold < 0.5) { armed = false; mode = "off"; Note("pilot changed the vertical mode - auto descent stood down"); return; }
            double tgtAlt = stage == 1 ? aA : aB, tgtSpd = stage == 1 ? sA : sB; gate = stage == 1 ? Convert.ToString(ga["name"]) : Convert.ToString(gb["name"]);
            if (stage == 1 && (v.alt - aA < 1500 || dtg < dA + 3)) { stage = 2; Note("gate A - continuing to " + gb["name"]); tgtAlt = aB; tgtSpd = sB; }
            if (stage == 2 && v.alt - aB < 400) { stage = 3; armed = false; mode = "done"; Note("ILS entry reached: arm LOC / GLIDE"); return; }
            SetAlt(send, tgtAlt);
            if (v.atArm > 0.5) SetSpd(send, v.mach > 1 ? Math.Min(380, v.ias) : tgtSpd);
            if (v.vertHold < 0.5) { send("code (A:AUTOPILOT FLIGHT LEVEL CHANGE, Bool) if{ (>K:FLIGHT_LEVEL_CHANGE) } (L:MAX CLIMB, Bool) if{ 0 (>L:MAX CLIMB) } (L:MAX CRUISE, Bool) if{ 0 (>L:MAX CRUISE) } (L:IAS_MODE_PITCH_HOLD, Bool) if{ 0 (>L:IAS_MODE_PITCH_HOLD) } (L:MACH_MODE_PITCH_HOLD, Bool) if{ 0 (>L:MACH_MODE_PITCH_HOLD) } (A:AUTOPILOT VERTICAL HOLD, Bool) ! if{ (>K:AP_VS_SET) }"); weEngagedVs = true;
                if (v.atArm < 0.5) send("event THROTTLE_CUT 0"); Note("VERT SPEED engaged" + (v.atArm < 0.5 ? ", thrust idle" : ", autothrottle holds the gate speed")); }
            double want = (double.IsNaN(idle) ? -2500 : idle) * (1 + Math.Max(-0.5, Math.Min(0.8, (double.IsNaN(dev) ? 0 : dev) / 20000.0)));
            double lo = v.mach > 1 ? -6000 : -4000, hi = v.mach > 1 ? -800 : -500; want = Math.Max(lo, Math.Min(hi, want));
            if (v.ias > 375) want = Math.Max(want * 0.6, hi);   // overspeed guard: shallower
            if (!double.IsNaN(lastVs)) want = Math.Max(lastVs - 300, Math.Min(lastVs + 300, want));
            want = Math.Round(want / 100) * 100;
            if (double.IsNaN(lastVs) || Math.Abs(want - lastVs) >= 100) { send("code " + want + " (>K:AP_VS_VAR_SET_ENGLISH)"); lastVs = want; sentAt = DateTime.Now; }
            mode = "descending to " + gate + " (" + Math.Round(tgtAlt) + " ft, V/S " + lastVs + ")";
        }
        static void Status(bool force) {
            if (!force && ((DateTime.Now - statAt).TotalSeconds < 1 || (!on && !armed))) return; statAt = DateTime.Now;
            try { var o = new Dictionary<string, object> { { "on", on }, { "armed", armed }, { "mode", mode }, { "stage", stage }, { "gate", gate }, { "vs_cmd", double.IsNaN(lastVs) ? null : (object)lastVs }, { "alt_cmd", double.IsNaN(lastAlt) ? null : (object)lastAlt }, { "note", note } };
                File.WriteAllText(Path.Combine(FlightLink.State, "vnav.json"), Js.Serialize(o)); } catch (Exception) { }
        }
    }
    // ================= flight recorder (operator 2026-12-11 00:38 PT: log flights to build the Concorde descent/energy computer) =================
    // One sample every 2 s while any engine runs: position, energy (alt, IAS/TAS/Mach, VS, GS, track), weight, fuel, per-engine fuel flow,
    // N1/N2, throttle, reheat, pitch, AoA, CG, wind, OAT, phase. File per sim session: fan\data\msfs\flights\<UTC start>.jsonl.
    // The latest sample also goes to state\flight-extra.json for the descent computer in DeckHost. Read-only, one request per second.
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct RecIn { public double weightLb, windKt, windDir, oat, ff1, ff2, ff3, ff4, n1a, n1b, n1c, n1d, n2a, n2b, n2c, n2d, th1, th2, th3, th4, ab1, ab2, ab3, ab4, pitch, aoa, tas, ias, mach, vs, alt, gs, lat, lon, trk, simRate, ground, cg; }
    static class Rec {
        static string file; static DateTime lastWrite = DateTime.MinValue, lastExtra = DateTime.MinValue; static bool defined;
        public static void Define(SimConnect sc) {
            string[][] v = { new[] { "TOTAL WEIGHT", "pounds" }, new[] { "AMBIENT WIND VELOCITY", "knots" }, new[] { "AMBIENT WIND DIRECTION", "degrees" }, new[] { "AMBIENT TEMPERATURE", "celsius" },
                new[] { "TURB ENG FUEL FLOW PPH:1", "pounds per hour" }, new[] { "TURB ENG FUEL FLOW PPH:2", "pounds per hour" }, new[] { "TURB ENG FUEL FLOW PPH:3", "pounds per hour" }, new[] { "TURB ENG FUEL FLOW PPH:4", "pounds per hour" },
                new[] { "TURB ENG N1:1", "percent" }, new[] { "TURB ENG N1:2", "percent" }, new[] { "TURB ENG N1:3", "percent" }, new[] { "TURB ENG N1:4", "percent" },
                new[] { "TURB ENG N2:1", "percent" }, new[] { "TURB ENG N2:2", "percent" }, new[] { "TURB ENG N2:3", "percent" }, new[] { "TURB ENG N2:4", "percent" },
                new[] { "GENERAL ENG THROTTLE LEVER POSITION:1", "percent" }, new[] { "GENERAL ENG THROTTLE LEVER POSITION:2", "percent" }, new[] { "GENERAL ENG THROTTLE LEVER POSITION:3", "percent" }, new[] { "GENERAL ENG THROTTLE LEVER POSITION:4", "percent" },
                new[] { "TURB ENG AFTERBURNER:1", "bool" }, new[] { "TURB ENG AFTERBURNER:2", "bool" }, new[] { "TURB ENG AFTERBURNER:3", "bool" }, new[] { "TURB ENG AFTERBURNER:4", "bool" },
                new[] { "PLANE PITCH DEGREES", "degrees" }, new[] { "INCIDENCE ALPHA", "degrees" }, new[] { "AIRSPEED TRUE", "knots" }, new[] { "AIRSPEED INDICATED", "knots" }, new[] { "AIRSPEED MACH", "mach" },
                new[] { "VERTICAL SPEED", "feet per minute" }, new[] { "PLANE ALTITUDE", "feet" }, new[] { "GROUND VELOCITY", "knots" }, new[] { "PLANE LATITUDE", "degrees" }, new[] { "PLANE LONGITUDE", "degrees" },
                new[] { "GPS GROUND TRUE TRACK", "degrees" }, new[] { "SIMULATION RATE", "number" }, new[] { "SIM ON GROUND", "bool" }, new[] { "CG PERCENT", "percent over 100" } };
            foreach (string[] x in v) sc.AddToDataDefinition(DEF.Rec, x[0], x[1], SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<RecIn>(DEF.Rec);
            sc.RequestDataOnSimObject(REQ.Rec, DEF.Rec, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0); defined = true; file = null;
        }
        public static void Close() { file = null; defined = false; }
        static double R(double v, int d) { return Math.Round(v, d); }
        public static void Sample(RecIn r) {
            DateTime now = DateTime.UtcNow; var dat = Engine.Now; string ph = Engine.PhaseNow;
            double ff = r.ff1 + r.ff2 + r.ff3 + r.ff4; bool running = ff > 1 || r.n2a > 20 || r.n2b > 20 || r.n2c > 20 || r.n2d > 20;
            var o = new Dictionary<string, object> { { "t", now.ToString("o") }, { "ph", ph }, { "lat", R(r.lat, 5) }, { "lon", R(r.lon, 5) }, { "alt", R(r.alt, 0) }, { "ias", R(r.ias, 1) }, { "tas", R(r.tas, 1) }, { "mach", R(r.mach, 3) },
                { "vs", R(r.vs, 0) }, { "gs", R(r.gs, 1) }, { "trk", R(r.trk, 1) }, { "wt_kg", R(r.weightLb * 0.45359237, 0) }, { "fuel_kg", R(dat.fuelLb * 0.45359237, 0) }, { "ff_kgh", R(ff * 0.45359237, 0) },
                { "ff", new[] { R(r.ff1 * 0.45359237, 0), R(r.ff2 * 0.45359237, 0), R(r.ff3 * 0.45359237, 0), R(r.ff4 * 0.45359237, 0) } }, { "n1", new[] { R(r.n1a, 1), R(r.n1b, 1), R(r.n1c, 1), R(r.n1d, 1) } }, { "n2", new[] { R(r.n2a, 1), R(r.n2b, 1), R(r.n2c, 1), R(r.n2d, 1) } },
                { "thr", new[] { R(r.th1, 1), R(r.th2, 1), R(r.th3, 1), R(r.th4, 1) } }, { "ab", (r.ab1 > .5 ? 1 : 0) + (r.ab2 > .5 ? 1 : 0) + (r.ab3 > .5 ? 1 : 0) + (r.ab4 > .5 ? 1 : 0) },
                { "pitch", R(-r.pitch, 2) }, { "aoa", R(r.aoa, 2) }, { "cg", R(r.cg * 100, 2) }, { "wind_kt", R(r.windKt, 0) }, { "wind_dir", R(r.windDir, 0) }, { "oat", R(r.oat, 1) }, { "rate", R(r.simRate, 2) }, { "gnd", r.ground > .5 ? 1 : 0 } };
            string js = Js.Serialize(o);
            if ((now - lastExtra).TotalSeconds >= 1) { lastExtra = now; try { string tmp = Path.Combine(State, "flight-extra.json.tmp"), f = Path.Combine(State, "flight-extra.json"); File.WriteAllText(tmp, js); if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); } catch (Exception) { } }
            if (!running || (now - lastWrite).TotalSeconds < 2) return; lastWrite = now;
            try { if (file == null) { string d = Path.Combine(Root, "data", "msfs", "flights"); Directory.CreateDirectory(d); file = Path.Combine(d, now.ToString("yyyyMMdd-HHmmss") + ".jsonl"); Log("flight recorder: " + file); }
                File.AppendAllText(file, js + "\n"); } catch (Exception e) { Log("recorder: " + e.Message); }
        }
    }
    // ================= airport procedures from the sim's own navdata (operator 23:58 PT: own plotter, SID/STAR from the game via the SDK) =================
    // "facility ICAO" -> SimConnect facility API: runways, departures (SIDs), arrivals (STARs) and approaches with every leg and fix position.
    // Written to fan\data\nav\proc\<ICAO>.json for the plotter; the cache works with the sim closed. Uses whatever navdata the sim has
    // (Navigraph's if it is installed in the sim). Read-only: nothing is sent to the aircraft.
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct FApt { public double lat, lon, alt; public int nRwy, nApp, nDep, nArr; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct FRwy { public double lat, lon; public float hdg, len; public int pn, pd, sn, sd; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)] internal struct FProc { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)] public string name; public int nRt, nEt, nLegs; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct FRwT { public int num, des, nLegs; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)] internal struct FEnT { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)] public string name; public int nLegs; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct FApp { public int type, suffix, num, des, nTr, nFin, nMiss; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)] internal struct FAppT { public int type; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)] public string name; public int nLegs; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)] internal struct FLeg { public int type; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)] public string fix; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)] public string region; public int fixType; public double lat, lon, alt; public int flyOver, turn; public float alt1, alt2; public int altDesc; public float speed, course, dist; public double arcLat, arcLon; }
    static class Fac {
        class Node { public uint id, parent; public SIMCONNECT_FACILITY_DATA_TYPE type; public object data; public List<Node> kids = new List<Node>(); }
        static Dictionary<uint, string> pending = new Dictionary<uint, string>(); static Dictionary<uint, List<Node>> got = new Dictionary<uint, List<Node>>(); static uint nextReq = 7000; static bool defined;
        static readonly string[] Leg = { "APPROACH_LEG", "FINAL_APPROACH_LEG", "MISSED_APPROACH_LEG" };
        static void Legs(SimConnect sc, string kind) { sc.AddToFacilityDefinition(DEF.Fac, "OPEN " + kind); foreach (string f in new[] { "TYPE", "FIX_ICAO", "FIX_REGION", "FIX_TYPE", "FIX_LATITUDE", "FIX_LONGITUDE", "FIX_ALTITUDE", "FLY_OVER", "TURN_DIRECTION", "ALTITUDE1", "ALTITUDE2", "APPROACH_ALT_DESC", "SPEED_LIMIT", "COURSE", "ROUTE_DISTANCE", "ARC_CENTER_FIX_LATITUDE", "ARC_CENTER_FIX_LONGITUDE" }) sc.AddToFacilityDefinition(DEF.Fac, f); sc.AddToFacilityDefinition(DEF.Fac, "CLOSE " + kind); }
        static void F(SimConnect sc, params string[] f) { foreach (string x in f) sc.AddToFacilityDefinition(DEF.Fac, x); }
        public static void Define(SimConnect sc) {
            defined = false; pending.Clear(); got.Clear();
            F(sc, "OPEN AIRPORT", "LATITUDE", "LONGITUDE", "ALTITUDE", "N_RUNWAYS", "N_APPROACHES", "N_DEPARTURES", "N_ARRIVALS");
            F(sc, "OPEN FREQUENCY", "TYPE", "FREQUENCY", "NAME", "CLOSE FREQUENCY");
            F(sc, "OPEN RUNWAY", "LATITUDE", "LONGITUDE", "HEADING", "LENGTH", "PRIMARY_NUMBER", "PRIMARY_DESIGNATOR", "SECONDARY_NUMBER", "SECONDARY_DESIGNATOR", "CLOSE RUNWAY");
            foreach (string pr in new[] { "DEPARTURE", "ARRIVAL" }) {
                F(sc, "OPEN " + pr, "NAME", "N_RUNWAY_TRANSITIONS", "N_ENROUTE_TRANSITIONS", "N_APPROACH_LEGS"); Legs(sc, "APPROACH_LEG");
                F(sc, "OPEN RUNWAY_TRANSITION", "RUNWAY_NUMBER", "RUNWAY_DESIGNATOR", "N_APPROACH_LEGS"); Legs(sc, "APPROACH_LEG"); F(sc, "CLOSE RUNWAY_TRANSITION");
                F(sc, "OPEN ENROUTE_TRANSITION", "NAME", "N_APPROACH_LEGS"); Legs(sc, "APPROACH_LEG"); F(sc, "CLOSE ENROUTE_TRANSITION", "CLOSE " + pr);
            }
            F(sc, "OPEN APPROACH", "TYPE", "SUFFIX", "RUNWAY_NUMBER", "RUNWAY_DESIGNATOR", "N_TRANSITIONS", "N_FINAL_APPROACH_LEGS", "N_MISSED_APPROACH_LEGS");
            F(sc, "OPEN APPROACH_TRANSITION", "TYPE", "NAME", "N_APPROACH_LEGS"); Legs(sc, "APPROACH_LEG"); F(sc, "CLOSE APPROACH_TRANSITION");
            Legs(sc, "FINAL_APPROACH_LEG"); Legs(sc, "MISSED_APPROACH_LEG"); F(sc, "CLOSE APPROACH", "CLOSE AIRPORT");
            sc.RegisterFacilityDataDefineStruct<FCom>(SIMCONNECT_FACILITY_DATA_TYPE.FREQUENCY);
            sc.RegisterFacilityDataDefineStruct<FApt>(SIMCONNECT_FACILITY_DATA_TYPE.AIRPORT); sc.RegisterFacilityDataDefineStruct<FRwy>(SIMCONNECT_FACILITY_DATA_TYPE.RUNWAY);
            sc.RegisterFacilityDataDefineStruct<FProc>(SIMCONNECT_FACILITY_DATA_TYPE.DEPARTURE); sc.RegisterFacilityDataDefineStruct<FProc>(SIMCONNECT_FACILITY_DATA_TYPE.ARRIVAL);
            sc.RegisterFacilityDataDefineStruct<FRwT>(SIMCONNECT_FACILITY_DATA_TYPE.RUNWAY_TRANSITION); sc.RegisterFacilityDataDefineStruct<FEnT>(SIMCONNECT_FACILITY_DATA_TYPE.ENROUTE_TRANSITION);
            sc.RegisterFacilityDataDefineStruct<FApp>(SIMCONNECT_FACILITY_DATA_TYPE.APPROACH); sc.RegisterFacilityDataDefineStruct<FAppT>(SIMCONNECT_FACILITY_DATA_TYPE.APPROACH_TRANSITION);
            sc.RegisterFacilityDataDefineStruct<FLeg>(SIMCONNECT_FACILITY_DATA_TYPE.APPROACH_LEG); sc.RegisterFacilityDataDefineStruct<FLeg>(SIMCONNECT_FACILITY_DATA_TYPE.FINAL_APPROACH_LEG); sc.RegisterFacilityDataDefineStruct<FLeg>(SIMCONNECT_FACILITY_DATA_TYPE.MISSED_APPROACH_LEG);
            defined = true;
        }
        public static void Request(SimConnect sc, string icao) {
            if (!defined || !System.Text.RegularExpressions.Regex.IsMatch(icao, "^[A-Z0-9]{3,5}$")) { Log("facility: refused " + icao); return; }
            if (pending.ContainsValue(icao)) return; uint r = nextReq++; if (nextReq > 7900) nextReq = 7000; pending[r] = icao; got[r] = new List<Node>();
            sc.RequestFacilityData(DEF.Fac, (REQ)r, icao, ""); Log("facility request " + icao);
        }
        public static void Data(SIMCONNECT_RECV_FACILITY_DATA d) {
            List<Node> l; if (!got.TryGetValue(d.UserRequestId, out l)) return;
            l.Add(new Node { id = d.UniqueRequestId, parent = d.ParentUniqueRequestId, type = (SIMCONNECT_FACILITY_DATA_TYPE)d.Type, data = d.Data != null && d.Data.Length > 0 ? d.Data[0] : null });
        }
        static string Rw(int num, int des) { string n = num >= 1 && num <= 36 ? num.ToString("00") : num == 37 ? "N" : num == 38 ? "NE" : num == 39 ? "E" : num == 40 ? "SE" : num == 41 ? "S" : num == 42 ? "SW" : num == 43 ? "W" : num == 44 ? "NW" : num == 0 ? "" : num.ToString(); return n + (des == 1 ? "L" : des == 2 ? "R" : des == 3 ? "C" : des == 5 ? "A" : des == 6 ? "B" : ""); }
        static readonly string[] LegT = { "", "AF", "CA", "CD", "CF", "CI", "CR", "DF", "FA", "FC", "FD", "FM", "HA", "HF", "HM", "IF", "PI", "RF", "TF", "VA", "VD", "VI", "VM", "VR" };
        static readonly string[] AppT = { "", "GPS", "VOR", "NDB", "ILS", "LOC", "SDF", "LDA", "VORDME", "NDBDME", "RNAV", "LOC BC" };
        static object LegJ(Node n) { var g = (FLeg)n.data; var o = new Dictionary<string, object> { { "t", g.type >= 0 && g.type < LegT.Length ? LegT[g.type] : g.type.ToString() }, { "fix", (g.fix ?? "").Trim() } };
            if (g.lat != 0 || g.lon != 0) { o["lat"] = Math.Round(g.lat, 6); o["lon"] = Math.Round(g.lon, 6); }
            if (g.alt1 != 0) o["a1"] = Math.Round(g.alt1 * 3.28084); if (g.alt2 != 0) o["a2"] = Math.Round(g.alt2 * 3.28084); if (g.altDesc != 0) o["ad"] = g.altDesc; if (g.speed != 0) o["spd"] = Math.Round(g.speed);
            if (g.course != 0) o["crs"] = Math.Round(g.course, 1); if (g.dist != 0) o["dist"] = Math.Round(g.dist / 1852.0, 1); if (g.flyOver != 0) o["fo"] = 1; if (g.turn != 0) o["turn"] = g.turn;
            if (g.arcLat != 0 || g.arcLon != 0) { o["clat"] = Math.Round(g.arcLat, 6); o["clon"] = Math.Round(g.arcLon, 6); } return o; }
        static List<object> LegsOf(Node n, SIMCONNECT_FACILITY_DATA_TYPE t) { return n.kids.Where(k => k.type == t && k.data != null).Select(k => LegJ(k)).ToList(); }
        public static void End(uint req) {
            string icao; List<Node> l; if (!pending.TryGetValue(req, out icao) || !got.TryGetValue(req, out l)) return; pending.Remove(req); got.Remove(req);
            var byId = new Dictionary<uint, Node>(); foreach (var n in l) byId[n.id] = n; Node root = null;
            foreach (var n in l) { Node p; if (n.type == SIMCONNECT_FACILITY_DATA_TYPE.AIRPORT) root = n; else if (byId.TryGetValue(n.parent, out p)) p.kids.Add(n); }
            if (root == null || root.data == null) { Log("facility " + icao + ": not found in sim navdata"); WriteJ(icao, new Dictionary<string, object> { { "icao", icao }, { "error", "not found in the sim's navdata" }, { "fetched", DateTime.UtcNow.ToString("o") } }); return; }
            var a = (FApt)root.data; var o = new Dictionary<string, object> { { "icao", icao }, { "source", "msfs-simconnect-facility" }, { "fetched", DateTime.UtcNow.ToString("o") }, { "lat", a.lat }, { "lon", a.lon }, { "elev_ft", Math.Round(a.alt * 3.28084) } };
            o["frequencies"] = root.kids.Where(k => k.type == SIMCONNECT_FACILITY_DATA_TYPE.FREQUENCY && k.data != null).Select(k => { var f = (FCom)k.data; return AtcSimLogic.Frequency(f.type, f.hz, f.name); }).ToList();
            o["runways"] = root.kids.Where(k => k.type == SIMCONNECT_FACILITY_DATA_TYPE.RUNWAY && k.data != null).Select(k => { var r = (FRwy)k.data; return (object)new Dictionary<string, object> { { "id", Rw(r.pn, r.pd) + "/" + Rw(r.sn, r.sd) }, { "lat", r.lat }, { "lon", r.lon }, { "hdg", Math.Round(r.hdg, 1) }, { "len_ft", Math.Round(r.len * 3.28084) } }; }).ToList();
            foreach (var pr in new[] { SIMCONNECT_FACILITY_DATA_TYPE.DEPARTURE, SIMCONNECT_FACILITY_DATA_TYPE.ARRIVAL })
                o[pr == SIMCONNECT_FACILITY_DATA_TYPE.DEPARTURE ? "sids" : "stars"] = root.kids.Where(k => k.type == pr && k.data != null).Select(k => { var p = (FProc)k.data; return (object)new Dictionary<string, object> { { "name", (p.name ?? "").Trim() }, { "legs", LegsOf(k, SIMCONNECT_FACILITY_DATA_TYPE.APPROACH_LEG) },
                    { "runways", k.kids.Where(x => x.type == SIMCONNECT_FACILITY_DATA_TYPE.RUNWAY_TRANSITION && x.data != null).Select(x => { var t = (FRwT)x.data; return (object)new Dictionary<string, object> { { "rwy", Rw(t.num, t.des) }, { "legs", LegsOf(x, SIMCONNECT_FACILITY_DATA_TYPE.APPROACH_LEG) } }; }).ToList() },
                    { "transitions", k.kids.Where(x => x.type == SIMCONNECT_FACILITY_DATA_TYPE.ENROUTE_TRANSITION && x.data != null).Select(x => { var t = (FEnT)x.data; return (object)new Dictionary<string, object> { { "name", (t.name ?? "").Trim() }, { "legs", LegsOf(x, SIMCONNECT_FACILITY_DATA_TYPE.APPROACH_LEG) } }; }).ToList() } }; }).ToList();
            o["approaches"] = root.kids.Where(k => k.type == SIMCONNECT_FACILITY_DATA_TYPE.APPROACH && k.data != null).Select(k => { var p = (FApp)k.data; string sfx = p.suffix > 32 && p.suffix < 127 ? ((char)p.suffix).ToString() : "";
                return (object)new Dictionary<string, object> { { "name", (p.type >= 0 && p.type < AppT.Length ? AppT[p.type] : "APP") + " " + Rw(p.num, p.des) + (sfx != "" ? "-" + sfx : "") }, { "type", p.type >= 0 && p.type < AppT.Length ? AppT[p.type] : p.type.ToString() }, { "rwy", Rw(p.num, p.des) },
                    { "transitions", k.kids.Where(x => x.type == SIMCONNECT_FACILITY_DATA_TYPE.APPROACH_TRANSITION && x.data != null).Select(x => { var t = (FAppT)x.data; return (object)new Dictionary<string, object> { { "name", (t.name ?? "").Trim() }, { "legs", LegsOf(x, SIMCONNECT_FACILITY_DATA_TYPE.APPROACH_LEG) } }; }).ToList() },
                    { "final", LegsOf(k, SIMCONNECT_FACILITY_DATA_TYPE.FINAL_APPROACH_LEG) }, { "missed", LegsOf(k, SIMCONNECT_FACILITY_DATA_TYPE.MISSED_APPROACH_LEG) } }; }).ToList();
            WriteJ(icao, o); Log("facility " + icao + ": " + ((List<object>)o["sids"]).Count + " SIDs, " + ((List<object>)o["stars"]).Count + " STARs, " + ((List<object>)o["approaches"]).Count + " approaches");
        }
        static void WriteJ(string icao, object o) { try { string d = Path.Combine(Root, "data", "nav", "proc"); Directory.CreateDirectory(d); string f = Path.Combine(d, icao + ".json"), tmp = f + ".tmp"; File.WriteAllText(tmp, Js.Serialize(o)); if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); } catch (Exception e) { Log("facility write: " + e.Message); } }
    }
    // ================= route option C: our own lateral navigation (operator 23:38 PT 2026-12-10; ships OFF: msfs.route.lnav) =================
    // Steers the autopilot HEADING bug (HEADING_BUG_SET, magnetic, whole degrees) along great-circle legs of our route. Cross-track error is
    // cancelled over ~2 minutes (intercept capped at 30 deg), wind drift is removed using ground track vs heading, and the next waypoint is
    // sequenced a turn-lead ahead (grows with ground speed) or once abeam. ATC vector "hdg" holds a heading until "resume". The aircraft
    // must be in HDG mode; we never press autopilot mode buttons. Nav data is requested once a second, and only while engaged.
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct NavIn { public double lat, lon, magvar, trk, hdg, gs, apHdg; }
    static class Lnav {
        class Wp { public string id; public double lat, lon; }
        static List<Wp> route = new List<Wp>(); static int active = -1; static bool engaged, requesting, on, defined; static string mode = "off", note = "", source = "";
        static double fromLat = double.NaN, fromLon = double.NaN, vecHdg = -1, lastCmd = -1, xte, dist, want; static DateTime cfgAt = DateTime.MinValue, dataAt = DateTime.MinValue, statAt = DateTime.MinValue, sentAt = DateTime.MinValue; static NavIn last; static bool have;
        public static void Note(string n) { note = DateTime.Now.ToString("HH:mm:ss") + " " + n; }
        static string RoutePath { get { return Path.Combine(FlightLink.State, "msfs", "nav-route.json"); } }
        public static void Define(SimConnect sc) { requesting = false;
            foreach (string[] v in new[] { new[] { "PLANE LATITUDE", "degrees" }, new[] { "PLANE LONGITUDE", "degrees" }, new[] { "MAGVAR", "degrees" }, new[] { "GPS GROUND TRUE TRACK", "degrees" }, new[] { "PLANE HEADING DEGREES TRUE", "degrees" }, new[] { "GROUND VELOCITY", "knots" }, new[] { "AUTOPILOT HEADING LOCK DIR", "degrees" } })
                sc.AddToDataDefinition(DEF.Nav, v[0], v[1], SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<NavIn>(DEF.Nav); defined = true; }
        static void Load() {
            route.Clear(); active = -1; source = "";
            try { var o = Js.Deserialize<Dictionary<string, object>>(File.ReadAllText(RoutePath)); source = o.ContainsKey("source") ? o["source"] as string : "";
                foreach (object x in (System.Collections.IEnumerable)o["points"]) { var d = (Dictionary<string, object>)x; route.Add(new Wp { id = Convert.ToString(d["id"]), lat = Convert.ToDouble(d["lat"], CultureInfo.InvariantCulture), lon = Convert.ToDouble(d["lon"], CultureInfo.InvariantCulture) }); } } catch (Exception e) { Note("route load failed: " + e.Message); }
        }
        public static void Cmd(SimConnect sc, string c, Action<string> send) {
            if (!on) { Note("refused (option C is off): " + c); return; }
            string[] p = c.Split(' '); int i; double a, b;
            switch (p[0]) {
                case "engage": if (route.Count == 0) Load(); if (route.Count < 1) { Note("no route"); return; } engaged = true; vecHdg = -1; lastCmd = -1; if (active < 0) active = -2; mode = "nav"; Note("engaged on " + route.Count + " points (" + source + ")"); break;
                case "off": engaged = false; mode = "off"; Note("disengaged"); break;
                case "reload": Load(); Note("route reloaded: " + route.Count + " points"); break;
                case "resume": vecHdg = -1; mode = engaged ? "nav" : "off"; fromLat = double.NaN; Note("resume own nav"); break;
                case "hdg": if (p.Length > 1 && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out a)) { vecHdg = a; mode = "vector"; send("event HEADING_BUG_SET " + Math.Round(a) % 360); send("lvar HDG_AP_VALUE " + Math.Round(a) % 360); lastCmd = a; Note("ATC heading " + Math.Round(a)); } break;
                case "direct": if (p.Length > 1 && int.TryParse(p[1], out i) && i >= 0 && i < route.Count) { active = i; fromLat = have ? last.lat : double.NaN; fromLon = have ? last.lon : double.NaN; vecHdg = -1; if (engaged) mode = "nav"; Note("direct to " + route[i].id); } break;
                case "delete": if (p.Length > 1 && int.TryParse(p[1], out i) && i >= 0 && i < route.Count) { Note("deleted " + route[i].id); route.RemoveAt(i); if (active > i) active--; if (active >= route.Count) active = route.Count - 1; } break;
                case "insert": if (p.Length > 3 && int.TryParse(p[1], out i) && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out a) && double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out b)) { i = Math.Max(0, Math.Min(route.Count, i)); route.Insert(i, new Wp { id = p.Length > 4 ? p[4] : "USR", lat = a, lon = b }); if (active >= i) active++; Note("inserted " + (p.Length > 4 ? p[4] : "USR") + " at " + i); } break;
            }
            Status(true);
        }
        public static void Tick(SimConnect sc, Action<string> send) {
            if ((DateTime.Now - cfgAt).TotalSeconds >= 2) { cfgAt = DateTime.Now; bool was = on; on = false;
                try { foreach (string l in File.ReadAllLines(Path.Combine(FlightLink.State, "constellation.ini"))) if (l.Trim() == "msfs.route.lnav=on") on = true; } catch (Exception) { }
                if (was && !on && engaged) { engaged = false; mode = "off"; Note("option C switched off - disengaged"); } }
            bool want2 = engaged && defined;
            if (want2 && !requesting) { sc.RequestDataOnSimObject(REQ.Nav, DEF.Nav, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SECOND, 0, 0, 0, 0); requesting = true; }
            if (!want2 && requesting) { sc.RequestDataOnSimObject(REQ.Nav, DEF.Nav, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.NEVER, 0, 0, 0, 0); requesting = false; }
            if (engaged && have && (DateTime.Now - dataAt).TotalMilliseconds < 1500 && (DateTime.Now - sentAt).TotalMilliseconds >= 900) Steer(send);
            Status(false);
        }
        public static void Data(NavIn n) { last = n; have = true; dataAt = DateTime.Now; }
        public static void Disconnected() { engaged = false; requesting = false; have = false; mode = "off"; defined = false; Status(true); }
        const double R2D = 180 / Math.PI, D2R = Math.PI / 180;
        static double Brg(double la1, double lo1, double la2, double lo2) { double f1 = la1 * D2R, f2 = la2 * D2R, dl = (lo2 - lo1) * D2R; return (Math.Atan2(Math.Sin(dl) * Math.Cos(f2), Math.Cos(f1) * Math.Sin(f2) - Math.Sin(f1) * Math.Cos(f2) * Math.Cos(dl)) * R2D + 360) % 360; }
        static double Nm(double la1, double lo1, double la2, double lo2) { double f1 = la1 * D2R, f2 = la2 * D2R, a = Math.Sin((f2 - f1) / 2), b = Math.Sin((lo2 - lo1) * D2R / 2); return 3440.065 * 2 * Math.Asin(Math.Min(1, Math.Sqrt(a * a + Math.Cos(f1) * Math.Cos(f2) * b * b))); }
        static double Wrap(double a) { a %= 360; if (a > 180) a -= 360; if (a < -180) a += 360; return a; }
        static void Steer(Action<string> send) {
            if (mode == "vector") return;
            var n = last; double gs = Math.Max(60, n.gs);
            if (active == -2) { int best = 0; double bd = 1e9; for (int i = 0; i < route.Count; i++) { double d = Nm(n.lat, n.lon, route[i].lat, route[i].lon); if (d < bd) { bd = d; best = i; } }   // first engage: closest point ahead
                if (best + 1 < route.Count && Math.Abs(Wrap(Brg(n.lat, n.lon, route[best].lat, route[best].lon) - n.trk)) > 90) best++; active = best; fromLat = best > 0 ? route[best - 1].lat : n.lat; fromLon = best > 0 ? route[best - 1].lon : n.lon; }
            if (active < 0 || active >= route.Count) { mode = "end"; return; }
            var w = route[active]; if (double.IsNaN(fromLat)) { fromLat = active > 0 ? route[active - 1].lat : n.lat; fromLon = active > 0 ? route[active - 1].lon : n.lon; }
            dist = Nm(n.lat, n.lon, w.lat, w.lon); double leg = Brg(fromLat, fromLon, w.lat, w.lon), legLen = Nm(fromLat, fromLon, w.lat, w.lon);
            double d13 = Nm(fromLat, fromLon, n.lat, n.lon) / 3440.065, t13 = Brg(fromLat, fromLon, n.lat, n.lon) * D2R, t12 = leg * D2R;
            xte = Math.Asin(Math.Sin(d13) * Math.Sin(t13 - t12)) * 3440.065;   // + = right of course
            double along = Math.Acos(Math.Max(-1, Math.Min(1, Math.Cos(d13) / Math.Max(1e-9, Math.Cos(xte / 3440.065))))) * 3440.065;
            double lead = Math.Max(2, Math.Min(15, gs / 100));   // nm: 2 nm slow, ~11.5 nm at Mach 2
            if ((dist < lead || along > legLen) && active + 1 < route.Count) { fromLat = w.lat; fromLon = w.lon; active++; Note("sequenced to " + route[active].id); return; }
            if (dist < lead && active + 1 >= route.Count) { mode = "end"; Note("route complete at " + w.id + " - holding heading"); return; }
            double courseHere = Brg(n.lat, n.lon, w.lat, w.lon);   // great-circle course from here, blended with the leg course to remove cross-track
            double intercept = Math.Max(-30, Math.Min(30, -Math.Atan2(xte, gs / 60.0 * 2) * R2D));
            double trackWant = (leg + Wrap(courseHere - leg) * 0.5 + intercept + 360) % 360;
            double drift = Wrap(n.trk - n.hdg); want = (trackWant - drift + 360) % 360;
            double magHdg = (want - n.magvar + 360) % 360;
            if (lastCmd < 0 || Math.Abs(Wrap(Math.Round(magHdg) - lastCmd)) >= 1) { send("event HEADING_BUG_SET " + (Math.Round(magHdg) % 360)); send("lvar HDG_AP_VALUE " + (Math.Round(magHdg) % 360)); lastCmd = Math.Round(magHdg) % 360; sentAt = DateTime.Now; }
        }
        static void Status(bool force) {
            if (!force && ((DateTime.Now - statAt).TotalSeconds < 1 || (!on && !engaged))) return; statAt = DateTime.Now;
            try { var o = new Dictionary<string, object> { { "on", on }, { "engaged", engaged }, { "mode", mode }, { "active", active }, { "wp", active >= 0 && active < route.Count ? route[active].id : "" }, { "dist_nm", Math.Round(dist, 1) }, { "xte_nm", Math.Round(xte, 2) },
                    { "cmd_hdg_mag", lastCmd < 0 ? null : (object)lastCmd }, { "vector", vecHdg < 0 ? null : (object)vecHdg }, { "source", source }, { "note", note }, { "route", route.Select(r => r.id).ToList() }, { "data_age_s", have ? Math.Round((DateTime.Now - dataAt).TotalSeconds, 1) : -1 } };
                string tmp = Path.Combine(FlightLink.State, "lnav.json.tmp"), f = Path.Combine(FlightLink.State, "lnav.json"); File.WriteAllText(tmp, Js.Serialize(o)); if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f); } catch (Exception) { }
        }
    }

    // ================= cockpit life (replaces FS Realistic; operator 2026-12-10 23:06 PT; MSFS memory/hook exemption 22:46 PT) =================
    // Moves the pilot's head through MSFS's own head-tracking input: we publish a pose in the FreeTrack shared memory (FT_SharedMem) and
    // MSFS reads it through NPClient64.dll (our own build of opentrack's GPL npclient, signed; registered only where no tracker is set up).
    // Nothing is injected into the sim. Only while the cockpit camera is active (CAMERA STATE 2) and msfs.life.mode=on.
    // Physics: a spring-mass-damper head per axis driven by body accelerations (so turbulence, G, braking and turns come for free),
    // plus touchdown impulse (scaled by sink rate), taxi rumble (by ground speed), reheat rumble (per lit afterburner, strongest on
    // the runway and below Mach 1.3) and transonic buffet (Mach 0.95-1.10). Settings: msfs.life.mode on|off, msfs.life.gain (1.0),
    // msfs.life.rumble (1.0), msfs.life.freq_hz (1.8), msfs.life.damping (0.55).
    [StructLayout(LayoutKind.Sequential, Pack = 1)] internal struct LifeIn { public double ax, ay, az, rx, ry, rz, cam, ground, gs, mach, td, ab1, ab2, ab3, ab4; }
    static class Life {
        static bool defined, requesting, on; static DateTime cfgAt = DateTime.MinValue, frameAt = DateTime.MinValue; static Dictionary<string, string> c = new Dictionary<string, string>();
        static System.IO.MemoryMappedFiles.MemoryMappedFile mm; static System.IO.MemoryMappedFiles.MemoryMappedViewAccessor va; static int dataId;
        static Stopwatch sw = Stopwatch.StartNew(); static double lastT = -1, wasGround = -1;
        static double[] pos = new double[3], vel = new double[3];          // head offset x (right), y (up), z (forward) in metres
        static double nPhase, nA, nB, rA, rB; static Random rnd = new Random();
        public static string State = "off"; public static double Peak;
        static double C(string k, double d) { string v; double r; return c.TryGetValue(k, out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out r) && !Double.IsNaN(r) && !Double.IsInfinity(r) ? r : d; }
        public static void Define(SimConnect sc) {
            defined = requesting = false;
            string[][] v = { new[] { "ACCELERATION BODY X", "feet per second squared" }, new[] { "ACCELERATION BODY Y", "feet per second squared" }, new[] { "ACCELERATION BODY Z", "feet per second squared" },
                new[] { "ROTATION VELOCITY BODY X", "radians per second" }, new[] { "ROTATION VELOCITY BODY Y", "radians per second" }, new[] { "ROTATION VELOCITY BODY Z", "radians per second" },
                new[] { "CAMERA STATE", "number" }, new[] { "SIM ON GROUND", "bool" }, new[] { "GROUND VELOCITY", "knots" }, new[] { "AIRSPEED MACH", "mach" }, new[] { "PLANE TOUCHDOWN NORMAL VELOCITY", "feet per second" },
                new[] { "TURB ENG AFTERBURNER:1", "bool" }, new[] { "TURB ENG AFTERBURNER:2", "bool" }, new[] { "TURB ENG AFTERBURNER:3", "bool" }, new[] { "TURB ENG AFTERBURNER:4", "bool" } };
            foreach (string[] x in v) sc.AddToDataDefinition(DEF.Life, x[0], x[1], SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<LifeIn>(DEF.Life); defined = true;
        }
        public static void Tick(SimConnect sc) {
            if ((DateTime.Now - cfgAt).TotalSeconds >= 2) { cfgAt = DateTime.Now; var n = new Dictionary<string, string>();
                try { foreach (string l in File.ReadAllLines(Path.Combine(FlightLink.State, "constellation.ini"))) { int i = l.IndexOf('='); if (i > 0 && l.StartsWith("msfs.life.")) n[l.Substring(10, i - 10).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
                c = n; string m; on = c.TryGetValue("mode", out m) && m == "on"; }
            if (on && defined && !requesting) { sc.RequestDataOnSimObject(REQ.Life, DEF.Life, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.SIM_FRAME, 0, 0, 0, 0); requesting = true; Open(); Log("cockpit life on"); }
            if (!on && requesting) { sc.RequestDataOnSimObject(REQ.Life, DEF.Life, SimConnect.SIMCONNECT_OBJECT_ID_USER, SIMCONNECT_PERIOD.NEVER, 0, 0, 0, 0); requesting = false; Stop(); Log("cockpit life off"); }
            if (requesting && (DateTime.Now - frameAt).TotalMilliseconds > 500) { Reset(); Write(0, 0, 0, 0, 0, 0); State = "waiting for frames (paused?)"; }
            if (!on) State = "off";
            WriteStatus();
        }
        static DateTime statusAt = DateTime.MinValue;
        static void WriteStatus() { if ((DateTime.Now - statusAt).TotalSeconds < 1) return; statusAt = DateTime.Now;
            try { File.WriteAllText(Path.Combine(FlightLink.State, "cockpit-life.json"), Js.Serialize(new Dictionary<string, object> { { "state", State }, { "peak_mm", Math.Round(Peak, 1) }, { "updated", DateTime.UtcNow.ToString("o") } })); Peak = 0; } catch (Exception) { } }
        static void Open() { try { if (mm == null) { mm = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateOrOpen("FT_SharedMem", 112); va = mm.CreateViewAccessor(0, 112); } } catch (Exception e) { Log("life: shared memory " + e.Message); } }
        public static void Stop() { try { if (va != null) Write(0, 0, 0, 0, 0, 0); } catch (Exception) { } try { if (va != null) va.Dispose(); if (mm != null) mm.Dispose(); } catch (Exception) { } va = null; mm = null; requesting = false; Reset(); }
        static void Reset() { for (int i = 0; i < 3; i++) pos[i] = vel[i] = 0; lastT = -1; }
        static void Write(double yaw, double pitch, double roll, double xmm, double ymm, double zmm) {
            if (va == null) return;
            int game = va.ReadInt32(92), game2 = va.ReadInt32(104);
            if (game != game2) { va.Write(96, 0L); va.Write(104, game); }   // MSFS 2020/2024 use protocol V160: no table (opentrack game list ids 8150/8151)
            va.Write(12, (float)yaw); va.Write(16, (float)pitch); va.Write(20, (float)roll); va.Write(24, (float)xmm); va.Write(28, (float)ymm); va.Write(32, (float)zmm);
            va.Write(36, (float)yaw); va.Write(40, (float)pitch); va.Write(44, (float)roll); va.Write(48, (float)xmm); va.Write(52, (float)ymm); va.Write(56, (float)zmm);
            va.Write(0, ++dataId);
        }
        static double Noise(ref double a, ref double b, double hz, double dt) {   // band-limited noise: white -> two one-pole low-passes
            double k = 1 - Math.Exp(-2 * Math.PI * hz * dt); a += (rnd.NextDouble() * 2 - 1 - a) * k; b += (a - b) * k; return b * 3;
        }
        public static void Frame(LifeIn f) {
            frameAt = DateTime.Now; double t = sw.Elapsed.TotalSeconds, dt = lastT < 0 ? 0.016 : Math.Min(0.05, Math.Max(0.002, t - lastT)); lastT = t;
            if (f.cam != 2) { Reset(); Write(0, 0, 0, 0, 0, 0); State = "standing by (not in the cockpit view)"; wasGround = f.ground; return; }
            double gain = C("gain", 1.0), rum = C("rumble", 1.0), w = 2 * Math.PI * C("freq_hz", 1.8), z = C("damping", 0.55), k = w * w, cd = 2 * z * w;
            const double ft = 0.3048;
            // body accel: X right, Y up, Z forward (ft/s2). The head lags the airframe: it moves opposite the acceleration.
            double[] a = { -f.ax * ft * 0.35 * gain, -f.ay * ft * 0.25 * gain, -f.az * ft * 0.30 * gain };
            if (wasGround == 0 && f.ground == 1) vel[1] -= Math.Min(0.9, Math.Abs(f.td) * ft * 0.12 * gain);   // touchdown thump, scaled by sink rate
            wasGround = f.ground;
            for (int i = 0; i < 3; i++) { double acc = a[i] - k * pos[i] - cd * vel[i]; vel[i] += acc * dt; pos[i] += vel[i] * dt; if (Math.Abs(pos[i]) > 0.06) { pos[i] = Math.Sign(pos[i]) * 0.06; vel[i] = 0; } }
            double shake = 0;   // vertical rumble amplitude in metres
            if (f.ground == 1 && f.gs > 2) shake += Math.Min(1.0, f.gs / 60) * 0.0012;
            int ab = (f.ab1 > 0.5 ? 1 : 0) + (f.ab2 > 0.5 ? 1 : 0) + (f.ab3 > 0.5 ? 1 : 0) + (f.ab4 > 0.5 ? 1 : 0);
            if (ab > 0) shake += ab * (f.ground == 1 ? 0.0005 : f.mach < 1.3 ? 0.00025 : 0.0001);
            if (f.mach > 0.95 && f.mach < 1.10) shake += 0.0006 * (1 - Math.Abs(f.mach - 1.02) / 0.08);
            shake *= rum; double n1 = Noise(ref nA, ref nB, 14, dt) * shake, n2 = Noise(ref rA, ref rB, 9, dt) * shake;
            double xmm = pos[0] * 1000, ymm = (pos[1] + n1) * 1000, zmm = pos[2] * 1000;
            double roll = -pos[0] * 1.2 + f.rz * -0.05 * gain, pitch = pos[1] * 0.8 + n2 * 4, yaw = 0;   // radians, small
            roll = Math.Max(-0.06, Math.Min(0.06, roll)); pitch = Math.Max(-0.06, Math.Min(0.06, pitch));
            Write(yaw, pitch, roll, xmm, ymm, -zmm);
            Peak = Math.Max(Peak, Math.Sqrt(xmm * xmm + ymm * ymm + zmm * zmm)); State = "active";
        }
    }

    // ================= performance governor (replaces AutoFPS; operator exception 2026-12-10 22:24 PT: MSFS only) =================
    // Reads/writes exactly two values in the running sim (terrain LOD, object LOD) at the pointer chain documented by the MIT-licensed
    // DynamicLOD (Fragtality) / DynamicLOD_ResetEdition (ResetXPDR) projects: WwiseLibPCx64P.dll + 0x4B2368 -> +0x3D0 -> [ptr] +0xC (TLOD) / +0x18 (OLOD).
    // No injection, no hooks, same user as MSFS. Validates on attach (value range + UserCfg.opt LoDFactor); anything off -> read-only.
    // Original values are written back when the governor stops or is switched off. Modes (state\constellation.ini msfs.gov.mode):
    //   auto (default) = control unless an AutoFPS/DynamicLOD process is running (then shadow) | on | shadow (compute, never write) | off
    // Inputs: AGL, VS, ground, phase (flight link), GPU % + VRAM % (NVML, read-only), FPS from PresentMon when bin\presentmon\PresentMon.exe exists.

    // Memory APIs exist only in the separate signed Pace helper. Never auto-launch it here.
    static class Governor {
        static string resetToken=Guid.NewGuid().ToString("N");
        public static string ResetToken {get{return resetToken;}}
        public static void Tick(){} public static void Release(bool simAlive){}
        public static void ResetPaceSession(){resetToken=Guid.NewGuid().ToString("N");}
        public static object PhaseStats(){
#if NO_GOVERNOR
            return new Dictionary<string,object>();
#else
            try{using(var f=new FileStream(Path.Combine(State,"msfs","perf.json"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){if(f.Length>65536)return new Dictionary<string,object>();using(var reader=new StreamReader(f)){var root=Js.DeserializeObject(reader.ReadToEnd())as Dictionary<string,object>;object token,stats,updated;DateTime at;if(root!=null&&root.TryGetValue("flight_reset_token",out token)&&Convert.ToString(token)==resetToken&&root.TryGetValue("updated",out updated)&&DateTime.TryParse(Convert.ToString(updated),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out at)&&Math.Abs((DateTime.UtcNow-at.ToUniversalTime()).TotalSeconds)<=15&&root.TryGetValue("phase_stats",out stats))return stats;}}}catch(Exception){}return new Dictionary<string,object>();
#endif
        }
    }

    // ================= phase engine =================
    static class Engine {
        public static string PacePhase { get {return phase=="taxi"&&landed?"taxi-in":phase=="prep"?"gate-origin":phase=="parked"?"gate-destination":phase;} }
        public static Data Now { get { return d; } } public static string PhaseNow { get { return phase; } } public static bool Live { get { return connected; } }
        static readonly MooseNet.Meridian.Preflight.TakeoffGate takeoffGate = new MooseNet.Meridian.Preflight.TakeoffGate();
        public static void PreflightLoading() { ResetFlight(); takeoffGate.Loading(DateTime.UtcNow); SetPhase("preshow"); }
        static bool connected; static string sim = "", aircraft = "", phase = "preshow", cand = ""; static DateTime phaseSince = DateTime.UtcNow, candSince = DateTime.UtcNow;
        static Data d; static bool airborneOnce, landed, logged; static DateTime takeoffAt, touchdownAt, blockStart = DateTime.MinValue, lastSample = DateTime.MinValue, lastTrack = DateTime.MinValue, parkedAt = DateTime.MinValue;
        static double maxMach, maxAlt, distNm, fuelStartKg = -1, landingFpm = double.NaN, prevLat = double.NaN, prevLon = double.NaN, origLat, origLon;
        static bool mach2Done, tocDone, todDone; static List<object> events = new List<object>(); static List<double[]> track = new List<double[]>();
        static Dictionary<string, object> plan; static DateTime planAt = DateTime.MinValue;
        static int Engines { get { return (d.e1 > 0.5 ? 1 : 0) + (d.e2 > 0.5 ? 1 : 0) + (d.e3 > 0.5 ? 1 : 0) + (d.e4 > 0.5 ? 1 : 0); } }

        public static void Disconnected() { if (connected) Log("sim gone"); connected = false; if (phase != "parked") SetPhase("preshow"); }
        static void ResetFlight() { takeoffGate.Reset(); Governor.ResetPaceSession(); airborneOnce = landed = logged = false; maxMach = maxAlt = distNm = 0; fuelStartKg = -1; landingFpm = double.NaN; mach2Done = tocDone = todDone = false;
            events.Clear(); track.Clear(); blockStart = DateTime.MinValue; parkedAt = DateTime.MinValue; prevLat = prevLon = double.NaN; }
        static void Event(string type, double value) { events.Add(new Dictionary<string, object> { { "t", DateTime.UtcNow.ToString("o") }, { "type", type }, { "value", Math.Round(value, 2) } }); Log("event " + type + " " + value.ToString("0.##")); }
        static void SetPhase(string p) { if (p == phase) return; Log("phase " + phase + " -> " + p); phase = p; phaseSince = DateTime.UtcNow; cand = p; candSince = DateTime.UtcNow; }

        public static void Update(Data n, string simName) {
            DateTime now = DateTime.UtcNow; bool wasGround = d.onGround > 0.5; double pLat = d.lat, pLon = d.lon; bool first = !connected;
            connected = true; sim = simName; d = n; aircraft = (n.title ?? "").Trim();
            bool ground = n.onGround > 0.5, inMenu = Math.Abs(n.lat) < 0.01 && Math.Abs(n.lon) < 0.01;
            if (inMenu) { if (FlightIntegrationEnabled("meridian.preflight.takeoff_gate")) takeoffGate.Loading(now); if (phase != "parked") SetPhase("preshow"); return; }
            if (!first && ground && Nm(pLat, pLon, n.lat, n.lon) > 30) { Log("relocated - new flight"); ResetFlight(); SetPhase("prep"); }   // flight loaded somewhere else
            if (phase == "parked" && Engines > 0) { ResetFlight(); SetPhase("taxi"); }   // next leg from the same gate
            if (blockStart == DateTime.MinValue && (Engines > 0 || n.gs > 3)) { blockStart = now; fuelStartKg = n.fuelLb * 0.45359237; }
            // edges: takeoff / touchdown switch at once
            bool gatedTakeoff = FlightIntegrationEnabled("meridian.preflight.takeoff_gate");
            bool takeoffConfirmed = gatedTakeoff ? takeoffGate.Update(now, ground, n.agl, n.ias, n.lat, n.lon) : wasGround && !ground;
            if (!first && takeoffConfirmed && (!gatedTakeoff || !airborneOnce)) { airborneOnce = true; takeoffAt = now; origLat = n.lat; origLon = n.lon; Event("takeoff", n.ias); SetPhase("takeoff"); }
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
                if (!airborneOnce) return eng == 0 ? "prep" : (FlightIntegrationEnabled("meridian.preflight.takeoff_gate") ? "taxi" : (n.gs > 40 ? "takeoff" : "taxi"));
                return (n.gs < 2 && eng == 0) ? "parked" : "landed";
            }
            if (FlightIntegrationEnabled("meridian.preflight.takeoff_gate") && !airborneOnce) return eng == 0 ? "prep" : "taxi";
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
                rec["pace_phase_stats"]=Governor.PhaseStats();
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
            r["pace_reset_token"]=Governor.ResetToken;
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
