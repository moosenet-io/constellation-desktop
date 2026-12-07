// MooseNet Input - Tartarus thumbstick / thumb button / scroll wheel remapping.
// These three still reach Windows as ordinary arrows, Left Alt and mouse wheel, identical to the main keyboard/mouse.
// Low-level hooks see the event first but not the device; Raw Input knows the device. So for an event the active profile
// remaps, the hook holds it, Raw Input says which device sent it, and then: pad -> run the profile action; anything
// else -> release the held event unchanged (re-sent within a few ms). Events the profile does not remap are never touched.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class PadHook {
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint tid);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WNDCLASS { public uint style; public WndProc proc; public int cls, wnd; public IntPtr inst, icon, cursor, bg; public string menu, name; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint a, uint b, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint tid, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr f);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [StructLayout(LayoutKind.Sequential)] struct RID { public ushort page, usage; public uint flags; public IntPtr target; }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RID[] d, uint n, uint sz);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint size, uint hdr);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, StringBuilder data, ref uint size);
    [StructLayout(LayoutKind.Sequential)] struct KBD { public uint vk, scan, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MSL { public int x, y; public uint data, flags, time; public IntPtr extra; }

    // a held event: kind 0 = key (vk, up), 1 = wheel (delta), 2 = middle button (up)
    class Held { public int Kind; public uint Vk; public bool Up; public int Delta; public uint Scan, KFlags; public DateTime At; public bool Done; }
    static readonly List<Held> held = new List<Held>();
    static IntPtr kbHook, msHook, hwnd; static HookProc kbProc, msProc; static WndProc wndProc; static uint tid;
    static Dictionary<IntPtr, bool> isPad = new Dictionary<IntPtr, bool>();
    public static volatile bool HyperHeld;
    public static Func<Profile> Current; public static Func<bool> HyperLayer; public static Action<string> Log;
    static HashSet<string> downHeld = new HashSet<string>();   // pad inputs currently held down (to release the right action)
    static Dictionary<string, Act> downAct = new Dictionary<string, Act>();

    static string StickName(uint vk) { return vk == 0x26 ? "stick_up" : vk == 0x28 ? "stick_down" : vk == 0x25 ? "stick_left" : vk == 0x27 ? "stick_right" : vk == 0xA4 ? "thumb" : null; }
    static bool Wants(string name) { Profile p = Current(); if (p == null || p.AntiCheat) return false; return p.Extra(name, HyperLayer()) != null || p.Extra(name, false) != null; }

    // Two threads: the low-level hooks run on their own Highest-priority thread and only ever hold or pass an event
    // (Windows makes every mouse/keyboard event wait for LL hooks, so they must never wait on raw-input work);
    // raw input (which device sent it) and the decisions run on a second thread with a 10 ms timer.
    static uint hookTid; static readonly List<RawEv> recent = new List<RawEv>();
    class RawEv { public int Kind; public uint Vk; public bool Up; public int Sign; public bool Pad; public DateTime At; }
    public static void Start() {
        Thread t = new Thread(Run); t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Priority = ThreadPriority.AboveNormal; t.Start();
        Thread h = new Thread(RunHooks); h.IsBackground = true; h.Priority = ThreadPriority.Highest; h.Start();
    }
    public static void Stop() { if (hookTid != 0) PostThreadMessage(hookTid, 0x0012, IntPtr.Zero, IntPtr.Zero); if (tid != 0) PostThreadMessage(tid, 0x0012, IntPtr.Zero, IntPtr.Zero); }
    static void RunHooks() {
        hookTid = GetCurrentThreadId(); kbProc = KbHook; msProc = MsHook;
        kbHook = SetWindowsHookEx(13, kbProc, GetModuleHandle(null), 0); msHook = SetWindowsHookEx(14, msProc, GetModuleHandle(null), 0);
        Log("hook: started (kb " + (kbHook != IntPtr.Zero) + ", mouse " + (msHook != IntPtr.Zero) + ", own thread)");
        MSG m; while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
        UnhookWindowsHookEx(kbHook); UnhookWindowsHookEx(msHook);
    }

    static void Run() {
        tid = GetCurrentThreadId(); wndProc = Wnd;
        WNDCLASS wc = new WNDCLASS(); wc.proc = wndProc; wc.name = "MooseNetPadHook"; wc.inst = GetModuleHandle(null); RegisterClass(ref wc);
        hwnd = CreateWindowEx(0, "MooseNetPadHook", "MooseNetPadHook", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, wc.inst, IntPtr.Zero);
        RID[] r = { new RID { page = 1, usage = 6, flags = 0x100, target = hwnd }, new RID { page = 1, usage = 2, flags = 0x100, target = hwnd } };
        if (!RegisterRawInputDevices(r, 2, (uint)Marshal.SizeOf(typeof(RID)))) Log("hook: raw input registration failed");
        SetTimer(hwnd, (IntPtr)1, 10, IntPtr.Zero);
        MSG m; while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
        FlushAll(); Log("hook: stopped");
    }

    static IntPtr KbHook(int code, IntPtr w, IntPtr l) {
        if (code >= 0) {
            KBD k = (KBD)Marshal.PtrToStructure(l, typeof(KBD));
            bool injected = (k.flags & 0x10) != 0; string name = StickName(k.vk);
            if (!injected && name != null && Wants(name)) {
                Held h = new Held { Kind = 0, Vk = k.vk, Up = (k.flags & 0x80) != 0, Scan = k.scan, KFlags = k.flags, At = DateTime.UtcNow };
                lock (held) held.Add(h); PostMessage(hwnd, 0x8001, IntPtr.Zero, IntPtr.Zero); return (IntPtr)1;   // hold it; the raw-input thread decides within ~10 ms
            }
        }
        return CallNextHookEx(kbHook, code, w, l);
    }
    static IntPtr MsHook(int code, IntPtr w, IntPtr l) {
        int mm = w.ToInt32();
        if (mm != 0x020A && mm != 0x0207 && mm != 0x0208) return CallNextHookEx(msHook, code, w, l);   // movement/buttons: pass straight through
        if (code >= 0) {
            MSL s = (MSL)Marshal.PtrToStructure(l, typeof(MSL)); int msg = w.ToInt32(); bool injected = (s.flags & 1) != 0;
            if (!injected) {
                if (msg == 0x020A) { int delta = (short)(s.data >> 16); string name = delta > 0 ? "wheel_up" : "wheel_down";
                    if (Wants(name)) { lock (held) held.Add(new Held { Kind = 1, Delta = delta, At = DateTime.UtcNow }); PostMessage(hwnd, 0x8001, IntPtr.Zero, IntPtr.Zero); return (IntPtr)1; } }
                else if ((msg == 0x0207 || msg == 0x0208) && Wants("wheel_click")) { lock (held) held.Add(new Held { Kind = 2, Up = msg == 0x0208, At = DateTime.UtcNow }); PostMessage(hwnd, 0x8001, IntPtr.Zero, IntPtr.Zero); return (IntPtr)1; }
            }
        }
        return CallNextHookEx(msHook, code, w, l);
    }

    static IntPtr Wnd(IntPtr h, uint m, IntPtr w, IntPtr l) {
        if (m == 0x00FF) { Raw(l); return IntPtr.Zero; }
        if (m == 0x0113 || m == 0x8001) { Expire(); return IntPtr.Zero; }
        return DefWindowProc(h, m, w, l);
    }
    static bool PadDevice(IntPtr dev) {
        bool v; if (isPad.TryGetValue(dev, out v)) return v;
        uint n = 512; StringBuilder sb = new StringBuilder(512); GetRawInputDeviceInfo(dev, 0x20000007, sb, ref n);
        v = sb.ToString().ToUpperInvariant().Contains("VID_1532&PID_0244"); isPad[dev] = v; return v;
    }
    static void Raw(IntPtr lp) {
        uint size = 0; int hs = IntPtr.Size == 8 ? 24 : 16; GetRawInputData(lp, 0x10000003, null, ref size, (uint)hs);
        if (size == 0) return; if (rawBuf.Length < size) rawBuf = new byte[size]; byte[] b = rawBuf; GetRawInputData(lp, 0x10000003, b, ref size, (uint)hs);
        uint ty = BitConverter.ToUInt32(b, 0); if (ty == 0 && BitConverter.ToUInt16(b, hs + 4) == 0) return;   // plain mouse movement: nothing to decide
        uint type = BitConverter.ToUInt32(b, 0); IntPtr dev = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(b, 8) : (IntPtr)BitConverter.ToInt32(b, 8);
        bool pad = dev != IntPtr.Zero && PadDevice(dev);
        lock (held) {
            if (type == 1) {
                ushort fl = BitConverter.ToUInt16(b, hs + 2), vk = BitConverter.ToUInt16(b, hs + 6); bool up = (fl & 1) != 0;
                if (vk == 0x12) vk = 0xA4;   // raw input reports generic VK_MENU
                bool hit = false; foreach (Held h in held) if (!h.Done && h.Kind == 0 && h.Vk == vk && h.Up == up) { Decide(h, pad); hit = true; break; }
                if (!hit && StickName(vk) != null) recent.Add(new RawEv { Kind = 0, Vk = vk, Up = up, Pad = pad, At = DateTime.UtcNow });
            } else if (type == 0) {
                ushort bf = BitConverter.ToUInt16(b, hs + 4); short wd = BitConverter.ToInt16(b, hs + 6);
                if ((bf & 0x0400) != 0) { bool hit = false; foreach (Held h in held) if (!h.Done && h.Kind == 1 && Math.Sign(h.Delta) == Math.Sign(wd)) { Decide(h, pad); hit = true; break; }
                    if (!hit) recent.Add(new RawEv { Kind = 1, Sign = Math.Sign(wd), Pad = pad, At = DateTime.UtcNow }); }
                if ((bf & 0x0010) != 0 || (bf & 0x0020) != 0) { bool up = (bf & 0x0020) != 0; bool hit = false; foreach (Held h in held) if (!h.Done && h.Kind == 2 && h.Up == up) { Decide(h, pad); hit = true; break; }
                    if (!hit) recent.Add(new RawEv { Kind = 2, Up = up, Pad = pad, At = DateTime.UtcNow }); }
            }
            held.RemoveAll(x => x.Done);
        }
    }
    static byte[] rawBuf = new byte[64];
    static void Expire() { lock (held) {
        foreach (Held h in held) { if (h.Done) continue;
            RawEv r = recent.Find(x => x.Kind == h.Kind && (h.Kind == 0 ? x.Vk == h.Vk && x.Up == h.Up : h.Kind == 1 ? x.Sign == Math.Sign(h.Delta) : x.Up == h.Up));
            if (r != null) { recent.Remove(r); Decide(h, r.Pad); } else if ((DateTime.UtcNow - h.At).TotalMilliseconds > 40) Decide(h, false); }
        held.RemoveAll(x => x.Done); recent.RemoveAll(x => (DateTime.UtcNow - x.At).TotalMilliseconds > 150); } }
    static void FlushAll() { lock (held) { foreach (Held h in held) if (!h.Done) Decide(h, false); held.Clear(); } }

    static void Decide(Held h, bool pad) {
        h.Done = true;
        if (!pad) { Replay(h); return; }
        Profile p = Current(); bool hyper = HyperLayer();
        string name = h.Kind == 1 ? (h.Delta > 0 ? "wheel_up" : "wheel_down") : h.Kind == 2 ? "wheel_click" : StickName(h.Vk);
        if (h.Kind == 1) { Act a = p.Extra(name, hyper); if (a == null) { Replay(h); return; } Fire(a, true); Fire(a, false); return; }
        if (!h.Up) {
            if (downHeld.Contains(name)) return;   // auto-repeat of a held input
            Act a = p.Extra(name, hyper); if (a == null) { Replay(h); return; }
            downHeld.Add(name); downAct[name] = a; Fire(a, true);
        } else {
            Act a; if (!downAct.TryGetValue(name, out a)) { Replay(h); return; }
            downHeld.Remove(name); downAct.Remove(name); Fire(a, false);
        }
    }
    static void Fire(Act a, bool down) {
        if (a.Special == "hypershift") { HyperHeld = down; return; }
        if (a.Special == "none") return;
        if (a.Macro != null) { if (down) PadEngine.Macro(a.Macro); return; }
        Out.Press(a, down);
    }
    static void Replay(Held h) {   // send the held event on unchanged (it is now marked injected, so the hook lets it pass)
        if (h.Kind == 1) { Out.Wheel(h.Delta); return; }
        if (h.Kind == 2) { Out.Key(4, !h.Up); return; }
        PadWin.INPUT[] i = new PadWin.INPUT[1]; i[0].type = 1; i[0].ki.wVk = (ushort)h.Vk; i[0].ki.wScan = (ushort)h.Scan;
        i[0].ki.dwFlags = (h.Up ? 2u : 0u) | ((h.KFlags & 1) != 0 ? 1u : 0u);
        PadWin.SendInput(1, i, Marshal.SizeOf(typeof(PadWin.INPUT)));
    }
}
