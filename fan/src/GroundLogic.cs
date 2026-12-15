// MooseNet ground services: pure logic (no SimConnect), unit-tested by GroundTests.cs.
// Pushback path planning, fuel and payload distribution, GSX-compatible state codes and the menu model.
// C# 5 (built with the .NET Framework csc like the rest of fan\src).
using System; using System.Collections.Generic; using System.Linq; using System.Text.RegularExpressions;

static class GroundLogic {
    public const double EarthR = 6371000.0, D2R = Math.PI / 180.0;

    // ---------------- pushback path ----------------
    // The path is sampled every Step metres of travel. Reversing: each metre moves the reference point backwards
    // along the nose vector; on the arc the heading turns by 1/R rad per metre. Tail-left = the tail swings to the
    // pilot's left, so the nose turns clockwise (heading increases).
    public class PushPath { public double[] x, y, h; public double Length, Step; }
    public static PushPath PlanPush(string dir, double straight1, double radius, double angleDeg, double straight2, double step) {
        int turn = dir == "tail-left" ? 1 : dir == "tail-right" ? -1 : 0;
        if (turn == 0) { straight1 = straight1 + (radius > 0 ? radius * angleDeg * D2R : 0) + straight2; straight2 = 0; angleDeg = 0; }
        double arc = turn == 0 ? 0 : Math.Max(1, radius) * angleDeg * D2R;
        double len = Math.Max(1, straight1) + arc + Math.Max(0, straight2);
        int n = (int)Math.Ceiling(len / step) + 1;
        var p = new PushPath { x = new double[n], y = new double[n], h = new double[n], Length = len, Step = step };
        double x = 0, y = 0, h = 0;   // local metres east/north, heading change in radians from the start heading
        for (int i = 0; i < n; i++) {
            p.x[i] = x; p.y[i] = y; p.h[i] = h;
            double s = i * step, ds = Math.Min(step, len - s); if (ds <= 0) continue;
            double onArcFrom = Math.Max(1, straight1), onArcTo = onArcFrom + arc;
            double mid = s + ds / 2;
            x -= Math.Sin(h) * ds; y -= Math.Cos(h) * ds;            // reverse along the nose vector (relative frame: start heading = north)
            if (turn != 0 && mid > onArcFrom && mid <= onArcTo) h += turn * ds / Math.Max(1, radius);
        }
        return p;
    }
    // Position along the path at distance s, rotated into the real start heading, as lat/lon/heading.
    public static void PushAt(PushPath p, double s, double lat0, double lon0, double hdg0Deg, out double lat, out double lon, out double hdgDeg) {
        s = Math.Max(0, Math.Min(p.Length, s)); double f = s / p.Step; int i = (int)Math.Floor(f); if (i >= p.x.Length - 1) { i = p.x.Length - 2; f = i + 1; }
        double t = f - i, lx = p.x[i] + (p.x[i + 1] - p.x[i]) * t, ly = p.y[i] + (p.y[i + 1] - p.y[i]) * t, lh = p.h[i] + (p.h[i + 1] - p.h[i]) * t;
        double a = hdg0Deg * D2R, east = lx * Math.Cos(a) + ly * Math.Sin(a), north = -lx * Math.Sin(a) + ly * Math.Cos(a);
        lat = lat0 + north / EarthR / D2R; lon = lon0 + east / (EarthR * Math.Cos(lat0 * D2R)) / D2R;
        hdgDeg = Norm360(hdg0Deg + lh / D2R);
    }
    public static double Norm360(double d) { d %= 360; if (d < 0) d += 360; return d; }
    // Trapezoid speed: accelerate, cruise, then stop exactly at the end.
    public static double PushSpeed(double s, double len, double vmax, double accel) {
        double toGo = len - s; if (toGo <= 0) return 0;
        double vEnd = Math.Sqrt(2 * accel * toGo), vStart = Math.Sqrt(2 * accel * Math.Max(0.05, s));
        return Math.Max(0.15, Math.Min(vmax, Math.Min(vEnd, vStart + 0.3)));
    }

    // ---------------- fuel ----------------
    // Target per tank: fill every tank to the same fraction of its capacity. Each step moves each tank towards its
    // target by its share of the pump volume this step (so all tanks finish together).
    public static double[] FuelTargets(double[] cap, double targetTotal) {
        double sum = cap.Sum(); var t = new double[cap.Length]; if (sum <= 0) return t;
        double frac = Math.Max(0, Math.Min(1, targetTotal / sum)); for (int i = 0; i < cap.Length; i++) t[i] = cap[i] * frac; return t;
    }
    public static double[] FuelStep(double[] qty, double[] target, double volumeThisStep) {
        var r = (double[])qty.Clone(); double totalGap = 0; for (int i = 0; i < qty.Length; i++) totalGap += Math.Abs(target[i] - qty[i]);
        if (totalGap <= 1e-6) return r;
        for (int i = 0; i < qty.Length; i++) { double gap = target[i] - qty[i], move = volumeThisStep * Math.Abs(gap) / totalGap; r[i] = Math.Abs(gap) <= move ? target[i] : qty[i] + Math.Sign(gap) * move; }
        return r;
    }

