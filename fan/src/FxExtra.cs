using System;
using System.Collections.Generic;

// Shared registry and small geometry helpers for the canvas effects.
static class FxExtra {
    public static Dictionary<string, Func<CanvasFx>> All() {
        Dictionary<string, Func<CanvasFx>> all = new Dictionary<string, Func<CanvasFx>>();
        all.Add("tide-jellies", delegate { return new FxTideJellies(); }); all.Add("lane-packets", delegate { return new FxLanePackets(); });
        all.Add("corner-conduits", delegate { return new FxCornerConduits(); }); all.Add("twin-vortex", delegate { return new FxTwinVortex(); });
        all.Add("slant-mist", delegate { return new FxSlantMist(); }); all.Add("cinder-lift", delegate { return new FxCinderLift(); });
        all.Add("sky-drift", delegate { return new FxSkyDrift(); }); all.Add("hex-relay", delegate { return new FxHexRelay(); });
        all.Add("climbing-worms", delegate { return new FxClimbingWorms(); }); all.Add("spark-branches", delegate { return new FxSparkBranches(); });
        all.Add("foam-run", delegate { return new FxFoamRun(); }); all.Add("orbit-flock", delegate { return new FxOrbitFlock(); });
        all.Add("opposing-bands", delegate { return new FxOpposingBands(); }); all.Add("bloom-rings", delegate { return new FxBloomRings(); });
        all.Add("ink-current", delegate { return new FxInkCurrent(); }); all.Add("ring-gateway", delegate { return new FxRingGateway(); });
        return all;
    }
}
static class FxMath {
    public static double Wrap(double v, double span) { v %= span; return v < 0 ? v + span : v; }
    public static void Half(int index, out double x, out double y) { x = index == 0 ? 80 : 240; y = 100; }
}
