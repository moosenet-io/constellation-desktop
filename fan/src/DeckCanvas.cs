// MooseNet deck canvas: MooseNet Light publishes the Stream Deck's region of the lighting canvas (48 x 24 colour cells,
// 6 x 6 per key on the 8 x 4 XL) into shared memory; MooseNetDeckHost paints key backgrounds from it, so the deck is
// one more surface of the same picture as the fans, RAM, keyboard and pad. C# 5 only.
using System;
using System.IO.MemoryMappedFiles;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

static class DeckCanvas {
    public const int W = 48, H = 24, Size = 128 + W * H * 3;
    static MemoryMappedFile mmf; static MemoryMappedViewAccessor view; static int seq; static DateTime lastTry = DateTime.MinValue;
    static readonly string[] Names = { @"Global\MooseNetDeckCanvas", @"Local\MooseNetDeckCanvas" };
    // ---- writer (Light, elevated) ----
    public static void Publish(byte[] rgb, string scene, string mode, string pal) {
        try {
            if (view == null) {
                if ((DateTime.Now - lastTry).TotalSeconds < 10) return; lastTry = DateTime.Now;
                MemoryMappedFileSecurity sec = new MemoryMappedFileSecurity();
                sec.AddAccessRule(new AccessRule<MemoryMappedFileRights>(new SecurityIdentifier(WellKnownSidType.WorldSid, null), MemoryMappedFileRights.Read, AccessControlType.Allow));
                sec.AddAccessRule(new AccessRule<MemoryMappedFileRights>(WindowsIdentity.GetCurrent().User, MemoryMappedFileRights.FullControl, AccessControlType.Allow));
                foreach (string n in Names) { try { mmf = MemoryMappedFile.CreateOrOpen(n, Size, MemoryMappedFileAccess.ReadWrite, MemoryMappedFileOptions.None, sec, System.IO.HandleInheritability.None); break; } catch (Exception) { mmf = null; } }
                if (mmf == null) return; view = mmf.CreateViewAccessor(0, Size);
            }
            byte[] hdr = new byte[128]; Encoding.ASCII.GetBytes("MNDC").CopyTo(hdr, 0);
            BitConverter.GetBytes(++seq).CopyTo(hdr, 4); hdr[8] = W; hdr[9] = H;
            byte[] s = Encoding.ASCII.GetBytes(((scene ?? "") + "|" + (mode ?? "") + "|" + (pal ?? "")).PadRight(112).Substring(0, 112)); s.CopyTo(hdr, 16);
            view.WriteArray(128, rgb, 0, Math.Min(rgb.Length, W * H * 3)); view.WriteArray(0, hdr, 0, 128);
        } catch (Exception) { try { if (view != null) view.Dispose(); if (mmf != null) mmf.Dispose(); } catch (Exception) { } view = null; mmf = null; }
    }
    // ---- reader (DeckHost, user) ----
    public static int ReadSeq = -1; public static string Scene = "", Mode = "", Pal = "";
    public static bool Read(byte[] rgb) {
        try {
            if (view == null) {
                if ((DateTime.Now - lastTry).TotalSeconds < 3) return false; lastTry = DateTime.Now;
                foreach (string n in Names) { try { mmf = MemoryMappedFile.OpenExisting(n, MemoryMappedFileRights.Read); break; } catch (Exception) { mmf = null; } }
                if (mmf == null) return false; view = mmf.CreateViewAccessor(0, Size, MemoryMappedFileAccess.Read);
            }
            byte[] hdr = new byte[128]; view.ReadArray(0, hdr, 0, 128);
            if (Encoding.ASCII.GetString(hdr, 0, 4) != "MNDC") return false;
            int sq = BitConverter.ToInt32(hdr, 4); if (sq == ReadSeq) return false; ReadSeq = sq;
            string[] p = Encoding.ASCII.GetString(hdr, 16, 112).Trim().Split('|'); Scene = p[0]; Mode = p.Length > 1 ? p[1] : ""; Pal = p.Length > 2 ? p[2] : "";
            view.ReadArray(128, rgb, 0, W * H * 3); return true;
        } catch (Exception) { try { if (view != null) view.Dispose(); if (mmf != null) mmf.Dispose(); } catch (Exception) { } view = null; mmf = null; return false; }
    }
    public static DateTime LastWrite { get { return lastOk; } } static DateTime lastOk;
}
