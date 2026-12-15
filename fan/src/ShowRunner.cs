// One-press show start ("from a dry start") and one-press return to the default state.
// Sequences are plain text in fan\config\shows\<id>.txt (one step per line, # comments); return = _return.txt.
// Keys arm on the first press and run on the second (within 4 s); pressing a running show aborts it.
using System; using System.IO; using System.Linq; using System.Threading; using System.Diagnostics; using System.Collections.Generic;

static class ShowRunner {
    public static string FanRoot = "";
    public static string Running = "", StepText = "", Last = ""; public static int Step, Steps; static volatile bool abort;
    static Dictionary<string, DateTime> armed = new Dictionary<string, DateTime>();
    static void Log(string m) { try { File.AppendAllText(Path.Combine(FanRoot, "logs", "show.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch (Exception) { } }
    public static bool Armed(string id) { DateTime t; return armed.TryGetValue(id, out t) && (DateTime.Now - t).TotalSeconds <= 4; }
    public static string Title(string id) { try { foreach (string l in File.ReadAllLines(Path.Combine(FanRoot, "config", "shows", id + ".txt"))) if (l.StartsWith("title ")) return l.Substring(6).Trim(); } catch (Exception) { } return id; }
    public static void Press(string id) {
        if (Running != "") { if (Running == id) { abort = true; Log("abort requested"); } return; }
        if (!Armed(id)) { armed[id] = DateTime.Now; return; }
        armed.Remove(id); string f = Path.Combine(FanRoot, "config", "shows", id + ".txt"); if (!File.Exists(f)) { Last = "no sequence " + id; return; }
        string[] lines = File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith("#") && !l.StartsWith("title ")).ToArray();
        Running = id; Steps = lines.Length; Step = 0; abort = false;
        new Thread(delegate () {
            Log("== " + id + " start (" + lines.Length + " steps)");
            try { foreach (string l in lines) { if (abort) { Last = "aborted at " + StepText; Log(Last); break; } Step++; StepText = l; Log("step " + Step + ": " + l); try { Do(l); } catch (Exception e) { Log("  ! " + e.Message); } }
                if (!abort) { Last = Title(id) + " done"; Log("== done"); } }
            finally { Running = ""; StepText = ""; }
        }) { IsBackground = true, Name = "show" }.Start();
    }
    static DAction A(string uuid, params string[] kv) { var s = new Dictionary<string, object>(); for (int i = 0; i + 1 < kv.Length; i += 2) s[kv[i]] = kv[i + 1]; return new DAction { Uuid = uuid, Settings = s }; }
    static string Kv(string file, string key) { try { foreach (string l in File.ReadAllLines(file)) if (l.StartsWith(key + "=")) return l.Substring(key.Length + 1).Trim(); } catch (Exception) { } return ""; }
    static void Wait(Func<bool> ok, int secs) { for (int i = 0; i < secs * 4 && !abort; i++) { if (ok()) return; Thread.Sleep(250); } }
    static void Do(string line) {
        string[] p = line.Split(new[] { ' ' }, 2); string verb = p[0], rest = p.Length > 1 ? p[1].Trim() : ""; string[] w = rest.Split(new[] { ' ' }, 2); string a0 = w[0], a1 = w.Length > 1 ? w[1].Trim() : "";
        string snap = Path.Combine(FanRoot, "state", "show-snapshot.txt");
        switch (verb) {
            case "snapshot": File.WriteAllLines(snap, new[] { "scene=" + Kv(Path.Combine(FanRoot, "state", "light.txt"), "scene"), "out=" + DeckNative.AudioOut() }); break;
            case "light": { string sc = a0 == "restore" ? Kv(snap, "scene") : a0; if (sc == "") sc = a1 != "" ? a1 : "violet-waterline"; DeckNative.Run(A("net.moosenet.scene", "scene", sc)); break; }
            case "hue": HueNative.Run(A("net.moosenet.hue", "op", a0, "target", a1.Split(' ')[0], "value", a1.Contains(" ") ? a1.Substring(a1.IndexOf(' ') + 1) : "")); break;
            case "mode": DeckNative.Run(A("net.moosenet.mode", "mode", a0)); break;
            case "tray": DeckNative.TrayCmdPublic(a0); break;
            case "audio": { string v = a1 == "restore" ? Kv(snap, "out") : a1; if (v == "") v = "headset"; DeckNative.Run(A("net.moosenet.audio", "op", "out", "value", v, "ch", "Game")); break; }
            case "music":
                if (a0 == "pause") { if (SpotifyNative.Playing) SpotifyNative.Run(A("net.moosenet.spotify", "op", "now")); }
                else if (a0 == "safe") SpotifyNative.Run(A("net.moosenet.spotify", "op", "safeplay", "q", a1));
                else if (a0 == "mine") SpotifyNative.Run(A("net.moosenet.spotify", "op", "mypick", "names", rest.Substring(rest.IndexOf(' ') + 1)));
                else SpotifyNative.Run(A("net.moosenet.spotify", "op", "vibe", "q", a1)); break;
            case "launch": { var cur = Process.GetProcesses().Select(x => x.ProcessName).ToList(); Process.Start(new ProcessStartInfo(rest) { UseShellExecute = true }); break; }
            case "wait":
                if (a0 == "process") { string[] q = a1.Split(' '); int s = q.Length > 1 ? int.Parse(q[1]) : 120; Wait(() => Process.GetProcessesByName(q[0]).Length > 0, s); }
                else if (a0 == "streamlabs") Wait(() => StreamNative.Connected, int.Parse(a1 == "" ? "90" : a1));
                else Wait(() => false, int.Parse(a0)); break;
            case "streamlabs":
                if (a0 == "launch") { if (Process.GetProcessesByName("Streamlabs OBS").Length == 0) StreamNative.Run(A("net.moosenet.stream", "op", "launch")); Wait(() => StreamNative.Connected, 120); }
                else if (a0 == "optimize") Log("  " + StreamNative.Optimize());
                else if (a0 == "scenes") { string[] gs = rest.Substring(rest.IndexOf(' ') + 1).Split('|'); Log("  " + StreamNative.EnsureGameScenes(gs[0].Trim(), gs.Length > 1 ? gs[1].Trim() : gs[0].Trim().ToLowerInvariant())); }
                else if (a0 == "collection") { if (StreamNative.Collection != a1) { StreamNative.Run(A("net.moosenet.stream", "op", "collection", "name", a1)); Thread.Sleep(4000); Wait(() => StreamNative.Connected && StreamNative.Collection == a1, 60); } }
                break;
            case "scene": StreamNative.Run(A("net.moosenet.stream", "op", "scene", "scene", rest)); break;
            case "live": if ((a0 == "start") != StreamNative.Live) StreamNative.Run(A("net.moosenet.stream", "op", "live")); Wait(() => StreamNative.Live == (a0 == "start"), 30); break;
            case "record": if ((a0 == "start") != StreamNative.Recording) StreamNative.Run(A("net.moosenet.stream", "op", "record")); break;
            case "twitch": if (a0 == "title") Log("  twitch: " + TwitchNative.SetChannel(a1)); break;
            case "discord": Process.Start(new ProcessStartInfo(rest) { UseShellExecute = true }); break;
            case "director": StreamNative.DirectorOn = a0 == "on"; break;
            default: Log("  unknown step " + verb); break;
        }
    }
}
