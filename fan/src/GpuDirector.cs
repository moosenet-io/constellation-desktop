// GPU director (2026-12-08). The WATERFORCE block is one visible zone (zone 1) with a row of LEDs the card can paint
// itself. Each frame the director picks ONE of:
//   Live(colour)            - we stream the scene canvas colour (<= gpu_hz, default 20/s)
//   Hw(mode, speed, list)   - the card runs its own animation (zero bus traffic after one setup burst)
// Hardware modes (camera-checked): 02 breathe, 04 flash, 08 double flash, 06 palette cycle, 0D palette gradient across the
// block, 0B palette alternate, 0A palette steady, 03 spectrum, 07 rainbow wave. 05 (fades to white) is never used.
// light.txt keys:
//   gpu_style      auto | live | solid | breathe | cycle | gradient | alternate | spectrum | rainbow   (default auto)
//   gpu_scene_<id> same values, per scene override
//   gpu_overlays   comma list from: alert, build, flight, space, heat, idle   (default alert,build,flight,space,idle)
//   gpu_idle_min   minutes without input before the idle breathe (default 5)
//   gpu_space_<name>  RRGGBB or a style name, for Aperture Desktop spaces (state\aperture-space.txt holds the active space)
// Hook files any app can write:  state\gpu-alert.txt = "RRGGBB|seconds|flash|double"   (one-shot flash, then back to scene)
using System; using System.Collections.Generic; using System.IO; using System.Runtime.InteropServices;

static class GpuDirector {
    [StructLayout(LayoutKind.Sequential)] struct LII { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LII p);
    static double IdleMinutes() { LII l = new LII(); l.cbSize = (uint)Marshal.SizeOf(l); if (!GetLastInputInfo(ref l)) return 0; return ((uint)Environment.TickCount - l.dwTime) / 60000.0; }
    static string alertKey = ""; static DateTime alertUntil = DateTime.MinValue; static Rgb alertCol; static byte alertMode = 0x04;
    static DateTime fileAt = DateTime.MinValue; static Dictionary<string, string> status = new Dictionary<string, string>(); static string flightPhase = "", space = "";
    public static string Last = "";

    static Rgb Hex(string h) { return Rgb.Hex(h); }
    static Rgb Lerp3(Rgb a, Rgb b, Rgb c, double x) { x = Math.Max(0, Math.Min(1, x)); return x < 0.5 ? Rgb.Lerp(a, b, x * 2) : Rgb.Lerp(b, c, (x - 0.5) * 2); }
    static double D(Dictionary<string, string> d, string k, double def) { string v; double r; return d.TryGetValue(k, out v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r) ? r : def; }

    static void ReadFiles() {
        if ((DateTime.Now - fileAt).TotalSeconds < 2) return; fileAt = DateTime.Now;
        try { var d = new Dictionary<string, string>(); foreach (string l in File.ReadAllLines(Log.P("state", "status.txt"))) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } status = d; } catch (Exception) { }
        try { string j = File.ReadAllText(Log.P("state", "flight.json")); flightPhase = j.Contains("\"connected\":true") ? Field(j, "phase") : ""; } catch (Exception) { flightPhase = ""; }
        try { string p = Log.P("state", "aperture-space.txt"); space = File.Exists(p) && (DateTime.Now - File.GetLastWriteTime(p)).TotalMinutes < 10 ? File.ReadAllText(p).Trim().ToLowerInvariant() : ""; } catch (Exception) { space = ""; }
        try {
            string p = Log.P("state", "gpu-alert.txt");
            if (File.Exists(p)) { string[] a = File.ReadAllText(p).Trim().Split('|'); File.Delete(p); double s = 3; if (a.Length > 1) double.TryParse(a[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out s);
                alertCol = Hex(a[0]); alertMode = (a.Length > 2 && a[2].Trim() == "double") ? (byte)0x08 : (byte)0x04; alertUntil = DateTime.Now.AddSeconds(Math.Max(1, Math.Min(30, s))); alertKey = a[0]; Log.W("gpu: alert " + a[0] + " " + s + "s"); }
        } catch (Exception) { }
    }
    static string Field(string j, string k) { int i = j.IndexOf("\"" + k + "\":\""); if (i < 0) return ""; i += k.Length + 4; int e = j.IndexOf('"', i); return e > i ? j.Substring(i, e - i) : ""; }

    // Returns true when it drove the GPU itself (overlay or hardware style); false means "stream the live canvas colour".
    public static void Drive(GpuDev gpu, Dictionary<string, string> c, Scene sc, Rgb[] pal, string scene, string mode, string presence, bool game, double master, Rgb live) {
        ReadFiles();
        Func<string, string, string> G = (k, d) => { string v; return c.TryGetValue(k, out v) && v.Trim() != "" ? v.Trim() : d; };
        var ov = new HashSet<string>(G("gpu_overlays", "alert,build,flight,space,idle").ToLowerInvariant().Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries));
        Rgb[] list = GpuDev.ShiftList(pal, live); byte br = (byte)Math.Max(10, Math.Min(0x63, Math.Round(0x63 * Math.Max(0.2, master))));
        byte spd = (byte)Math.Max(1, Math.Min(4, Math.Round(1 + (1 - Math.Max(0, Math.Min(1, sc.Speed))) * 3)));   // calmer scene -> slower card animation
        string why;

