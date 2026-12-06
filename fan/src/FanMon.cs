// FanMon - MooseNet fan app, stage 1: MONITOR ONLY. Reads sensors once a second and logs them. Never writes to fan controls.
// Build: compiled by the in-box .NET Framework csc against vendor\lhm\LibreHardwareMonitorLib.dll (0.9.6, PawnIO).
// Run (admin, needed to read the Super I/O chip): FanMon.exe [minutes]   default 30. Output: B:\MooseNet\fan\logs\
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using LibreHardwareMonitor.Hardware;

class UpdateVisitor : IVisitor {
    public void VisitComputer(IComputer c) { c.Traverse(this); }
    public void VisitHardware(IHardware h) { h.Update(); foreach (IHardware s in h.SubHardware) s.Accept(this); }
    public void VisitSensor(ISensor s) { }
    public void VisitParameter(IParameter p) { }
}

static class FanMon {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static bool Wanted(ISensor s) {
        HardwareType t = s.Hardware.HardwareType;
        if (t == HardwareType.SuperIO) return s.SensorType == SensorType.Temperature || s.SensorType == SensorType.Fan || s.SensorType == SensorType.Control;
        if (t == HardwareType.Cpu) return s.SensorType == SensorType.Temperature || (s.SensorType == SensorType.Power && s.Name.Contains("Package")) || (s.SensorType == SensorType.Load && s.Name == "CPU Total");
        if (t == HardwareType.GpuNvidia || t == HardwareType.GpuAmd) return s.SensorType == SensorType.Temperature || (s.SensorType == SensorType.Power && s.Name.Contains("Package")) || (s.SensorType == SensorType.Load && s.Name == "GPU Core") || s.SensorType == SensorType.Fan;
        return false;
    }

    static void Collect(IHardware h, List<ISensor> list) {
        foreach (ISensor s in h.Sensors) if (Wanted(s)) list.Add(s);
        foreach (IHardware sub in h.SubHardware) Collect(sub, list);
    }

    static int Main(string[] args) {
        int minutes = 30;
        if (args.Length > 0) int.TryParse(args[0], out minutes);
        string root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
        string logs = Path.Combine(root, "logs");
        Directory.CreateDirectory(logs);
        string stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ", Inv);
        string csvPath = Path.Combine(logs, "fanmon-" + stamp + ".csv");
        string latest = Path.Combine(logs, "latest.txt");
        string stopFile = Path.Combine(logs, "STOP");
        if (File.Exists(stopFile)) File.Delete(stopFile);

        Computer pc = new Computer();
        pc.IsMotherboardEnabled = true; pc.IsCpuEnabled = true; pc.IsGpuEnabled = true;
        pc.Open();
        UpdateVisitor v = new UpdateVisitor();
        pc.Accept(v);

        List<ISensor> sensors = new List<ISensor>();
        StringBuilder inv = new StringBuilder();
        foreach (IHardware h in pc.Hardware) {
            inv.AppendLine("HW " + h.HardwareType + " | " + h.Name + " | " + h.Identifier);
            foreach (IHardware sub in h.SubHardware) inv.AppendLine("  SUB " + sub.HardwareType + " | " + sub.Name + " | " + sub.Identifier);
            Collect(h, sensors);
        }
        foreach (ISensor s in sensors) inv.AppendLine("S " + s.Identifier + " | " + s.Hardware.Name + " | " + s.SensorType + " | " + s.Name + " | " + Fmt(s.Value));
        File.WriteAllText(Path.Combine(logs, "inventory-" + stamp + ".txt"), inv.ToString());
        if (sensors.Count == 0) { Console.Error.WriteLine("no sensors read (driver missing or not admin?)"); pc.Close(); return 2; }

        using (StreamWriter w = new StreamWriter(csvPath, false, Encoding.UTF8)) {
            StringBuilder hdr = new StringBuilder("utc");
            foreach (ISensor s in sensors) hdr.Append(",").Append((s.Hardware.Name + "/" + s.SensorType + "/" + s.Name).Replace(",", ";"));
            w.WriteLine(hdr.ToString()); w.Flush();
            DateTime end = DateTime.UtcNow.AddMinutes(minutes);
            while (DateTime.UtcNow < end && !File.Exists(stopFile)) {
                pc.Accept(v);
                StringBuilder row = new StringBuilder(DateTime.UtcNow.ToString("o", Inv));
                StringBuilder lt = new StringBuilder(DateTime.UtcNow.ToString("o", Inv) + "\r\n");
                foreach (ISensor s in sensors) {
                    row.Append(",").Append(Fmt(s.Value));
                    lt.Append(s.Hardware.Name).Append(" | ").Append(s.SensorType).Append(" | ").Append(s.Name).Append(" = ").Append(Fmt(s.Value)).Append("\r\n");
                }
                w.WriteLine(row.ToString()); w.Flush();
                try { File.WriteAllText(latest, lt.ToString()); } catch (IOException) { }
                Thread.Sleep(1000);
            }
        }
        pc.Close();
        return 0;
    }

    static string Fmt(float? f) { return f.HasValue ? f.Value.ToString("0.##", Inv) : ""; }
}
