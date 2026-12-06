// MooseNet app sets: companion apps that run only while a trigger app runs (or a panel flag is on),
// instead of starting with Windows. Config: config\appsets.txt   Status: state\appsets-status.txt
using System.Threading;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

static class AppSets {
    class Set { public string Name; public List<string> Triggers = new List<string>(); public string Flag; public List<string> Start = new List<string>(); public bool StopAfter = true; public int Grace = 60;
                public bool Active; public DateTime OffSince = DateTime.MinValue; public List<int> Pids = new List<int>(); }
    static List<Set> sets = new List<Set>(); static DateTime loaded = DateTime.MinValue, cfgTime = DateTime.MinValue;
    static string Cfg { get { return Log.P("config", "appsets.txt"); } }
    static void Load() {
        try {
            DateTime t = File.Exists(Cfg) ? File.GetLastWriteTime(Cfg) : DateTime.MinValue; if (t == cfgTime) return; cfgTime = t;
            Dictionary<string, Set> old = sets.ToDictionary(s => s.Name, s => s); sets = new List<Set>(); Set cur = null;
            if (!File.Exists(Cfg)) return;
            foreach (string raw in File.ReadAllLines(Cfg)) {
                string l = raw.Trim(); if (l == "" || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]")) { string n = l.Substring(1, l.Length - 2).Trim(); cur = old.ContainsKey(n) ? old[n] : new Set { Name = n }; cur.Triggers.Clear(); cur.Start.Clear(); cur.Flag = null; sets.Add(cur); continue; }
                int eq = l.IndexOf('='); if (eq < 0 || cur == null) continue; string k = l.Substring(0, eq).Trim().ToLowerInvariant(), v = l.Substring(eq + 1).Trim();
                if (k == "trigger") cur.Triggers.AddRange(v.Split(',').Select(x => Path.GetFileNameWithoutExtension(x.Trim())).Where(x => x != ""));
                else if (k == "flag") cur.Flag = v;
                else if (k == "start") cur.Start.Add(v);
                else if (k == "stop_after") cur.StopAfter = v == "1" || v.ToLowerInvariant() == "true";
                else if (k == "grace") int.TryParse(v, out cur.Grace);
            }
            Log.W("appsets: loaded " + sets.Count + " set(s)");
        } catch (Exception e) { Log.W("appsets load: " + e.Message); }
    }
    static bool Running(string exeName) { try { return Process.GetProcessesByName(exeName).Length > 0; } catch (Exception) { return false; } }
    public static void Tick() {
        Load(); List<string> status = new List<string>();
        foreach (Set s in sets) {
            bool on = s.Triggers.Any(Running) || (s.Flag != null && File.Exists(Log.P("state", s.Flag)));
            if (on) {
                s.OffSince = DateTime.MinValue;
                if (!s.Active) { s.Active = true; Log.W("appsets: " + s.Name + " on"); }
                foreach (string exe in s.Start) {   // (re)start any companion that is not running
                    string n = Path.GetFileNameWithoutExtension(exe); if (Running(n) || !File.Exists(exe)) continue;
                    try { Process p = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true }); if (p != null) s.Pids.Add(p.Id); Log.W("appsets: started " + n); }
                    catch (Exception e) { Log.W("appsets: start " + n + ": " + e.Message); }
                }
            } else if (s.Active) {
                if (s.OffSince == DateTime.MinValue) s.OffSince = DateTime.Now;
                if ((DateTime.Now - s.OffSince).TotalSeconds >= s.Grace) {
                    s.Active = false; Log.W("appsets: " + s.Name + " off");
                    if (s.StopAfter) foreach (string exe in s.Start) {   // close companions by name (only the ones this set owns)
                        string n = Path.GetFileNameWithoutExtension(exe);
                        foreach (Process p in Process.GetProcessesByName(n)) { try { if (!p.CloseMainWindow() || !p.WaitForExit(4000)) p.Kill(); Log.W("appsets: closed " + n + " " + p.Id); } catch (Exception) { } }
                    }
                    s.Pids.Clear();
                }
            }
            status.Add(s.Name + "=" + (s.Active ? "on" : "off"));
        }
        try { File.WriteAllLines(Log.P("state", "appsets-status.txt"), status.ToArray()); } catch (Exception) { }
    }
}

// One background thread per device: the render loop posts the newest frame; the worker sends it as fast as the device
// allows (min interval per device). A slow device (HTTP, SMBus) never holds up the others; stale frames are dropped.
class Worker {
    readonly object lk = new object(); Action pending; volatile bool stop; readonly int minMs; readonly string name; Thread th;
    public Worker(string name, int minMs) { this.name = name; this.minMs = minMs; th = new Thread(Run) { IsBackground = true, Name = "light-" + name }; th.Start(); }
    public void Post(Action a) { lock (lk) { pending = a; Monitor.Pulse(lk); } }
    public void Stop() { stop = true; lock (lk) Monitor.Pulse(lk); th.Join(2000); }
    void Run() {
        while (!stop) {
            Action a; lock (lk) { while (pending == null && !stop) Monitor.Wait(lk, 500); a = pending; pending = null; }
            if (a == null) continue; DateTime t0 = DateTime.Now;
            try { a(); } catch (Exception e) { Log.W("worker " + name + ": " + e.Message); }
            int left = minMs - (int)(DateTime.Now - t0).TotalMilliseconds; if (left > 0) Thread.Sleep(left);
        }
    }
}
