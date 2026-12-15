// Temporary legacy-ingress guard. No native action on type load. The worker,
// not a PowerShell runspace, acquires AND releases the thread-affine mutex.
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

public sealed class ApertureLegacyOpsLease : IDisposable {
    public enum Owner { Go, Rust, Unavailable }
    public enum Resource { Ops, Tdarr }
    readonly ManualResetEvent ready=new ManualResetEvent(false),release=new ManualResetEvent(false);
    readonly Thread worker;
    volatile bool held;
    volatile bool disposed;
    public bool Acquired { get { return held; } }
    [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
    public static bool SupportedSession(int session,uint console,bool elevated) { return session>0 && (uint)session==console && !elevated; }
    static bool SupportedHost() {
        try { return SupportedSession(Process.GetCurrentProcess().SessionId,WTSGetActiveConsoleSessionId(),new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)); }
        catch { return false; }
    }
    public static Owner ParseOwner(string text) { return ParseOwner(text,Resource.Ops); }
    public static Owner ParseOwner(string text,Resource resource) {
        if(resource!=Resource.Ops && resource!=Resource.Tdarr)return Owner.Unavailable;
        string key=resource==Resource.Ops?"owner.ops":"owner.tdarr";
        if(text==null||text.Length>65536)return Owner.Unavailable;
        text=text.TrimStart('\uFEFF');int count=0;string value="";
        foreach(string raw in text.Split('\n')) { string line=raw.Trim();if(line.StartsWith("#")||line.StartsWith(";"))continue;int i=line.IndexOf('=');if(i<0){if(line.StartsWith(key,StringComparison.Ordinal))return Owner.Unavailable;continue;}string left=line.Substring(0,i).Trim();if(left!=key){if(left.StartsWith(key,StringComparison.Ordinal))return Owner.Unavailable;continue;}count++;value=line.Substring(i+1).Trim(); }
        return count==0?Owner.Go:count==1&&value=="go"?Owner.Go:count==1&&value=="rust"?Owner.Rust:Owner.Unavailable;
    }
    public static Owner ReadOwner(string control) { return ReadOwner(control,Resource.Ops); }
    public static Owner ReadOwner(string control,Resource resource) {
        if(resource!=Resource.Ops && resource!=Resource.Tdarr)return Owner.Unavailable;
        try {
            using(var f=new FileStream(Path.Combine(control,"aperture.ini"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                if(f.Length>65536)return Owner.Unavailable;byte[] b=new byte[65537];int n=0,k;
                while(n<b.Length&&(k=f.Read(b,n,b.Length-n))>0)n+=k;
                if(n>65536)return Owner.Unavailable;return ParseOwner(new UTF8Encoding(false,true).GetString(b,0,n),resource);
            }
        } catch(FileNotFoundException){return Owner.Go;} catch(DirectoryNotFoundException){return Owner.Go;} catch{return Owner.Unavailable;}
    }
    public static bool LegacyStartAllowed(Owner owner,bool acquired,bool supportedSession) { return acquired && supportedSession && owner==Owner.Go; }
    public ApertureLegacyOpsLease(string control) : this(control,Resource.Ops) {}
    public ApertureLegacyOpsLease(string control,Resource resource) {
        worker=new Thread(()=>{
            Mutex mutex=null;bool mine=false;
            try {
                if((resource!=Resource.Ops && resource!=Resource.Tdarr)||!SupportedHost())return;
                mutex=new Mutex(false,resource==Resource.Ops?@"Local\MooseNetOpsOwnerV1":@"Local\MooseNetTdarrOwnerV1");
                try{mine=mutex.WaitOne(5000);}catch(AbandonedMutexException){mine=true;}
                if(!mine||ReadOwner(control,resource)!=Owner.Go)return;
                held=true;ready.Set();release.WaitOne();
            } catch { }
            finally {
                held=false;
                if(mine && mutex!=null)mutex.ReleaseMutex();
                if(mutex!=null)mutex.Dispose();
                ready.Set();
            }
        });
        worker.IsBackground=true;worker.Name="legacy-ops-owner-lease";worker.Start();
        if(!ready.WaitOne(6000)){release.Set();worker.Join();}
    }
    public void Dispose() {
        if(disposed)return;disposed=true;release.Set();worker.Join();ready.Dispose();release.Dispose();
    }
}