        if (mode == "overnight" || scene == "off") { Set(gpu, "off", () => gpu.Live(GpuDev.Dark)); return; }
        if (mode == "fan-emergency") { Set(gpu, "emergency", () => gpu.Hw(0x08, 1, new[] { new Rgb(255, 40, 0) }, 0x63)); return; }
        if (ov.Contains("alert") && DateTime.Now < alertUntil) { Set(gpu, "alert " + alertKey, () => gpu.Hw(alertMode, 1, new[] { alertCol }, 0x63)); return; }
        if (mode == "event" && scene == "build-done" && ov.Contains("build")) { Set(gpu, "build-done", () => gpu.Hw(0x08, 1, new[] { new Rgb(40, 255, 110) }, 0x63)); return; }
        if (ov.Contains("flight") && flightPhase != "" && flightPhase != "preshow") {
            Rgb fc; switch (flightPhase) { case "taxi": case "taxi-out": case "taxi-in": fc = Hex("FFB000"); break; case "takeoff": case "climb": fc = Hex("00E5D0"); break; case "cruise": fc = Hex("2F6BFF"); break;
                case "descent": case "approach": fc = Hex("7C5CFF"); break; case "landed": case "parked": fc = Hex("40FF6E"); break; default: fc = Hex("456FE8"); break; }
            Set(gpu, "flight " + flightPhase, () => gpu.Live(fc.Scale(Math.Max(0.4, master)))); return;
        }
        if (ov.Contains("space") && space != "") {
            string v = G("gpu_space_" + space, "");
            if (v.Length == 6 || v.StartsWith("#")) { Rgb s = Hex(v); Set(gpu, "space " + space, () => gpu.Live(s.Scale(Math.Max(0.4, master)))); return; }
            if (v != "") { Style(gpu, v, list, spd, br, live, "space " + space); return; }
        }
        if (ov.Contains("build") && presence == "building" && !game) { Set(gpu, "building", () => gpu.Hw(0x02, 2, new[] { list[0] }, br)); return; }
        if (ov.Contains("heat")) {
            double gc = D(status, "gpu_c", 40), wc = D(status, "water_est_c", 32);
            double x = Math.Max((gc - 35) / 40.0, (wc - 28) / 12.0);   // GPU 35->75 C or coolant 28->40 C, whichever is hotter
            Rgb hc = Lerp3(Hex("2F6BFF"), Hex("00E5D0"), Hex("FF8A00"), x); if (x > 1) hc = Hex("FF2A00");
            Set(gpu, "heat " + gc.ToString("0") + "/" + wc.ToString("0.0"), () => gpu.Live(hc.Scale(Math.Max(0.35, master)))); return;
        }
        if (ov.Contains("idle") && !game && IdleMinutes() >= D(c, "gpu_idle_min", 5)) { Set(gpu, "idle", () => gpu.Hw(0x02, 4, new[] { list[0] }, (byte)Math.Max(10, br / 2))); return; }

        string style = G("gpu_scene_" + scene, G("gpu_style", "auto")).ToLowerInvariant();
        if (game && style == "auto") style = "live";
        if (style == "auto") {
            switch (sc.Anim) { case "static": style = "solid"; break; case "breathe": style = "breathe"; break; case "gradient-drift": style = "gradient"; break; case "sparkle": case "stars": style = "cycle"; break; default: style = "live"; break; }
        }
        Style(gpu, style, list, spd, br, live, "scene " + scene + " (" + style + ")");
    }
    static void Style(GpuDev gpu, string style, Rgb[] list, byte spd, byte br, Rgb live, string why) {
        switch (style) {
            case "solid": Set(gpu, why, () => gpu.Live(list[0].Scale(br / 99.0))); break;
            case "breathe": Set(gpu, why, () => gpu.Hw(0x02, spd, new[] { list[0] }, br)); break;
            case "cycle": Set(gpu, why, () => gpu.Hw(0x06, spd, list, br)); break;
            case "gradient": Set(gpu, why, () => gpu.Hw(0x0D, spd, list, br)); break;
            case "alternate": Set(gpu, why, () => gpu.Hw(0x0B, spd, list, br)); break;
            case "spectrum": Set(gpu, why, () => gpu.Hw(0x03, spd, null, br)); break;
            case "rainbow": Set(gpu, why, () => gpu.Hw(0x07, spd, null, br)); break;
            default: Set(gpu, why, () => gpu.Live(live.IsBlack ? new Rgb(1, 1, 1) : live)); break;
        }
    }
    static void Set(GpuDev gpu, string why, Action a) { if (why != Last) { Log.W("gpu: " + why); Last = why; } a(); }
}
