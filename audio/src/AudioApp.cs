// MooseNet Audio - channel mixer (up to 10 channels), Game/Chat mix (incl. the base station ChatMix dial), drag-and-drop
// app routing, and Arctis Nova Pro Wireless controls (hardware 10-band EQ + presets, sidetone, auto-off, base lights, battery).
// Runs as the user (started by the lighting engine via Explorer). Window: MooseNetAudio.exe --show, or state\audio-show flag.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MooseNetAudio {
    class Channel { public string Name, Color = "#934BFF", Role = "other", Output = ""; public double Volume = 1.0; public bool Mute; public List<string> Apps = new List<string>(); }
    class Config {
        public List<Channel> Channels = new List<Channel>(); public string Unassigned = "Game"; public double Mix = 0;   // -1 = all game .. +1 = all chat
        public bool Active; public string PrevOut, PrevMic; public bool UseDial = true; public string MicDevice = ""; public double MicVolume = 1.0; public bool MicMute;
        public int EqPreset = 0; public double[] Eq = new double[10]; public int Sidetone = 0, AutoOff = 30, BaseLights = 10;
        public Dictionary<string, double> Trim = new Dictionary<string, double>();
    }

    // ---- Arctis Nova Pro Wireless base station (HID interface 4; protocol from HeadsetControl + nova-chatmix-linux) ----
    static class Headset {
        static HidSharp.HidStream hs; static int outLen; static DateTime lastTry = DateTime.MinValue; static Thread reader;
        public static int Game = 100, Chat = 100, Battery = -1; public static bool Charging, Online, DialSeen; public static string Status = "not connected";
        public static bool Open() {
            if (hs != null) return true; if ((DateTime.Now - lastTry).TotalSeconds < 10) return false; lastTry = DateTime.Now;
            try {
                foreach (int pid in new[] { 0x12E5, 0x12E0 }) foreach (HidSharp.HidDevice d in HidSharp.DeviceList.Local.GetHidDevices(0x1038, pid)) {
                    string p = d.DevicePath.ToLowerInvariant(); if (p.IndexOf("mi_04") < 0 || p.IndexOf("col01") < 0) continue;
                    HidSharp.HidStream s; if (!d.TryOpen(out s)) continue; hs = s; outLen = d.GetMaxOutputReportLength(); hs.ReadTimeout = Timeout.Infinite;
                    reader = new Thread(Read) { IsBackground = true }; reader.Start(); Status = "connected"; return true;
                }
            } catch (Exception e) { Status = "open: " + e.Message; }
            return false;
        }
        static void Send(params byte[] cmd) {
            if (!Open()) return; byte[] b = new byte[outLen]; b[0] = 0; Array.Copy(cmd, 0, b, 1, Math.Min(cmd.Length, outLen - 1));
            try { lock (hs) hs.Write(b); } catch (Exception e) { Status = "write: " + e.Message; try { hs.Dispose(); } catch (Exception) { } hs = null; }
        }
        static void Read() {
            byte[] b = new byte[64];
            while (hs != null) {
                int n; try { n = hs.Read(b); } catch (Exception) { Thread.Sleep(200); continue; }
                if (n < 4) continue; int o = b[0] == 0 ? 1 : 0;   // HidSharp keeps the report id byte
                if (b[o] != 0x07) continue;
                if (b[o + 1] == 0x45) { Game = b[o + 2]; Chat = b[o + 3]; DialSeen = true; }
                else if (b[o + 1] == 0xB0 && n > o + 15) { int st = b[o + 15]; Online = st != 0x01; Charging = st == 0x02; Battery = Math.Min(100, b[o + 6] * 100 / 8); }
            }
        }
        public static void EnableChatMix() { Send(0x06, 0x49, 0x01); Send(0x06, 0x8D, 0x01); }
        public static void DisableChatMix() { Send(0x06, 0x49, 0x00); Send(0x06, 0x8D, 0x00); }
        public static void PollBattery() { Send(0x06, 0xB0); }
        public static void Sidetone(int level) { Send(0x06, 0x39, (byte)Math.Max(0, Math.Min(3, level))); }
        public static void Lights(int strength) { Send(0x06, 0xBF, (byte)Math.Max(1, Math.Min(10, strength))); }
        public static void AutoOff(int minutes) { byte l = (byte)(minutes <= 0 ? 0 : minutes < 3 ? 1 : minutes < 8 ? 2 : minutes < 13 ? 3 : minutes < 23 ? 4 : minutes < 45 ? 5 : 6); Send(0x06, 0xC1, l); }
        public static void EqPreset(int p) { Send(0x06, 0x2E, (byte)Math.Max(0, Math.Min(4, p))); }
        public static void EqBands(double[] db) {
            Send(0x06, 0x2E, 0x04); byte[] c = new byte[12]; c[0] = 0x06; c[1] = 0x33;
            for (int i = 0; i < 10; i++) { double v = Math.Max(-10, Math.Min(10, Math.Round(db[i] * 2) / 2)); c[2 + i] = (byte)(0x14 + (int)Math.Round(2 * v)); }
            Send(c);
        }
        public static void Save() { Send(0x06, 0x09); }
        public static void Close() { DisableChatMix(); try { if (hs != null) hs.Dispose(); } catch (Exception) { } hs = null; }
    }

    // ---- engine: apply routes and volumes every 500 ms ----
    static class Engine {
        public static Config Cfg = new Config(); public static List<Session> Live = new List<Session>(); public static List<Endpoint> Outputs = new List<Endpoint>(), Inputs = new List<Endpoint>();
        public static string Root = Path.GetDirectoryName(Path.GetDirectoryName(Application.ExecutablePath));   // ...\audio
        static string CfgPath { get { return Path.Combine(Root, "audio.json"); } }
        static JavaScriptSerializer js = new JavaScriptSerializer();
        static Dictionary<uint, string> routed = new Dictionary<uint, string>(); static Guid ctx = new Guid("6d6f6f73-656e-6574-6175-64696f000001");
        public static string HeadsetOut, HeadsetMic;
        // all Core Audio work runs on this MTA thread (session objects refuse STA); the window only reads snapshots
        public static Dictionary<string, float> Peaks = new Dictionary<string, float>(); public static List<string> LiveApps = new List<string>();
        static readonly Queue<Action> work = new Queue<Action>(); public static string Message = ""; public static DateTime MessageAt;
        public static void Post(Action a) { lock (work) work.Enqueue(a); }
        public static void StartThread() {
            Thread t = new Thread(delegate () {
                int n = 0;
                while (true) {
                    Action a; while (true) { lock (work) a = work.Count > 0 ? work.Dequeue() : null; if (a == null) break; try { a(); } catch (Exception e) { Log("cmd: " + e.Message); } }
                    Tick(); Meter(); n++; if (n % 120 == 0 && Cfg.Active && Headset.Open()) Headset.PollBattery();
                    Thread.Sleep(Visible ? 100 : 500);
                }
            }) { IsBackground = true }; t.SetApartmentState(ApartmentState.MTA); t.Start();
        }
        public static volatile bool Visible;
        static void Meter() {
            Dictionary<string, float> pk = new Dictionary<string, float>(); List<string> apps = new List<string>();
            foreach (Session s in Live) { if (s.System) continue; if (!apps.Contains(s.Exe)) apps.Add(s.Exe); float v = 0; try { if (s.Meter != null) s.Meter.GetPeakValue(out v); } catch (Exception) { }
                Channel c = ChannelOf(s.Exe); if (c == null) continue; float o; pk.TryGetValue(c.Name, out o); pk[c.Name] = Math.Max(o, v); }
            Peaks = pk; LiveApps = apps;
        }
        public static void Log(string s) { try { File.AppendAllText(Path.Combine(Root, "audio.log"), DateTime.Now.ToString("s") + " " + s + "\r\n"); } catch (Exception) { } }

        public static void Load() {
            try { if (File.Exists(CfgPath)) Cfg = js.Deserialize<Config>(File.ReadAllText(CfgPath)); } catch (Exception e) { Log("config: " + e.Message); }
            if (Cfg.Channels.Count == 0) {   // first run: Sonar's classic channels
                Cfg.Channels.Add(new Channel { Name = "Game", Role = "game", Color = "#2BE7DF" });
                Cfg.Channels.Add(new Channel { Name = "Chat", Role = "chat", Color = "#F06ACF", Apps = new List<string> { "discord.exe", "teams.exe", "ms-teams.exe", "zoom.exe", "slack.exe" } });
                Cfg.Channels.Add(new Channel { Name = "Media", Color = "#F6C75F", Apps = new List<string> { "spotify.exe", "vlc.exe", "plex.exe", "plexamp.exe" } });
                Cfg.Channels.Add(new Channel { Name = "Browser", Color = "#934BFF", Apps = new List<string> { "chrome.exe", "msedge.exe", "opera.exe", "firefox.exe" } });
                Cfg.Channels.Add(new Channel { Name = "Aux", Color = "#77718F" });
            }
            if (Cfg.Eq == null || Cfg.Eq.Length != 10) Cfg.Eq = new double[10]; if (Cfg.Trim == null) Cfg.Trim = new Dictionary<string, double>();
        }
        public static void Save() { try { File.WriteAllText(CfgPath, js.Serialize(Cfg)); } catch (Exception e) { Log("save: " + e.Message); } }

        public static Channel ChannelOf(string exe) {
            foreach (Channel c in Cfg.Channels) if (c.Apps.Any(a => string.Equals(a, exe, StringComparison.OrdinalIgnoreCase))) return c;
            return Cfg.Channels.FirstOrDefault(c => c.Name == Cfg.Unassigned) ?? Cfg.Channels.FirstOrDefault();
        }
        public static void Assign(string exe, Channel to) {
            foreach (Channel c in Cfg.Channels) c.Apps.RemoveAll(a => string.Equals(a, exe, StringComparison.OrdinalIgnoreCase));
            if (to != null) to.Apps.Add(exe); routed.Clear(); Save();
        }
        public static double MixFactor(Channel c) {
            double g = 1, ch = 1;
            if (Cfg.UseDial && Headset.DialSeen) { g = Headset.Game / 100.0; ch = Headset.Chat / 100.0; }
            else { if (Cfg.Mix > 0) g = 1 - Cfg.Mix; if (Cfg.Mix < 0) ch = 1 + Cfg.Mix; }
            return c.Role == "game" ? g : c.Role == "chat" ? ch : 1;
        }
        public static string OutputFor(Channel c) { return string.IsNullOrEmpty(c.Output) ? HeadsetOut : c.Output; }
        public static void Tick() {
            try {
                Outputs = Core.Endpoints(EDataFlow.Render); Inputs = Core.Endpoints(EDataFlow.Capture);
                Endpoint hp = Outputs.FirstOrDefault(e => (e.Device ?? "").IndexOf("Arctis Nova Pro", StringComparison.OrdinalIgnoreCase) >= 0); HeadsetOut = hp == null ? null : hp.Id;
                Endpoint hm = Inputs.FirstOrDefault(e => (e.Device ?? "").IndexOf("Arctis Nova Pro", StringComparison.OrdinalIgnoreCase) >= 0); HeadsetMic = hm == null ? null : hm.Id;
                Live = Core.Sessions();
                if (!Cfg.Active) { WriteStatus(); return; }   // observe only until "Take over from Sonar" is pressed
                foreach (Session s in Live) {
                    if (s.System) continue; Channel c = ChannelOf(s.Exe); if (c == null) continue;
                    string want = OutputFor(c);
                    if (want != null && Core.RoutingAvailable) { string had; if (!routed.TryGetValue(s.Pid, out had) || had != want) { if (Core.SetRoute(s.Pid, EDataFlow.Render, want)) { routed[s.Pid] = want; Log("route " + s.Exe + " -> " + c.Name); } } }
                    double trim; if (!Cfg.Trim.TryGetValue(s.Exe, out trim)) trim = 1;
                    float v = c.Mute ? 0f : (float)Math.Max(0, Math.Min(1, c.Volume * MixFactor(c) * trim)); float cur; s.Vol.GetMasterVolume(out cur);
                    if (Math.Abs(cur - v) > 0.01f) s.Vol.SetMasterVolume(v, ref ctx);
                }
                string mic = string.IsNullOrEmpty(Cfg.MicDevice) ? HeadsetMic : Cfg.MicDevice;
                if (mic != null) { IAudioEndpointVolume ev = Core.EndpointVolume(mic); if (ev != null) { float cur; ev.GetMasterVolumeLevelScalar(out cur); if (Math.Abs(cur - Cfg.MicVolume) > 0.01) ev.SetMasterVolumeLevelScalar((float)Cfg.MicVolume, ref ctx); bool mm; ev.GetMute(out mm); if (mm != Cfg.MicMute) ev.SetMute(Cfg.MicMute, ref ctx); } }
                WriteStatus();
            } catch (Exception e) { Log("tick: " + e.Message); }
        }
        static DateTime statAt = DateTime.MinValue;
        static void WriteStatus() {
            if ((DateTime.Now - statAt).TotalSeconds < 2) return; statAt = DateTime.Now;
            try { File.WriteAllText(Path.Combine(Root, "audio-status.txt"), "headset=" + Headset.Status + "\r\nbattery=" + Headset.Battery + "\r\ndial=" + (Headset.DialSeen ? Headset.Game + "/" + Headset.Chat : "-") + "\r\nrouting=" + (Core.RoutingAvailable ? "ok" : Core.LastError) + "\r\nactive=" + Cfg.Active + "\r\nsessions=" + Live.Count + "\r\nupdated=" + DateTime.Now.ToString("s") + "\r\n"); } catch (Exception) { }
        }
        public static void ApplyHeadset() { Headset.EqPreset(Cfg.EqPreset); if (Cfg.EqPreset == 4) Headset.EqBands(Cfg.Eq); Headset.Sidetone(Cfg.Sidetone); Headset.AutoOff(Cfg.AutoOff); Headset.Lights(Cfg.BaseLights); }
    }

    static class Program {
        [STAThread]
        static int Main(string[] args) {
            int si = Array.IndexOf(args, "--shot");
            if (si >= 0 && si + 1 < args.Length) {   // render the mixer to a PNG (no window), observe-only
                Engine.Load(); Engine.Cfg.Active = false; string dump = "";
                Thread mt = new Thread(delegate () { Engine.Tick(); dump = "diag=" + Core.Diag + "\r\nvols=" + string.Join(" ", Engine.Live.Select(x => { float v = -1; if (x.Vol != null) x.Vol.GetMasterVolume(out v); return x.Exe + "=" + v.ToString("0.00"); }).ToArray()) + "\r\nlasterror=" + Core.LastError + "\r\nsessions:\r\n" + string.Join("\r\n", Engine.Live.Select(x => x.Exe + " pid " + x.Pid + " on " + x.EndpointId + " route=" + Core.GetRoute(x.Pid, EDataFlow.Render)).ToArray()); });
                mt.SetApartmentState(ApartmentState.MTA); mt.Start(); mt.Join(); Engine.LiveApps = Engine.Live.Where(x => !x.System).Select(x => x.Exe).Distinct().ToList();
                MixerForm f0 = new MixerForm(); f0.CreateControl();
                using (Bitmap bmp = new Bitmap(f0.ClientSize.Width, f0.ClientSize.Height)) { f0.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height)); bmp.Save(args[si + 1], System.Drawing.Imaging.ImageFormat.Png); }
                File.WriteAllText(args[si + 1] + ".txt", dump);
                return 0;
            }
            bool first; Mutex mx = new Mutex(true, "MooseNetAudio", out first);
            string flag = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Application.ExecutablePath)), "state", "audio-show");
            if (!first) { if (Array.IndexOf(args, "--show") >= 0) try { File.WriteAllText(flag, "1"); } catch (Exception) { } return 0; }
            Application.EnableVisualStyles();
            Engine.Load(); Engine.Log("start, routing " + (Core.RoutingAvailable ? "available" : "unavailable: " + Core.LastError));
            if (Engine.Cfg.Active) Engine.Post(delegate { if (Headset.Open()) { if (Engine.Cfg.UseDial) Headset.EnableChatMix(); Headset.PollBattery(); } });
            MixerForm form = null;
            Engine.StartThread();
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 100 };
            t.Tick += delegate {
                Engine.Visible = form != null && !form.IsDisposed && form.Visible;
                if (File.Exists(flag)) { try { File.Delete(flag); } catch (Exception) { } if (form == null || form.IsDisposed) form = new MixerForm(); form.Show(); form.Activate(); }
                if (File.Exists(Path.Combine(Path.GetDirectoryName(flag), "audio-quit"))) { try { File.Delete(Path.Combine(Path.GetDirectoryName(flag), "audio-quit")); } catch (Exception) { } Application.Exit(); }
                if (form != null && !form.IsDisposed && form.Visible) form.Invalidate();
            };
            t.Start();
            if (Array.IndexOf(args, "--show") >= 0) { form = new MixerForm(); form.Show(); }
            Application.Run(); Headset.Close(); GC.KeepAlive(mx); return 0;
        }
    }
}
