// MooseNet Audio - Core Audio interop: endpoints, sessions, per-app volume, default device and per-app routing.
// No virtual driver: channels are groups of apps. Each app is routed (Windows' own per-app output setting, the same one
// Settings > Volume mixer uses) to its channel's output device, and its session volume = channel fader x mix x app trim.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace MooseNetAudio {
    enum EDataFlow { Render = 0, Capture = 1 }
    enum ERole { Console = 0, Multimedia = 1, Communications = 2 }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow flow, int mask, out IMMDeviceCollection devs);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice dev);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice dev);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IMMDevice dev); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 {
        [PreserveSig] int GetAudioSessionControl(IntPtr g, int f, out IntPtr c);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr g, int f, out IntPtr v);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, out IntPtr s); }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2 {
        [PreserveSig] int GetState(out int s);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string n);
        [PreserveSig] int SetDisplayName(string n, ref Guid g);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string p);
        [PreserveSig] int SetIconPath(string p, ref Guid g);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid c);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6F0EE24F1A8C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume {
        [PreserveSig] int SetMasterVolume(float v, ref Guid ctx); [PreserveSig] int GetMasterVolume(out float v);
        [PreserveSig] int SetMute(bool m, ref Guid ctx); [PreserveSig] int GetMute(out bool m);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float v); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr n); [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
        [PreserveSig] int GetChannelCount(out uint n); [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid g);
        [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid g); [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float v); [PreserveSig] int SetChannelVolumeLevel(uint c, float db, ref Guid g);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint c, float v, ref Guid g); [PreserveSig] int GetChannelVolumeLevel(uint c, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint c, out float v); [PreserveSig] int SetMute(bool m, ref Guid g); [PreserveSig] int GetMute(out bool m);
    }
    // undocumented but stable since Vista: set the system default endpoint (what Sound settings uses)
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigCo { }
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig {
        [PreserveSig] int GetMixFormat(string id, IntPtr f); [PreserveSig] int GetDeviceFormat(string id, bool def, IntPtr f); [PreserveSig] int ResetDeviceFormat(string id);
        [PreserveSig] int SetDeviceFormat(string id, IntPtr e, IntPtr m); [PreserveSig] int GetProcessingPeriod(string id, bool def, IntPtr a, IntPtr b);
        [PreserveSig] int SetProcessingPeriod(string id, IntPtr p); [PreserveSig] int GetShareMode(string id, IntPtr m); [PreserveSig] int SetShareMode(string id, IntPtr m);
        [PreserveSig] int GetPropertyValue(string id, IntPtr k, IntPtr v); [PreserveSig] int SetPropertyValue(string id, IntPtr k, IntPtr v);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, ERole role);
        [PreserveSig] int SetEndpointVisibility(string id, bool v);
    }
    // per-app output device (Settings > System > Sound > Volume mixer), Windows 10 21H2+ factory layout (as used by EarTrumpet)
    [Guid("ab3d4648-e242-459f-b02f-541c70306324"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    interface IAudioPolicyConfigFactory {
        int __a(); int __b(); int __c(); int __d(); int __e(); int __f(); int __g(); int __h(); int __i(); int __j();
        int __k(); int __l(); int __m(); int __n(); int __o(); int __p(); int __q(); int __r(); int __s();
        [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint pid, EDataFlow flow, ERole role, IntPtr deviceId);
        [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint pid, EDataFlow flow, ERole role, out IntPtr deviceId);
        [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
    }

    // ISimpleAudioVolume called through its vtable: on Windows 11 24H2 the session objects return E_NOINTERFACE to a
    // QueryInterface for ISimpleAudioVolume (even on the pointer GetSimpleAudioVolume hands back), so no RCW cast.
    class RawVolume {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetF(IntPtr t, float v, ref Guid g);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetF(IntPtr t, out float v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetM(IntPtr t, int m, ref Guid g);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetM(IntPtr t, out int m);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint Rel(IntPtr t);
        // IChannelAudioVolume (Windows 11 26H2 still exposes it on sessions): GetChannelCount 3, SetChannelVolume 4, GetChannelVolume 5, SetAllVolumes 6
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CountF(IntPtr t, out uint n);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetChF(IntPtr t, uint i, out float v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetAllF(IntPtr t, uint n, float[] v, ref Guid g);
        bool channel; CountF cnt; GetChF getCh; SetAllF setAll;
        public static RawVolume Channel(IntPtr ptr) { RawVolume r = new RawVolume(); r.channel = true; r.p = ptr; IntPtr vt = Marshal.ReadIntPtr(ptr);
            r.cnt = (CountF)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 3 * IntPtr.Size), typeof(CountF));
            r.getCh = (GetChF)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 5 * IntPtr.Size), typeof(GetChF));
            r.setAll = (SetAllF)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 6 * IntPtr.Size), typeof(SetAllF)); return r; }
        RawVolume() { }
        IntPtr p; SetF setV; GetF getV; SetM setM; GetM getM;
        public RawVolume(IntPtr ptr) { p = ptr; IntPtr vt = Marshal.ReadIntPtr(p);
            setV = (SetF)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 3 * IntPtr.Size), typeof(SetF)); getV = (GetF)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 4 * IntPtr.Size), typeof(GetF));
            setM = (SetM)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 5 * IntPtr.Size), typeof(SetM)); getM = (GetM)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt, 6 * IntPtr.Size), typeof(GetM)); }
        public int SetMasterVolume(float v, ref Guid g) { if (channel) { uint n; cnt(p, out n); if (n == 0) return 0; float[] a = new float[n]; for (int i = 0; i < n; i++) a[i] = v; return setAll(p, n, a, ref g); } return setV(p, v, ref g); }
        public int GetMasterVolume(out float v) { if (channel) return getCh(p, 0, out v); return getV(p, out v); }
        public int SetMute(bool m, ref Guid g) { if (channel) return 0; return setM(p, m ? 1 : 0, ref g); }   // channel mode: mute = volume 0 (engine)
        public int GetMute(out bool m) { if (channel) { m = false; return 0; } int i; int h = getM(p, out i); m = i != 0; return h; }
        ~RawVolume() { try { if (p != IntPtr.Zero) Marshal.Release(p); } catch (Exception) { } }
    }
    class Endpoint { public string Id, Name, Device; public EDataFlow Flow; }
    class Session { public uint Pid; public string Exe, Display, EndpointId; public RawVolume Vol; public IAudioMeterInformation Meter; public bool System; }

    static class Core {
        [DllImport("combase.dll")] static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string s, int len, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out uint len);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, [MarshalAs(UnmanagedType.IInspectable)] out object f);
        static IMMDeviceEnumerator en; static IAudioPolicyConfigFactory policy; static bool policyTried;
        public static string LastError = "", Diag = "";
        static IMMDeviceEnumerator En { get { if (en == null) en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); return en; } }

        public static List<Endpoint> Endpoints(EDataFlow flow) {
            List<Endpoint> l = new List<Endpoint>(); IMMDeviceCollection c; if (En.EnumAudioEndpoints(flow, 1, out c) != 0) return l;
            int n; c.GetCount(out n);
            for (int i = 0; i < n; i++) { IMMDevice d; c.Item(i, out d); string id; d.GetId(out id); Endpoint e = new Endpoint { Id = id, Flow = flow }; Names(e); l.Add(e); }
            return l;
        }
        static void Names(Endpoint e) {   // friendly names from the registry (avoids PROPVARIANT marshalling)
            try {
                string guid = e.Id.Substring(e.Id.LastIndexOf('.') + 1);
                string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + (e.Flow == EDataFlow.Render ? "Render" : "Capture") + @"\" + guid + @"\Properties";
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key)) {
                    if (k != null) { e.Name = k.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string; e.Device = k.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string; }
                }
            } catch (Exception) { }
            if (e.Name == null) e.Name = e.Id;
        }
        public static string DefaultId(EDataFlow flow, ERole role) { IMMDevice d; if (En.GetDefaultAudioEndpoint(flow, role, out d) != 0) return null; string id; d.GetId(out id); return id; }
        public static bool SetDefault(string id) {
            try { IPolicyConfig p = (IPolicyConfig)new PolicyConfigCo(); bool ok = true;
                foreach (ERole r in new[] { ERole.Console, ERole.Multimedia, ERole.Communications }) ok &= p.SetDefaultEndpoint(id, r) == 0; return ok; }
            catch (Exception e) { LastError = e.Message; return false; }
        }

        public static List<Session> Sessions() {
            List<Session> l = new List<Session>();
            foreach (Endpoint ep in Endpoints(EDataFlow.Render)) {
                try {
                    IMMDevice d; if (En.GetDevice(ep.Id, out d) != 0) continue;
                    Guid iid = typeof(IAudioSessionManager2).GUID; object o; int hr = d.Activate(ref iid, 1, IntPtr.Zero, out o);   // CLSCTX_INPROC_SERVER: 23 (ALL) can hand back a proxy without ISimpleAudioVolume if (hr != 0) { LastError = "activate 0x" + hr.ToString("X8"); continue; }
                    IAudioSessionManager2 m = (IAudioSessionManager2)o; IAudioSessionEnumerator se; if (m.GetSessionEnumerator(out se) != 0) continue;
                    int n; se.GetCount(out n);
                    for (int i = 0; i < n; i++) {
                        IntPtr raw; if (se.GetSession(i, out raw) != 0 || raw == IntPtr.Zero) continue;
                        // QI the raw session pointer before .NET wraps it (the wrapper's QI path refused ISimpleAudioVolume)
                        Guid svg = new Guid("87CE5498-68D6-44E5-9215-6F0EE24F1A8C"); IntPtr pvRaw; int rq = Marshal.QueryInterface(raw, ref svg, out pvRaw);
                        Guid c2g = typeof(IAudioSessionControl2).GUID; IntPtr c2; int cq = Marshal.QueryInterface(raw, ref c2g, out c2);
                        IAudioSessionControl2 s = cq == 0 ? (IAudioSessionControl2)Marshal.GetTypedObjectForIUnknown(c2, typeof(IAudioSessionControl2)) : null;
                        if (cq == 0) Marshal.Release(c2); Marshal.Release(raw);
                        if (s == null) { if (rq == 0) Marshal.Release(pvRaw); continue; }
                        int st; s.GetState(out st); if (st == 2) continue;   // expired
                        uint pid; s.GetProcessId(out pid); if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) continue; bool sys = s.IsSystemSoundsSession() == 0;
                        Session x = new Session { Pid = pid, EndpointId = ep.Id, System = sys };
                        // first a raw QI (works on older builds), then the session manager by grouping GUID, cross-process
                        IntPtr pv = pvRaw; int qh = rq;
                        RawVolume rv = null;
                        if (qh == 0 && pv != IntPtr.Zero) rv = new RawVolume(pv);
                        else { IntPtr u2 = Marshal.GetIUnknownForObject(s); Guid cg = new Guid("1C158861-B533-4B30-B1CF-E853E51C59B8"); IntPtr cp; int ch = Marshal.QueryInterface(u2, ref cg, out cp); Marshal.Release(u2); if (ch == 0) rv = RawVolume.Channel(cp); }
                        if (rv == null) { LastError = "no volume interface for " + ep.Name + " pid " + pid; Diag += "F "; continue; }
                        x.Vol = rv;
                        try { x.Meter = (IAudioMeterInformation)s; } catch (Exception) { }
                        string dn; s.GetDisplayName(out dn); x.Display = dn;
                        x.Exe = sys ? "System sounds" : ProcName(pid);
                        if (x.Exe != null) l.Add(x); Diag += "ok:" + x.Exe + " ";
                    }
                } catch (Exception e) { LastError = "sessions " + ep.Name + ": " + e.GetType().Name + " " + e.Message; }
            }
            return l;
        }
        static Dictionary<uint, string> pname = new Dictionary<uint, string>();
        public static string ProcName(uint pid) {
            string n; if (pname.TryGetValue(pid, out n)) return n;
            try { n = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant() + ".exe"; } catch (Exception) { n = null; }
            pname[pid] = n; return n;
        }

        // ---- per-app routing ----
        static IAudioPolicyConfigFactory Policy {
            get {
                if (policy != null || policyTried) return policy; policyTried = true;
                try {
                    IntPtr h; string cls = "Windows.Media.Internal.AudioPolicyConfig"; WindowsCreateString(cls, cls.Length, out h);
                    Guid iid = typeof(IAudioPolicyConfigFactory).GUID; object f; int hr = RoGetActivationFactory(h, ref iid, out f); WindowsDeleteString(h);
                    if (hr == 0) policy = (IAudioPolicyConfigFactory)f; else LastError = "policy factory hr 0x" + hr.ToString("X8");
                } catch (Exception e) { LastError = "policy factory: " + e.Message; }
                return policy;
            }
        }
        public static bool RoutingAvailable { get { return Policy != null; } }
        static string Full(string id, EDataFlow flow) { return @"\\?\SWD#MMDEVAPI#" + id + (flow == EDataFlow.Render ? "#{e6327cad-dcec-4949-ae8a-991e976a79d2}" : "#{2eef81be-33fa-4800-9670-1cd474972c3f}"); }
        public static string GetRoute(uint pid, EDataFlow flow) {
            IAudioPolicyConfigFactory p = Policy; if (p == null) return null;
            IntPtr h; if (p.GetPersistedDefaultAudioEndpoint(pid, flow, ERole.Multimedia, out h) != 0 || h == IntPtr.Zero) return null;
            uint len; string s = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h, out len), (int)len); WindowsDeleteString(h);
            int a = s.IndexOf("{0."); if (a < 0) return s; int b = s.IndexOf('#', a); return b > a ? s.Substring(a, b - a) : s.Substring(a);
        }
        public static bool SetRoute(uint pid, EDataFlow flow, string endpointId) {   // null/empty = follow the system default
            IAudioPolicyConfigFactory p = Policy; if (p == null) return false;
            IntPtr h = IntPtr.Zero; if (!string.IsNullOrEmpty(endpointId)) { string f = Full(endpointId, flow); WindowsCreateString(f, f.Length, out h); }
            int r1 = p.SetPersistedDefaultAudioEndpoint(pid, flow, ERole.Multimedia, h), r2 = p.SetPersistedDefaultAudioEndpoint(pid, flow, ERole.Console, h);
            if (h != IntPtr.Zero) WindowsDeleteString(h);
            if (r1 != 0) LastError = "route hr 0x" + r1.ToString("X8"); return r1 == 0 && r2 == 0;
        }

        public static IAudioEndpointVolume EndpointVolume(string id) {
            try { IMMDevice d; if (En.GetDevice(id, out d) != 0) return null; Guid iid = typeof(IAudioEndpointVolume).GUID; object o;
                  return d.Activate(ref iid, 23, IntPtr.Zero, out o) == 0 ? (IAudioEndpointVolume)o : null; } catch (Exception) { return null; }
        }
        public static float EndpointPeak(string id) {
            try { IMMDevice d; if (En.GetDevice(id, out d) != 0) return 0; Guid iid = typeof(IAudioMeterInformation).GUID; object o;
                  if (d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return 0; float v; ((IAudioMeterInformation)o).GetPeakValue(out v); return v; } catch (Exception) { return 0; }
        }
    }
}