    // ---------------- payload stations ----------------
    static readonly Regex PaxRx = new Regex("pax|passenger|cabin|row|seat|class|zone|economy|business|first|main deck", RegexOptions.IgnoreCase);
    static readonly Regex NotPaxRx = new Regex("crew|pilot|cockpit|captain|officer|attendant|cargo|bag|hold|luggage|freight|baggage|galley|water|catering", RegexOptions.IgnoreCase);
    static readonly Regex CargoRx = new Regex("cargo|bag|hold|luggage|freight|baggage", RegexOptions.IgnoreCase);
    public static void SplitStations(string[] names, out List<int> pax, out List<int> cargo) {
        pax = new List<int>(); cargo = new List<int>();
        for (int i = 0; i < names.Length; i++) { string n = names[i] ?? ""; if (CargoRx.IsMatch(n)) cargo.Add(i); else if (PaxRx.IsMatch(n) && !NotPaxRx.IsMatch(n)) pax.Add(i); }
        if (pax.Count == 0) for (int i = 0; i < names.Length; i++) { string n = names[i] ?? ""; if (!NotPaxRx.IsMatch(n) && !CargoRx.IsMatch(n)) pax.Add(i); }
    }
    // People spread evenly over the stations (the first stations take the remainder).
    public static double[] Spread(int count, int stations, double each) {
        var w = new double[Math.Max(0, stations)]; if (stations <= 0) return w;
        for (int i = 0; i < stations; i++) w[i] = (count / stations + (i < count % stations ? 1 : 0)) * each; return w;
    }

    // ---------------- GSX-compatible service codes ----------------
    // 1 can be requested, 2 not available, 3 bypassed, 4 requested, 5 in progress, 6 completed
    public static int GsxCode(string jobState) {
        switch (jobState) { case "available": return 1; case "unavailable": return 2; case "bypassed": return 3; case "requested": case "waiting": case "connected": return 4;
            case "in_progress": return 5; case "done": return 6; default: return 1; }
    }

    // ---------------- menu ----------------
    public class Menu { public string Id, Title; public List<string> Options = new List<string>(); public List<string> Actions = new List<string>(); }
    public static Menu MainMenu(string stand, bool onGround, bool enginesOff) {
        var m = new Menu { Id = "main", Title = "Mach & Moose ground services" + (string.IsNullOrEmpty(stand) ? "" : " - " + stand) };
        Action<string, string> add = (o, a) => { m.Options.Add(o); m.Actions.Add(a); };
        add("Request Deboarding", "deboard"); add("Request Catering Service", "catering"); add("Request Refueling", "menu:refuel"); add("Request Boarding", "menu:board");
        add("Request Pushback", "menu:push"); add("Request De-Icing", "menu:deice"); add("Operate jetways", "jetway"); add("Operate stairs", "stairs"); add("Ground power (GPU)", "gpu");
        add("Select parking position", "menu:park:0");
        return m;
    }
    public static Menu PushMenu() {
        var m = new Menu { Id = "push", Title = "Select pushback direction" };
        m.Options.Add("Push back, tail left (nose ends right)"); m.Actions.Add("push tail-left");
        m.Options.Add("Push back, tail right (nose ends left)"); m.Actions.Add("push tail-right");
        m.Options.Add("Push back straight"); m.Actions.Add("push straight");
        m.Options.Add("Cancel"); m.Actions.Add("close");
        return m;
    }
    public static Menu FuelMenu(double planKg, double fullKg, double currentKg) {
        var m = new Menu { Id = "refuel", Title = "Refuel: " + Math.Round(currentKg) + " kg on board" };
        if (planKg > 0) { m.Options.Add("Fuel to the flight plan (" + Math.Round(planKg) + " kg)"); m.Actions.Add("refuel " + Math.Round(planKg)); }
        foreach (int pct in new[] { 50, 75, 100 }) { m.Options.Add("Fill to " + pct + "% (" + Math.Round(fullKg * pct / 100) + " kg)"); m.Actions.Add("refuel " + Math.Round(fullKg * pct / 100)); }
        m.Options.Add("Cancel"); m.Actions.Add("close");
        return m;
    }
    public static Menu BoardMenu(int planPax, int defaultPax) {
        var m = new Menu { Id = "board", Title = "Boarding" };
        if (planPax > 0) { m.Options.Add("Board the flight plan load (" + planPax + " passengers)"); m.Actions.Add("board " + planPax); }
        m.Options.Add("Board " + defaultPax + " passengers"); m.Actions.Add("board " + defaultPax);
        m.Options.Add("Cancel"); m.Actions.Add("close");
        return m;
    }
    public static Menu DeiceMenu() {
        var m = new Menu { Id = "deice", Title = "De-icing: select the fluid" };
        string[] f = { "Type I (heated, short holdover)", "Type II (thickened)", "Type III (regional aircraft)", "Type IV (longest holdover)" };
        for (int i = 0; i < 4; i++) { m.Options.Add(f[i]); m.Actions.Add("deice " + (i + 1)); }
        m.Options.Add("Cancel"); m.Actions.Add("close"); return m;
    }

