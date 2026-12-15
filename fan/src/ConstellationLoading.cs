// MooseNet loading screens for MSFS (replaces Parallel 42 Stripr). The in-sim side is the Community package
// `moosenet-loading` (an override of the sim's Loading page that reads this endpoint over localhost). No sim files are patched.
//  GET /constellation/loading.json        -> plan (route fixes), airline summary, flight history, newest cinematic shots
//  GET /constellation/loading/shot?f=     -> one shot (jpg) from fan\state\msfs\shots
// Cinematic shots: while MSFS is the foreground window and a flight is live, the client area is captured on phase changes
// (take-off, climb, cruise, descent, approach, landed) and every 4 min in cruise. Newest 60 kept. Setting msfs.shots=off stops it.
using System; using System.IO; using System.Linq; using System.Text; using System.Net.Sockets;
using System.Collections.Generic; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;

static partial class StreamNative {
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out LRect r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref LPoint p);
    [StructLayout(LayoutKind.Sequential)] struct LRect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct LPoint { public int X, Y; }

    static string ShotDir { get { string d = Path.Combine(FanRoot, "state", "msfs", "shots"); try { Directory.CreateDirectory(d); } catch (Exception) { } return d; } }
    static string shotPhase = ""; static DateTime shotAt = DateTime.MinValue;
    static System.Threading.Timer shotTimer = new System.Threading.Timer(delegate { try { ShotTick(); } catch (Exception) { } }, null, 15000, 5000);
    static readonly string[] ShotPhases = { "takeoff", "climb", "cruise", "descent", "approach", "landed" };

    static void ShotTick() {
        if (MsfsSet("shots", "on") == "off") return;
        var f = Flight(); bool live = f.ContainsKey("connected") && Convert.ToBoolean(f["connected"]); if (!live) { shotPhase = ""; return; }
        string ph = DS(f, "phase"); bool change = ph != shotPhase; shotPhase = ph;
        bool due = (change && ShotPhases.Contains(ph)) || (ph == "cruise" && (DateTime.UtcNow - shotAt).TotalMinutes >= 4);
        if (!due || (DateTime.UtcNow - shotAt).TotalSeconds < 20) return;
        IntPtr fg = GetForegroundWindow(); uint pid; GetWindowThreadProcessId(fg, out pid);
        string pn = ""; try { pn = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch (Exception) { }
        if (!pn.StartsWith("FlightSimulator", StringComparison.OrdinalIgnoreCase)) return;   // only when the sim is what's on screen
        LRect r; if (!GetClientRect(fg, out r) || r.R - r.L < 640) return; var p = new LPoint(); ClientToScreen(fg, ref p);
        int w = r.R - r.L, h = r.B - r.T;
        using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb)) {
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(p.X, p.Y, 0, 0, new Size(w, h));
            if (ShotBlank(bmp)) return;   // exclusive full screen or a black frame: skip
            int tw = Math.Min(2560, w), th = (int)((long)h * tw / w);
            using (var sc = new Bitmap(bmp, new Size(tw, th))) {
                var enc = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg"); var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 86L);
                string name = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + ph + ".jpg"; sc.Save(Path.Combine(ShotDir, name), enc, ep);
            }
        }
        shotAt = DateTime.UtcNow;
        foreach (var old in new DirectoryInfo(ShotDir).GetFiles("*.jpg").OrderByDescending(x => x.Name).Skip(60)) try { old.Delete(); } catch (Exception) { }
    }
    static bool ShotBlank(Bitmap b) {
        long sum = 0; int n = 0; for (int y = b.Height / 8; y < b.Height; y += b.Height / 8) for (int x = b.Width / 8; x < b.Width; x += b.Width / 8) { var c = b.GetPixel(x, y); sum += c.R + c.G + c.B; n++; }
        return n == 0 || sum / n < 12;
    }

    static object loadHist; static DateTime loadHistAt = DateTime.MinValue;
    static bool LoadingServe(NetworkStream ns, string path, string query) {
        if (path == "/constellation/loading/shot") {
            string fn = Path.GetFileName(Q(query, "f") ?? ""); string fp = Path.Combine(ShotDir, fn);
            if (fn == "" || !fn.EndsWith(".jpg") || !File.Exists(fp)) { Reply(ns, 404, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false}")); return true; }
            Reply(ns, 200, "image/jpeg", File.ReadAllBytes(fp)); return true;
        }
        if (path != "/constellation/loading.json") return false;
        var r = new Dictionary<string, object> { { "ok", true } };
        var p = Plan();
        if (p != null) {
            var fx = (Dig(p, "fixes") as System.Collections.IList ?? new System.Collections.ArrayList()).Cast<object>().Select(q => new Dictionary<string, object> { { "id", DS(q, "ident") }, { "la", DD(q, "lat") }, { "lo", DD(q, "lon") }, { "t", DS(q, "type") } }).ToList();
            r["plan"] = new Dictionary<string, object> { { "flight_no", DS(p, "callsign") }, { "orig", DS(p, "orig", "icao") }, { "orig_name", DS(p, "orig", "name") }, { "dest", DS(p, "dest", "icao") }, { "dest_name", DS(p, "dest", "name") },
                { "dist_nm", (int)DD(p, "dist_nm") }, { "air_min", (int)(DD(p, "air_s") / 60) }, { "pax", (int)DD(p, "weights", "pax") }, { "fixes", fx } };
        }
        Dictionary<string, object> s; lock (cabinLock) s = cabinState;
        if (s != null) { r["airline"] = s.ContainsKey("airline") ? s["airline"] : null; r["profile"] = s.ContainsKey("profile") ? s["profile"] : null; }
        if (CabinToken != "" && (DateTime.UtcNow - loadHistAt).TotalSeconds > 60) {
            try { var lg = Js.Deserialize<Dictionary<string, object>>(CabinHttp("GET", "/cabin/logbook", null, 4000)); loadHist = lg.ContainsKey("flights") ? lg["flights"] : null; } catch (Exception) { }
            loadHistAt = DateTime.UtcNow;
        }
        r["history"] = loadHist;
        r["shots"] = new DirectoryInfo(ShotDir).GetFiles("*.jpg").OrderByDescending(x => x.Name).Take(24).Select(x => x.Name).ToList();
        Reply(ns, 200, "application/json", Encoding.UTF8.GetBytes(Js.Serialize(r))); return true;
    }
}
