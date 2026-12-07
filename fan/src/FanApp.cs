// MooseNet Fan - desktop window (dashboard, graphs, overrides, profiles, settings) and floating widget.
// Reads ..\state\status.txt and ..\logs\fanctl-*.csv written by the MooseNetFan service; writes ..\state\override.txt,
// ..\config\profiles.ini and ..\config\fanctl.ini (the service re-reads them). Style: STYLE.md (Terminus family).
// Usage: FanApp.exe            main window
//        FanApp.exe --widget   floating always-on-top widget only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

static class Theme {
    public static readonly Color Canvas = Color.FromArgb(0x0D, 0x0B, 0x1A), Panel = Color.FromArgb(0x15, 0x13, 0x2A),
        Border = Color.FromArgb(0x43, 0x25, 0x66), Violet = Color.FromArgb(0x93, 0x4B, 0xFF), Aqua = Color.FromArgb(0x2B, 0xE7, 0xDF),
        Pink = Color.FromArgb(0xF0, 0x6A, 0xCF), Amber = Color.FromArgb(0xF6, 0xC7, 0x5F), Head = Color.FromArgb(0xF3, 0xF0, 0xFF),
        Body = Color.FromArgb(0xB9, 0xB4, 0xD0), Muted = Color.FromArgb(0x77, 0x71, 0x8F), Live = Color.FromArgb(0x35, 0xE6, 0xC7),
        Coral = Color.FromArgb(0xFF, 0x6B, 0x7B);
    public static Font F(float size, bool bold) { return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular); }
    public static void Style(Control c) {
        c.BackColor = Canvas; c.ForeColor = Body;
        foreach (Control k in c.Controls) Style(k);
    }
}

static class Data {
    public static string Root = Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'));
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static string PathOf(string sub, string f) { return Path.Combine(Root, sub, f); }
    public static Dictionary<string, string> Status() {
        Dictionary<string, string> d = new Dictionary<string, string>();
        try { foreach (string l in File.ReadAllLines(PathOf("state", "status.txt"))) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch (Exception) { }
        return d;
    }
    public static bool Fresh(Dictionary<string, string> d) {
        string u; DateTime t;
        return d.TryGetValue("updated", out u) && DateTime.TryParse(u, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) && (DateTime.UtcNow - t).TotalSeconds < 15;
    }
    public static string G(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) && v.Length > 0 ? v : "-"; }
    public class Row { public DateTime T; public double Water, Gpu, GpuW, Cpu, CpuW, Rad, Pump, Case, RadRpm; }
    // Reads the last N minutes from the daily CSVs (today and, if needed, yesterday), downsampled to <= maxPoints.
    public static List<Row> History(int minutes, int maxPoints) {
        List<Row> rows = new List<Row>(); DateTime since = DateTime.UtcNow.AddMinutes(-minutes);
        foreach (DateTime day in new DateTime[] { DateTime.Now.AddDays(-1), DateTime.Now }) {
            string f = PathOf("logs", "fanctl-" + day.ToString("yyyyMMdd", Inv) + ".csv");
            if (!File.Exists(f)) continue;
            try {
                using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader r = new StreamReader(fs)) {
                    string line;
                    while ((line = r.ReadLine()) != null) {
                        string[] c = line.Split(','); if (c.Length < 11 || c[0] == "utc") continue;
                        DateTime t; if (!DateTime.TryParse(c[0], Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) || t < since) continue;
                        Row x = new Row(); x.T = t.ToLocalTime();
                        x.Water = N(c[1]); x.Gpu = N(c[2]); x.GpuW = N(c[4]); x.Cpu = N(c[5]); x.CpuW = N(c[6]); x.Rad = N(c[8]); x.Pump = N(c[9]); x.Case = N(c[10]);
                        x.RadRpm = c.Length > 13 ? N(c[13]) : double.NaN;
                        rows.Add(x);
                    }
                }
            } catch (Exception) { }
        }
        if (rows.Count <= maxPoints) return rows;
        int step = (int)Math.Ceiling(rows.Count / (double)maxPoints);
        List<Row> o = new List<Row>(); for (int i = 0; i < rows.Count; i += step) o.Add(rows[i]); return o;
    }
    static double N(string s) { double d; return double.TryParse(s, NumberStyles.Float, Inv, out d) ? d : double.NaN; }
}

