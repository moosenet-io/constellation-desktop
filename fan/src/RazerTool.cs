// Razer Tartarus Pro (1532:0244) protocol probe over HID, read-only unless a mode is given.
// info : list interfaces, query firmware / serial / device mode on every 91-byte feature interface (tid 1F, 3F, FF)
// listen <s> : print raw input reports from every interface (press pad keys while it runs)
using System;
using System.Collections.Generic;
using System.Threading;
using HidSharp;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
static class W {
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string n, uint acc, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
}
static class RazerTool {
    static byte[] Pkt(byte tid, byte cls, byte id, byte size, params byte[] args) {
        byte[] p = new byte[91]; p[0] = 0; p[2] = tid; p[6] = size; p[7] = cls; p[8] = id;
        for (int i = 0; i < args.Length; i++) p[9 + i] = args[i];
        byte c = 0; for (int i = 3; i < 89; i++) c ^= p[i]; p[89] = c; return p;
    }
    static string Hex(byte[] b, int from, int n) { string s = ""; for (int i = from; i < Math.Min(b.Length, from + n); i++) s += b[i].ToString("X2") + " "; return s; }
    static int Main(string[] a) {
        string m = a.Length > 0 ? a[0] : "info";
        List<HidDevice> devs = new List<HidDevice>(DeviceList.Local.GetHidDevices(0x1532, 0x0244));
        if (m == "info") {
            foreach (HidDevice d in devs) {
                int fl = 0, il = 0; try { fl = d.GetMaxFeatureReportLength(); il = d.GetMaxInputReportLength(); } catch (Exception) { }
                Console.WriteLine("{0}  feat {1} in {2}", d.DevicePath, fl, il);
                if (fl < 91) continue;
                SafeFileHandle h = W.CreateFile(d.DevicePath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) { Console.WriteLine("   CreateFile(0) failed " + Marshal.GetLastWin32Error()); continue; }
                using (h) foreach (byte tid in new byte[] { 0x1F, 0x3F, 0xFF }) {
                    foreach (byte[] q in new byte[][] { new byte[] { 0x00, 0x81, 0x02 }, new byte[] { 0x00, 0x82, 0x16 }, new byte[] { 0x00, 0x84, 0x02 } }) {
                        byte[] pk = Pkt(tid, q[0], q[1], q[2]);
                        bool ok = W.HidD_SetFeature(h, pk, 91); int e1 = Marshal.GetLastWin32Error(); Thread.Sleep(60);
                        byte[] r = new byte[91]; bool ok2 = W.HidD_GetFeature(h, r, 91); int e2 = Marshal.GetLastWin32Error();
                        Console.WriteLine("   tid {0:X2} cmd {1:X2}{2:X2}: set {3}/{4} get {5}/{6} | {7}", tid, q[0], q[1], ok, e1, ok2, e2, Hex(r, 1, 30));
                    }
                }
            }
            return 0;
        }
        if (m == "listen") {
            int secs = int.Parse(a[1]); DateTime end = DateTime.Now.AddSeconds(secs);
            List<Thread> ts = new List<Thread>();
            foreach (HidDevice d0 in devs) {
                HidDevice d = d0; int il = 0; try { il = d.GetMaxInputReportLength(); } catch (Exception) { }
                if (il <= 0) continue;
                HidStream s; if (!d.TryOpen(out s)) { Console.WriteLine("open failed " + d.DevicePath); continue; }
                string tag = d.DevicePath.Substring(Math.Max(0, d.DevicePath.IndexOf("mi_"))); tag = tag.Substring(0, Math.Min(tag.Length, 16));
                Thread t = new Thread(delegate () {
                    s.ReadTimeout = 500; byte[] r = new byte[il];
                    while (DateTime.Now < end) { try { int n = s.Read(r); lock (typeof(RazerTool)) Console.WriteLine("{0} {1} [{2}] {3}", DateTime.Now.ToString("HH:mm:ss.fff"), tag, n, Hex(r, 0, Math.Min(n, 24))); } catch (TimeoutException) { } catch (Exception e) { Console.WriteLine(tag + " " + e.Message); break; } }
                    s.Dispose();
                });
                t.Start(); ts.Add(t);
            }
            foreach (Thread t in ts) t.Join(); return 0;
        }
        if (m == "mode") {   // mode <00|03> : device mode (00 normal, 03 driver)
            byte md = (byte)Convert.ToInt32(a[1], 16);
            foreach (HidDevice d in devs) {
                int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { } if (fl < 91) continue;
                using (SafeFileHandle h = W.CreateFile(d.DevicePath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
                    W.HidD_SetFeature(h, Pkt(0x1F, 0x00, 0x04, 0x02, md, 0x00), 91); Thread.Sleep(80);
                    byte[] r = new byte[91]; W.HidD_GetFeature(h, r, 91); Console.WriteLine("set mode {0:X2}: status {1:X2}", md, r[1]);
                    W.HidD_SetFeature(h, Pkt(0x1F, 0x00, 0x84, 0x02), 91); Thread.Sleep(80); W.HidD_GetFeature(h, r, 91); Console.WriteLine("mode now {0:X2}", r[9]);
                }
            }
            return 0;
        }
        if (m == "fwmap") {   // read-only: onboard assignments. fwmap <profile> [mode 0|1]
            byte prof = (byte)int.Parse(a.Length > 1 ? a[1] : "1"), md = (byte)int.Parse(a.Length > 2 ? a[2] : "0");
            foreach (HidDevice d in devs) {
                int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { } if (fl < 91) continue;
                using (SafeFileHandle h = W.CreateFile(d.DevicePath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
                    Func<byte, byte, byte, byte[], byte[]> q = delegate (byte cls, byte id, byte size, byte[] args) {
                        byte[] pk = Pkt(0x1F, cls, id, size, args); W.HidD_SetFeature(h, pk, 91); byte[] r = new byte[91];
                        for (int t = 0; t < 20; t++) { Thread.Sleep(4); W.HidD_GetFeature(h, r, 91); if (r[1] != 0x01) break; } return r; };
                    byte[] x = q(0x02, 0xB6, 0x02, new byte[0]); Console.WriteLine("active keymap: status {0:X2} | {1}", x[1], Hex(x, 9, 4));
                    x = q(0x02, 0xB7, 0x01, new byte[0]); Console.WriteLine("obm target keymap: status {0:X2} | {1}", x[1], Hex(x, 9, 4));
                    x = q(0x02, 0xB2, 0x01, new byte[0]); Console.WriteLine("num keymaps: status {0:X2} | {1}", x[1], Hex(x, 9, 4));
                    for (int fw = 1; fw <= 140; fw++) {
                        x = q(0x02, 0x8D, 0x50, new byte[] { prof, (byte)fw, md });
                        byte[] y = q(0x02, 0x92, 0x50, new byte[] { prof, (byte)fw, md });
                        bool a1 = x[1] == 0x02 && (x[12] != 0 || x[13] != 0), a2 = y[1] == 0x02 && (y[14] != 0 || y[15] != 0 || y[12] != 0);
                        if (a1 || a2) Console.WriteLine("fw {0,3}: key[{1:X2}] {2} | analog[{3:X2}] {4}", fw, x[1], Hex(x, 9, 10), y[1], Hex(y, 9, 12));
                    }
                }
            }
            return 0;
        }
        if (m == "raw") {   // raw <class> <id> <size> [args hex...] : one query, prints status + 24 data bytes
            byte cls = (byte)Convert.ToInt32(a[1], 16), id = (byte)Convert.ToInt32(a[2], 16), size = (byte)Convert.ToInt32(a[3], 16);
            byte[] args = new byte[a.Length - 4]; for (int i = 4; i < a.Length; i++) args[i - 4] = (byte)Convert.ToInt32(a[i], 16);
            foreach (HidDevice d in devs) {
                int fl = 0; try { fl = d.GetMaxFeatureReportLength(); } catch (Exception) { } if (fl < 91) continue;
                using (SafeFileHandle h = W.CreateFile(d.DevicePath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
                    byte tidv = (byte)Convert.ToInt32(Environment.GetEnvironmentVariable("RZ_TID") ?? "1F", 16); W.HidD_SetFeature(h, Pkt(tidv, cls, id, size, args), 91); byte[] r = new byte[91];
                    for (int t = 0; t < 20; t++) { Thread.Sleep(5); W.HidD_GetFeature(h, r, 91); if (r[1] != 0x01) break; }
                    Console.WriteLine("{0:X2}/{1:X2} {2}: status {3:X2} size {4:X2} | {5}", cls, id, Hex(args, 0, args.Length), r[1], r[6], Hex(r, 9, 24));
                }
            }
            return 0;
        }
        Console.WriteLine("usage: info | listen <s> | mode <00|03> | fwmap <profile> [mode] | raw <cls> <id> <size> [args]"); return 1;
    }
}
