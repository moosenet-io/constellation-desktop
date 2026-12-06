// Gigabyte IT5711 diagnostics. config: read the controller's config table (read-only). zone <id hex> <RRGGBB> [order]: one static zone + commit.
using System;
using HidSharp;
static class GbTool {
    static int Main(string[] a) {
        HidStream s = null; int len = 0;
        foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x048D, 0x5711)) {
            if (d.DevicePath.ToLowerInvariant().IndexOf("mi_01") < 0) continue;
            int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { }
            if (fl < 64) continue; HidStream st; if (d.TryOpen(out st)) { s = st; len = fl; break; }
        }
        if (s == null) { Console.WriteLine("controller not found"); return 1; }
        using (s) {
            if (a.Length == 0 || a[0] == "config") {
                byte[] q = new byte[len]; q[0] = 0xCC; q[1] = 0x60; s.SetFeature(q);
                byte[] r = new byte[len]; r[0] = 0xCC; s.GetFeature(r);
                for (int i = 0; i < r.Length; i += 16) { Console.Write("{0:X2}: ", i); for (int j = i; j < Math.Min(i + 16, r.Length); j++) Console.Write("{0:X2} ", r[j]); Console.WriteLine(); }
                string desc = ""; for (int i = 12; i < 40 && i < r.Length; i++) desc += r[i] >= 32 && r[i] < 127 ? ((char)r[i]).ToString() : ".";
                Console.WriteLine("fw {0}.{1}.{2}.{3} desc '{4}'", r[4], r[5], r[6], r[7], desc);
                return 0;
            }
            if (a[0] == "zone" && a.Length >= 3) {
                int z = Convert.ToInt32(a[1], 16); int c = Convert.ToInt32(a[2].TrimStart('#'), 16); string order = a.Length > 3 ? a[3] : "BGR";
                byte R = (byte)(c >> 16), G = (byte)(c >> 8), B = (byte)c;
                byte[] p = new byte[len]; p[0] = 0xCC; p[1] = (byte)z; int sh = Math.Abs(0x20 - z); p[2] = (byte)(sh < 8 ? 1 << sh : 0);
                p[3] = (byte)(z == 0x91 ? 2 : z == 0x92 ? 4 : z == 0x90 ? 1 : 0); p[0x0B] = 1; p[0x0C] = 0x5A;
                byte[] col = order == "RGB" ? new byte[] { R, G, B } : order == "GRB" ? new byte[] { G, R, B } : new byte[] { B, G, R };
                p[0x0E] = col[0]; p[0x0F] = col[1]; p[0x10] = col[2];
                s.SetFeature(p);
                byte[] cm = new byte[len]; cm[0] = 0xCC; cm[1] = 0x28; cm[2] = 0xFF; cm[3] = 0x07; s.SetFeature(cm);
                Console.WriteLine("zone 0x{0:X2} -> {1} ({2}) committed", z, a[2], order); return 0;
            }
        }
        Console.WriteLine("usage: config | zone <id> <RRGGBB> [BGR|RGB|GRB]"); return 1;
    }
}