class Tile : Panel {
    public Label Title = new Label(), Value = new Label(), Sub = new Label();
    public Tile(string title) {
        BackColor = Theme.Panel; Padding = new Padding(14); Margin = new Padding(8); Size = new Size(200, 118);
        Title.Text = title.ToUpperInvariant(); Title.Font = Theme.F(8.5f, true); Title.ForeColor = Theme.Muted; Title.AutoSize = true; Title.Location = new Point(14, 12);
        Value.Font = Theme.F(24f, true); Value.ForeColor = Theme.Head; Value.AutoSize = true; Value.Location = new Point(12, 34);
        Sub.Font = Theme.F(9f, false); Sub.ForeColor = Theme.Body; Sub.AutoSize = true; Sub.Location = new Point(14, 86);
        Controls.Add(Title); Controls.Add(Value); Controls.Add(Sub);
        Paint += delegate(object s, PaintEventArgs e) { using (Pen p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); };
    }
}

static class Charts {
    public static Chart Make() {
        Chart ch = new Chart(); ch.BackColor = Theme.Panel; ch.Dock = DockStyle.Fill;
        ChartArea a = new ChartArea("a"); a.BackColor = Theme.Panel;
        foreach (Axis ax in new Axis[] { a.AxisX, a.AxisY, a.AxisY2 }) {
            ax.LineColor = Theme.Border; ax.MajorGrid.LineColor = Color.FromArgb(40, Theme.Border); ax.LabelStyle.ForeColor = Theme.Muted; ax.LabelStyle.Font = Theme.F(8f, false);
        }
        a.AxisX.LabelStyle.Format = "HH:mm"; a.AxisY.Title = "C"; a.AxisY.TitleForeColor = Theme.Muted; a.AxisY2.Enabled = AxisEnabled.True; a.AxisY2.Title = "% / RPM/30"; a.AxisY2.TitleForeColor = Theme.Muted; a.AxisY2.Minimum = 0; a.AxisY2.Maximum = 100;
        ch.ChartAreas.Add(a);
        Legend lg = new Legend(); lg.BackColor = Theme.Panel; lg.ForeColor = Theme.Body; lg.Docking = Docking.Top; ch.Legends.Add(lg);
        Add(ch, "Water (est.)", Theme.Aqua, false); Add(ch, "CPU", Theme.Violet, false); Add(ch, "GPU", Theme.Pink, false);
        Add(ch, "Radiator %", Theme.Amber, true); Add(ch, "Pump %", Theme.Muted, true);
        return ch;
    }
    static void Add(Chart ch, string name, Color c, bool y2) {
        Series s = new Series(name); s.ChartType = SeriesChartType.FastLine; s.Color = c; s.BorderWidth = 2; s.XValueType = ChartValueType.DateTime;
        if (y2) s.YAxisType = AxisType.Secondary; ch.Series.Add(s);
    }
    public static void Fill(Chart ch, List<Data.Row> rows) {
        foreach (Series s in ch.Series) s.Points.Clear();
        foreach (Data.Row r in rows) {
            double x = r.T.ToOADate();
            if (!double.IsNaN(r.Water)) ch.Series["Water (est.)"].Points.AddXY(x, r.Water);
            if (!double.IsNaN(r.Cpu)) ch.Series["CPU"].Points.AddXY(x, r.Cpu);
            if (!double.IsNaN(r.Gpu)) ch.Series["GPU"].Points.AddXY(x, r.Gpu);
            if (!double.IsNaN(r.Rad)) ch.Series["Radiator %"].Points.AddXY(x, r.Rad);
            if (!double.IsNaN(r.Pump)) ch.Series["Pump %"].Points.AddXY(x, r.Pump);
        }
        ch.ChartAreas[0].RecalculateAxesScale();
    }
}

class MainForm : Form {
    Panel content = new Panel(); Dictionary<string, Control> pages = new Dictionary<string, Control>(); Dictionary<string, Button> nav = new Dictionary<string, Button>();
    Tile tWater, tCpu, tGpu, tRad, tPump, tCase, tMode; Chart dashChart, histChart; int histMinutes = 60;
    Timer timer = new Timer();

