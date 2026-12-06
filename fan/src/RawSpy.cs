// Raw Input listener: shows which physical device each key / mouse / HID event comes from (read-only, nothing blocked).
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
class RawSpy : Form {
    [StructLayout(LayoutKind.Sequential)] struct RID { public ushort page, usage; public uint flags; public IntPtr target; }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RID[] d, uint n, uint sz);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint size, uint hdr);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, StringBuilder data, ref uint size);
    static int secs;
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        RID[] r = { new RID { page = 1, usage = 6, flags = 0x100, target = Handle }, new RID { page = 1, usage = 2, flags = 0x100, target = Handle },
                    new RID { page = 1, usage = 4, flags = 0x100, target = Handle }, new RID { page = 1, usage = 5, flags = 0x100, target = Handle },
                    new RID { page = 0x0C, usage = 1, flags = 0x100, target = Handle } };
        Console.WriteLine("register " + RegisterRawInputDevices(r, (uint)r.Length, (uint)Marshal.SizeOf(typeof(RID))));
        Timer t = new Timer(); t.Interval = secs * 1000; t.Tick += delegate { Application.Exit(); }; t.Start();
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x00FF) {
            uint size = 0; int hs = IntPtr.Size == 8 ? 24 : 16; GetRawInputData(m.LParam, 0x10000003, null, ref size, (uint)hs);
            byte[] b = new byte[size]; GetRawInputData(m.LParam, 0x10000003, b, ref size, (uint)hs);
            uint type = BitConverter.ToUInt32(b, 0); IntPtr dev = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(b, 8) : (IntPtr)BitConverter.ToInt32(b, 8);
            uint n = 512; StringBuilder sb = new StringBuilder(512); GetRawInputDeviceInfo(dev, 0x20000007, sb, ref n);
            string name = sb.ToString(); int i = name.IndexOf("VID_", StringComparison.OrdinalIgnoreCase); string tag = i >= 0 ? name.Substring(i, Math.Min(32, name.Length - i)) : (dev == IntPtr.Zero ? "(injected/none)" : name);
            string d;
            if (type == 1) { ushort make = BitConverter.ToUInt16(b, hs), fl = BitConverter.ToUInt16(b, hs + 2), vk = BitConverter.ToUInt16(b, hs + 6); d = string.Format("KEY make {0:X2} vk {1:X2} {2}", make, vk, (fl & 1) != 0 ? "up" : "down"); }
            else if (type == 0) { ushort bf = BitConverter.ToUInt16(b, hs + 4); short wheel = BitConverter.ToInt16(b, hs + 6); int x = BitConverter.ToInt32(b, hs + 12), y = BitConverter.ToInt32(b, hs + 16); if (bf == 0 && x == 0 && y == 0) return; d = string.Format("MOUSE btn {0:X4} wheel {1} dx {2} dy {3}", bf, wheel, x, y); }
            else { uint sz = BitConverter.ToUInt32(b, hs), cnt = BitConverter.ToUInt32(b, hs + 4); StringBuilder h = new StringBuilder(); for (int k = hs + 8; k < Math.Min(b.Length, hs + 8 + sz * cnt); k++) h.Append(b[k].ToString("X2")).Append(' '); d = "HID " + h; }
            Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + tag + " " + d);
        }
        base.WndProc(ref m);
    }
    [STAThread] static void Main(string[] a) { secs = a.Length > 0 ? int.Parse(a[0]) : 20; RawSpy f = new RawSpy(); f.ShowInTaskbar = false; f.WindowState = FormWindowState.Minimized; f.Opacity = 0; Application.Run(f); }
}
