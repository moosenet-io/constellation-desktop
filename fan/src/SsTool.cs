// SteelSeries direct-HID probe (no GG): list interfaces of every 1038 device; optional direct per-key test on the Apex.
// list | apex-test <hexKeyId> <RRGGBB> | raw <vid:pid> <mi> <feature|output> <hex bytes...>
using System;
using System.Collections.Generic;
using HidSharp;
static class SsTool {
    static string Hex(byte[] b, int n) { string s = ""; for (int i = 0; i < Math.Min(n, b.Length); i++) s += b[i].ToString("X2") + " "; return s; }
    static string Pn(HidDevice d) { try { return d.GetProductName(); } catch (Exception) { return "?"; } }
    static int Main(string[] a) {
        string m = a.Length > 0 ? a[0] : "list";
        List<HidDevice> devs = new List<HidDevice>(DeviceList.Local.GetHidDevices(0x1038));
        if (m == "list") {
            foreach (HidDevice d in devs) {
                int fl = -1, ol = -1, il = -1; string up = "";
                try { fl = d.GetMaxFeatureReportLength(); ol = d.GetMaxOutputReportLength(); il = d.GetMaxInputReportLength(); } catch (Exception) { }
                try { foreach (var item in d.GetReportDescriptor().DeviceItems) foreach (uint u in item.Usages.GetAllValues()) { up += (u >> 16).ToString("X4") + ":" + (u & 0xFFFF).ToString("X2") + " "; break; } } catch (Exception) { }
                string p = d.DevicePath.ToLowerInvariant(); int i = p.IndexOf("pid_"); string tag = i >= 0 ? p.Substring(i, Math.Min(26, p.Length - i)) : p;
                Console.WriteLine("{0:X4} {1,-28} feat {2,4} out {3,4} in {4,4}  usage {5} {6}", d.ProductID, tag, fl, ol, il, up, Pn(d));
            }
            return 0;
        }
        if (m == "apex-test") {   // legacy Apex direct: feature report [0][0x3A][count]{keyId,R,G,B}...
            byte key = (byte)Convert.ToInt32(a[1], 16); int c = Convert.ToInt32(a[2], 16);
            foreach (HidDevice d in devs) {
                if (d.ProductID != 0x1612) continue; int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { }
                if (fl < 600) continue;
                HidStream s; if (!d.TryOpen(out s)) { Console.WriteLine("open failed " + d.DevicePath); continue; }
                using (s) {
                    byte[] buf = new byte[fl]; buf[0] = 0; buf[1] = 0x3A; buf[2] = 1; buf[3] = key; buf[4] = (byte)(c >> 16); buf[5] = (byte)(c >> 8); buf[6] = (byte)c;
                    try { s.SetFeature(buf); Console.WriteLine("sent 0x3A key {0:X2} #{1:X6} on feat {2}", key, c, fl); } catch (Exception e) { Console.WriteLine("send failed: " + e.Message); }
                }
            }
            return 0;
        }
        if (m == "raw") {
            string[] vp = a[1].Split(':'); int pid = Convert.ToInt32(vp[1], 16); string mi = "mi_" + a[2]; bool feat = a[3] == "feature";
            byte[] bytes = new byte[a.Length - 4]; for (int i = 4; i < a.Length; i++) bytes[i - 4] = (byte)Convert.ToInt32(a[i], 16);
            foreach (HidDevice d in devs) {
                if (d.ProductID != pid || d.DevicePath.ToLowerInvariant().IndexOf(mi) < 0) continue;
                int len = 0; try { len = feat ? d.GetMaxFeatureReportLength() : d.GetMaxOutputReportLength(); } catch (Exception) { } if (len <= 0) continue;
                HidStream s; if (!d.TryOpen(out s)) { Console.WriteLine("open failed"); continue; }
                using (s) {
                    byte[] buf = new byte[len]; Array.Copy(bytes, buf, Math.Min(len, bytes.Length));
                    try { if (feat) s.SetFeature(buf); else s.Write(buf); Console.WriteLine("ok " + len + " " + d.DevicePath); } catch (Exception e) { Console.WriteLine("fail " + e.Message); }
                    try { s.ReadTimeout = 300; byte[] r = new byte[d.GetMaxInputReportLength()]; int n = s.Read(r); Console.WriteLine("reply " + Hex(r, Math.Min(n, 32))); } catch (Exception) { }
                }
                return 0;
            }
            Console.WriteLine("no matching interface"); return 1;
        }
        return 1;
    }
}
