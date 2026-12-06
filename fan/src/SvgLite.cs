// SvgLite - small SVG rasteriser for Stream Deck key icons (GDI+). Covers what plugin icons use:
// svg/g/path/rect/circle/ellipse/line/polyline/polygon/text, transforms, fill/stroke/opacity, fill-rule,
// style="", linear/radial gradients (approximated), defs/use by id. Unsupported bits (filters, masks, clip paths) are ignored.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

static class SvgLite {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    class Ctx { public string Fill = "black", Stroke = "none", FillRule = "nonzero", LineCap = "butt", LineJoin = "miter", FontFamily = "Segoe UI", Anchor = "start", FontWeight = "normal";
                public float StrokeW = 1, FillOp = 1, StrokeOp = 1, Op = 1, FontSize = 16; public string Color = "white";
                public Ctx Copy() { return (Ctx)MemberwiseClone(); } }
    static Dictionary<string, XmlElement> ids;

    public static Bitmap Render(string svg, int size) {
        XmlDocument doc = new XmlDocument(); doc.XmlResolver = null;
        XmlReaderSettings rs = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using (XmlReader r = XmlReader.Create(new System.IO.StringReader(svg), rs)) doc.Load(r);
        XmlElement root = doc.DocumentElement; if (root == null || root.LocalName != "svg") return null;
        ids = new Dictionary<string, XmlElement>();
        foreach (XmlNode n in root.SelectNodes("//*")) { XmlElement e = n as XmlElement; if (e != null && e.HasAttribute("id")) ids[e.GetAttribute("id")] = e; }
        float vx = 0, vy = 0, vw = Num(root.GetAttribute("width"), 0), vh = Num(root.GetAttribute("height"), 0);
        string vb = root.GetAttribute("viewBox");
        if (vb != "") { float[] v = Nums(vb); if (v.Length == 4) { vx = v[0]; vy = v[1]; vw = v[2]; vh = v[3]; } }
        if (vw <= 0) vw = 144; if (vh <= 0) vh = vw;
        Bitmap b = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(b)) {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            float s = Math.Min(size / vw, size / vh);
            g.TranslateTransform((size - vw * s) / 2, (size - vh * s) / 2); g.ScaleTransform(s, s); g.TranslateTransform(-vx, -vy);
            Ctx c = new Ctx(); Apply(root, c); Children(g, root, c);
        }
        return b;
    }

    static void Children(Graphics g, XmlElement e, Ctx c) { foreach (XmlNode n in e.ChildNodes) { XmlElement ch = n as XmlElement; if (ch != null) Node(g, ch, c); } }

    static void Node(Graphics g, XmlElement e, Ctx parent) {
        string tag = e.LocalName;
        if (tag == "defs" || tag == "clipPath" || tag == "mask" || tag == "linearGradient" || tag == "radialGradient" || tag == "title" || tag == "desc" || tag == "style" || tag == "filter" || tag == "symbol" || tag == "pattern" || tag == "metadata") return;
        Ctx c = parent.Copy(); c.Op = 1; Apply(e, c);
        if (Attr(e, "display") == "none" || Attr(e, "visibility") == "hidden") return;
        GraphicsState saved = g.Save();
        try {
            string tf = e.GetAttribute("transform"); if (tf != "") using (Matrix m = Transform(tf)) g.MultiplyTransform(m);
            float op = parent.Op * c.Op; c.Op = op;
            switch (tag) {
                case "svg": case "g": case "a": Children(g, e, c); break;
                case "use": {
                    string href = e.GetAttribute("href"); if (href == "") href = e.GetAttribute("xlink:href");
                    XmlElement t; if (href.StartsWith("#") && ids.TryGetValue(href.Substring(1), out t) && t != e) { g.TranslateTransform(Num(e.GetAttribute("x"), 0), Num(e.GetAttribute("y"), 0)); if (t.LocalName == "symbol") Children(g, t, c); else Node(g, t, c); }
                    break; }
                case "text": Text(g, e, c); break;
                default: using (GraphicsPath p = Shape(e)) if (p != null) Paint(g, p, c); break;
            }
        } catch (Exception) { }
        g.Restore(saved);
    }

    static GraphicsPath Shape(XmlElement e) {
        GraphicsPath p = new GraphicsPath();
        switch (e.LocalName) {
            case "path": PathData(p, e.GetAttribute("d")); break;
            case "rect": {
                float x = Num(e.GetAttribute("x"), 0), y = Num(e.GetAttribute("y"), 0), w = Num(e.GetAttribute("width"), 0), h = Num(e.GetAttribute("height"), 0);
                if (w <= 0 || h <= 0) return null;
                float rx = Num(e.GetAttribute("rx"), -1), ry = Num(e.GetAttribute("ry"), -1); if (rx < 0) rx = ry; if (ry < 0) ry = rx; rx = Math.Min(Math.Max(rx, 0), w / 2); ry = Math.Min(Math.Max(ry, 0), h / 2);
                if (rx <= 0) p.AddRectangle(new RectangleF(x, y, w, h));
                else { p.AddArc(x, y, rx * 2, ry * 2, 180, 90); p.AddArc(x + w - rx * 2, y, rx * 2, ry * 2, 270, 90); p.AddArc(x + w - rx * 2, y + h - ry * 2, rx * 2, ry * 2, 0, 90); p.AddArc(x, y + h - ry * 2, rx * 2, ry * 2, 90, 90); p.CloseFigure(); }
                break; }
            case "circle": { float cx = Num(e.GetAttribute("cx"), 0), cy = Num(e.GetAttribute("cy"), 0), r = Num(e.GetAttribute("r"), 0); if (r <= 0) return null; p.AddEllipse(cx - r, cy - r, r * 2, r * 2); break; }
            case "ellipse": { float cx = Num(e.GetAttribute("cx"), 0), cy = Num(e.GetAttribute("cy"), 0), rx = Num(e.GetAttribute("rx"), 0), ry = Num(e.GetAttribute("ry"), 0); if (rx <= 0 || ry <= 0) return null; p.AddEllipse(cx - rx, cy - ry, rx * 2, ry * 2); break; }
            case "line": p.AddLine(Num(e.GetAttribute("x1"), 0), Num(e.GetAttribute("y1"), 0), Num(e.GetAttribute("x2"), 0), Num(e.GetAttribute("y2"), 0)); break;
            case "polyline": case "polygon": {
                float[] v = Nums(e.GetAttribute("points")); if (v.Length < 4) return null;
                PointF[] pts = new PointF[v.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(v[i * 2], v[i * 2 + 1]);
                p.AddLines(pts); if (e.LocalName == "polygon") p.CloseFigure(); break; }
            default: p.Dispose(); return null;
        }
        return p;
    }

    static void Paint(Graphics g, GraphicsPath p, Ctx c) {
        p.FillMode = c.FillRule == "evenodd" ? FillMode.Alternate : FillMode.Winding;
        using (Brush fb = MakeBrush(c.Fill, c.FillOp * c.Op, p, c)) if (fb != null) g.FillPath(fb, p);
        if (c.Stroke != "none" && c.StrokeW > 0) {
            using (Brush sb = MakeBrush(c.Stroke, c.StrokeOp * c.Op, p, c)) if (sb != null) using (Pen pen = new Pen(sb, c.StrokeW)) {
                pen.StartCap = pen.EndCap = c.LineCap == "round" ? LineCap.Round : c.LineCap == "square" ? LineCap.Square : LineCap.Flat;
                pen.LineJoin = c.LineJoin == "round" ? LineJoin.Round : c.LineJoin == "bevel" ? LineJoin.Bevel : LineJoin.MiterClipped;
                g.DrawPath(pen, p);
            }
        }
    }

    static Brush MakeBrush(string paint, float op, GraphicsPath p, Ctx c) {
        if (paint == null || paint == "none" || op <= 0) return null;
        Match m = Regex.Match(paint, @"url\(\s*#([^)\s]+)\s*\)");
        if (m.Success) {
            XmlElement gr; if (!ids.TryGetValue(m.Groups[1].Value, out gr)) return null;
            List<float> pos = new List<float>(); List<Color> cols = new List<Color>(); CollectStops(gr, pos, cols, 0);
            if (cols.Count == 0) return null;
            for (int i = 0; i < cols.Count; i++) cols[i] = Color.FromArgb((int)(cols[i].A * op), cols[i]);
            if (cols.Count == 1) return new SolidBrush(cols[0]);
            RectangleF bb = p.GetBounds(); if (bb.Width < 0.01f) bb.Width = 0.01f; if (bb.Height < 0.01f) bb.Height = 0.01f;
            if (gr.LocalName == "radialGradient") {   // approximate: path gradient over the bounds' ellipse, centre colour = first stop
                GraphicsPath ep = new GraphicsPath(); ep.AddEllipse(bb.X - bb.Width * 0.2f, bb.Y - bb.Height * 0.2f, bb.Width * 1.4f, bb.Height * 1.4f);
                PathGradientBrush pg = new PathGradientBrush(ep); pg.CenterColor = cols[0]; pg.SurroundColors = new[] { cols[cols.Count - 1] }; return pg;
            }
            bool user = gr.GetAttribute("gradientUnits") == "userSpaceOnUse";
            float x1 = Frac(gr.GetAttribute("x1"), 0), y1 = Frac(gr.GetAttribute("y1"), 0), x2 = Frac(gr.GetAttribute("x2"), 1), y2 = Frac(gr.GetAttribute("y2"), 0);
            if (user) { x1 = Num(gr.GetAttribute("x1"), bb.Left); y1 = Num(gr.GetAttribute("y1"), bb.Top); x2 = Num(gr.GetAttribute("x2"), bb.Right); y2 = Num(gr.GetAttribute("y2"), bb.Top); }
            else { x1 = bb.X + x1 * bb.Width; y1 = bb.Y + y1 * bb.Height; x2 = bb.X + x2 * bb.Width; y2 = bb.Y + y2 * bb.Height; }
            if (Math.Abs(x2 - x1) < 0.01f && Math.Abs(y2 - y1) < 0.01f) return new SolidBrush(cols[0]);
            LinearGradientBrush lb = new LinearGradientBrush(new PointF(x1, y1), new PointF(x2, y2), cols[0], cols[cols.Count - 1]) { WrapMode = WrapMode.TileFlipXY };
            ColorBlend cb = new ColorBlend(cols.Count + 2); List<float> P = new List<float>(); List<Color> C = new List<Color>();
            P.Add(0); C.Add(cols[0]); for (int i = 0; i < cols.Count; i++) { float v = Math.Max(P[P.Count - 1], Math.Min(1, pos[i])); P.Add(v); C.Add(cols[i]); } P.Add(1); C.Add(cols[cols.Count - 1]);
            cb.Positions = P.ToArray(); cb.Colors = C.ToArray(); try { lb.InterpolationColors = cb; } catch (Exception) { }
            return lb;
        }
        Color? col = ParseColor(paint == "currentColor" ? c.Color : paint); if (col == null) return null;
        return new SolidBrush(Color.FromArgb((int)Math.Max(0, Math.Min(255, col.Value.A * op)), col.Value));
    }
    static void CollectStops(XmlElement gr, List<float> pos, List<Color> cols, int depth) {
        foreach (XmlNode n in gr.ChildNodes) {
            XmlElement s = n as XmlElement; if (s == null || s.LocalName != "stop") continue;
            Dictionary<string, string> st = Style(s); string sc = st.ContainsKey("stop-color") ? st["stop-color"] : s.GetAttribute("stop-color"); if (sc == "") sc = "black";
            string so = st.ContainsKey("stop-opacity") ? st["stop-opacity"] : s.GetAttribute("stop-opacity");
            Color? c = ParseColor(sc); if (c == null) continue; float o = Num(so, 1);
            cols.Add(Color.FromArgb((int)(c.Value.A * Math.Max(0, Math.Min(1, o))), c.Value)); pos.Add(Frac(s.GetAttribute("offset"), 0));
        }
        if (cols.Count == 0 && depth < 4) { string href = gr.GetAttribute("href"); if (href == "") href = gr.GetAttribute("xlink:href"); XmlElement t; if (href.StartsWith("#") && ids.TryGetValue(href.Substring(1), out t)) CollectStops(t, pos, cols, depth + 1); }
    }

    static void Text(Graphics g, XmlElement e, Ctx c) {
        string txt = e.InnerText.Trim(); if (txt == "") return;
        float x = Num(e.GetAttribute("x"), 0), y = Num(e.GetAttribute("y"), 0);
        string fam = c.FontFamily.Split(',')[0].Trim().Trim('\'', '"'); FontStyle fs = c.FontWeight == "bold" || c.FontWeight == "700" || c.FontWeight == "600" || c.FontWeight == "800" ? FontStyle.Bold : FontStyle.Regular;
        try {
            using (FontFamily ff = new FontFamily(fam)) using (GraphicsPath p = new GraphicsPath()) {
                StringFormat sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = c.Anchor == "middle" ? StringAlignment.Center : c.Anchor == "end" ? StringAlignment.Far : StringAlignment.Near };
                float asc = c.FontSize * ff.GetCellAscent(fs) / ff.GetEmHeight(fs);
                p.AddString(txt, ff, (int)fs, c.FontSize, new PointF(x, y - asc), sf); Paint(g, p, c);
            }
        } catch (Exception) { using (FontFamily ff = new FontFamily("Segoe UI")) using (GraphicsPath p = new GraphicsPath()) { p.AddString(txt, ff, (int)fs, c.FontSize, new PointF(x, y - c.FontSize), StringFormat.GenericTypographic); Paint(g, p, c); } }
    }

    // ---- attributes / style ----
    static Dictionary<string, string> Style(XmlElement e) {
        Dictionary<string, string> d = new Dictionary<string, string>();
        foreach (string part in e.GetAttribute("style").Split(';')) { int i = part.IndexOf(':'); if (i > 0) d[part.Substring(0, i).Trim().ToLowerInvariant()] = part.Substring(i + 1).Trim(); }
        return d;
    }
    static string Attr(XmlElement e, string name) { Dictionary<string, string> s = Style(e); return s.ContainsKey(name) ? s[name] : e.GetAttribute(name); }
    static void Apply(XmlElement e, Ctx c) {
        Dictionary<string, string> s = Style(e);
        Func<string, string> A = n => s.ContainsKey(n) ? s[n] : (e.HasAttribute(n) ? e.GetAttribute(n) : null);
        string v;
        if ((v = A("color")) != null && v != "inherit") c.Color = v;
        if ((v = A("fill")) != null && v != "inherit") c.Fill = v;
        if ((v = A("stroke")) != null && v != "inherit") c.Stroke = v;
        if ((v = A("stroke-width")) != null) c.StrokeW = Num(v, c.StrokeW);
        if ((v = A("fill-opacity")) != null) c.FillOp = Frac(v, 1);
        if ((v = A("stroke-opacity")) != null) c.StrokeOp = Frac(v, 1);
        if ((v = A("opacity")) != null) c.Op = Frac(v, 1);
        if ((v = A("fill-rule")) != null) c.FillRule = v;
        if ((v = A("stroke-linecap")) != null) c.LineCap = v;
        if ((v = A("stroke-linejoin")) != null) c.LineJoin = v;
        if ((v = A("font-size")) != null) c.FontSize = Num(v, c.FontSize);
        if ((v = A("font-family")) != null) c.FontFamily = v;
        if ((v = A("font-weight")) != null) c.FontWeight = v;
        if ((v = A("text-anchor")) != null) c.Anchor = v;
    }
    static Color? ParseColor(string s) {
        if (string.IsNullOrEmpty(s)) return null; s = s.Trim(); if (s == "none" || s == "transparent") return null;
        try {
            if (s.StartsWith("#")) {
                string h = s.Substring(1); if (h.Length == 3 || h.Length == 4) { StringBuilder sb = new StringBuilder(); foreach (char ch in h) sb.Append(ch).Append(ch); h = sb.ToString(); }
                int r = Convert.ToInt32(h.Substring(0, 2), 16), gg = Convert.ToInt32(h.Substring(2, 2), 16), b = Convert.ToInt32(h.Substring(4, 2), 16), a = h.Length >= 8 ? Convert.ToInt32(h.Substring(6, 2), 16) : 255;
                return Color.FromArgb(a, r, gg, b);
            }
            Match m = Regex.Match(s, @"rgba?\(([^)]*)\)");
            if (m.Success) {
                string[] p = m.Groups[1].Value.Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
                Func<string, int> ch = x => x.EndsWith("%") ? (int)(float.Parse(x.TrimEnd('%'), Inv) * 2.55f) : (int)float.Parse(x, Inv);
                int a = p.Length > 3 ? (int)(Frac(p[3], 1) * 255) : 255;
                return Color.FromArgb(Clamp(a), Clamp(ch(p[0])), Clamp(ch(p[1])), Clamp(ch(p[2])));
            }
            Color nc = Color.FromName(s); if (nc.IsKnownColor || nc.A > 0) return nc;
        } catch (Exception) { }
        return null;
    }
    static int Clamp(int v) { return Math.Max(0, Math.Min(255, v)); }
    static float Num(string s, float def) {
        if (string.IsNullOrEmpty(s)) return def; Match m = Regex.Match(s, @"[-+]?(\d*\.\d+|\d+\.?)([eE][-+]?\d+)?");
        float v; return m.Success && float.TryParse(m.Value, NumberStyles.Float, Inv, out v) ? v : def;
    }
    static float Frac(string s, float def) { if (string.IsNullOrEmpty(s)) return def; s = s.Trim(); if (s.EndsWith("%")) return Num(s, def * 100) / 100f; return Num(s, def); }
    static float[] Nums(string s) {
        List<float> l = new List<float>(); foreach (Match m in Regex.Matches(s ?? "", @"[-+]?(\d*\.\d+|\d+\.?)([eE][-+]?\d+)?")) { float v; if (float.TryParse(m.Value, NumberStyles.Float, Inv, out v)) l.Add(v); }
        return l.ToArray();
    }
    static Matrix Transform(string t) {
        Matrix m = new Matrix();
        foreach (Match f in Regex.Matches(t, @"(matrix|translate|scale|rotate|skewX|skewY)\s*\(([^)]*)\)")) {
            float[] a = Nums(f.Groups[2].Value);
            switch (f.Groups[1].Value) {
                case "matrix": if (a.Length == 6) using (Matrix n = new Matrix(a[0], a[1], a[2], a[3], a[4], a[5])) m.Multiply(n, MatrixOrder.Prepend); break;
                case "translate": if (a.Length > 0) m.Translate(a[0], a.Length > 1 ? a[1] : 0, MatrixOrder.Prepend); break;
                case "scale": if (a.Length > 0) m.Scale(a[0], a.Length > 1 ? a[1] : a[0], MatrixOrder.Prepend); break;
                case "rotate": if (a.Length == 1) m.Rotate(a[0], MatrixOrder.Prepend); else if (a.Length >= 3) m.RotateAt(a[0], new PointF(a[1], a[2]), MatrixOrder.Prepend); break;
                case "skewX": if (a.Length > 0) m.Shear((float)Math.Tan(a[0] * Math.PI / 180), 0, MatrixOrder.Prepend); break;
                case "skewY": if (a.Length > 0) m.Shear(0, (float)Math.Tan(a[0] * Math.PI / 180), MatrixOrder.Prepend); break;
            }
        }
        return m;
    }

    // ---- path data ----
    static void PathData(GraphicsPath p, string d) {
        List<string> tok = new List<string>();
        foreach (Match m in Regex.Matches(d ?? "", @"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(\d*\.\d+|\d+\.?)([eE][-+]?\d+)?")) tok.Add(m.Value);
        int i = 0; char cmd = 'M'; PointF cur = PointF.Empty, start = PointF.Empty, lastCtl = PointF.Empty; char lastCmd = ' ';
        Func<float> N = () => float.Parse(tok[i++], NumberStyles.Float, Inv);
        Func<bool> HasNum = () => i < tok.Count && !char.IsLetter(tok[i][0]);
        // arc flags may be packed like "a1 1 0 01-1 1": split single-digit flags
        while (i < tok.Count) {
            if (char.IsLetter(tok[i][0])) { cmd = tok[i][0]; i++; }
            bool rel = char.IsLower(cmd); char C = char.ToUpperInvariant(cmd);
            if (C == 'Z') { p.CloseFigure(); cur = start; lastCmd = 'Z'; if (!HasNum()) continue; cmd = rel ? 'l' : 'L'; continue; }
            if (!HasNum()) { i++; continue; }
            try {
                switch (C) {
                    case 'M': { float x = N(), y = N(); if (rel) { x += cur.X; y += cur.Y; } p.StartFigure(); cur = start = new PointF(x, y); cmd = rel ? 'l' : 'L'; break; }
                    case 'L': { float x = N(), y = N(); if (rel) { x += cur.X; y += cur.Y; } PointF n = new PointF(x, y); p.AddLine(cur, n); cur = n; break; }
                    case 'H': { float x = N(); if (rel) x += cur.X; PointF n = new PointF(x, cur.Y); p.AddLine(cur, n); cur = n; break; }
                    case 'V': { float y = N(); if (rel) y += cur.Y; PointF n = new PointF(cur.X, y); p.AddLine(cur, n); cur = n; break; }
                    case 'C': { PointF c1 = P(N(), N(), rel, cur), c2 = P(N(), N(), rel, cur), e = P(N(), N(), rel, cur); p.AddBezier(cur, c1, c2, e); lastCtl = c2; cur = e; break; }
                    case 'S': { PointF c1 = "CS".IndexOf(lastCmd) >= 0 ? new PointF(2 * cur.X - lastCtl.X, 2 * cur.Y - lastCtl.Y) : cur; PointF c2 = P(N(), N(), rel, cur), e = P(N(), N(), rel, cur); p.AddBezier(cur, c1, c2, e); lastCtl = c2; cur = e; break; }
                    case 'Q': { PointF q = P(N(), N(), rel, cur), e = P(N(), N(), rel, cur); Quad(p, cur, q, e); lastCtl = q; cur = e; break; }
                    case 'T': { PointF q = "QT".IndexOf(lastCmd) >= 0 ? new PointF(2 * cur.X - lastCtl.X, 2 * cur.Y - lastCtl.Y) : cur; PointF e = P(N(), N(), rel, cur); Quad(p, cur, q, e); lastCtl = q; cur = e; break; }
                    case 'A': {
                        float rx = N(), ry = N(), rot = N(); float la = Flag(tok, ref i), sw = Flag(tok, ref i); PointF e = P(N(), N(), rel, cur);
                        Arc(p, cur, e, rx, ry, rot, la != 0, sw != 0); cur = e; break; }
                    default: i++; break;
                }
                lastCmd = C;
            } catch (Exception) { break; }
        }
    }
    static float Flag(List<string> tok, ref int i) {
        string t = tok[i];
        if (t.Length > 1 && (t[0] == '0' || t[0] == '1') && t[1] != '.') { tok[i] = t.Substring(1); return t[0] - '0'; }   // packed flags "01"
        i++; return float.Parse(t, NumberStyles.Float, Inv);
    }
    static PointF P(float x, float y, bool rel, PointF cur) { return rel ? new PointF(cur.X + x, cur.Y + y) : new PointF(x, y); }
    static void Quad(GraphicsPath p, PointF a, PointF q, PointF b) { p.AddBezier(a, new PointF(a.X + 2f / 3 * (q.X - a.X), a.Y + 2f / 3 * (q.Y - a.Y)), new PointF(b.X + 2f / 3 * (q.X - b.X), b.Y + 2f / 3 * (q.Y - b.Y)), b); }
    static void Arc(GraphicsPath p, PointF a, PointF b, float rx, float ry, float rotDeg, bool large, bool sweep) {
        if (rx == 0 || ry == 0) { p.AddLine(a, b); return; }
        rx = Math.Abs(rx); ry = Math.Abs(ry); double phi = rotDeg * Math.PI / 180, cp = Math.Cos(phi), sp = Math.Sin(phi);
        double dx = (a.X - b.X) / 2.0, dy = (a.Y - b.Y) / 2.0, x1 = cp * dx + sp * dy, y1 = -sp * dx + cp * dy;
        double lam = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry); if (lam > 1) { double s = Math.Sqrt(lam); rx = (float)(rx * s); ry = (float)(ry * s); }
        double num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1, den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
        double co = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, num / den));
        double cx1 = co * rx * y1 / ry, cy1 = -co * ry * x1 / rx;
        double cx = cp * cx1 - sp * cy1 + (a.X + b.X) / 2.0, cy = sp * cx1 + cp * cy1 + (a.Y + b.Y) / 2.0;
        double t1 = Math.Atan2((y1 - cy1) / ry, (x1 - cx1) / rx), t2 = Math.Atan2((-y1 - cy1) / ry, (-x1 - cx1) / rx), dt = t2 - t1;
        if (sweep && dt < 0) dt += 2 * Math.PI; else if (!sweep && dt > 0) dt -= 2 * Math.PI;
        int segs = (int)Math.Ceiling(Math.Abs(dt) / (Math.PI / 2)); if (segs < 1) segs = 1; double step = dt / segs;
        double k = 4.0 / 3 * Math.Tan(step / 4); PointF prev = a;
        for (int i = 0; i < segs; i++) {
            double s1 = t1 + i * step, s2 = s1 + step;
            Func<double, double, PointF> E = (ex, ey) => new PointF((float)(cx + cp * ex * rx - sp * ey * ry), (float)(cy + sp * ex * rx + cp * ey * ry));
            PointF c1 = E(Math.Cos(s1) - k * Math.Sin(s1), Math.Sin(s1) + k * Math.Cos(s1)), c2 = E(Math.Cos(s2) + k * Math.Sin(s2), Math.Sin(s2) - k * Math.Cos(s2)), e = i == segs - 1 ? b : E(Math.Cos(s2), Math.Sin(s2));
            p.AddBezier(prev, c1, c2, e); prev = e;
        }
    }
}
