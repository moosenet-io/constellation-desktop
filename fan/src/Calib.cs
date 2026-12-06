// MooseNet Light calibration: lights one target at a time (white, everything else dark) and grabs a webcam frame for each.
// Run with the engine stopped. Output: B:\MooseNet\rgb\calib\NN-name.jpg + steps.txt. Analysis happens off-box.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

static class CalibMain {
    static string Ff = @"B:\MooseNet\tools\ffmpeg\ffmpeg-9.1-essentials_build\bin\ffmpeg.exe";
    static string Dir = @"B:\MooseNet\rgb\calib";
    static void Grab(string name) {
        Thread.Sleep(700);
        ProcessStartInfo p = new ProcessStartInfo(Ff, "-hide_banner -loglevel error -f dshow -video_size 1920x1080 -i video=\"c922 Pro Stream Webcam\" -frames:v 1 -y \"" + Path.Combine(Dir, name + ".jpg") + "\"");
        p.UseShellExecute = false; p.CreateNoWindow = true;
        using (Process pr = Process.Start(p)) pr.WaitForExit(15000);
        File.AppendAllText(Path.Combine(Dir, "steps.txt"), name + "\r\n");
    }
    static Rgb W = new Rgb(255, 255, 255), K = new Rgb(0, 0, 0);
    static Frame Dark() { Frame f = new Frame(); for (int c = 0; c < 3; c++) for (int l = 0; l < 120; l++) f.Argb[c][l] = K; return f; }
    static int Main() {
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
}
