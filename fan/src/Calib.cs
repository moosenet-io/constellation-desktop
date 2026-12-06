// MooseNet Light calibration: lights one target at a time (white, everything else dark) and grabs a webcam frame for each.
// Run with the engine stopped. Output: B:\MooseNet\rgb\calib\NN-name.jpg + steps.txt. Analysis happens off-box.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

static class CalibMain {
    static string Ff = @"B:\MooseNet\tools\ffmpeg\ffmpeg-9.1-essentials_build\bin\ffmpeg.exe";
    static string Dir = @"B:\MooseNet\rgb\calib"; static string Cam = "c922 Pro Stream Webcam";
    static void Grab(string name) {
        Thread.Sleep(700);
        ProcessStartInfo p = new ProcessStartInfo(Ff, "-hide_banner -loglevel error -f dshow -video_size 1920x1080 -i video=\"" + Cam + "\" -frames:v 1 -y \"" + Path.Combine(Dir, name + ".jpg") + "\"");
        p.UseShellExecute = false; p.CreateNoWindow = true;
        using (Process pr = Process.Start(p)) pr.WaitForExit(15000);
        File.AppendAllText(Path.Combine(Dir, "steps.txt"), name + "\r\n");
    }
    static Rgb W = new Rgb(255, 255, 255), K = new Rgb(0, 0, 0);
    static Frame Dark() { Frame f = new Frame(); for (int c = 0; c < 3; c++) for (int l = 0; l < 120; l++) f.Argb[c][l] = K; return f; }
    static int Main(string[] args) {
        if (args.Length > 1) Cam = args[1];
        if (args.Length > 0 && args[0] == "desk") return Desk();
        if (args.Length > 0) return Extra(args[0]);
        Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "steps.txt"), "");
        Gigabyte gb = new Gigabyte(); gb.Open(); RamDev ram = new RamDev(); ram.Open(); GpuDev gpu = new GpuDev(); gpu.Open();
        Rgb[][] ramOff = { new Rgb[10], new Rgb[10] };
        Action allOff = delegate { gb.Apply(Dark()); ram.Apply(ramOff, 0); gpu.Apply(K, 0); };
        allOff(); Grab("00-base");
        int n = 1;
        // motherboard static zones
        { Frame f = Dark(); for (int i = 0; i < f.Zones.Length; i++) f.Zones[i] = W; gb.Apply(f); Grab((n++).ToString("00") + "-zones"); gb.Apply(Dark()); }
        // ARGB channels: whole channel, then 10-LED segments
        for (int ch = 0; ch < 3; ch++) {
            Frame f = Dark(); for (int l = 0; l < 120; l++) f.Argb[ch][l] = W; gb.Apply(f); Grab((n++).ToString("00") + "-argb" + ch + "-all");
            for (int seg = 0; seg < 12; seg++) {
                Frame g = Dark(); for (int l = seg * 10; l < seg * 10 + 10; l++) g.Argb[ch][l] = W; gb.Apply(g);
                Grab((n++).ToString("00") + "-argb" + ch + "-seg" + seg.ToString("00"));
            }
            gb.Apply(Dark());
        }
        // RAM sticks: whole stick, then top and bottom LED
        for (int st = 0; st < 2; st++) {
            Rgb[][] r = { new Rgb[10], new Rgb[10] }; for (int l = 0; l < 10; l++) r[st][l] = W; ram.Apply(r, 0); Grab((n++).ToString("00") + "-ram" + st + "-all");
            Rgb[][] r0 = { new Rgb[10], new Rgb[10] }; r0[st][0] = W; ram.Apply(r0, 0); Grab((n++).ToString("00") + "-ram" + st + "-led0");
            Rgb[][] r9 = { new Rgb[10], new Rgb[10] }; r9[st][9] = W; ram.Apply(r9, 0); Grab((n++).ToString("00") + "-ram" + st + "-led9");
            ram.Apply(ramOff, 0);
        }
        // GPU
        gpu.Apply(W, 0); Grab((n++).ToString("00") + "-gpu"); gpu.Apply(K, 0);
        allOff(); Grab((n++).ToString("00") + "-end");
        gb.Close(); ram.Close();
        Console.WriteLine("calibration frames: " + n);
        return 0;
    }
    // desk: SteelSeries keyboard rows/columns (bitmap 22x6), mouse, Razer pad rows/columns (4x5). Everything else dark.
    static int Desk() {
        Dir = Path.Combine(Dir, "desk"); Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "steps.txt"), "");
        Razer rz = new Razer(); SteelSeries ss = new SteelSeries();
        Rgb[] kb = new Rgb[132], pad = new Rgb[20];
        Action show = delegate { for (int k = 0; k < 3; k++) { rz.Apply(K, pad); ss.Apply(kb, K); Thread.Sleep(400); } };
        show(); Thread.Sleep(1500); show(); Grab("00-base");
        for (int r = 0; r < 6; r++) { kb = new Rgb[132]; for (int c = 0; c < 22; c++) kb[r * 22 + c] = W; show(); Grab("kb-row" + r); }
        for (int c = 0; c < 22; c++) { kb = new Rgb[132]; for (int r = 0; r < 6; r++) kb[r * 22 + c] = W; show(); Grab("kb-col" + c.ToString("00")); }
        kb = new Rgb[132]; show();
        for (int k = 0; k < 3; k++) { rz.Apply(K, pad); ss.Apply(kb, W); Thread.Sleep(400); } Grab("mouse");
        for (int k = 0; k < 3; k++) { ss.Apply(kb, K); Thread.Sleep(400); }
        for (int r = 0; r < 4; r++) { pad = new Rgb[20]; for (int c = 0; c < 5; c++) pad[r * 5 + c] = W; show(); Grab("pad-row" + r); }
        for (int c = 0; c < 5; c++) { pad = new Rgb[20]; for (int r = 0; r < 4; r++) pad[r * 5 + c] = W; show(); Grab("pad-col" + c); }
        pad = new Rgb[20]; show(); Grab("99-end");
        rz.Release(); ss.Release(); Console.WriteLine("done desk"); return 0;
    }
    // argb1-leds: one LED at a time on header 2 (0-19). gpu-perled: try the per-LED register set (0xB0 + zone*4 + k, 2 LEDs per packet).
    static int Extra(string mode) {
        Dir = Path.Combine(Dir, mode); Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "steps.txt"), "");
        Gigabyte gb = new Gigabyte(); gb.Open(); RamDev ram = new RamDev(); ram.Open(); GpuDev gpu = new GpuDev(); gpu.Open();
        Rgb[][] ramOff = { new Rgb[10], new Rgb[10] };
        gb.Apply(Dark()); ram.Apply(ramOff, 0); gpu.Apply(K, 0); Grab("00-base");
        if (mode == "argb1-leds") {
            for (int l = 0; l < 20; l++) { Frame f = Dark(); f.Argb[1][l] = W; gb.Apply(f); Grab((l + 1).ToString("00") + "-led" + l.ToString("00")); }
        } else if (mode == "gpu-perled") {
            Rgb[] pal = { new Rgb(255, 0, 0), new Rgb(0, 255, 0), new Rgb(0, 0, 255), new Rgb(255, 255, 0), new Rgb(255, 0, 255), new Rgb(0, 255, 255), new Rgb(255, 255, 255), new Rgb(255, 128, 0) };
            foreach (int mz in new int[] { 2, 0 }) {
                Nv.Write8(0x64, 0x88, 0x01, 0x06, 0x63, 0x08, (byte)mz);
                for (int zone = 0; zone < 4; zone++) for (int k = 0; k < 4; k++) {
                    Rgb a = pal[(zone * 8 + k * 2) % 8], b = pal[(zone * 8 + k * 2 + 1) % 8];
                    Nv.Write8(0x64, (byte)(0xB0 + zone * 4 + k), 0x01, a.R, a.G, a.B, b.R, b.G, b.B);
                }
                Grab("perled-modezone" + mz);
            }
            // single-LED walk on zone 0 packet 0 (first LED white, rest dark) to see if one LED isolates
            Nv.Write8(0x64, 0x88, 0x01, 0x06, 0x63, 0x08, 0x02);
            for (int zone = 0; zone < 4; zone++) for (int k = 0; k < 4; k++) Nv.Write8(0x64, (byte)(0xB0 + zone * 4 + k), 0x01, 0, 0, 0, 0, 0, 0);
            Nv.Write8(0x64, 0xB0, 0x01, 255, 255, 255, 0, 0, 0); Grab("perled-first-only");
        }
        gb.Apply(Dark()); gb.Close(); ram.Close(); Console.WriteLine("done " + mode); return 0;
    }
}