    // ---------------- stands (SimConnect facility TAXI_PARKING) ----------------
    // NAME / SUFFIX use the SDK parking-name enum (the same numbering GSX publishes in FSDT_GSX_SetGate_*):
    // 0 none, 1 parking, 2-9 N..NW parking, 10 gate, 11 dock, 12-37 gate A..Z.
    public class Stand { public int name, suffix, type; public uint number; public double lat, lon, hdg, radius; }
    static readonly string[] Compass = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
    public static string StandName(int name, uint number, int suffix) {
        string b; if (name == 1) b = "Parking"; else if (name >= 2 && name <= 9) b = Compass[name - 2] + " Parking"; else if (name == 10) b = "Gate"; else if (name == 11) b = "Dock";
        else if (name >= 12 && name <= 37) b = "Gate " + (char)('A' + name - 12); else b = "Stand";
        string sfx = suffix >= 12 && suffix <= 37 ? ((char)('A' + suffix - 12)).ToString() : "";
        return b + " " + number + sfx;
    }
    // BIAS_X / BIAS_Z are metres east / north of the airport reference point.
    public static void StandPos(double aptLat, double aptLon, double biasX, double biasZ, out double lat, out double lon) {
        lat = aptLat + biasZ / EarthR / D2R; lon = aptLon + biasX / (EarthR * Math.Cos(aptLat * D2R)) / D2R;
    }
    public static double Metres(double la1, double lo1, double la2, double lo2) {
        double dy = (la2 - la1) * D2R * EarthR, dx = (lo2 - lo1) * D2R * EarthR * Math.Cos(la1 * D2R); return Math.Sqrt(dx * dx + dy * dy);
    }
    // Nearest stand whose circle (radius + margin) contains the aircraft; -1 when none.
    public static int NearestStand(List<Stand> st, double lat, double lon, double margin, out double dist) {
        int best = -1; dist = double.MaxValue;
        for (int i = 0; i < st.Count; i++) { double d = Metres(st[i].lat, st[i].lon, lat, lon); if (d <= st[i].radius + margin && d < dist) { dist = d; best = i; } }
        return best;
    }
    // Stand with hysteresis: keep the current stand while the aircraft stays inside radius + margin + hold_m (a jetway or tug nudge
    // must not 'leave' it); only switch to another stand when it is clearly closer. Returns the stand to report.
    public static int StandHold(List<Stand> st, int current, double lat, double lon, double margin, double holdM) {
        double d; int ns = NearestStand(st, lat, lon, margin, out d);
        if (current >= 0 && current < st.Count) { double dc = Metres(st[current].lat, st[current].lon, lat, lon);
            if (dc <= st[current].radius + margin + holdM && (ns < 0 || ns == current || d > dc - 5)) return current; }
        return ns;
    }
    // Gates first, then other parking; each group by name then number.
    public static List<int> StandOrder(List<Stand> st) {
        return Enumerable.Range(0, st.Count).OrderBy(i => st[i].name >= 10 ? 0 : 1).ThenBy(i => st[i].name).ThenBy(i => st[i].number).ThenBy(i => st[i].suffix).ToList();
    }
    public static Menu ParkMenu(List<Stand> st, List<int> order, int page, string icao) {
        var m = new Menu { Id = "park:" + page, Title = "Select parking position" + (string.IsNullOrEmpty(icao) ? "" : " - " + icao) };
        int per = 9, from = page * per;
        for (int k = from; k < Math.Min(order.Count, from + per); k++) { var s = st[order[k]]; m.Options.Add(StandName(s.name, s.number, s.suffix)); m.Actions.Add("park " + order[k]); }
        if (from + per < order.Count) { m.Options.Add("More parking positions"); m.Actions.Add("menu:park:" + (page + 1)); }
        else if (page > 0) { m.Options.Add("Back to the first page"); m.Actions.Add("menu:park:0"); }
        return m;
    }
    // The menu file: line 1 the title, then at most 10 options.
    public static string[] MenuLines(Menu m) { var l = new List<string> { m.Title }; l.AddRange(m.Options.Take(10)); return l.ToArray(); }
    public static string ChoiceAction(Menu m, int choice) { return m != null && choice >= 0 && choice < m.Actions.Count ? m.Actions[choice] : null; }
}
