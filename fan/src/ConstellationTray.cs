// Dock tray (operator 15:21 PT: "build the dock's tray hosting on ManagedShell so it takes over the Windows tray on the main monitor").
//  GET  /constellation/tray.json           -> {"running","error","icons":[{id,title,exe,hidden,pinned}]}
//  GET  /constellation/tray/icon?id=        -> PNG of that tray icon (404 when unknown)
//  POST /constellation/tray/click?id=&b=left|right|middle&x=&y=   -> the callback messages Explorer would send; the app opens its own menu
// Hosting lives in MooseNet.Tray.dll (ManagedShell, Apache-2.0, compiled from source). Settings in state\constellation.ini:
//  tray_host=1 (0 = hand the tray back to Explorer at once), tray_hide_explorer=1 (hide Explorer's taskbars while we host).
// On exit the tray is handed back (TaskbarCreated) and Explorer's taskbars are shown again.
using System; using System.IO; using System.Linq; using System.Collections.Generic;

static partial class StreamNative {
    static bool trayStarted, trayHooked; static DateTime trayCfgAt = DateTime.MinValue; static bool trayWant = true, trayHide = true;
    static void TrayCfg() {
        if ((DateTime.Now - trayCfgAt).TotalSeconds < 10) return; trayCfgAt = DateTime.Now;
        try { foreach (string l in File.ReadAllLines(StatePath("constellation.ini"))) { int i = l.IndexOf('='); if (i < 0) continue; string k = l.Substring(0, i).Trim(), v = l.Substring(i + 1).Trim();
            if (k == "tray_host") trayWant = v != "0"; else if (k == "tray_hide_explorer") trayHide = v != "0"; } } catch (Exception) { }
    }
    static void TrayEnsure() {
        TrayCfg();
        if (!trayHooked) { trayHooked = true; AppDomain.CurrentDomain.ProcessExit += delegate { try { MooseNet.Tray.TrayHost.Stop(); } catch (Exception) { } }; }
        if (trayWant && !trayStarted) { trayStarted = true; MooseNet.Tray.TrayHost.Start(trayHide); }
        else if (!trayWant && trayStarted) { trayStarted = false; MooseNet.Tray.TrayHost.Stop(); }
    }
    // DeckHost's quit path calls this before it exits, so the tray is handed back before the process ends
    internal static void TrayShutdown() { if (trayStarted) { trayStarted = false; try { MooseNet.Tray.TrayHost.Stop(); } catch (Exception) { } } }
    static string TrayJson() {
        TrayEnsure();
        var icons = trayStarted ? MooseNet.Tray.TrayHost.List() : new List<Dictionary<string, object>>();
        return Js.Serialize(new Dictionary<string, object> { { "running", MooseNet.Tray.TrayHost.Running }, { "error", trayWant ? MooseNet.Tray.TrayHost.Error : "tray_host=0" }, { "icons", icons } });
    }
    static byte[] TrayIconPng(string id) { if (!trayStarted || string.IsNullOrEmpty(id)) return null; return MooseNet.Tray.TrayHost.Icon(id); }
    static string TrayClick(string id, string b, string xs, string ys) {
        int x, y; if (!trayStarted || !int.TryParse(xs, out x) || !int.TryParse(ys, out y)) return "{\"ok\":false,\"error\":\"bad request\"}";
        if (b != "left" && b != "right" && b != "middle") b = "left";
        return MooseNet.Tray.TrayHost.Click(id, b, x, y) ? "{\"ok\":true}" : "{\"ok\":false,\"error\":\"no such tray icon\"}";
    }
}