    public MainForm() {
        Text = "MooseNet Fan"; Size = new Size(1180, 760); MinimumSize = new Size(980, 640); BackColor = Theme.Canvas; ForeColor = Theme.Body; Font = Theme.F(10f, false);
        try { Icon = new Icon(Data.PathOf("assets", "fan-cool.ico")); } catch (Exception) { }
        FlowLayoutPanel rail = new FlowLayoutPanel(); rail.Dock = DockStyle.Left; rail.Width = 190; rail.FlowDirection = FlowDirection.TopDown; rail.BackColor = Theme.Panel; rail.Padding = new Padding(10, 18, 10, 10);
        Label brand = new Label(); brand.Text = "MOOSENET FAN"; brand.Font = Theme.F(11f, true); brand.ForeColor = Theme.Head; brand.AutoSize = true; brand.Margin = new Padding(6, 0, 0, 22); rail.Controls.Add(brand);
        foreach (string n in new string[] { "Dashboard", "Graphs", "Overrides", "Profiles", "Settings" }) {
            Button b = new Button(); b.Text = n; b.Width = 168; b.Height = 40; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Theme.Border; b.ForeColor = Theme.Body; b.BackColor = Theme.Panel; b.TextAlign = ContentAlignment.MiddleLeft; b.Margin = new Padding(0, 0, 0, 6);
            string name = n; b.Click += delegate { Show(name); }; nav[n] = b; rail.Controls.Add(b);
        }
        Button wb = new Button(); wb.Text = "Floating widget"; wb.Width = 168; wb.Height = 40; wb.FlatStyle = FlatStyle.Flat; wb.FlatAppearance.BorderColor = Theme.Aqua; wb.ForeColor = Theme.Aqua; wb.Margin = new Padding(0, 24, 0, 0);
        wb.Click += delegate { Process.Start(Application.ExecutablePath, "--widget"); }; rail.Controls.Add(wb);
        content.Dock = DockStyle.Fill; content.Padding = new Padding(18); content.BackColor = Theme.Canvas;
        Controls.Add(content); Controls.Add(rail);

        pages["Dashboard"] = BuildDashboard(); pages["Graphs"] = BuildGraphs(); pages["Overrides"] = BuildOverrides(); pages["Profiles"] = BuildProfiles(); pages["Settings"] = BuildSettings();
        Show("Dashboard");
        timer.Interval = 2000; timer.Tick += delegate { Tick(); }; timer.Start(); Tick();
    }

    void Show(string name) {
        content.Controls.Clear(); content.Controls.Add(pages[name]);
        foreach (KeyValuePair<string, Button> kv in nav) { kv.Value.BackColor = kv.Key == name ? Theme.Violet : Theme.Panel; kv.Value.ForeColor = kv.Key == name ? Theme.Head : Theme.Body; }
        if (name == "Graphs") RefreshHistory();
    }

    Control BuildDashboard() {
        TableLayoutPanel t = new TableLayoutPanel(); t.Dock = DockStyle.Fill; t.RowCount = 2; t.ColumnCount = 1; t.RowStyles.Add(new RowStyle(SizeType.Absolute, 280)); t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        FlowLayoutPanel tiles = new FlowLayoutPanel(); tiles.Dock = DockStyle.Fill;
        tWater = new Tile("Water (estimated)"); tCpu = new Tile("CPU"); tGpu = new Tile("GPU"); tMode = new Tile("Mode");
        tRad = new Tile("Radiator fans"); tPump = new Tile("Pump"); tCase = new Tile("Case fans");
        foreach (Tile x in new Tile[] { tWater, tCpu, tGpu, tMode, tRad, tPump, tCase }) tiles.Controls.Add(x);
        dashChart = Charts.Make();
        t.Controls.Add(tiles, 0, 0); t.Controls.Add(dashChart, 0, 1);
        return t;
    }

    Control BuildGraphs() {
        Panel p = new Panel(); p.Dock = DockStyle.Fill;
        FlowLayoutPanel bar = new FlowLayoutPanel(); bar.Dock = DockStyle.Top; bar.Height = 44;
        foreach (int m in new int[] { 10, 60, 360, 1440 }) {
            Button b = new Button(); int mm = m; b.Text = m < 60 ? m + " min" : (m / 60) + " h"; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Theme.Border; b.ForeColor = Theme.Body; b.Width = 80; b.Height = 32;
            b.Click += delegate { histMinutes = mm; RefreshHistory(); }; bar.Controls.Add(b);
        }
        histChart = Charts.Make(); p.Controls.Add(histChart); p.Controls.Add(bar);
        return p;
    }
    void RefreshHistory() { Charts.Fill(histChart, Data.History(histMinutes, 1500)); }

