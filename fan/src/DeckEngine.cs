// MooseNet Deck - Stream Deck XL (0FD9:006C) driver, replaces the Elgato app. 32 keys (8x4), 96x96 JPEG per key, rotated 180.
// Pages: config\deck\<page>.txt, one line per key:  kNN = Label | icon | action     (NN = 00..31, row-major from top-left)
//   icon: a widget/flyout icon name (rgb, fan, water, cpu, gpu, build, queue, tdarr, power, sys, disk, moon, game ...) or a .png path
//   action: launch <exe or path> [args] | keys <combo>  (CTRL+SHIFT+M, PLAYPAUSE, VOLUP ...) | scene <id> | light toggle
//           | brightness <+n|-n|n> | mode <normal|game|full|overnight> | tray <cmd> | page <name> | url <https://...>
//           | pad <profile|auto> | live <water|cpu|gpu|clock|scene|pad|build>  (display-only live tile)
// Never runs while the Elgato app (StreamDeck.exe) runs. Dark in Overnight. Deck brightness: fan\state\light.txt deck_brightness.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using HidSharp;

static class DeckEngine {
    static string Root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
    static string Node = Path.Combine(Path.GetDirectoryName(Root), "node");
    static void Log(string s) { try { File.AppendAllText(Path.Combine(Root, "logs", "deck.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n"); } catch (Exception) { } }
    static Dictionary<string, string> Kv(string p) { Dictionary<string, string> d = new Dictionary<string, string>(); try { foreach (string l in File.ReadAllLines(p)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { } return d; }
    static string G(Dictionary<string, string> d, string k, string def) { string v; return d.TryGetValue(k, out v) ? v : def; }
    static void SetKv(string path, string k, string v) {
        try { List<string> o = new List<string>(); bool done = false; if (File.Exists(path)) foreach (string l in File.ReadAllLines(path)) { if (l.StartsWith(k + "=")) { o.Add(k + "=" + v); done = true; } else o.Add(l); }
              if (!done) o.Add(k + "=" + v); File.WriteAllLines(path, o.ToArray()); } catch (Exception) { }
    }
    class Key { public string Label = "", Icon = "", Action = ""; }
    static Key[] keys = new Key[32]; static string page = "home"; static HidStream hs; static HidDevice dev; static int outLen;
    static string[] lastImg = new string[32];

    static void LoadPage(string name) {
        for (int i = 0; i < 32; i++) { keys[i] = new Key(); lastImg[i] = null; }
        string f = Path.Combine(Root, "config", "deck", name + ".txt"); if (!File.Exists(f)) { Log("page missing: " + name); return; }
        foreach (string raw in File.ReadAllLines(f)) {
            string l = raw.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue; int eq = l.IndexOf('='); if (eq < 0) continue;
            string k = l.Substring(0, eq).Trim(); int n; if (k.Length != 3 || k[0] != 'k' || !int.TryParse(k.Substring(1), out n) || n < 0 || n > 31) continue;
            string[] p = l.Substring(eq + 1).Split('|');
            keys[n] = new Key { Label = p[0].Trim(), Icon = p.Length > 1 ? p[1].Trim() : "", Action = p.Length > 2 ? p[2].Trim() : "" };
        }
        page = name; Log("page " + name);
    }
    static bool Open() {
        foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x0FD9, 0x006C)) { HidStream s; if (d.TryOpen(out s)) { dev = d; hs = s; outLen = d.GetMaxOutputReportLength(); hs.ReadTimeout = 200; return true; } }
        return false;
    }
    static void Brightness(int pct) { try { byte[] r = new byte[dev.GetMaxFeatureReportLength()]; r[0] = 0x03; r[1] = 0x08; r[2] = (byte)Math.Max(0, Math.Min(100, pct)); hs.SetFeature(r); } catch (Exception) { } }
    static void SendImage(int key, byte[] jpg) {
        int pageNo = 0, sent = 0, payload = outLen - 8;
        while (sent < jpg.Length) {
            int n = Math.Min(payload, jpg.Length - sent); byte[] p = new byte[outLen];
            p[0] = 0x02; p[1] = 0x07; p[2] = (byte)key; p[3] = (byte)(sent + n >= jpg.Length ? 1 : 0); p[4] = (byte)(n & 255); p[5] = (byte)(n >> 8); p[6] = (byte)(pageNo & 255); p[7] = (byte)(pageNo >> 8);
            Array.Copy(jpg, sent, p, 8, n); hs.Write(p); sent += n; pageNo++;
        }
    }

    // ---- key art (Constellation design system) ----
    static readonly Color Canvas = Color.FromArgb(13, 11, 26), Panel = Color.FromArgb(28, 24, 56), Border = Color.FromArgb(67, 37, 102), Violet = Color.FromArgb(147, 75, 255),
        Aqua = Color.FromArgb(43, 231, 223), Head = Color.FromArgb(243, 240, 255), Muted = Color.FromArgb(119, 113, 143);
    static ImageCodecInfo jpegCodec; static EncoderParameters jpegParams;
    static byte[] Render(Key k, string live, bool pressed, bool active) {
        using (Bitmap b = new Bitmap(96, 96)) {
            using (Graphics g = Graphics.FromImage(b)) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Black);
                if (k.Label == "" && k.Icon == "" && k.Action == "") { g.Clear(Color.Black); }
                else {
                    RectangleF r = new RectangleF(3, 3, 90, 90);
                    using (GraphicsPath p = Round(r, 14)) {
                        using (LinearGradientBrush lb = new LinearGradientBrush(r, active ? Color.FromArgb(120, 60, 220) : Panel, active ? Color.FromArgb(60, 30, 130) : Canvas, 90f)) g.FillPath(lb, p);
                        using (Pen pen = new Pen(pressed ? Aqua : active ? Aqua : Border, pressed ? 3f : 1.5f)) g.DrawPath(pen, p);
                    }
                    if (live != null) {
                        using (Font f = new Font("Segoe UI Light", live.Length > 5 ? 20 : 26, GraphicsUnit.Pixel)) { SizeF z = g.MeasureString(live, f); using (SolidBrush br = new SolidBrush(Head)) g.DrawString(live, f, br, (96 - z.Width) / 2, 22); }
                    } else {
                        Bitmap art = null; string ip = k.Icon;
                        if (ip.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && File.Exists(ip)) art = new Bitmap(ip);
                        else {
                            string[] names = { ip }; Dictionary<string, string> alias = new Dictionary<string, string> { { "fan", "fan-radiator" }, { "queue", "door-queue" }, { "tdarr", "tdarr-media" }, { "power", "power-mode" }, { "sys", "system" }, { "moon", "overnight" }, { "rgb", "rgb-lighting" }, { "node", "node-edge-inference" } };
                            string al; string[] cands = { Path.Combine(Root, "assets", "flyout", "icons", ip + "-48.png"), Path.Combine(Root, "assets", "icons", (alias.TryGetValue(ip, out al) ? al : ip) + "-32.png") };
                            foreach (string c in cands) if (File.Exists(c)) { art = new Bitmap(c); break; }
                        }
                        RectangleF ir = new RectangleF(28, 14, 40, 40);
                        if (art != null) using (art) g.DrawImage(art, ir);
                        else using (Pen pen = new Pen(active ? Color.White : Violet, 3f)) g.DrawEllipse(pen, 34, 18, 28, 28);
                    }
                    string lab = k.Label; using (Font f = new Font("Segoe UI Semibold", lab.Length > 9 ? 11 : 13, FontStyle.Bold, GraphicsUnit.Pixel)) {
                        SizeF z = g.MeasureString(lab, f); using (SolidBrush br = new SolidBrush(active ? Color.White : Head)) g.DrawString(lab, f, br, Math.Max(2, (96 - z.Width) / 2), 64); }
                }
            }
            b.RotateFlip(RotateFlipType.Rotate180FlipNone);
            using (MemoryStream ms = new MemoryStream()) { b.Save(ms, jpegCodec, jpegParams); return ms.ToArray(); }
        }
    }
    static GraphicsPath Round(RectangleF r, float rad) { GraphicsPath p = new GraphicsPath(); float d = rad * 2; p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }

    // ---- live values + active state ----
    static string Live(string what) {
        Dictionary<string, string> fan = Kv(Path.Combine(Root, "state", "status.txt")), light = Kv(Path.Combine(Root, "state", "light.txt")), pad = Kv(Path.Combine(Root, "state", "pad-status.txt"));
        switch (what) {
            case "water": return G(fan, "water_est_c", "-") + "°";
            case "cpu": return G(fan, "cpu_c", "-") + "°";
            case "gpu": return G(fan, "gpu_c", "-") + "°";
            case "clock": return DateTime.Now.ToString("HH:mm");
            case "scene": return G(light, "scene", "-");
            case "pad": { string p = G(pad, "profile", "-"); return p.Length > 8 ? p.Substring(0, 8) : p; }
            case "build": { string j = ""; try { j = File.ReadAllText(Path.Combine(Node, "ops", "control", ".presence.json")); } catch (Exception) { } int i = j.IndexOf("\"state\""); if (i < 0) return "-"; int q = j.IndexOf('"', j.IndexOf(':', i) + 1); int q2 = j.IndexOf('"', q + 1); return q > 0 && q2 > q ? j.Substring(q + 1, q2 - q - 1) : "-"; }
        }
        return "";
    }
    static bool Active(Key k) {
        string[] a = k.Action.Split(new[] { ' ' }, 2); if (a.Length < 2) return false;
        Dictionary<string, string> light = Kv(Path.Combine(Root, "state", "light.txt"));
        if (a[0] == "scene") return G(light, "scene", "") == a[1];
        if (a[0] == "light") return G(light, "enabled", "1") != "0";
        if (a[0] == "mode") { Dictionary<string, string> t = Kv(Path.Combine(Node, "ops", "control", "tray-state.ini"));
            if (a[1] == "overnight") return G(t, "overnight", "0") == "1"; if (a[1] == "game") return G(t, "game", "0") == "1"; if (a[1] == "full") return G(t, "full_power", "0") == "1";
            return G(t, "overnight", "0") != "1" && G(t, "game", "0") != "1" && G(t, "full_power", "0") != "1"; }
        if (a[0] == "page") return a[1] == page;
        if (a[0] == "pad") { string o = ""; try { o = File.ReadAllText(Path.Combine(Root, "state", "pad-profile.txt")).Trim(); } catch (Exception) { } return (o == "" ? "auto" : o) == a[1]; }
        return false;
    }

    // ---- actions ----
    [DllImport("user32.dll")] static extern uint SendInput(uint n, PadWin.INPUT[] i, int size);
    static void Do(Key k) {
        string[] a = k.Action.Split(new[] { ' ' }, 2); string verb = a[0], arg = a.Length > 1 ? a[1].Trim() : "";
        Log("key " + k.Label + " -> " + k.Action);
        try {
            switch (verb) {
                case "launch": { string exe = arg, args = ""; if (arg.StartsWith("\"")) { int q = arg.IndexOf('"', 1); exe = arg.Substring(1, q - 1); args = arg.Substring(q + 1).Trim(); }
                    Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(exe), args) { UseShellExecute = true }); break; }
                case "url": Process.Start(new ProcessStartInfo(arg) { UseShellExecute = true }); break;
                case "keys": { Act act = Act.Parse(arg); Out.Press(act, true); Thread.Sleep(30); Out.Press(act, false); break; }
                case "scene": SetKv(Path.Combine(Root, "state", "light.txt"), "scene", arg); break;
                case "light": { string f = Path.Combine(Root, "state", "light.txt"); SetKv(f, "enabled", G(Kv(f), "enabled", "1") == "0" ? "1" : "0"); break; }
                case "brightness": { string f = Path.Combine(Root, "state", "light.txt"); int cur; int.TryParse(G(Kv(f), "brightness", "60"), out cur); int v;
                    if (arg.StartsWith("+") || arg.StartsWith("-")) v = cur + int.Parse(arg); else v = int.Parse(arg); SetKv(f, "brightness", Math.Max(5, Math.Min(100, v)).ToString()); break; }
                case "mode": { Dictionary<string, string> t = Kv(Path.Combine(Node, "ops", "control", "tray-state.ini")); List<string> cmds = new List<string>();
                    bool night = G(t, "overnight", "0") == "1", game = G(t, "game", "0") == "1", full = G(t, "full_power", "0") == "1";
                    if (arg != "overnight" && night) cmds.Add("normal"); if (arg != "game" && game) cmds.Add("game"); if (arg != "full" && full) cmds.Add("full");
                    if (arg == "overnight" && !night) cmds.Add("overnight"); if (arg == "game" && !game) cmds.Add("game"); if (arg == "full" && !full) cmds.Add("full");
                    File.AppendAllText(Path.Combine(Node, "ops", "control", "TRAY_CMD"), string.Join("\r\n", cmds.ToArray()) + "\r\n"); break; }
                case "tray": File.AppendAllText(Path.Combine(Node, "ops", "control", "TRAY_CMD"), arg + "\r\n"); break;
                case "page": LoadPage(arg); break;
                case "pad": File.WriteAllText(Path.Combine(Root, "state", "pad-profile.txt"), arg); break;
            }
        } catch (Exception e) { Log("action failed: " + e.Message); }
    }

    static int Main(string[] args) {
        bool force = Array.IndexOf(args, "--force") >= 0;
        bool first; Mutex single = new Mutex(true, "Global\\MooseNetDeck", out first); if (!first) return 3; GC.KeepAlive(single);
        Directory.CreateDirectory(Path.Combine(Root, "logs"));
        foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") jpegCodec = c;
        jpegParams = new EncoderParameters(1); jpegParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
        if (!force && Process.GetProcessesByName("StreamDeck").Length > 0) { Log("Elgato Stream Deck app is running - not started"); return 2; }
        if (!Open()) { Log("no Stream Deck"); return 1; }
        LoadPage(File.Exists(Path.Combine(Root, "config", "deck", "home.txt")) ? "home" : "home");
        Log("deck engine start");
        byte[] input = new byte[dev.GetMaxInputReportLength()]; bool[] prev = new bool[32]; int lastBri = -1; bool dark = false;
        DateTime lastLive = DateTime.MinValue, lastState = DateTime.MinValue; int stopAfter = 0; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--seconds") stopAfter = int.Parse(args[i + 1]);
        DateTime end = stopAfter > 0 ? DateTime.Now.AddSeconds(stopAfter) : DateTime.MaxValue; DateTime pageStamp = DateTime.MinValue;
        while (DateTime.Now < end) {
            if (File.Exists(Path.Combine(Root, "state", "deck-quit"))) { try { File.Delete(Path.Combine(Root, "state", "deck-quit")); } catch (Exception) { } break; }
            if (!force && Process.GetProcessesByName("StreamDeck").Length > 0) { Log("Elgato app started - handing the deck back"); break; }
            // brightness / overnight
            if ((DateTime.Now - lastState).TotalSeconds > 1) {
                lastState = DateTime.Now;
                bool night = File.Exists(Path.Combine(Node, "ops", "control", "OVERNIGHT"));
                int bri; int.TryParse(G(Kv(Path.Combine(Root, "state", "light.txt")), "deck_brightness", "80"), out bri); if (bri <= 0) bri = 80;
                int want = night ? 0 : bri; if (want != lastBri) { Brightness(want); lastBri = want; dark = night; }
                DateTime ps = File.GetLastWriteTimeUtc(Path.Combine(Root, "config", "deck", page + ".txt")); if (ps != pageStamp) { pageStamp = ps; LoadPage(page); }
            }
            // key images (only changed ones; live tiles every 2 s)
            bool liveTick = (DateTime.Now - lastLive).TotalSeconds > 2; if (liveTick) lastLive = DateTime.Now;
            for (int k = 0; k < 32; k++) {
                Key key = keys[k]; string live = key.Action.StartsWith("live ") ? Live(key.Action.Substring(5).Trim()) : null;
                bool act = Active(key); string sig = key.Label + "|" + key.Icon + "|" + key.Action + "|" + live + "|" + act + "|" + prev[k];
                if (sig != lastImg[k] && (live == null || liveTick || lastImg[k] == null)) { try { SendImage(k, Render(key, live, prev[k], act)); lastImg[k] = sig; } catch (Exception e) { Log("image: " + e.Message); } }
            }
            // input: report 01, bytes 4.. = key states
            try {
                int n = hs.Read(input);
                if (n > 4 && input[0] == 0x01) for (int k = 0; k < 32 && 4 + k < n; k++) {
                    bool down = input[4 + k] != 0;
                    if (down && !prev[k]) { prev[k] = true; if (keys[k].Action != "" && !keys[k].Action.StartsWith("live ")) Do(keys[k]); }
                    else if (!down && prev[k]) prev[k] = false;
                }
            } catch (TimeoutException) { } catch (Exception e) { Log("read: " + e.Message); Thread.Sleep(1000); if (!Open()) break; }
        }
        Brightness(lastBri > 0 ? lastBri : 60); Log("deck engine stop"); return 0;
    }
}
