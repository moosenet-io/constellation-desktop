// Stream Deck XL (0FD9:006C) experiments over HID, coexisting with the Elgato app.
// info | bright <0-100> | key <0-31> <RRGGBB> | listen <seconds>
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using HidSharp;
static class DeckTool {
    static HidStream Open(out HidDevice dev) {
        dev = null;
        foreach (HidDevice d in DeviceList.Local.GetHidDevices(0x0FD9)) { HidStream s; if (d.TryOpen(out s)) { dev = d; return s; } }
        return null;
    }
    static int Main(string[] a) {
        HidDevice dev; HidStream s = Open(out dev); if (s == null) { Console.WriteLine("no Stream Deck"); return 1; }
        using (s) {
            int fl = dev.GetMaxFeatureReportLength(), ol = dev.GetMaxOutputReportLength();
            string m = a.Length > 0 ? a[0] : "info";
            if (m == "info") {
                foreach (int id in new int[] { 0x05, 0x06 }) { try { byte[] r = new byte[fl]; r[0] = (byte)id; s.GetFeature(r); string t = ""; for (int i = 0; i < r.Length; i++) t += r[i] >= 32 && r[i] < 127 ? ((char)r[i]).ToString() : "."; Console.WriteLine("feature 0x{0:X2}: {1}", id, t); } catch (Exception e) { Console.WriteLine("feature 0x{0:X2}: {1}", id, e.Message); } }
                Console.WriteLine("feature len " + fl + ", output len " + ol + ", input len " + dev.GetMaxInputReportLength());
                return 0;
            }
            if (m == "bright") { byte[] r = new byte[fl]; r[0] = 0x03; r[1] = 0x08; r[2] = (byte)int.Parse(a[1]); s.SetFeature(r); Console.WriteLine("brightness " + a[1]); return 0; }
            if (m == "key") {
                int key = int.Parse(a[1]); int c = Convert.ToInt32(a[2].TrimStart('#'), 16);
                byte[] jpg;
                using (Bitmap b = new Bitmap(96, 96)) {
                    using (Graphics g = Graphics.FromImage(b)) {
                        g.Clear(Color.FromArgb(c >> 16, (c >> 8) & 255, c & 255));
                        using (Font f = new Font("Segoe UI", 20, FontStyle.Bold)) g.DrawString("MN", f, Brushes.White, 14, 26);
                    }
                    b.RotateFlip(RotateFlipType.Rotate180FlipNone);   // XL v1 shows images rotated 180
                    using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Jpeg); jpg = ms.ToArray(); }
                }
                int page = 0, sent = 0, payload = ol - 8;
                while (sent < jpg.Length) {
                    int n = Math.Min(payload, jpg.Length - sent); byte[] p = new byte[ol];
                    p[0] = 0x02; p[1] = 0x07; p[2] = (byte)key; p[3] = (byte)(sent + n >= jpg.Length ? 1 : 0); p[4] = (byte)(n & 255); p[5] = (byte)(n >> 8); p[6] = (byte)(page & 255); p[7] = (byte)(page >> 8);
                    Array.Copy(jpg, sent, p, 8, n); s.Write(p); sent += n; page++;
                }
                Console.WriteLine("key " + key + " image " + jpg.Length + " bytes in " + page + " pages"); return 0;
            }
            if (m == "listen") {
                s.ReadTimeout = 1000; DateTime end = DateTime.Now.AddSeconds(int.Parse(a[1])); byte[] r = new byte[dev.GetMaxInputReportLength()];
                while (DateTime.Now < end) { try { int n = s.Read(r); string keys = ""; for (int i = 4; i < Math.Min(n, 36); i++) if (r[i] != 0) keys += (i - 4) + " "; Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " pressed: " + keys); } catch (TimeoutException) { } }
                return 0;
            }
        }
        Console.WriteLine("usage: info | bright <n> | key <n> <RRGGBB> | listen <s>"); return 1;
    }
}
