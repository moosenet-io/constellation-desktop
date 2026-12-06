// MooseNet FanCtl - water-temperature fan controller for Dork-Slayer (Windows service "MooseNetFan", or --console).
// Hardware: ITE IT8696E via LibreHardwareMonitorLib 0.9.6 + PawnIO. No loop sensor on this board, so water temperature is
// ESTIMATED from the factory-welded GPU water block: water ~= GPUcore - K * GPUwatts (smoothed).
// Channels (IT8696E control index): 1 Bottom case fan, 2 Pump, 3 Rear case fan, 4 Radiator fans (all 6, powered splitter).
// Safety: any sensor loss or hot limit -> everything 100%. On stop -> every channel back to BIOS/hardware control.
// C# 5 (in-box .NET Framework csc). Config: ..\config\fanctl.ini   Status: ..\state\status.txt   Logs: ..\logs\fanctl-*.csv
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using LibreHardwareMonitor.Hardware;

class Cfg {
    public Dictionary<string, string> V = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public double D(string k, double def) { string s; double d; return V.TryGetValue(k, out s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : def; }
    public static Cfg Load(string path) {
        Cfg c = new Cfg();
        if (File.Exists(path)) foreach (string raw in File.ReadAllLines(path)) {
            string l = raw.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
            int i = l.IndexOf('='); if (i > 0) c.V[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
        }
        return c;
    }
}

class Upd : IVisitor {
    public void VisitComputer(IComputer c) { c.Traverse(this); }
    public void VisitHardware(IHardware h) { h.Update(); foreach (IHardware s in h.SubHardware) s.Accept(this); }
    public void VisitSensor(ISensor s) { }
    public void VisitParameter(IParameter p) { }
}

// One output channel with slew limiting, deadband and hysteresis-friendly behaviour.
class Chan {
    public string Name; public int Index; public IControl Ctl; public double Cur = -1; public double UpPerSec, DownPerSec, Deadband;
    public void Drive(double target, double dt, bool emergency) {
        if (Ctl == null) return;
        target = Math.Max(0, Math.Min(100, target));
        if (Cur < 0) Cur = target;
        else if (emergency) Cur = target;
        else {
            double diff = target - Cur;
            if (Math.Abs(diff) < Deadband && target > 0 && Cur > 0) return;
            double step = diff > 0 ? Math.Min(diff, UpPerSec * dt) : Math.Max(diff, -DownPerSec * dt);
            Cur += step;
        }
        Ctl.SetSoftware((float)Math.Round(Cur, 1));
    }
}

class Controller {
    readonly string root; Cfg cfg; Computer pc; Upd upd = new Upd();
    ISensor gpuT, gpuHot, gpuW, cpuT, cpuW, radRpm, pumpRpm, bottomRpm;
    Chan rad, pump, bottom, rear;
    double water = double.NaN, loadAvg = 0, cpuSmooth = double.NaN;
    bool caseOn = false; double caseHeld = -1; DateTime caseHighSince = DateTime.MinValue, caseLowSince = DateTime.MinValue, caseOnAt = DateTime.MinValue;
    int pumpLevel = 1; DateTime pumpHoldUntil = DateTime.MinValue; DateTime highLoadSince = DateTime.MinValue, lowLoadSince = DateTime.MinValue;
    int sensorFailSecs = 0; StreamWriter csv; string csvDay = "";
    public volatile bool Stop;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public Controller(string root) { this.root = root; }

    string P(string sub, string file) { string d = Path.Combine(root, sub); Directory.CreateDirectory(d); return Path.Combine(d, file); }
    void Log(string m) { try { File.AppendAllText(P("logs", "fanctl.log"), DateTime.Now.ToString("o", Inv) + " " + m + "\r\n"); } catch (IOException) { } }

    static ISensor Find(IHardware h, HardwareType t, SensorType st, string name) {
        if (h.HardwareType == t) foreach (ISensor s in h.Sensors) if (s.SensorType == st && s.Name == name) return s;
        foreach (IHardware sub in h.SubHardware) { ISensor r = Find(sub, t, st, name); if (r != null) return r; }
        return null;
    }
    ISensor FindAll(HardwareType t, SensorType st, string name) { foreach (IHardware h in pc.Hardware) { ISensor s = Find(h, t, st, name); if (s != null) return s; } return null; }

    Chan MakeChan(string name, int idx, double up, double down, double dead) {
        ISensor s = FindAll(HardwareType.SuperIO, SensorType.Control, "Fan #" + (idx + 1));
        Chan c = new Chan(); c.Name = name; c.Index = idx; c.Ctl = s == null ? null : s.Control; c.UpPerSec = up; c.DownPerSec = down; c.Deadband = dead;
        Log(string.Format("channel {0} -> Fan #{1} {2}", name, idx + 1, c.Ctl == null ? "MISSING" : "ok"));
        return c;
    }

    public void Start() {
        cfg = Cfg.Load(P("config", "fanctl.ini"));
        pc = new Computer(); pc.IsMotherboardEnabled = true; pc.IsCpuEnabled = true; pc.IsGpuEnabled = true; pc.Open(); pc.Accept(upd);
        gpuT = FindAll(HardwareType.GpuNvidia, SensorType.Temperature, "GPU Core");
        gpuHot = FindAll(HardwareType.GpuNvidia, SensorType.Temperature, "GPU Hot Spot");
        gpuW = FindAll(HardwareType.GpuNvidia, SensorType.Power, "GPU Package");
        cpuT = FindAll(HardwareType.Cpu, SensorType.Temperature, "Core (Tctl/Tdie)");
        cpuW = FindAll(HardwareType.Cpu, SensorType.Power, "Package");
        radRpm = FindAll(HardwareType.SuperIO, SensorType.Fan, "Fan #" + ((int)cfg.D("rad_channel", 4) + 1));
        pumpRpm = FindAll(HardwareType.SuperIO, SensorType.Fan, "Fan #" + ((int)cfg.D("pump_channel", 2) + 1));
        bottomRpm = FindAll(HardwareType.SuperIO, SensorType.Fan, "Fan #" + ((int)cfg.D("bottom_channel", 1) + 1));
        Log(string.Format("sensors gpuT={0} gpuHot={1} gpuW={2} cpuT={3} cpuW={4}", gpuT != null, gpuHot != null, gpuW != null, cpuT != null, cpuW != null));
        rad = MakeChan("radiator", (int)cfg.D("rad_channel", 4), cfg.D("rad_up_per_s", 2.0), cfg.D("rad_down_per_s", 0.4), cfg.D("rad_deadband", 2.0));
        pump = MakeChan("pump", (int)cfg.D("pump_channel", 2), cfg.D("pump_ramp_per_s", 1.0), cfg.D("pump_ramp_per_s", 1.0), 0.5);
        bottom = MakeChan("bottom", (int)cfg.D("bottom_channel", 1), 1.0, 0.3, 2.0);
        rear = MakeChan("rear", (int)cfg.D("rear_channel", 3), 1.0, 0.3, 2.0);
        Log("FanCtl started");
    }

    static double V(ISensor s) { return s != null && s.Value.HasValue ? s.Value.Value : double.NaN; }
    static double Interp(double x, double[] xs, double[] ys) {
        if (x <= xs[0]) return ys[0];
        for (int i = 1; i < xs.Length; i++) if (x <= xs[i]) return ys[i - 1] + (ys[i] - ys[i - 1]) * (x - xs[i - 1]) / (xs[i] - xs[i - 1]);
        return ys[ys.Length - 1];
    }

    public void Tick(double dt) {
        pc.Accept(upd);
        double gt = V(gpuT), gh = V(gpuHot), gw = V(gpuW), ct = V(cpuT), cw = V(cpuW);
        bool sensorsOk = !double.IsNaN(gt) && !double.IsNaN(gw) && !double.IsNaN(ct) && gt > 5 && gt < 120;
        sensorFailSecs = sensorsOk ? 0 : sensorFailSecs + 1;

        // Virtual water sensor: GPU core minus watts * K, smoothed (time constant tau seconds).
        double k = cfg.D("k_c_per_w", 0.04), tau = cfg.D("water_tau_s", 30);
        if (sensorsOk) {
            double raw = gt - k * gw;
            water = double.IsNaN(water) ? raw : water + (raw - water) * Math.Min(1.0, dt / tau);
        }
        double load = (double.IsNaN(gw) ? 0 : gw) + (double.IsNaN(cw) ? 0 : cw);
        loadAvg += (load - loadAvg) * Math.Min(1.0, dt / 20.0);

        bool hot = (!double.IsNaN(gt) && gt >= cfg.D("gpu_core_max", 70)) || (!double.IsNaN(gh) && gh >= cfg.D("gpu_hotspot_max", 85))
                || (!double.IsNaN(ct) && ct >= cfg.D("cpu_max", 92)) || (!double.IsNaN(water) && water >= cfg.D("water_max", 42));
        bool emergency = hot || sensorFailSecs >= 5;
        bool maxOverride = OverrideMax();

        // Radiator: water-temperature curve; early floor when sustained heavy load (pre-ramp before the water warms).
        ReadOverride(); ReadProfiles();
        double shift = profOffset + (ovMode == "quiet" ? cfg.D("quiet_offset_c", 2) : 0);
        double[] wx = { cfg.D("w0", 31) + shift, cfg.D("w1", 33) + shift, cfg.D("w2", 35) + shift, cfg.D("w3", 37) + shift, cfg.D("w4", 39) + shift };
        double[] wy = { cfg.D("r0", 30), cfg.D("r1", 38), cfg.D("r2", 50), cfg.D("r3", 70), cfg.D("r4", 100) };
        double radT = double.IsNaN(water) ? 60 : Interp(water, wx, wy);
        double floor = profFloor >= 0 ? profFloor : cfg.D("preramp_floor", 42);
        if (ovMode == "quiet") floor = 0;
        if (loadAvg >= cfg.D("preramp_watts", 250)) radT = Math.Max(radT, floor);
        // CPU demand: under long all-core builds the 9900X3D is die-limited (rides near Tjmax) even with cool water.
        // Add radiator airflow in proportion (smoothed CPU temp), instead of tripping the all-100% emergency.
        if (!double.IsNaN(ct)) cpuSmooth = double.IsNaN(cpuSmooth) ? ct : cpuSmooth + (ct - cpuSmooth) * Math.Min(1.0, dt / cfg.D("cpu_tau_s", 15));
        if (!double.IsNaN(cpuSmooth)) {
            double[] cx = { cfg.D("c0", 85), cfg.D("c1", 89), cfg.D("c2", 92), cfg.D("c3", 95) };
            double[] cy = { cfg.D("cr0", 0), cfg.D("cr1", 40), cfg.D("cr2", 60), cfg.D("cr3", 85) };
            if (cpuSmooth > cx[0]) radT = Math.Max(radT, Interp(cpuSmooth, cx, cy));
        }
        if (maxOverride) radT = 100;
        if (ovMode == "manual") radT = ov.D("rad", radT);
        if (emergency) radT = 100;
        rad.Drive(radT, dt, emergency);

        // Pump: stepped levels chosen from water temperature and sustained load (whichever asks for more), so flow
        // rises as heat soaks into the loop. Gentle on the pump: an up-step needs the condition held for pump_up_after_s,
        // a down-step for pump_down_after_s, any change then holds for pump_hold_min, and the speed ramps 1 %/s.
        DateTime now = DateTime.UtcNow;
        double[] pl = { cfg.D("pump_l0", 70), cfg.D("pump_l1", 79), cfg.D("pump_l2", 88), cfg.D("pump_l3", 100) };
        int wantLvl = 0;
        if (!double.IsNaN(water)) {
            if (water >= cfg.D("pump_w3", 39)) wantLvl = 3; else if (water >= cfg.D("pump_w2", 36)) wantLvl = 2; else if (water >= cfg.D("pump_w1", 33)) wantLvl = 1;
        } else wantLvl = 2;
        if (loadAvg >= cfg.D("pump_load_w3", 400)) wantLvl = Math.Max(wantLvl, 3);
        else if (loadAvg >= cfg.D("pump_load_w2", 250)) wantLvl = Math.Max(wantLvl, 2);
        else if (loadAvg >= cfg.D("pump_load_w1", 120)) wantLvl = Math.Max(wantLvl, 1);
        if (wantLvl > pumpLevel) { lowLoadSince = DateTime.MinValue; if (highLoadSince == DateTime.MinValue) highLoadSince = now; }
        else if (wantLvl < pumpLevel) { highLoadSince = DateTime.MinValue; if (lowLoadSince == DateTime.MinValue) lowLoadSince = now; }
        else { highLoadSince = DateTime.MinValue; lowLoadSince = DateTime.MinValue; }
        if (now >= pumpHoldUntil) {
            if (highLoadSince != DateTime.MinValue && (now - highLoadSince).TotalSeconds >= cfg.D("pump_up_after_s", 90)) { pumpLevel = wantLvl; pumpHoldUntil = now.AddMinutes(cfg.D("pump_hold_min", 10)); highLoadSince = DateTime.MinValue; Log("pump -> level " + pumpLevel); }
            else if (lowLoadSince != DateTime.MinValue && (now - lowLoadSince).TotalSeconds >= cfg.D("pump_down_after_s", 600)) { pumpLevel = Math.Max(wantLvl, pumpLevel - 1); pumpHoldUntil = now.AddMinutes(cfg.D("pump_hold_min", 10)); lowLoadSince = DateTime.MinValue; Log("pump -> level " + pumpLevel); }
        }
        if (pumpLevel < 0 || pumpLevel > 3) pumpLevel = 1;
        double pumpT = pl[pumpLevel];
        if (ovMode == "manual") pumpT = Math.Max(cfg.D("pump_manual_min", 50), ov.D("pump", pumpT));
        if (emergency) pumpT = 100;
        pump.Drive(pumpT, dt, emergency);

        // Case fans: gentle, tied to radiator demand.
        // Case fans: fully stopped while the radiators are near their floor; above case_on_rad they run at
        // max(case_min, radiator * case_ratio), with a spin-up kick (case_kick %) when starting from a stop.
        // Case fans change state rarely (operator: on/off cycling is distracting): they start only after the radiators
        // have been at or above case_on_rad for case_on_after_s, stay on at least case_min_on_s, and stop only after the
        // radiators have been below case_off_rad for case_off_after_s. While on, their speed is held steady (only
        // re-targeted when it would move by case_step %).
        DateTime nowC = DateTime.UtcNow;
        if (rad.Cur >= cfg.D("case_on_rad", 45)) { if (caseHighSince == DateTime.MinValue) caseHighSince = nowC; } else caseHighSince = DateTime.MinValue;
        if (rad.Cur < cfg.D("case_off_rad", 25)) { if (caseLowSince == DateTime.MinValue) caseLowSince = nowC; } else caseLowSince = DateTime.MinValue;
        if (!caseOn && caseHighSince != DateTime.MinValue && (nowC - caseHighSince).TotalSeconds >= cfg.D("case_on_after_s", 120)) { caseOn = true; caseOnAt = nowC; Log("case fans on"); }
        else if (caseOn && caseLowSince != DateTime.MinValue && (nowC - caseLowSince).TotalSeconds >= cfg.D("case_off_after_s", 600) && (nowC - caseOnAt).TotalSeconds >= cfg.D("case_min_on_s", 900)) { caseOn = false; Log("case fans off"); }
        double caseWant = Math.Max(cfg.D("case_min", 20), rad.Cur * cfg.D("case_ratio", 0.4));
        if (caseOn && (caseHeld < 0 || Math.Abs(caseWant - caseHeld) >= cfg.D("case_step", 10))) caseHeld = caseWant;
        if (!caseOn) caseHeld = -1;
        double caseT = caseOn ? caseHeld : 0;
        if (ovMode == "manual") caseT = ov.D("case", caseT);
        if (maxOverride) caseT = 100;
        if (emergency) caseT = 100;
        foreach (Chan cf in new Chan[] { bottom, rear }) {
            bool kick = caseT > 0 && cf.Cur >= 0 && cf.Cur < 1;
            cf.Drive(kick ? Math.Max(caseT, cfg.D("case_kick", 35)) : caseT, dt, emergency || kick || caseT == 0);
        }

        WriteStatus(gt, gh, gw, ct, cw, emergency, hot);
    }

    // Override: state\override.txt  mode=max|quiet|manual  [until=<ISO UTC>]  [rad= pump= case=  (manual %)].
    // Expired, unknown or missing = automatic. Safety (emergency) always wins over any override.
    DateTime ovCheck = DateTime.MinValue; bool ovMax = false; string ovMode = "auto"; Cfg ov = new Cfg();
    bool OverrideMax() { ReadOverride(); return ovMax; }
    void ReadOverride() {
        if ((DateTime.UtcNow - ovCheck).TotalSeconds < 2) return;
        ovCheck = DateTime.UtcNow; ovMax = false; ovMode = "auto"; ov = new Cfg();
        try {
            string f = P("state", "override.txt");
            if (!File.Exists(f)) return;
            Cfg o = Cfg.Load(f); string m, u; DateTime until;
            if (!o.V.TryGetValue("mode", out m)) return;
            if (o.V.TryGetValue("until", out u) && (!DateTime.TryParse(u, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out until) || until <= DateTime.UtcNow)) return;
            if (m == "max" || m == "quiet" || m == "manual") { ovMode = m; ov = o; ovMax = m == "max"; }
        } catch (Exception) { }
    }

    // Profiles: config\profiles.ini, one per line: <process name without .exe> = <water offset C>, <pre-ramp floor %>, <label>
    // A positive offset lets the water run warmer before the fans rise (quieter); negative cools harder.
    DateTime profCheck = DateTime.MinValue; string profLabel = ""; double profOffset = 0, profFloor = -1;
    void ReadProfiles() {
        if ((DateTime.UtcNow - profCheck).TotalSeconds < 5) return;
        profCheck = DateTime.UtcNow; profLabel = ""; profOffset = 0; profFloor = -1;
        try {
            string f = P("config", "profiles.ini");
            if (!File.Exists(f)) return;
            HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Diagnostics.Process pr in System.Diagnostics.Process.GetProcesses()) { try { running.Add(pr.ProcessName); } catch (Exception) { } }
            foreach (string raw in File.ReadAllLines(f)) {
                string l = raw.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue;
                int i = l.IndexOf('='); if (i <= 0) continue;
                string exe = l.Substring(0, i).Trim(); if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = exe.Substring(0, exe.Length - 4);
                if (!running.Contains(exe)) continue;
                string[] parts = l.Substring(i + 1).Split(',');
                double off, fl;
                if (parts.Length > 0 && double.TryParse(parts[0].Trim(), NumberStyles.Float, Inv, out off)) profOffset = off;
                if (parts.Length > 1 && double.TryParse(parts[1].Trim(), NumberStyles.Float, Inv, out fl)) profFloor = fl;
                profLabel = parts.Length > 2 ? parts[2].Trim() : exe;
                return;
            }
        } catch (Exception) { }
    }

    void WriteStatus(double gt, double gh, double gw, double ct, double cw, bool emergency, bool hot) {
        string day = DateTime.Now.ToString("yyyyMMdd", Inv);
        if (day != csvDay) {
            if (csv != null) csv.Dispose();
            string path = P("logs", "fanctl-" + day + ".csv"); bool exists = File.Exists(path);
            csv = new StreamWriter(path, true, Encoding.UTF8);
            if (!exists) csv.WriteLine("utc,water_est,gpu_c,gpu_hot,gpu_w,cpu_c,cpu_w,load_avg,rad,pump,case,pump_level,emergency,rad_rpm,pump_rpm,bottom_rpm");
            csvDay = day;
        }
        string line = string.Format(Inv, "{0:o},{1:0.0},{2:0.0},{3:0.0},{4:0},{5:0.0},{6:0},{7:0},{8:0.0},{9:0.0},{10:0.0},{11},{12}",
            DateTime.UtcNow, water, gt, gh, gw, ct, cw, loadAvg, rad.Cur, pump.Cur, bottom.Cur, pumpLevel, emergency ? (hot ? "HOT" : "SENSOR") : "")
            + string.Format(Inv, ",{0:0},{1:0},{2:0}", V(radRpm), V(pumpRpm), V(bottomRpm));
        csv.WriteLine(line); csv.Flush();
        try {
            File.WriteAllText(P("state", "status.txt"), string.Format(Inv,
                "rad_rpm=" + V(radRpm).ToString("0", Inv) + "\r\npump_rpm=" + V(pumpRpm).ToString("0", Inv) + "\r\ncpu_w=" + V(cpuW).ToString("0", Inv) + "\r\ngpu_w=" + V(gpuW).ToString("0", Inv) + "\r\nprofile=" + profLabel + "\r\nupdated={0:o}\r\nmode={1}\r\nwater_est_c={2:0.0}\r\nload_w={3:0}\r\nradiator_pct={4:0}\r\npump_pct={5:0}\r\ncase_pct={6:0}\r\ngpu_c={7:0.0}\r\ncpu_c={8:0.0}\r\n",
                DateTime.UtcNow, emergency ? "EMERGENCY" : (ovMode != "auto" ? ovMode : (pumpLevel >= 2 ? "load" : "desktop")), water, loadAvg, rad.Cur, pump.Cur, bottom.Cur, gt, ct));
        } catch (IOException) { }
    }

    public void Release() {
        foreach (Chan c in new Chan[] { rad, pump, bottom, rear }) if (c != null && c.Ctl != null) { try { c.Ctl.SetDefault(); } catch (Exception) { } }
        Log("released all channels to BIOS/hardware control");
        try { if (csv != null) csv.Dispose(); pc.Close(); } catch (Exception) { }
    }

    public void Run() {
        Start();
        DateTime last = DateTime.UtcNow; DateTime cfgCheck = DateTime.UtcNow;
        try {
            while (!Stop) {
                Thread.Sleep(1000);
                DateTime now = DateTime.UtcNow; double dt = (now - last).TotalSeconds; last = now;
                if ((now - cfgCheck).TotalSeconds > 30) { cfg = Cfg.Load(P("config", "fanctl.ini")); cfgCheck = now; }
                try { Tick(Math.Min(dt, 5)); }
                catch (Exception e) { Log("tick error: " + e.Message); foreach (Chan c in new Chan[] { rad, pump, bottom, rear }) if (c != null && c.Ctl != null) { try { c.Ctl.SetSoftware(100); } catch (Exception) { } } }
            }
        } finally { Release(); }
    }
}

class FanService : ServiceBase {
    Controller ctl; Thread th;
    public FanService(Controller c) { ctl = c; ServiceName = "MooseNetFan"; CanStop = true; CanShutdown = true; }
    protected override void OnStart(string[] args) { th = new Thread(ctl.Run); th.IsBackground = true; th.Start(); }
    protected override void OnStop() { ctl.Stop = true; if (th != null) th.Join(10000); }
    protected override void OnShutdown() { OnStop(); }
}

static class Program {
    static int Main(string[] args) {
        string root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
        Controller c = new Controller(root);
        if (args.Length > 0 && args[0] == "--console") {
            Console.CancelKeyPress += delegate(object s, ConsoleCancelEventArgs e) { e.Cancel = true; c.Stop = true; };
            c.Run(); return 0;
        }
        ServiceBase.Run(new FanService(c));
        return 0;
    }
}
