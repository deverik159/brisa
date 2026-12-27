using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Brisa
{
    // Fondos, cursores e iconos dibujados por Brisa: no hay nada que descargar.
    public static class Art
    {
        public static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        static BitmapSource Paint(int w, int h, Action<DrawingContext> draw)
        {
            var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (var dc = v.RenderOpen()) draw(dc);
            var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            b.Render(v); b.Freeze(); return b;
        }
        public static void SavePng(BitmapSource b, string file)
        {
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
            string tmp = file + ".tmp";
            using (var f = File.Create(tmp)) e.Save(f);
            File.Delete(file); File.Move(tmp, file);
        }

        // ---------- Fondos ----------
        public class Scene { public string Name; public Color Top, Low, Far, Near, Sun; public double SunX, SunY; public int Seed; }
        static Scene S(string n, string top, string low, string far, string near, string sun, double x, double y, int seed)
        { return new Scene { Name = n, Top = C(top), Low = C(low), Far = C(far), Near = C(near), Sun = C(sun), SunX = x, SunY = y, Seed = seed }; }

        public static readonly Scene[] Scenes = {
            S("Brisa", "#0C1F1B", "#2E7D66", "#2A6F5C", "#07130F", "#B8F5DC", 0.72, 0.36, 3),
            S("Océano", "#0A1730", "#3D7FB8", "#2C6396", "#050D1C", "#CDE9FF", 0.30, 0.34, 8),
            S("Atardecer", "#2B1B3D", "#F08A5D", "#A9495B", "#170C20", "#FFE1A8", 0.62, 0.50, 5),
            S("Lavanda", "#241F45", "#A894E0", "#6F5BB0", "#120E26", "#F3E9FF", 0.38, 0.38, 12),
            S("Arena", "#E9D8BD", "#F7EAD3", "#D9B98C", "#8C6239", "#FFFFFF", 0.70, 0.30, 7),
            S("Grafito", "#15181B", "#4A5157", "#3A4046", "#0B0D0F", "#D6DCE1", 0.50, 0.34, 10) };

        public static BitmapSource Render(Scene s, int w, int h)
        {
            return Paint(w, h, dc =>
            {
                dc.DrawRectangle(new LinearGradientBrush(s.Top, s.Low, 90), null, new Rect(0, 0, w, h));
                var c = new Point(s.SunX * w, s.SunY * h);
                var glow = new RadialGradientBrush(Color.FromArgb(120, s.Sun.R, s.Sun.G, s.Sun.B), Color.FromArgb(0, s.Sun.R, s.Sun.G, s.Sun.B));
                dc.DrawEllipse(glow, null, c, h * 0.75, h * 0.75);
                dc.DrawEllipse(new SolidColorBrush(s.Sun) { Opacity = 0.9 }, null, c, h * 0.075, h * 0.075);
                const int layers = 6;
                for (int i = 0; i < layers; i++)
                {
                    double t = i / (layers - 1.0), y0 = h * (0.52 + 0.40 * t), amp = h * (0.05 + 0.035 * t);
                    double f1 = 1.1 + 0.35 * ((s.Seed * (i + 2)) % 5), f2 = 2.3 + 0.4 * ((s.Seed + i * 3) % 4), ph = s.Seed * 1.7 + i * 2.1;
                    var g = new StreamGeometry();
                    using (var p = g.Open())
                    {
                        p.BeginFigure(new Point(0, h), true, true);
                        for (int k = 0; k <= 160; k++)
                        {
                            double x = k / 160.0;
                            p.LineTo(new Point(x * w, y0 + amp * (Math.Sin(x * Math.PI * f1 + ph) + 0.35 * Math.Sin(x * Math.PI * f2 + ph * 1.6))), true, true);
                        }
                        p.LineTo(new Point(w, h), true, true);
                    }
                    var col = Mix(s.Far, s.Near, t);
                    var fill = new LinearGradientBrush { StartPoint = new Point(0, y0 - amp), EndPoint = new Point(0, h), MappingMode = BrushMappingMode.Absolute };
                    fill.GradientStops.Add(new GradientStop(Mix(col, s.Low, 0.22 * (1 - t)), 0)); fill.GradientStops.Add(new GradientStop(Mix(col, s.Near, 0.55), 1));
                    dc.DrawGeometry(fill, null, g);
                }
            });
        }

        // ---------- Cursores: dibujados sobre una cuadrícula de 32 ----------
        public class Shape { public string Role, Path; public double X, Y, Turn; public bool Stroke; }
        const string Double = "M16,3 L22,10 H18.2 V22 H22 L16,29 L10,22 H13.8 V10 H10 Z";
        public static readonly Shape[] Cursors = {
            new Shape { Role = "Arrow", Path = "M4,2.5 L4,24.5 L9.6,19.4 L13.4,28 L17.4,26.2 L13.7,17.9 L21.3,17.4 Z", X = 4, Y = 2.5 },
            new Shape { Role = "Hand", Path = "M10.5,5 A2.25,2.25 0 0 1 15,5 V12.6 A2.1,2.1 0 0 1 19.2,13.2 A2.1,2.1 0 0 1 23.2,14 A2,2 0 0 1 27,15 V21 C27,26.5 24,29.3 19,29.3 C15,29.3 12.8,27.8 11,25 L5.4,17.6 C3.9,15 7,12.6 9,14.6 L10.5,16.3 Z", X = 12.7, Y = 3 },
            new Shape { Role = "IBeam", Path = "M12,4.5 H20 M16,4.5 V27.5 M12,27.5 H20", X = 16, Y = 16, Stroke = true },
            new Shape { Role = "Crosshair", Path = "M16,4 V28 M4,16 H28", X = 16, Y = 16, Stroke = true },
            new Shape { Role = "No", Path = "M16,5 A11,11 0 1 1 15.99,5 M8.4,8.4 L23.6,23.6", X = 16, Y = 16, Stroke = true },
            new Shape { Role = "SizeNS", Path = Double, X = 16, Y = 16 },
            new Shape { Role = "SizeWE", Path = Double, X = 16, Y = 16, Turn = 90 },
            new Shape { Role = "SizeNWSE", Path = Double, X = 16, Y = 16, Turn = -45 },
            new Shape { Role = "SizeNESW", Path = Double, X = 16, Y = 16, Turn = 45 },
            new Shape { Role = "SizeAll", Path = "M16,2 L20.5,7.5 H17.6 V14.4 H24.5 V11.5 L30,16 L24.5,20.5 V17.6 H17.6 V24.5 H20.5 L16,30 L11.5,24.5 H14.4 V17.6 H7.5 V20.5 L2,16 L7.5,11.5 V14.4 H14.4 V7.5 H11.5 Z", X = 16, Y = 16 },
            new Shape { Role = "UpArrow", Path = "M16,3 L23,11.5 H18.4 V28 H13.6 V11.5 H9 Z", X = 16, Y = 3 } };

        static Pen Pen(Color c, double w) { return new Pen(new SolidColorBrush(c), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; }

        static BitmapSource RenderCursor(Shape s, Color fill, Color line, int size)
        {
            return Paint(size, size, dc =>
            {
                dc.PushTransform(new ScaleTransform(size / 32.0, size / 32.0));
                dc.PushTransform(new RotateTransform(s.Turn, 16, 16));
                var g = Geometry.Parse(s.Path);
                if (s.Stroke) { dc.DrawGeometry(null, Pen(line, 4.6), g); dc.DrawGeometry(null, Pen(fill, 2.2), g); }
                else { dc.DrawGeometry(null, Pen(line, 3), g); dc.DrawGeometry(new SolidColorBrush(fill), null, g); }
            });
        }
        public static void SaveCursor(Shape s, Color fill, Color line, string file)
        {
            var sizes = new[] { 32, 48, 64, 96 }; var frames = new List<BitmapSource>();
            foreach (int n in sizes) frames.Add(RenderCursor(s, fill, line, n));
            Pack(file, 2, frames, s.X / 32, s.Y / 32);
        }

        // ---------- Iconos ----------
        public class Glyph { public string Text; public bool Dot, Folder; }
        static Glyph T(string s) { return new Glyph { Text = s }; }
        static Glyph F(string s) { return new Glyph { Text = s, Folder = true }; }
        public static readonly Dictionary<string, Glyph> Icons = new Dictionary<string, Glyph> {
            { "Equipo", T("\uE7F4") }, { "Usuario", T("\uE77B") }, { "Red", T("\uE774") }, { "Vacia", T("\uE74D") }, { "Llena", new Glyph { Text = "\uE74D", Dot = true } },
            { "Disco", T("\uEDA2") }, { "Carpeta", F("") }, { "Escritorio", F("\uE7F4") }, { "Descargas", F("\uE896") }, { "Documentos", F("\uE8A5") },
            { "Imagenes", F("\uE8B9") }, { "Musica", F("\uE8D6") }, { "Videos", F("\uE714") } };

        static void Label(DrawingContext dc, string glyph, double size, double em, double cx, double cy)
        {
            var t = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe Fluent Icons, Segoe MDL2 Assets"), size * em, Brushes.White, 1.0);
            dc.DrawText(t, new Point(size * cx - t.Width / 2, size * cy - t.Height / 2));
        }
        static void Tile(DrawingContext dc, Color a, Color b, int size)
        {
            double m = size * 0.04, r = size * 0.24;
            dc.DrawRoundedRectangle(new LinearGradientBrush(a, b, 60), null, new Rect(m, m, size - 2 * m, size - 2 * m), r, r);
        }

        public static BitmapSource RenderIcon(Glyph g, Color a, Color b, int size)
        {
            return Paint(size, size, dc =>
            {
                if (g.Folder)
                {
                    dc.PushTransform(new ScaleTransform(size / 64.0, size / 64.0));
                    dc.DrawGeometry(new SolidColorBrush(Mix(b, Colors.Black, 0.18)), null, Geometry.Parse("M4,16 A5,5 0 0 1 9,11 H22 L29,17 H55 A5,5 0 0 1 60,22 V30 H4 Z"));
                    dc.DrawRoundedRectangle(new LinearGradientBrush(Mix(a, Colors.White, 0.12), b, 90), null, new Rect(4, 22, 56, 33), 5, 5);
                    dc.Pop();
                    if (g.Text != "") Label(dc, g.Text, size, 0.34, 0.5, 0.605);
                    return;
                }
                Tile(dc, a, b, size);
                Label(dc, g.Text, size, 0.52, 0.5, 0.5);
                if (g.Dot) dc.DrawEllipse(Brushes.White, null, new Point(size * 0.77, size * 0.25), size * 0.085, size * 0.085);
            });
        }
        static void SaveSizes(string file, Func<int, BitmapSource> draw)
        {
            var frames = new List<BitmapSource>();
            foreach (int n in new[] { 16, 24, 32, 48, 64, 256 }) frames.Add(draw(n));
            Pack(file, 1, frames, 0, 0);
        }
        public static void SaveIcon(Glyph g, Color a, Color b, string file) { SaveSizes(file, n => RenderIcon(g, a, b, n)); }

        // El icono original del programa sobre una placa del color del pack: sigue siendo reconocible.
        public static BitmapSource RenderApp(BitmapSource app, Color a, Color b, int size)
        {
            return Paint(size, size, dc =>
            {
                Tile(dc, Mix(a, Colors.White, 0.25), b, size);
                double m = size * 0.19; dc.DrawImage(app, new Rect(m, m, size - 2 * m, size - 2 * m));
            });
        }
        public static void SaveApp(BitmapSource app, Color a, Color b, string file) { SaveSizes(file, n => RenderApp(app, a, b, n)); }

        // Una imagen de la tienda convertida en icono de Windows.
        public static void SavePicture(BitmapSource s, string file)
        {
            SaveSizes(file, n => { var t = new TransformedBitmap(s, new ScaleTransform((double)n / s.PixelWidth, (double)n / s.PixelHeight)); t.Freeze(); return t; });
        }

        // Escribe .ico (tipo 1) o .cur (tipo 2), que solo se diferencian en el punto activo.
        static void Pack(string file, short type, List<BitmapSource> frames, double hx, double hy)
        {
            var data = new List<byte[]>();
            foreach (var f in frames) data.Add(f.PixelWidth >= 256 ? Png(f) : Dib(f));
            string tmp = file + ".tmp";
            using (var w = new BinaryWriter(File.Create(tmp)))
            {
                w.Write((short)0); w.Write(type); w.Write((short)frames.Count);
                int at = 6 + 16 * frames.Count;
                for (int i = 0; i < frames.Count; i++)
                {
                    int n = frames[i].PixelWidth;
                    w.Write((byte)(n % 256)); w.Write((byte)(n % 256)); w.Write((short)0);
                    w.Write(type == 2 ? (short)Math.Round(hx * n) : (short)1); w.Write(type == 2 ? (short)Math.Round(hy * n) : (short)32);
                    w.Write(data[i].Length); w.Write(at); at += data[i].Length;
                }
                foreach (var d in data) w.Write(d);
            }
            File.Delete(file); File.Move(tmp, file);
        }
        static byte[] Png(BitmapSource b)
        {
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
            using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); }
        }
        static byte[] Dib(BitmapSource b)
        {
            int n = b.PixelWidth, stride = n * 4, mask = (n + 31) / 32 * 4;
            var px = new byte[stride * n]; new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0).CopyPixels(px, stride, 0);
            using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
            {
                w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(px.Length + mask * n);
                w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = n - 1; y >= 0; y--) w.Write(px, y * stride, stride);
                w.Write(new byte[mask * n]);
                return m.ToArray();
            }
        }
    }
}
