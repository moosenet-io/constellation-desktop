// ================= ground service vehicles placed by MooseNet (operator 2026-12-11 23:11 PT: "hone in the coordinates of the service vehicles") =================
// The DC Designs Concorde's own service points are baked into its encrypted flight model (read back through INTERACTIVE POINT simvars:
// main door L1 -4/+0.8/+50.7 ft, cargo +15/+3/-68.9 ft, GPU +27.8/-9/+54.6 ft, fuel hose -29.5/-10/-10.4 ft), so the sim's own
// baggage/catering/GPU vehicles park where those points say. We place our own vehicles (stock Asobo SimObjects) at Concorde positions
// from config\msfs\concorde-services.json instead: x right (m), z forward (m) from the aircraft reference point, heading relative to
// the nose (deg). The file is re-read on change and the vehicles re-placed, so positions can be tuned live with screenshots.
// They appear while their job runs (or always, after "ground props show") and leave when it ends, the aircraft moves, or "ground props clear".
using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Globalization; using Microsoft.FlightSimulator.SimConnect;

static partial class FlightLink {
    static class Props {
        class P { public string id, title, job; public double x, z, hdg; public uint obj; public bool want, asked; public int req; public List<double[]> path; }
        static List<P> props = new List<P>(); static DateTime cfgAt = DateTime.MinValue; static bool showAll; static int nextReq = 9500; static DateTime lastWalk = DateTime.MinValue; static bool defined;
        static string CfgPath { get { return Path.Combine(Path.GetDirectoryName(State), "config", "msfs", "concorde-services.json"); } }
        public static void Define(SimConnect sc) {
            defined = true; foreach (P p in props) { p.obj = 0; p.asked = false; }
            sc.OnRecvAssignedObjectId += delegate (SimConnect s, SIMCONNECT_RECV_ASSIGNED_OBJECT_ID d) {
                P p = props.FirstOrDefault(q => q.req == (int)d.dwRequestID); if (p == null) return; p.obj = d.dwObjectID; Log("props: " + p.id + " placed (object " + d.dwObjectID + ")");
                if (!p.want) Remove(s, p); };
        }
        static void Load(SimConnect sc) {
            DateTime t; try { t = File.GetLastWriteTimeUtc(CfgPath); } catch (Exception) { return; } if (t == cfgAt) return; cfgAt = t;
            foreach (P p in props) Remove(sc, p);
            var np = new List<P>();
            try { var js = new System.Web.Script.Serialization.JavaScriptSerializer(); var root = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(CfgPath));
                foreach (object o in (System.Collections.ArrayList)root["vehicles"]) { var d = (Dictionary<string, object>)o;
                    Func<string, double> N = k => d.ContainsKey(k) ? Convert.ToDouble(d[k], CultureInfo.InvariantCulture) : 0;
                    var pp = new P { id = (string)d["id"], title = (string)d["title"], job = d.ContainsKey("job") ? (string)d["job"] : "", x = N("x"), z = N("z"), hdg = N("hdg") };
                    if (d.ContainsKey("path")) { pp.path = new List<double[]>(); foreach (object q in (System.Collections.ArrayList)d["path"]) { var a = (System.Collections.ArrayList)q; pp.path.Add(new[] { Convert.ToDouble(a[0], CultureInfo.InvariantCulture), Convert.ToDouble(a[1], CultureInfo.InvariantCulture) }); } if (pp.path.Count > 0) { pp.x = pp.path[0][0]; pp.z = pp.path[0][1]; } }
                    np.Add(pp); } }
            catch (Exception e) { Log("props: config " + e.Message); }
            props = np; Log("props: " + props.Count + " vehicle positions loaded");
        }
        static void Remove(SimConnect sc, P p) { if (p.obj != 0) { try { sc.AIRemoveObject(p.obj, (FlightLink.REQ)(9400)); } catch (Exception) { } Log("props: " + p.id + " removed"); } p.obj = 0; p.asked = false; }
        public static void Cmd(SimConnect sc, string a) {
            if (a == "show") showAll = true; else if (a == "clear") { showAll = false; foreach (P p in props) { p.want = false; Remove(sc, p); } } else if (a == "reload") cfgAt = DateTime.MinValue;
            Log("props: " + a);
        }
        // jobActive: job kind -> running (requested/in progress, or GPU connected)
        public static void Tick(SimConnect sc, double lat, double lon, double hdgDeg, double gs, double onGround, Func<string, bool> jobActive, double walkFrac) {
            if (!defined) return; Load(sc);
            bool parked = onGround > 0.5 && gs < 2;
            foreach (P p in props) {
                p.want = parked && (showAll || (p.job != "" && p.job.Split('|').Any(jobActive)));
                if (p.want && !p.asked && lat != 0
#if MERIDIAN_GROUND_ARRIVAL
                    && Ground.ArrivalCanSpawn()
#endif
                ) {
                    double h = hdgDeg * Math.PI / 180, dE = p.z * Math.Sin(h) + p.x * Math.Cos(h), dN = p.z * Math.Cos(h) - p.x * Math.Sin(h);
                    var ip = new SIMCONNECT_DATA_INITPOSITION { Latitude = lat + dN / 111320.0, Longitude = lon + dE / (111320.0 * Math.Cos(lat * Math.PI / 180)), Altitude = 0, Pitch = 0, Bank = 0,
                        Heading = (hdgDeg + p.hdg + 360) % 360, OnGround = 1, Airspeed = 0 };
                    p.req = nextReq++; p.asked = true;
                    try { sc.AICreateSimulatedObject(p.title, ip, (FlightLink.REQ)p.req); } catch (Exception e) { Log("props: " + p.id + " " + e.Message); }
                }
                else if (!p.want && p.asked) Remove(sc, p);
                // walk-around: move the person along the closed path (x,z metres) as the job progresses
                if (p.want && p.obj != 0 && p.path != null && p.path.Count > 1 && walkFrac >= 0 && (DateTime.Now - lastWalk).TotalMilliseconds > 400) {
                    lastWalk = DateTime.Now; double total = 0; var seg = new List<double>(); for (int i = 0; i < p.path.Count; i++) { var a = p.path[i]; var b = p.path[(i + 1) % p.path.Count]; double l = Math.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1])); seg.Add(l); total += l; }
                    double t = (walkFrac % 1) * total; int k = 0; while (k < seg.Count - 1 && t > seg[k]) { t -= seg[k]; k++; }
                    var pa = p.path[k]; var pb = p.path[(k + 1) % p.path.Count]; double f = seg[k] > 0 ? t / seg[k] : 0; double wx = pa[0] + (pb[0] - pa[0]) * f, wz = pa[1] + (pb[1] - pa[1]) * f;
                    double h = hdgDeg * Math.PI / 180, dE = wz * Math.Sin(h) + wx * Math.Cos(h), dN = wz * Math.Cos(h) - wx * Math.Sin(h);
                    double walkHdg = (hdgDeg + Math.Atan2(pb[0] - pa[0], pb[1] - pa[1]) * 180 / Math.PI + 360) % 360;
                    try { sc.SetDataOnSimObject((FlightLink.DEF)8002, p.obj, SIMCONNECT_DATA_SET_FLAG.DEFAULT, new GrPos { lat = lat + dN / 111320.0, lon = lon + dE / (111320.0 * Math.Cos(lat * Math.PI / 180)), hdg = walkHdg }); } catch (Exception e) { Log("props: walk " + e.Message); }
                }
            }
        }
        public static void Disconnected() { defined = false; foreach (P p in props) { p.obj = 0; p.asked = false; } }
    }
}