    RadioButton rAuto, rQuiet, rMax, rManual; NumericUpDown maxMin; TrackBar tbRad, tbPump, tbCase; Label lRad, lPump, lCase, ovState;
    Control BuildOverrides() {
        FlowLayoutPanel f = new FlowLayoutPanel(); f.Dock = DockStyle.Fill; f.FlowDirection = FlowDirection.TopDown; f.WrapContents = false; f.AutoScroll = true;
        f.Controls.Add(H("Fan mode"));
        rAuto = Radio("Automatic - water-temperature control (recommended)"); rQuiet = Radio("Quiet - lets the water run 2 C warmer, no pre-ramp");
        FlowLayoutPanel maxRow = new FlowLayoutPanel(); maxRow.AutoSize = true; rMax = Radio("Max cooling for"); maxMin = new NumericUpDown(); maxMin.Minimum = 5; maxMin.Maximum = 240; maxMin.Value = 30; maxMin.Width = 70; maxMin.BackColor = Theme.Panel; maxMin.ForeColor = Theme.Head;
        Label mins = new Label(); mins.Text = "minutes"; mins.AutoSize = true; mins.Margin = new Padding(6, 6, 0, 0); maxRow.Controls.Add(rMax); maxRow.Controls.Add(maxMin); maxRow.Controls.Add(mins);
        rManual = Radio("Manual - fixed speeds (safety limits still apply)");
        f.Controls.Add(rAuto); f.Controls.Add(rQuiet); f.Controls.Add(maxRow); f.Controls.Add(rManual);
        tbRad = Track(f, "Radiator fans", out lRad); tbPump = Track(f, "Pump (min 50%)", out lPump); tbCase = Track(f, "Case fans", out lCase);
        tbPump.Minimum = 50; tbRad.Value = 30; tbPump.Value = 79; tbCase.Value = 0; UpdTrackLabels();
        Button apply = new Button(); apply.Text = "Apply"; apply.Width = 140; apply.Height = 38; apply.FlatStyle = FlatStyle.Flat; apply.BackColor = Theme.Violet; apply.ForeColor = Theme.Head; apply.Margin = new Padding(0, 16, 0, 0);
        apply.Click += delegate { ApplyOverride(); }; f.Controls.Add(apply);
        ovState = new Label(); ovState.AutoSize = true; ovState.ForeColor = Theme.Muted; ovState.Margin = new Padding(0, 10, 0, 0); f.Controls.Add(ovState);
        rAuto.Checked = true;
        return f;
    }
    Label H(string s) { Label l = new Label(); l.Text = s; l.Font = Theme.F(16f, true); l.ForeColor = Theme.Head; l.AutoSize = true; l.Margin = new Padding(0, 0, 0, 12); return l; }
    RadioButton Radio(string s) { RadioButton r = new RadioButton(); r.Text = s; r.AutoSize = true; r.ForeColor = Theme.Body; r.Margin = new Padding(0, 4, 0, 4); return r; }
    TrackBar Track(FlowLayoutPanel f, string name, out Label val) {
        FlowLayoutPanel row = new FlowLayoutPanel(); row.AutoSize = true; row.Margin = new Padding(24, 6, 0, 0);
        Label l = new Label(); l.Text = name; l.Width = 140; l.Margin = new Padding(0, 8, 0, 0);
        TrackBar t = new TrackBar(); t.Minimum = 0; t.Maximum = 100; t.Width = 360; t.TickFrequency = 10; t.BackColor = Theme.Canvas;
        val = new Label(); val.Width = 60; val.Margin = new Padding(6, 8, 0, 0); val.ForeColor = Theme.Aqua;
        t.ValueChanged += delegate { UpdTrackLabels(); };
        row.Controls.Add(l); row.Controls.Add(t); row.Controls.Add(val); f.Controls.Add(row); return t;
    }
    void UpdTrackLabels() { if (lRad != null) { lRad.Text = tbRad.Value + "%"; lPump.Text = tbPump.Value + "%"; lCase.Text = tbCase.Value + "%"; } }
    void ApplyOverride() {
        string f = Data.PathOf("state", "override.txt");
        try {
            if (rAuto.Checked) { if (File.Exists(f)) File.Delete(f); }
            else if (rQuiet.Checked) File.WriteAllText(f, "mode=quiet\r\n");
            else if (rMax.Checked) File.WriteAllText(f, "mode=max\r\nuntil=" + DateTime.UtcNow.AddMinutes((double)maxMin.Value).ToString("o", Data.Inv) + "\r\n");
            else File.WriteAllText(f, string.Format(Data.Inv, "mode=manual\r\nrad={0}\r\npump={1}\r\ncase={2}\r\n", tbRad.Value, tbPump.Value, tbCase.Value));
            ovState.Text = "Applied " + DateTime.Now.ToString("T");
        } catch (Exception e) { ovState.Text = "Could not apply: " + e.Message; }
    }

