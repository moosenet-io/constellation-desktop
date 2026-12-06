// Codex-lane canvas effects register here (each a CanvasFx subclass in its own Fx*.cs file).
using System;
using System.Collections.Generic;
static class FxExtra {
    public static Dictionary<string, Func<CanvasFx>> All() {
        Dictionary<string, Func<CanvasFx>> d = new Dictionary<string, Func<CanvasFx>>();
        // d["jellyfish"] = delegate { return new FxJellyfish(); };
        return d;
    }
}
