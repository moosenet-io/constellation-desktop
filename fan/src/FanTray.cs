// MooseNet Fan tray: shows the MooseNetFan service status and gives quick controls. Reads ..\state\status.txt every 2 s.
// Icon colours: blue = desktop, amber = load / max cooling, red = emergency, grey = service not reporting.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class FanTray {
    static string root, stateFile, ovFile;
    static NotifyIcon ni; static Icon icCool, icLoad, icHot, icOff;
    static ToolStripMenuItem miMode, miWater, miFans, miMax, miAuto, miAutostart;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [STAThread]
    static void Main() {
        bool first; Mutex mx = new Mutex(true, "MooseNetFanTray", out first);
        if (!first) return;
        root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
        stateFile = Path.Combine(root, "state\\status.txt"); ovFile = Path.Combine(root, "state\\override.txt");
        string a = Path.Combine(root, "assets");
        icCool = new Icon(Path.Combine(a, "fan-cool.ico")); icLoad = new Icon(Path.Combine(a, "fan-load.ico"));
        icHot = new Icon(Path.Combine(a, "fan-hot.ico")); icOff = new Icon(Path.Combine(a, "fan-off.ico"));
        Application.EnableVisualStyles();

        ContextMenuStrip m = new ContextMenuStrip();
        miMode = Info(m, "Mode: ..."); miWater = Info(m, "Water: ..."); miFans = Info(m, "Fans: ...");
        m.Items.Add(new ToolStripSeparator());
        miAuto = new ToolStripMenuItem("Automatic (water-temperature control)", null, delegate { SetOverride(null); });
        miMax = new ToolStripMenuItem("Max cooling for 30 minutes", null, delegate { SetOverride(DateTime.UtcNow.AddMinutes(30)); });
        m.Items.Add(miAuto); m.Items.Add(miMax);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("Open settings", null, delegate { Shell("notepad.exe", Path.Combine(root, "config\\fanctl.ini"), false); }));
        m.Items.Add(new ToolStripMenuItem("Open logs folder", null, delegate { Shell("explorer.exe", Path.Combine(root, "logs"), false); }));
        m.Items.Add(new ToolStripMenuItem("Restart fan service", null, delegate { Shell("cmd.exe", "/c sc stop MooseNetFan & timeout /t 3 /nobreak >nul & sc start MooseNetFan", true); }));
        m.Items.Add(new ToolStripMenuItem("Stop fan service (fans return to BIOS control)", null, delegate { Shell("cmd.exe", "/c sc stop MooseNetFan", true); }));
        m.Items.Add(new ToolStripSeparator());
        miAutostart = new ToolStripMenuItem("Start with Windows", null, delegate { ToggleAutostart(); });
        miAutostart.Checked = Autostart();
        m.Items.Add(miAutostart);
        m.Items.Add(new ToolStripMenuItem("Exit tray (fan control keeps running)", null, delegate { ni.Visible = false; Application.Exit(); }));

        ni = new NotifyIcon(); ni.Icon = icOff; ni.Text = "MooseNet Fan"; ni.ContextMenuStrip = m; ni.Visible = true;
        ni.DoubleClick += delegate { Shell("explorer.exe", Path.Combine(root, "logs"), false); };
        if (!Autostart() && !File.Exists(Path.Combine(root, "state\\autostart-set"))) { SetAutostart(true); try { File.WriteAllText(Path.Combine(root, "state\\autostart-set"), "1"); } catch (IOException) { } miAutostart.Checked = true; }
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 2000; t.Tick += delegate { Refresh(); }; t.Start(); Refresh();
        Application.Run();
    }

    static ToolStripMenuItem Info(ContextMenuStrip m, string text) { ToolStripMenuItem i = new ToolStripMenuItem(text); i.Enabled = false; m.Items.Add(i); return i; }

    static Dictionary<string, string> Read() {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try { foreach (string l in File.ReadAllLines(stateFile)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch (Exception) { }
        return d;
    }

    static void Refresh() {
        Dictionary<string, string> d = Read(); string u, mode;
        DateTime upd; bool fresh = d.TryGetValue("updated", out u) && DateTime.TryParse(u, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out upd) && (DateTime.UtcNow - upd).TotalSeconds < 15;
        if (!fresh || !d.TryGetValue("mode", out mode)) {
            ni.Icon = icOff; ni.Text = "MooseNet Fan: service not reporting (fans on BIOS control?)";
            miMode.Text = "Mode: service not reporting"; miWater.Text = "Water: -"; miFans.Text = "Fans: -"; return;
        }
        string w = G(d, "water_est_c"), r = G(d, "radiator_pct"), p = G(d, "pump_pct"), c = G(d, "case_pct"), lw = G(d, "load_w");
        ni.Icon = mode == "EMERGENCY" ? icHot : (mode == "load" || mode == "max") ? icLoad : icCool;
        string tip = string.Format("MooseNet Fan: {0}\nWater ~{1} C, {2} W\nRad {3}%  Pump {4}%", mode, w, lw, r, p);
        ni.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        miMode.Text = "Mode: " + mode;
        miWater.Text = string.Format("Water (estimated): {0} C   Load: {1} W", w, lw);
        miFans.Text = string.Format("Radiator {0}%   Pump {1}%   Case {2}%", r, p, c);
        miMax.Checked = mode == "max"; miAuto.Checked = mode != "max";
    }
    static string G(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : "?"; }

    static void SetOverride(DateTime? until) {
        try {
            if (until == null) { if (File.Exists(ovFile)) File.Delete(ovFile); }
            else File.WriteAllText(ovFile, "mode=max\r\nuntil=" + until.Value.ToString("o", Inv) + "\r\n");
        } catch (Exception e) { MessageBox.Show("Could not change mode: " + e.Message, "MooseNet Fan"); }
        Refresh();
    }

    static void Shell(string exe, string args, bool admin) {
        try { ProcessStartInfo psi = new ProcessStartInfo(exe, args); psi.UseShellExecute = true; if (admin) { psi.Verb = "runas"; psi.WindowStyle = ProcessWindowStyle.Hidden; } Process.Start(psi); }
        catch (Exception) { }
    }

    const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
    static bool Autostart() { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) { return k != null && k.GetValue("MooseNet Fan") != null; } }
    static void SetAutostart(bool on) {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true)) {
            if (on) k.SetValue("MooseNet Fan", "\"" + Path.Combine(root, "bin\\FanTray.exe") + "\""); else k.DeleteValue("MooseNet Fan", false);
        }
    }
    static void ToggleAutostart() { SetAutostart(!Autostart()); miAutostart.Checked = Autostart(); }
}