    DataGridView profGrid;
    Control BuildProfiles() {
        Panel p = new Panel(); p.Dock = DockStyle.Fill;
        Label help = new Label(); help.Dock = DockStyle.Top; help.Height = 60; help.ForeColor = Theme.Body;
        help.Text = "Per app / per game profiles. While a listed program runs, its profile applies. Water offset: +2 lets the water run 2 C warmer before the fans rise (quieter); -2 cools harder. Pre-ramp floor: radiator % under heavy load (blank = default).";
        profGrid = Grid(); profGrid.Columns.Add("exe", "Program (process name)"); profGrid.Columns.Add("off", "Water offset C"); profGrid.Columns.Add("floor", "Pre-ramp floor %"); profGrid.Columns.Add("label", "Label");
        profGrid.Columns[0].Width = 260; profGrid.Columns[3].Width = 260;
        FlowLayoutPanel bar = new FlowLayoutPanel(); bar.Dock = DockStyle.Bottom; bar.Height = 50;
        Button add = Btn("Add a running program..."); add.Click += delegate { AddRunning(); };
        Button save = Btn("Save profiles"); save.BackColor = Theme.Violet; save.Click += delegate { SaveProfiles(); };
        bar.Controls.Add(add); bar.Controls.Add(save);
        p.Controls.Add(profGrid); p.Controls.Add(bar); p.Controls.Add(help);
        LoadProfiles(); return p;
    }
    DataGridView Grid() {
        DataGridView g = new DataGridView(); g.Dock = DockStyle.Fill; g.BackgroundColor = Theme.Panel; g.GridColor = Theme.Border; g.BorderStyle = BorderStyle.None;
        g.DefaultCellStyle.BackColor = Theme.Panel; g.DefaultCellStyle.ForeColor = Theme.Head; g.DefaultCellStyle.SelectionBackColor = Theme.Violet;
        g.ColumnHeadersDefaultCellStyle.BackColor = Theme.Canvas; g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted; g.EnableHeadersVisualStyles = false; g.RowHeadersVisible = false;
        return g;
    }
    Button Btn(string s) { Button b = new Button(); b.Text = s; b.AutoSize = true; b.Height = 36; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Theme.Border; b.ForeColor = Theme.Head; b.Margin = new Padding(0, 8, 10, 0); return b; }
    void LoadProfiles() {
        profGrid.Rows.Clear(); string f = Data.PathOf("config", "profiles.ini"); if (!File.Exists(f)) return;
        foreach (string raw in File.ReadAllLines(f)) {
            string l = raw.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue; int i = l.IndexOf('='); if (i <= 0) continue;
            string[] parts = l.Substring(i + 1).Split(',');
            profGrid.Rows.Add(l.Substring(0, i).Trim(), parts.Length > 0 ? parts[0].Trim() : "0", parts.Length > 1 ? parts[1].Trim() : "", parts.Length > 2 ? parts[2].Trim() : "");
        }
    }
    void SaveProfiles() {
        List<string> lines = new List<string>(); lines.Add("# <process name> = <water offset C>, <pre-ramp floor % or blank>, <label>   (written by FanApp)");
        foreach (DataGridViewRow r in profGrid.Rows) {
            if (r.IsNewRow || r.Cells[0].Value == null) continue;
            lines.Add(string.Format("{0} = {1}, {2}, {3}", r.Cells[0].Value, r.Cells[1].Value ?? "0", r.Cells[2].Value ?? "", r.Cells[3].Value ?? r.Cells[0].Value));
        }
        try { File.WriteAllLines(Data.PathOf("config", "profiles.ini"), lines.ToArray()); MessageBox.Show("Profiles saved. The fan service picks them up within a few seconds.", "MooseNet Fan"); }
        catch (Exception e) { MessageBox.Show("Could not save: " + e.Message, "MooseNet Fan"); }
    }
    void AddRunning() {
        List<string> names = new List<string>();
        foreach (Process pr in Process.GetProcesses()) { try { if (pr.MainWindowHandle != IntPtr.Zero && !names.Contains(pr.ProcessName)) names.Add(pr.ProcessName); } catch (Exception) { } }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        Form pick = new Form(); pick.Text = "Add a running program"; pick.Size = new Size(420, 520); pick.BackColor = Theme.Canvas; pick.StartPosition = FormStartPosition.CenterParent;
        ListBox lb = new ListBox(); lb.Dock = DockStyle.Fill; lb.BackColor = Theme.Panel; lb.ForeColor = Theme.Head; lb.Items.AddRange(names.ToArray());
        Button ok = Btn("Add"); ok.Dock = DockStyle.Bottom; ok.Click += delegate { if (lb.SelectedItem != null) profGrid.Rows.Add(lb.SelectedItem.ToString(), "2", "", lb.SelectedItem.ToString()); pick.Close(); };
        pick.Controls.Add(lb); pick.Controls.Add(ok); pick.ShowDialog(this);
    }

