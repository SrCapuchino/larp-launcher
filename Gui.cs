// Piezas de la interfaz WPF: arranque, tema, logo, ilustración, controles pequeños y diálogos.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace LarpLauncher
{
    static class Gui
    {
        public static ResourceDictionary Theme;

        static void LoadTheme()
        {
            if (Theme != null) return;
            using (var s = typeof(Gui).Assembly.GetManifestResourceStream("LarpLauncher.Theme.xaml"))
                Theme = (ResourceDictionary)XamlReader.Load(s);
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Application.Current.Resources.MergedDictionaries.Add(Theme);
        }

        public static void Run(bool capture, string pngBase)
        {
            LoadTheme();
            var app = Application.Current;
            app.DispatcherUnhandledException += (s, e) =>
            {
                Core.Log("ERROR inesperado: " + e.Exception);
                Dialog.Show(app.MainWindow, "Error inesperado", e.Exception.Message, "Vale");
                e.Handled = true;
            };
            var w = new MainWindow { CaptureBase = pngBase };
            app.MainWindow = w;
            app.Run(w);
        }

        public static void AlreadyOpen()
        {
            LoadTheme();
            Dialog.Show(null, "Rampa ya está abierto", "Busca su ventana en la barra de tareas.", "Vale");
        }

        // ---- recursos ----
        public static Brush B(string key) { return (Brush)Theme[key]; }
        public static Color C(string key) { return (Color)Theme[key]; }
        public static Style S(string key) { return (Style)Theme[key]; }
        public static FontFamily F(string key) { return (FontFamily)Theme[key]; }

        // ---- construcción rápida ----
        public static TextBlock T(string text, string style = null, double size = 0)
        {
            var t = new TextBlock { Text = text };
            if (style != null) t.Style = S(style);
            if (size > 0) t.FontSize = size;
            return t;
        }

        public static StackPanel V(params UIElement[] kids)
        {
            var p = new StackPanel();
            foreach (var k in kids) if (k != null) p.Children.Add(k);
            return p;
        }

        public static StackPanel H(params UIElement[] kids)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var k in kids) if (k != null) p.Children.Add(k);
            return p;
        }

        public static Border Card(UIElement child, string title = null)
        {
            var b = new Border { Style = S("Card") };
            if (title == null) { b.Child = child; return b; }
            var head = T(title, "H3", 14);
            head.Foreground = B("Sodium");
            var p = V(Gap(head, 0, 0, 0, 14), child);
            b.Child = p;
            return b;
        }

        public static T Gap<T>(T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }

        public static Button Btn(string text, string style, Action click)
        {
            var b = new Button { Content = text, Style = S(style) };
            if (click != null) b.Click += (s, e) => click();
            return b;
        }

        public static Ellipse Dot(Brush b) { return new Ellipse { Width = 8, Height = 8, Fill = b, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 10, 0) }; }

        // Fila de estado: punto de color y texto.
        public static Grid StatusRow(out Ellipse dot, out TextBlock text)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            dot = Dot(B("Mist"));
            text = T("", "Small", 13.5); text.Foreground = B("Foam");
            Grid.SetColumn(text, 1);
            g.Children.Add(dot); g.Children.Add(text);
            return g;
        }

        // Icono de línea para la barra lateral (geometría en una caja de 18×18).
        public static System.Windows.Shapes.Path Icon(string data)
        {
            var p = new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Width = 18, Height = 18, Stretch = Stretch.None, StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Margin = new Thickness(0, 0, 12, 0) };
            p.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Control), 1) });
            return p;
        }

        public static System.Windows.Shapes.Path Chevron(Brush b)
        {
            return new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L5,5 L10,0"), Stroke = b, StrokeThickness = 1.8, Width = 10, Height = 6, Stretch = Stretch.None,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 2, 0, 0) };
        }

        // ---- logo ----
        // Rampa: señal ámbar con una rampa que sube hacia la derecha y una bola que sale disparada de ella,
        // dejando una estela de dos trazos. Caja de 100×100.
        public static DrawingGroup Logo(bool detailed)
        {
            var g = new DrawingGroup();
            var sodium = new SolidColorBrush(Color.FromRgb(0xFF, 0xB2, 0x3F));
            var ink = new SolidColorBrush(Color.FromRgb(0x15, 0x26, 0x29));
            g.Children.Add(new GeometryDrawing(sodium, null, new RectangleGeometry(new Rect(0, 0, 100, 100), 22, 22)));
            if (detailed) g.Children.Add(new GeometryDrawing(null, new Pen(ink, 4.5), new RectangleGeometry(new Rect(8.5, 8.5, 83, 83), 14, 14)));
            // La rampa: cuña con la punta alta a la derecha y el borde de salida algo redondeado.
            g.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M20,77 L66,77 Q70,77 70,73 L70,49 Q70,45 66.5,47 L21.5,73 Q17,76 20,77 Z")));
            // La bola, ya en el aire, y su estela.
            g.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(76, 29), 9.5, 9.5)));
            if (detailed)
            {
                var trail = new Pen(ink, 4.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                g.Children.Add(new GeometryDrawing(null, trail, Geometry.Parse("M53,45 L62,38")));
                g.Children.Add(new GeometryDrawing(null, trail, Geometry.Parse("M44,42 L49,38")));
            }
            return g;
        }

        public static Image LogoImage(double size)
        {
            var img = new Image { Source = new DrawingImage(Logo(size >= 32)), Width = size, Height = size };
            RenderOptions.SetEdgeMode(img, EdgeMode.Unspecified);
            return img;
        }

        static BitmapSource RenderLogo(int px)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(px / 100.0, px / 100.0));
                dc.DrawDrawing(Logo(px >= 32));
            }
            var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            return bmp;
        }

        // .ico con el logo en 16…256 px (PNG dentro, como los de Windows Vista en adelante).
        public static int WriteIcon(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var pngs = sizes.Select(px =>
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(RenderLogo(px)));
                using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
            }).ToList();
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)));
            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
            return 0;
        }

        // ---- ilustración de la portada: carretera hacia una ciudad al anochecer ----
        public static DrawingBrush Illustration()
        {
            const double W = 1200, Hh = 360, horizon = 262, vx = 860;
            var g = new DrawingGroup();
            Func<string, Color> c = hex => (Color)ColorConverter.ConvertFromString(hex);

            var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            sky.GradientStops.Add(new GradientStop(c("#0A1D22"), 0));
            sky.GradientStops.Add(new GradientStop(c("#103540"), 0.5));
            sky.GradientStops.Add(new GradientStop(c("#2C5552"), 0.78));
            sky.GradientStops.Add(new GradientStop(c("#A87C4A"), 0.93));
            sky.GradientStops.Add(new GradientStop(c("#E7AA58"), 1));
            g.Children.Add(new GeometryDrawing(sky, null, new RectangleGeometry(new Rect(0, 0, W, horizon))));

            var rnd = new Random(7);
            var stars = new GeometryGroup();
            for (int i = 0; i < 70; i++)
            {
                double x = rnd.NextDouble() * W, y = rnd.NextDouble() * horizon * 0.55, r = 0.6 + rnd.NextDouble() * 0.8;
                stars.Children.Add(new EllipseGeometry(new Point(x, y), r, r));
            }
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(90, 234, 243, 240)), null, stars));

            var glow = new RadialGradientBrush { GradientOrigin = new Point(0.5, 0.5) };
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(150, 255, 190, 95), 0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 178, 63), 1));
            g.Children.Add(new GeometryDrawing(glow, null, new EllipseGeometry(new Point(vx, horizon), 560, 120)));

            var sun = new RadialGradientBrush();
            sun.GradientStops.Add(new GradientStop(c("#FFE2A6"), 0));
            sun.GradientStops.Add(new GradientStop(c("#FFB648"), 0.7));
            sun.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 178, 63), 1));
            g.Children.Add(new GeometryDrawing(sun, null, new EllipseGeometry(new Point(vx, horizon + 6), 64, 64)));

            // Ciudad: más alta cerca del punto de fuga, baja a la izquierda (donde va el texto).
            var city = new GeometryGroup();
            var lit = new GeometryGroup();
            double x0 = 330;
            while (x0 < W)
            {
                double w = 16 + rnd.NextDouble() * 34;
                double near = Math.Exp(-Math.Pow((x0 - vx) / 260, 2));
                double h = 14 + rnd.NextDouble() * 40 + near * (40 + rnd.NextDouble() * 90);
                if (x0 < 520) h *= 0.55;
                city.Children.Add(new RectangleGeometry(new Rect(x0, horizon - h, w, h + 1)));
                if (rnd.NextDouble() < 0.18) city.Children.Add(new RectangleGeometry(new Rect(x0 + w / 2 - 1, horizon - h - 10, 2, 10)));
                for (double wy = horizon - h + 6; wy < horizon - 6; wy += 7)
                    for (double wx = x0 + 4; wx < x0 + w - 4; wx += 6)
                        if (rnd.NextDouble() < 0.07) lit.Children.Add(new RectangleGeometry(new Rect(wx, wy, 2, 3)));
                x0 += w + (rnd.NextDouble() < 0.3 ? rnd.NextDouble() * 10 : 0);
            }
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(c("#0A1A1F")), null, city));
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(170, 255, 190, 100)), null, lit));

            // Suelo y carretera en perspectiva.
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(c("#06151A")), null, new RectangleGeometry(new Rect(0, horizon, W, Hh - horizon))));
            var road = new StreamGeometry();
            using (var ctx = road.Open())
            {
                ctx.BeginFigure(new Point(vx - 4, horizon), true, true);
                ctx.LineTo(new Point(vx + 4, horizon), true, false);
                ctx.LineTo(new Point(vx + 330, Hh), true, false);
                ctx.LineTo(new Point(vx - 330, Hh), true, false);
            }
            var roadFill = new LinearGradientBrush(c("#0B2329"), c("#12313A"), 90);
            g.Children.Add(new GeometryDrawing(roadFill, null, road));
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(60, 234, 243, 240)), 1.4);
            g.Children.Add(new GeometryDrawing(null, edge, new LineGeometry(new Point(vx - 4, horizon), new Point(vx - 330, Hh))));
            g.Children.Add(new GeometryDrawing(null, edge, new LineGeometry(new Point(vx + 4, horizon), new Point(vx + 330, Hh))));
            var dashes = new GeometryGroup();
            for (double t = 0.04; t < 1; t = t * 1.55 + 0.03)
            {
                double y1 = horizon + (Hh - horizon) * t, y2 = horizon + (Hh - horizon) * Math.Min(1, t * 1.28 + 0.01);
                double w1 = 0.6 + 5 * t, w2 = 0.6 + 5 * Math.Min(1, t * 1.28);
                var dg = new StreamGeometry();
                using (var ctx = dg.Open())
                {
                    ctx.BeginFigure(new Point(vx - w1 / 2, y1), true, true);
                    ctx.LineTo(new Point(vx + w1 / 2, y1), true, false);
                    ctx.LineTo(new Point(vx + w2 / 2, y2), true, false);
                    ctx.LineTo(new Point(vx - w2 / 2, y2), true, false);
                }
                dashes.Children.Add(dg);
            }
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(c("#FFB23F")), null, dashes));

            // Palmeras.
            var palms = new GeometryGroup();
            Palm(palms, 1062, Hh, 150, -10);
            Palm(palms, 1128, Hh, 196, 14);
            Palm(palms, 612, horizon + 30, 92, -6);
            g.Children.Add(new GeometryDrawing(new SolidColorBrush(c("#04100F")), null, palms));

            g.ClipGeometry = new RectangleGeometry(new Rect(0, 0, W, Hh));
            return new DrawingBrush(g) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right, AlignmentY = AlignmentY.Bottom };
        }

        static void Palm(GeometryGroup into, double x, double groundY, double h, double lean)
        {
            var trunk = new StreamGeometry();
            using (var ctx = trunk.Open())
            {
                ctx.BeginFigure(new Point(x - 4, groundY), true, true);
                ctx.QuadraticBezierTo(new Point(x - 2 + lean * 0.2, groundY - h * 0.5), new Point(x + lean - 1.5, groundY - h), true, true);
                ctx.LineTo(new Point(x + lean + 1.5, groundY - h), true, false);
                ctx.QuadraticBezierTo(new Point(x + 3 + lean * 0.2, groundY - h * 0.5), new Point(x + 4, groundY), true, true);
            }
            into.Children.Add(trunk);
            double tx = x + lean, ty = groundY - h;
            double[] ang = { -170, -140, -110, -70, -40, -10, 15, -95 };
            foreach (double a in ang)
            {
                double rad = a * Math.PI / 180, len = h * (0.34 + (Math.Abs(a + 90) / 90) * 0.06);
                var tip = new Point(tx + Math.Cos(rad) * len, ty + Math.Sin(rad) * len * 0.55 + len * 0.42);
                var mid = new Point(tx + Math.Cos(rad) * len * 0.5, ty + Math.Sin(rad) * len * 0.5 - len * 0.12);
                var leaf = new StreamGeometry();
                using (var ctx = leaf.Open())
                {
                    ctx.BeginFigure(new Point(tx, ty), true, true);
                    ctx.QuadraticBezierTo(new Point(mid.X, mid.Y - 6), tip, true, true);
                    ctx.QuadraticBezierTo(new Point(mid.X, mid.Y + 3), new Point(tx, ty + 2), true, true);
                }
                into.Children.Add(leaf);
            }
        }

        // ---- ventanas ----
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // Barra de título oscura y esquinas redondeadas de Windows 11.
        public static void Chrome(Window w, double caption)
        {
            w.FontFamily = F("Body");
            w.Foreground = B("Foam");
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Ideal);
            WindowChrome.SetWindowChrome(w, new WindowChrome { CaptionHeight = caption, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            w.SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(w).Handle;
                int on = 1, round = 2;
                DwmSetWindowAttribute(h, 20, ref on, 4);
                DwmSetWindowAttribute(h, 33, ref round, 4);
            };
        }

        public static void SavePng(FrameworkElement e, string png)
        {
            e.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(e);
            int w = (int)Math.Ceiling(e.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(e.ActualHeight * dpi.DpiScaleY);
            var bmp = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            bmp.Render(e);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(png)) enc.Save(fs);
        }
    }

    // Selector segmentado: una fila de opciones, una elegida.
    class Seg : Border
    {
        readonly List<RadioButton> items = new List<RadioButton>();
        readonly List<string> values = new List<string>();
        public event Action<string> Changed;
        bool quiet;

        public Seg(IEnumerable<Choice> choices, string group, bool stretch = false)
        {
            Background = Gui.B("Night");
            BorderBrush = Gui.B("Line");
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(2);
            Panel host = stretch ? (Panel)new UniformGrid { Rows = 1 } : new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var c in choices)
            {
                var rb = new RadioButton { Content = c.Label, Style = Gui.S("SegItem"), GroupName = group + GetHashCode() };
                string v = c.Value;
                rb.Checked += (s, e) => { if (!quiet && Changed != null) Changed(v); };
                items.Add(rb); values.Add(v);
                host.Children.Add(rb);
            }
            Child = host;
        }

        public string Value
        {
            get { int i = items.FindIndex(r => r.IsChecked == true); return i < 0 ? null : values[i]; }
            set
            {
                quiet = true;
                int i = values.IndexOf(value);
                for (int k = 0; k < items.Count; k++) items[k].IsChecked = k == i;
                quiet = false;
            }
        }

        public void SetCaption(string value, string tip)
        {
            int i = values.IndexOf(value);
            if (i >= 0) items[i].ToolTip = tip;
        }
    }

    // Botón que muestra el valor elegido y abre un menú con las opciones.
    class Picker : Button
    {
        readonly List<Choice> choices;
        readonly TextBlock label;
        string value;
        public event Action<string> Changed;

        public Picker(List<Choice> choices)
        {
            this.choices = choices;
            Style = Gui.S("Btn");
            Padding = new Thickness(14, 8, 12, 8);
            MinWidth = 200;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            label = new TextBlock { FontFamily = Gui.F("Display"), FontSize = 13.5, Foreground = Gui.B("Foam") };
            var dock = new DockPanel { LastChildFill = true };
            var chev = Gui.Chevron(Gui.B("Mist"));
            DockPanel.SetDock(chev, Dock.Right);
            dock.Children.Add(chev);
            dock.Children.Add(label);
            Content = dock;
            Click += (s, e) => Open();
        }

        public string Value
        {
            get { return value; }
            set
            {
                this.value = value;
                var c = choices.FirstOrDefault(x => x.Value == value);
                label.Text = c != null ? c.Label : value;
            }
        }

        void Open()
        {
            var m = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Bottom, MinWidth = ActualWidth };
            foreach (var c in choices)
            {
                var it = new MenuItem { Header = c.Label, IsChecked = c.Value == value };
                string v = c.Value;
                it.Click += (s, e) => { Value = v; if (Changed != null) Changed(v); };
                m.Items.Add(it);
            }
            m.IsOpen = true;
        }
    }

    // Gráfica de fps de una partida: línea de fps y la del objetivo.
    class FpsChart : FrameworkElement
    {
        public List<double> Values = new List<double>();
        public double Target = 60;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 10 || h < 10) return;
            var line = new Pen(Gui.B("Line"), 1);
            double top = Math.Max(Target * 1.25, Values.Count > 0 ? Values.Max() * 1.05 : Target);
            Func<double, double> Y = v => h - 16 - (v / top) * (h - 24);
            // Objetivo.
            double ty = Y(Target);
            var dash = new Pen(Gui.B("Dim"), 1) { DashStyle = new DashStyle(new double[] { 4, 4 }, 0) };
            dc.DrawLine(dash, new Point(0, ty), new Point(w, ty));
            var ft = new FormattedText("objetivo " + Target.ToString("0"), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, Gui.B("Dim"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(w - ft.Width, ty - ft.Height - 2));
            dc.DrawLine(line, new Point(0, h - 16), new Point(w, h - 16));
            if (Values.Count < 2) return;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int i = 0; i < Values.Count; i++)
                {
                    var p = new Point(i * w / (Values.Count - 1), Y(Values[i]));
                    if (i == 0) ctx.BeginFigure(p, false, false); else ctx.LineTo(p, true, true);
                }
            }
            dc.DrawGeometry(null, new Pen(Gui.B("Sodium"), 1.8) { LineJoin = PenLineJoin.Round }, geo);
        }
    }

    // Diálogo propio (el MessageBox de Windows desentona): título, texto, campo opcional y botones.
    class Dialog : Window
    {
        public string Answer;
        public bool Accepted;

        Dialog(Window owner, string title, string text, string ok, string cancel, string input)
        {
            Owner = owner;
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            Title = title;
            Width = 500; SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = owner == null;
            Background = Gui.B("Panel");
            Gui.Chrome(this, 0);
            UseLayoutRounding = true;

            var root = new StackPanel { Margin = new Thickness(28, 26, 28, 22) };
            root.Children.Add(Gui.Gap(Gui.T(title, "H2"), 0, 0, 0, 10));
            var body = Gui.T(text, "Lead");
            body.Foreground = Gui.B("Foam");
            root.Children.Add(body);
            TextBox box = null;
            if (input != null)
            {
                box = new TextBox { Text = input, Margin = new Thickness(0, 16, 0, 0) };
                root.Children.Add(box);
                Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
            if (cancel != null)
            {
                var c = Gui.Btn(cancel, "BtnGhost", () => { Accepted = false; Close(); });
                c.IsCancel = true; c.Margin = new Thickness(0, 0, 10, 0); c.FontSize = 14;
                buttons.Children.Add(c);
            }
            var o = Gui.Btn(ok, "BtnAccent", () =>
            {
                if (box != null) { Answer = box.Text.Trim(); if (Answer == "") return; }
                Accepted = true; Close();
            });
            o.IsDefault = true; o.MinWidth = 110;
            if (cancel == null) o.IsCancel = true;
            buttons.Children.Add(o);
            root.Children.Add(buttons);
            Content = new Border { BorderBrush = Gui.B("Line"), BorderThickness = new Thickness(1), Child = root };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Accepted = false; Close(); } };
        }

        public static bool Show(Window owner, string title, string text, string ok, string cancel = null)
        {
            var d = new Dialog(owner, title, text, ok, cancel, null);
            d.ShowDialog();
            return d.Accepted;
        }

        public static string Ask(Window owner, string title, string text, string value, string ok = "Guardar")
        {
            var d = new Dialog(owner, title, text, ok, "Cancelar", value ?? "");
            d.ShowDialog();
            return d.Accepted ? d.Answer : null;
        }
    }
}