    DataGridView setGrid; Chart curve;
    Control BuildSettings() {
        TableLayoutPanel t = new TableLayoutPanel(); t.Dock = DockStyle.Fill; t.ColumnCount = 2; t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        Panel left = new Panel(); left.Dock = DockStyle.Fill;
        setGrid = Grid(); setGrid.Columns.Add("k", "Setting"); setGrid.Columns.Add("v", "Value"); setGrid.Columns[0].ReadOnly = true; setGrid.Columns[0].Width = 180;
        setGrid.CellEndEdit += delegate { DrawCurve(); };
        FlowLayoutPanel bar = new FlowLayoutPanel(); bar.Dock = DockStyle.Bottom; bar.Height = 50;
        Button save = Btn("Save settings"); save.BackColor = Theme.Violet; save.Click += delegate { SaveSettings(); };
        Button reload = Btn("Reload"); reload.Click += delegate { LoadSettings(); };
        bar.Controls.Add(save); bar.Controls.Add(reload);
        left.Controls.Add(setGrid); left.Controls.Add(bar);
        curve = new Chart(); curve.Dock = DockStyle.Fill; curve.BackColor = Theme.Panel;
        ChartArea a = new ChartArea("c"); a.BackColor = Theme.Panel; a.AxisX.Title = "Water C"; a.AxisY.Title = "Radiator %"; a.AxisY.Minimum = 0; a.AxisY.Maximum = 100;
        foreach (Axis ax in new Axis[] { a.AxisX, a.AxisY }) { ax.LineColor = Theme.Border; ax.MajorGrid.LineColor = Color.FromArgb(40, Theme.Border); ax.LabelStyle.ForeColor = Theme.Muted; ax.TitleForeColor = Theme.Muted; }
        curve.ChartAreas.Add(a);
        Series s = new Series("curve"); s.ChartType = SeriesChartType.Line; s.Color = Theme.Aqua; s.BorderWidth = 3; s.MarkerStyle = MarkerStyle.Circle; s.MarkerSize = 10; s.MarkerColor = Theme.Violet; curve.Series.Add(s);
        t.Controls.Add(left, 0, 0); t.Controls.Add(curve, 1, 0);
        LoadSettings(); return t;
    }
    void LoadSettings() {
        setGrid.Rows.Clear();
        foreach (string raw in File.ReadAllLines(Data.PathOf("config", "fanctl.ini"))) {
            string l = raw.Trim(); if (l.Length == 0 || l.StartsWith("#")) continue; int i = l.IndexOf('='); if (i <= 0) continue;
            setGrid.Rows.Add(l.Substring(0, i).Trim(), l.Substring(i + 1).Trim());
        }
        DrawCurve();
    }
    string SetVal(string k) { foreach (DataGridViewRow r in setGrid.Rows) if (r.Cells[0].Value != null && r.Cells[0].Value.ToString() == k) return Convert.ToString(r.Cells[1].Value); return null; }
    void DrawCurve() {
        Series s = curve.Series["curve"]; s.Points.Clear();
        for (int i = 0; i <= 4; i++) { double x, y; if (double.TryParse(SetVal("w" + i), NumberStyles.Float, Data.Inv, out x) && double.TryParse(SetVal("r" + i), NumberStyles.Float, Data.Inv, out y)) s.Points.AddXY(x, y); }
    }
    void SaveSettings() {
        string f = Data.PathOf("config", "fanctl.ini");
        try {
            File.Copy(f, f + ".bak-app", true);
            List<string> outl = new List<string>();
            foreach (string raw in File.ReadAllLines(f)) {
                string l = raw.Trim(); int i = l.IndexOf('=');
                if (l.Length == 0 || l.StartsWith("#") || i <= 0) { outl.Add(raw); continue; }
                string k = l.Substring(0, i).Trim(); string v = SetVal(k); outl.Add(v == null ? raw : k + " = " + v);
            }
            File.WriteAllLines(f, outl.ToArray()); MessageBox.Show("Saved. The fan service re-reads settings within 30 seconds. Backup: fanctl.ini.bak-app", "MooseNet Fan");
        } catch (Exception e) { MessageBox.Show("Could not save: " + e.Message, "MooseNet Fan"); }
    }

    int tickN = 0;
    void Tick() {
        Dictionary<string, string> d = Data.Status(); bool fresh = Data.Fresh(d);
        tWater.Value.Text = Data.G(d, "water_est_c") + " C"; tWater.Sub.Text = "Total load " + Data.G(d, "load_w") + " W";
        tCpu.Value.Text = Data.G(d, "cpu_c") + " C"; tCpu.Sub.Text = Data.G(d, "cpu_w") + " W";
        tGpu.Value.Text = Data.G(d, "gpu_c") + " C"; tGpu.Sub.Text = Data.G(d, "gpu_w") + " W";
        tRad.Value.Text = Data.G(d, "radiator_pct") + "%"; tRad.Sub.Text = Data.G(d, "rad_rpm") + " RPM";
        tPump.Value.Text = Data.G(d, "pump_pct") + "%"; tPump.Sub.Text = Data.G(d, "pump_rpm") + " RPM";
        tCase.Value.Text = Data.G(d, "case_pct") + "%"; tCase.Sub.Text = Data.G(d, "case_pct") == "0" ? "stopped" : "spinning";
        string mode = fresh ? Data.G(d, "mode") : "not reporting"; string prof = Data.G(d, "profile");
        tMode.Value.Text = mode; tMode.Value.ForeColor = mode == "EMERGENCY" ? Theme.Coral : (fresh ? Theme.Live : Theme.Muted); tMode.Sub.Text = prof == "-" ? "no profile" : "profile: " + prof;
        if (tickN++ % 5 == 0 && content.Controls.Count > 0 && content.Controls[0] == pages["Dashboard"]) Charts.Fill(dashChart, Data.History(10, 600));
    }
}

class Widget : Form {
    Label l1 = new Label(), l2 = new Label(), l3 = new Label(); Point drag; bool locked, hoverFull = true, hovering; double baseOp = 0.85; Timer saveT = new Timer();
    string ini = Data.PathOf("state", "widget.ini");
    public Widget() {
        FormBorderStyle = FormBorderStyle.None; TopMost = true; ShowInTaskbar = false; BackColor = Theme.Panel; Size = new Size(300, 112); StartPosition = FormStartPosition.Manual;
        Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - 320, 40);
        foreach (Label l in new Label[] { l1, l2, l3 }) { l.AutoSize = false; l.Width = 284; l.Left = 10; l.ForeColor = Theme.Head; Controls.Add(l); }
        l1.Top = 8; l1.Height = 34; l1.Font = Theme.F(17f, true); l1.ForeColor = Theme.Aqua;
        l2.Top = 46; l2.Height = 28; l2.Font = Theme.F(9.5f, false); l3.Top = 76; l3.Height = 28; l3.Font = Theme.F(9.5f, false); l3.ForeColor = Theme.Body;
        LoadPos(); ClampToScreen(); Opacity = baseOp; SaveVisible(true);
        saveT.Interval = 800; saveT.Tick += delegate { saveT.Stop(); SavePos(); };
        LocationChanged += delegate { saveT.Stop(); saveT.Start(); };
        FormClosing += delegate(object s2, FormClosingEventArgs e2) { SavePos(); };
        Timer hv = new Timer(); hv.Interval = 150; hv.Tick += delegate { HoverTick(); }; hv.Start();
        MouseDown += Down; MouseMove += Move2; foreach (Control c in Controls) { c.MouseDown += Down; c.MouseMove += Move2; c.MouseUp += delegate { SavePos(); }; }
        Paint += delegate(object s, PaintEventArgs e) { using (Pen p = new Pen(Theme.Border, 2)) e.Graphics.DrawRectangle(p, 1, 1, Width - 3, Height - 3); };
        ContextMenuStrip m = new ContextMenuStrip();
        ToolStripMenuItem om = new ToolStripMenuItem("Opacity"); m.Items.Add(om);
        foreach (int o in new int[] { 15, 25, 40, 55, 70, 85, 100 }) { int oo = o; ToolStripMenuItem it = new ToolStripMenuItem(o + "%"); it.Tag = o; it.Click += delegate { baseOp = oo / 100.0; if (!hovering || !hoverFull) Opacity = baseOp; SavePos(); MarkOp(om); }; om.DropDownItems.Add(it); }
        MarkOp(om);
        ToolStripMenuItem hf = new ToolStripMenuItem("Full opacity on mouse-over"); hf.Checked = hoverFull; hf.Click += delegate { hoverFull = !hoverFull; hf.Checked = hoverFull; if (!hoverFull) Opacity = baseOp; SavePos(); }; m.Items.Add(hf);
        ToolStripMenuItem lk = new ToolStripMenuItem("Lock position"); lk.Click += delegate { locked = !locked; lk.Checked = locked; SavePos(); }; m.Items.Add(lk);
        ToolStripMenuItem tm = new ToolStripMenuItem("Always on top"); tm.Checked = TopMost; tm.Click += delegate { TopMost = !TopMost; tm.Checked = TopMost; SavePos(); }; m.Items.Add(tm);
        m.Items.Add("Close widget", null, delegate { SavePos(); SaveVisible(false); Close(); });
        ContextMenuStrip = m; foreach (Control c in Controls) c.ContextMenuStrip = m; lk.Checked = locked;
        Timer t = new Timer(); t.Interval = 1500; t.Tick += delegate { Upd(); }; t.Start(); Upd();
    }
    void Down(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) drag = e.Location; }
    void Move2(object s, MouseEventArgs e) {
        if (locked || e.Button != MouseButtons.Left) return;
        Control c = (Control)s; Point p = c == this ? e.Location : new Point(e.X + c.Left, e.Y + c.Top);
        Location = new Point(Location.X + p.X - drag.X - (c == this ? 0 : c.Left), Location.Y + p.Y - drag.Y - (c == this ? 0 : c.Top));
    }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); SavePos(); }
    void Upd() {
        Dictionary<string, string> d = Data.Status();
        if (!Data.Fresh(d)) { l1.Text = "Fans: no data"; l2.Text = "service not reporting"; l3.Text = ""; return; }
        l1.Text = "Water " + Data.G(d, "water_est_c") + " C";
        l2.Text = string.Format("CPU {0}C {1}W  |  GPU {2}C {3}W", Data.G(d, "cpu_c"), Data.G(d, "cpu_w"), Data.G(d, "gpu_c"), Data.G(d, "gpu_w"));
        l3.Text = string.Format("Rad {0}%  Pump {1}%  Case {2}%  ({3})", Data.G(d, "radiator_pct"), Data.G(d, "pump_pct"), Data.G(d, "case_pct"), Data.G(d, "mode"));
        l1.ForeColor = Data.G(d, "mode") == "EMERGENCY" ? Theme.Coral : Theme.Aqua;
    }
    void LoadPos() {
        try {
            foreach (string l in File.ReadAllLines(ini)) {
                string[] kv = l.Split('='); if (kv.Length != 2) continue; int v;
                if (kv[0] == "x" && int.TryParse(kv[1], out v)) Left = v; if (kv[0] == "y" && int.TryParse(kv[1], out v)) Top = v;
                if (kv[0] == "opacity" && int.TryParse(kv[1], out v)) baseOp = Math.Max(15, Math.Min(100, v)) / 100.0; if (kv[0] == "locked") locked = kv[1] == "1"; if (kv[0] == "topmost") TopMost = kv[1] == "1"; if (kv[0] == "hover_full") hoverFull = kv[1] == "1";
            }
        } catch (Exception) { }
    }
    void SavePos() {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(ini));
            string vis = "1"; try { foreach (string l in File.ReadAllLines(ini)) if (l == "visible=0") vis = "0"; } catch (Exception) { }
            string body = string.Format("x={0}\r\ny={1}\r\nopacity={2}\r\nlocked={3}\r\ntopmost={4}\r\nhover_full={5}\r\nvisible={6}\r\n", Left, Top, (int)Math.Round(baseOp * 100), locked ? 1 : 0, TopMost ? 1 : 0, hoverFull ? 1 : 0, vis);
            File.WriteAllText(ini, body);
        } catch (Exception) { }
    }
    void SaveVisible(bool v) {
        try { List<string> o = new List<string>(); if (File.Exists(ini)) foreach (string l in File.ReadAllLines(ini)) if (!l.StartsWith("visible=")) o.Add(l); o.Add("visible=" + (v ? "1" : "0")); Directory.CreateDirectory(Path.GetDirectoryName(ini)); File.WriteAllLines(ini, o.ToArray()); } catch (Exception) { }
    }
    void MarkOp(ToolStripMenuItem om) { foreach (ToolStripItem i in om.DropDownItems) { ToolStripMenuItem mi = i as ToolStripMenuItem; if (mi != null) mi.Checked = (int)mi.Tag == (int)Math.Round(baseOp * 100); } }
    void HoverTick() {
        bool inside = Bounds.Contains(Control.MousePosition) || (ContextMenuStrip != null && ContextMenuStrip.Visible);
        if (inside == hovering) return; hovering = inside;
        Opacity = (hovering && hoverFull) ? 1.0 : baseOp;
    }
    void ClampToScreen() {
        Rectangle r = new Rectangle(Left, Top, Width, Height); bool ok = false;
        foreach (Screen sc in Screen.AllScreens) { Rectangle i = Rectangle.Intersect(sc.WorkingArea, r); if (i.Width >= 60 && i.Height >= 40) { ok = true; break; } }
        if (!ok) Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - 320, 40);
    }
}

static class FanApp {
    [STAThread]
    static void Main(string[] args) {
        Application.EnableVisualStyles();
        if (args.Length > 0 && args[0] == "--flyout") { Flyout.Run(args.Length > 1 ? args[1] : "left"); return; }
        if (args.Length > 1 && args[0] == "--flyout-shot") { int sk = -1; if (args.Length > 3) int.TryParse(args[3], out sk); Flyout.Shot(args[1], args.Length > 2 ? args[2] : "left", sk); return; }
        if (args.Length > 0 && args[0] == "--widget") {
            bool first; System.Threading.Mutex mx = new System.Threading.Mutex(true, "MooseNetFanWidget", out first);
            if (!first && args.Length > 1 && args[1] == "--wait") { for (int i = 0; i < 40 && !first; i++) { try { first = mx.WaitOne(250); } catch (System.Threading.AbandonedMutexException) { first = true; } } }   // restart hand-over
            if (!first) return;
            Application.Run(new BubbleWidget()); GC.KeepAlive(mx); return;
        }
        bool f2; System.Threading.Mutex m2 = new System.Threading.Mutex(true, "MooseNetFanApp", out f2); if (!f2) return;
        Application.Run(new MainForm()); GC.KeepAlive(m2);
    }
}
