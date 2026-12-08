// Aspecto del launcher: noche en una carretera de la costa. Fondo azul petróleo, la luz ámbar de las farolas de
// sodio para lo que importa, Bahnschrift (la DIN de las señales de tráfico, viene con Windows) para títulos.
// El botón principal es una placa de señal: fondo ámbar con el filete interior de las señales de verdad.
// Todo se pinta a mano con colores fijos: así se ve igual con cualquier tema de Windows (también los de contraste).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LarpLauncher
{
    static class Theme
    {
        public static readonly Color Sea = Color.FromArgb(15, 42, 51);       // fondo
        public static readonly Color Well = Color.FromArgb(11, 33, 41);      // huecos: campos, registro
        public static readonly Color Water = Color.FromArgb(23, 68, 80);     // superficies
        public static readonly Color WaterHi = Color.FromArgb(31, 85, 99);   // superficie bajo el ratón
        public static readonly Color Line = Color.FromArgb(54, 106, 118);     // bordes y filetes
        public static readonly Color Foam = Color.FromArgb(232, 241, 238);   // texto
        public static readonly Color Mist = Color.FromArgb(143, 179, 176);   // texto secundario
        public static readonly Color Sodium = Color.FromArgb(255, 181, 71);  // la acción
        public static readonly Color SodiumHi = Color.FromArgb(255, 199, 112);
        public static readonly Color SodiumLo = Color.FromArgb(232, 160, 52);
        public static readonly Color Mint = Color.FromArgb(110, 211, 180);   // bien
        public static readonly Color Coral = Color.FromArgb(242, 102, 122);  // mal / borrar

        static HashSet<string> families;
        static bool Has(string f)
        {
            if (families == null)
                using (var c = new InstalledFontCollection()) families = new HashSet<string>(c.Families.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
            return families.Contains(f);
        }

        // Títulos y la placa: Bahnschrift. Texto: Segoe UI Variable (Windows 11) o Segoe UI.
        public static Font Display(float size) { return new Font(Has("Bahnschrift SemiBold") ? "Bahnschrift SemiBold" : "Segoe UI Semibold", size); }
        public static Font DisplayRegular(float size) { return new Font(Has("Bahnschrift") ? "Bahnschrift" : "Segoe UI", size); }
        public static Font Body(float size) { return new Font(Has("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI", size); }
        public static Font BodyBold(float size) { return new Font(Has("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold", size); }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Text(Graphics g, string t, Font f, Rectangle r, Color c, TextFormatFlags extra)
        {
            TextRenderer.DrawText(g, t, f, r, c, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | extra);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // Barra de título oscura y del color del fondo (Windows 10 20H1+ / Windows 11); en otros no hace nada.
        public static void Apply(Form f)
        {
            f.BackColor = Sea;
            f.ForeColor = Foam;
            f.Font = Body(9.5f);
            f.HandleCreated += (s, e) =>
            {
                try
                {
                    int on = 1;
                    DwmSetWindowAttribute(f.Handle, 20, ref on, 4);
                    int cap = Sea.R | (Sea.G << 8) | (Sea.B << 16);
                    DwmSetWindowAttribute(f.Handle, 35, ref cap, 4);
                    int txt = Foam.R | (Foam.G << 8) | (Foam.B << 16);
                    DwmSetWindowAttribute(f.Handle, 36, ref txt, 4);
                }
                catch { }
            };
        }

        public static Label Label(Control parent, string text, Rectangle r, Font f, Color c)
        {
            var l = new Label { Text = text, Bounds = r, Font = f, ForeColor = c, BackColor = Color.Transparent, UseMnemonic = false, AutoSize = false };
            parent.Controls.Add(l);
            return l;
        }

        public static ContextMenuStrip Menu()
        {
            var m = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new SeaColors()), ShowImageMargin = false, ShowCheckMargin = true };
            m.BackColor = Sea; m.ForeColor = Foam; m.Font = Body(10f);
            return m;
        }

        class SeaColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Sea; } }
            public override Color MenuBorder { get { return Line; } }
            public override Color MenuItemBorder { get { return Water; } }
            public override Color MenuItemSelected { get { return Water; } }
            public override Color ImageMarginGradientBegin { get { return Sea; } }
            public override Color ImageMarginGradientMiddle { get { return Sea; } }
            public override Color ImageMarginGradientEnd { get { return Sea; } }
            public override Color SeparatorDark { get { return Line; } }
            public override Color SeparatorLight { get { return Sea; } }
            public override Color CheckBackground { get { return Sea; } }
            public override Color CheckSelectedBackground { get { return Water; } }
            public override Color CheckPressedBackground { get { return Water; } }
        }
    }

    // Base: pintado propio, doble búfer, se maneja con teclado (Tab, Enter, espacio) y enseña el foco.
    abstract class PaintedControl : Control
    {
        protected bool hover, pressed;
        float? dpi;
        protected float Dpi { get { if (dpi == null) dpi = DeviceDpiScale(); return dpi.Value; } }
        float DeviceDpiScale() { using (var g = CreateGraphics()) return g.DpiX / 96f; }
        protected int S(float px) { return (int)Math.Round(px * Dpi); }

        protected PaintedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            ForeColor = Theme.Foam;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Focus(); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyUp(e);
        }

        protected bool ShowFocus { get { return Focused && ShowFocusCues; } }

        protected void FocusRing(Graphics g, RectangleF r, float radius, Color c)
        {
            using (var p = Theme.Round(r, radius))
            using (var pen = new Pen(c, Math.Max(1.5f, Dpi * 1.5f)) { DashStyle = DashStyle.Dot })
                g.DrawPath(pen, p);
        }
    }

    enum ButtonKind { Sign, Stop, Outline, Ghost, Danger }

    class Btn : PaintedControl
    {
        ButtonKind kind;
        string caption = "";
        public float TextSize = 9.5f;
        public ButtonKind Kind { get { return kind; } set { kind = value; Invalidate(); } }
        public string Caption { get { return caption; } set { caption = value ?? ""; Invalidate(); } }

        public Btn(string text, ButtonKind k) { Text = text; kind = k; AccessibleRole = AccessibleRole.PushButton; }

        // Ancho que necesita un botón de texto (Ghost / Outline).
        public int Natural()
        {
            using (var f = Theme.Body(TextSize)) return TextRenderer.MeasureText(Text, f).Width + S(kind == ButtonKind.Outline ? 32 : 4);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (kind == ButtonKind.Sign || kind == ButtonKind.Stop) PaintSign(g, r);
            else if (kind == ButtonKind.Outline)
            {
                using (var p = Theme.Round(r, S(6)))
                {
                    if (Enabled && (hover || pressed)) using (var b = new SolidBrush(pressed ? Theme.Water : Theme.WaterHi)) g.FillPath(b, p);
                    using (var pen = new Pen(Enabled && hover ? Theme.Mist : Theme.Line, Math.Max(1f, Dpi))) g.DrawPath(pen, p);
                }
                using (var f = Theme.Body(TextSize))
                    Theme.Text(g, Text, f, ClientRectangle, Enabled ? Theme.Foam : Theme.Line, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (ShowFocus) FocusRing(g, RectangleF.Inflate(r, -S(3), -S(3)), S(4), Theme.Sodium);
            }
            else
            {
                Color c = !Enabled ? Theme.Line : kind == ButtonKind.Danger ? Theme.Coral : (hover ? Theme.Foam : Theme.Mist);
                using (var f = Theme.Body(TextSize))
                {
                    Theme.Text(g, Text, f, ClientRectangle, c, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    if (Enabled && (hover || ShowFocus))
                    {
                        int w = TextRenderer.MeasureText(Text, f).Width;
                        int y = Height / 2 + f.Height / 2;
                        using (var pen = new Pen(ShowFocus ? Theme.Sodium : c, Math.Max(1f, Dpi))) g.DrawLine(pen, 0, y, w, y);
                    }
                }
            }
        }

        void PaintSign(Graphics g, RectangleF r)
        {
            bool stop = kind == ButtonKind.Stop;
            Color plate = !Enabled ? Theme.Water : stop ? (hover ? Theme.WaterHi : Theme.Water) : pressed ? Theme.SodiumLo : hover ? Theme.SodiumHi : Theme.Sodium;
            Color ink = !Enabled ? Theme.Mist : stop ? Theme.Foam : Theme.Sea;
            Color rule = !Enabled ? Theme.Line : stop ? Theme.Coral : Theme.Sea;
            float radius = Math.Min(S(12), Height / 4f);
            using (var p = Theme.Round(r, radius)) using (var b = new SolidBrush(plate)) g.FillPath(b, p);
            float inset = Math.Max(S(4), Height / 16f);
            var inner = RectangleF.Inflate(r, -inset, -inset);
            using (var p = Theme.Round(inner, Math.Max(2, radius - inset * 0.6f)))
            using (var pen = new Pen(rule, Math.Max(2f, Height / 40f))) g.DrawPath(pen, p);

            float big = TextSize > 12 ? TextSize : Math.Max(12f, Height / Dpi * 0.30f);
            using (var f = Theme.Display(big))
            using (var fc = Theme.Body(9f))
            {
                var rc = Rectangle.Round(inner);
                if (caption == "")
                    Theme.Text(g, Text, f, rc, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                else
                {
                    int th = TextRenderer.MeasureText(Text, f).Height, ch = TextRenderer.MeasureText(caption, fc).Height;
                    int top = rc.Y + (rc.Height - th - ch + S(2)) / 2;
                    Theme.Text(g, Text, f, new Rectangle(rc.X, top, rc.Width, th), ink, TextFormatFlags.HorizontalCenter);
                    Theme.Text(g, caption, fc, new Rectangle(rc.X + S(12), top + th - S(2), rc.Width - S(24), ch), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
                }
            }
            if (ShowFocus) FocusRing(g, RectangleF.Inflate(inner, -S(4), -S(4)), S(4), ink);
        }
    }

    // Elegir una opción entre varias (Series S / X, fps, memoria...). Flechas para moverse.
    class Segmented : PaintedControl
    {
        readonly string[] titles, captions;
        int selected;
        public event EventHandler Changed;
        public int Selected { get { return selected; } set { if (value == selected) return; selected = value; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); } }

        public Segmented(string[] titles, string[] captions) { this.titles = titles; this.captions = captions; AccessibleRole = AccessibleRole.RadioButton; }

        public void SetCaption(int i, string c) { if (captions != null && i < captions.Length) { captions[i] = c; Invalidate(); } }

        Rectangle Seg(int i)
        {
            int w = Width / titles.Length;
            return new Rectangle(i * w, 0, i == titles.Length - 1 ? Width - i * w : w, Height);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            for (int i = 0; i < titles.Length; i++) if (Seg(i).Contains(e.Location)) Selected = i;
            base.OnMouseUp(e);
        }
        protected override void OnMouseMove(MouseEventArgs e) { Invalidate(); base.OnMouseMove(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left && selected > 0) Selected = selected - 1;
            if (e.KeyCode == Keys.Right && selected < titles.Length - 1) Selected = selected + 1;
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e) { } // espacio/Enter no hacen nada aquí

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(outer, S(8))) using (var b = new SolidBrush(Theme.Well)) g.FillPath(b, p);
            var mouse = PointToClient(MousePosition);
            bool hasCap = captions != null && captions.Any(c => !string.IsNullOrEmpty(c));
            using (var ft = Theme.DisplayRegular(hasCap ? 12.5f : 11f))
            using (var fs = Theme.Display(hasCap ? 12.5f : 11f))
            using (var fc = Theme.Body(8.5f))
                for (int i = 0; i < titles.Length; i++)
                {
                    var r = Seg(i);
                    bool sel = i == selected;
                    var rr = new RectangleF(r.X + S(3), r.Y + S(3), r.Width - S(6), r.Height - S(6));
                    if (sel) using (var p = Theme.Round(rr, S(6))) using (var b = new SolidBrush(Theme.Water)) g.FillPath(b, p);
                    else if (hover && Enabled && r.Contains(mouse)) using (var p = Theme.Round(rr, S(6))) using (var b = new SolidBrush(Color.FromArgb(18, 53, 63))) g.FillPath(b, p);
                    if (sel)
                    {
                        // marca de carril bajo la opción elegida
                        float y = rr.Bottom - S(3);
                        using (var pen = new Pen(Theme.Sodium, S(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawLine(pen, rr.X + S(14), y, rr.X + S(14) + Math.Min(S(36), rr.Width / 3), y);
                    }
                    Color tc = !Enabled ? Theme.Line : sel ? Theme.Foam : Theme.Mist;
                    var inner = new Rectangle(r.X + S(16), r.Y, r.Width - S(24), r.Height);
                    string cap = hasCap && i < captions.Length ? captions[i] : "";
                    if (cap == "")
                        Theme.Text(g, titles[i], sel ? fs : ft, inner, tc, (hasCap ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | TextFormatFlags.VerticalCenter);
                    else
                    {
                        Theme.Text(g, titles[i], sel ? fs : ft, new Rectangle(inner.X, r.Y + S(8), inner.Width, S(24)), tc, TextFormatFlags.Left);
                        Theme.Text(g, cap, fc, new Rectangle(inner.X, r.Y + S(31), inner.Width, S(18)), sel ? Theme.Mist : Color.FromArgb(104, 140, 140), TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                    }
                    if (sel && ShowFocus) FocusRing(g, RectangleF.Inflate(rr, -S(2), -S(2)), S(5), Theme.Sodium);
                }
        }
    }

    // La partida elegida, en grande. Al pulsarla sale el menú con las demás.
    class SaveCard : PaintedControl
    {
        string title = "", detail = "";
        public string Title { get { return title; } set { title = value ?? ""; Invalidate(); } }
        public string Detail { get { return detail; } set { detail = value ?? ""; Invalidate(); } }
        public SaveCard() { AccessibleRole = AccessibleRole.ComboBox; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, S(8))) using (var b = new SolidBrush(Enabled && hover ? Theme.WaterHi : Theme.Water)) g.FillPath(b, p);
            using (var ft = Theme.Display(15f))
            using (var fd = Theme.Body(9f))
            using (var fa = Theme.Body(9.5f))
            {
                int right = S(118);
                Theme.Text(g, title, ft, new Rectangle(S(18), S(10), Width - S(18) - right, S(30)), Enabled ? Theme.Foam : Theme.Mist, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                Theme.Text(g, detail, fd, new Rectangle(S(18), S(40), Width - S(18) - right, S(20)), Theme.Mist, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                var ra = new Rectangle(Width - right, 0, right - S(36), Height);
                Theme.Text(g, "Cambiar", fa, ra, Enabled ? Theme.Sodium : Theme.Line, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                float cx = Width - S(22), cy = Height / 2f;
                using (var pen = new Pen(Enabled ? Theme.Sodium : Theme.Line, Math.Max(1.6f, Dpi * 1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(pen, new[] { new PointF(cx - S(5), cy - S(2.5f)), new PointF(cx, cy + S(2.5f)), new PointF(cx + S(5), cy - S(2.5f)) });
            }
            if (ShowFocus) FocusRing(g, RectangleF.Inflate(r, -S(3), -S(3)), S(6), Theme.Sodium);
        }
    }

    // Una ruta de carpeta, solo para leer.
    class PathField : PaintedControl
    {
        public string Placeholder = "";
        public PathField() { TabStop = false; Cursor = Cursors.Default; SetStyle(ControlStyles.Selectable, false); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Round(r, S(6)))
            {
                using (var b = new SolidBrush(Theme.Well)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Line, Math.Max(1f, Dpi))) g.DrawPath(pen, p);
            }
            using (var f = Theme.Body(9.5f))
                Theme.Text(g, Text == "" ? Placeholder : Text, f, new Rectangle(S(12), 0, Width - S(24), Height), Text == "" ? Theme.Mist : Theme.Foam,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis);
        }
    }

    // Línea de progreso fina, ámbar. Sin valor conocido, un tramo que recorre la línea.
    class ThinBar : Control
    {
        int value;
        bool marquee;
        float phase;
        readonly Timer timer = new Timer { Interval = 30 };
        public ThinBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            timer.Tick += (s, e) => { phase = (phase + 0.012f) % 1.3f; Invalidate(); };
        }
        public void Set(int pct)
        {
            marquee = pct < 0;
            value = Math.Max(0, Math.Min(100, pct));
            timer.Enabled = marquee && SystemInformation.UIEffectsEnabled;
            if (marquee && !timer.Enabled) phase = 0.4f;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (!marquee && value == 0) return; // sin nada en marcha no se ve
            using (var b = new SolidBrush(Theme.Water)) g.FillRectangle(b, ClientRectangle);
            using (var b = new SolidBrush(Theme.Sodium))
            {
                if (marquee)
                {
                    float w = Width * 0.28f, x = (phase - 0.3f) * Width;
                    g.FillRectangle(b, x, 0, w, Height);
                }
                else if (value > 0) g.FillRectangle(b, 0, 0, Width * value / 100f, Height);
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
    }

    // Una línea de estado: punto de color y texto.
    class StatusLine : Control
    {
        Color dot = Theme.Mist;
        public Color Dot { get { return dot; } set { dot = value; Invalidate(); } }
        public StatusLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s;
            using (var gg = CreateGraphics()) s = gg.DpiX / 96f;
            float d = 8 * s;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, 1, (Height - d) / 2f, d, d);
            using (var f = Theme.Body(9.5f))
                Theme.Text(g, Text, f, new Rectangle((int)(20 * s), 0, Width - (int)(20 * s), Height), Theme.Foam, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // Casilla de sí/no.
    class Check : PaintedControl
    {
        bool on;
        public bool Checked { get { return on; } set { on = value; Invalidate(); } }
        public Check(string text, bool value) { Text = text; on = value; AccessibleRole = AccessibleRole.CheckButton; }
        protected override void OnClick(EventArgs e) { on = !on; Invalidate(); base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float box = S(18);
            var r = new RectangleF(1, (Height - box) / 2f, box, box);
            using (var p = Theme.Round(r, S(4)))
            {
                using (var b = new SolidBrush(on ? Theme.Sodium : Theme.Well)) g.FillPath(b, p);
                using (var pen = new Pen(on ? Theme.Sodium : (hover ? Theme.Mist : Theme.Line), Math.Max(1f, Dpi))) g.DrawPath(pen, p);
            }
            if (on)
                using (var pen = new Pen(Theme.Sea, Math.Max(2f, Dpi * 2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(r.X + box * 0.24f, r.Y + box * 0.52f), new PointF(r.X + box * 0.43f, r.Y + box * 0.70f), new PointF(r.X + box * 0.77f, r.Y + box * 0.32f) });
            using (var f = Theme.Body(9.5f))
                Theme.Text(g, Text, f, new Rectangle(S(30), 0, Width - S(30), Height), Theme.Foam, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            if (ShowFocus) FocusRing(g, RectangleF.Inflate(r, S(3), S(3)), S(6), Theme.Sodium);
        }
    }

    // Lista de dos líneas (título y detalle) pintada a mano.
    class TwoLineList : ListBox
    {
        public Func<object, string> Line1 = o => o.ToString();
        public Func<object, string> Line2 = o => "";
        public Func<object, string> Tag2 = o => "";
        readonly float scale;
        int S(float px) { return (int)Math.Round(px * scale); }

        public TwoLineList(float scale, int rowHeight)
        {
            this.scale = scale;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = Math.Min(255, S(rowHeight));
            BorderStyle = BorderStyle.None;
            BackColor = Theme.Well;
            ForeColor = Theme.Foam;
            IntegralHeight = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            SelectedIndexChanged += (s, e) => Invalidate();
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var g = e.Graphics;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var r = e.Bounds;
            using (var b = new SolidBrush(sel ? Theme.Water : Theme.Well)) g.FillRectangle(b, r);
            if (sel) using (var b = new SolidBrush(Theme.Sodium)) g.FillRectangle(b, r.X, r.Y + S(6), S(3), r.Height - S(12));
            object o = Items[e.Index];
            string tag = Tag2(o);
            using (var f1 = Theme.Body(10f))
            using (var f2 = Theme.Body(8.5f))
            using (var ft = Theme.BodyBold(8.5f))
            {
                int tagW = tag == "" ? 0 : TextRenderer.MeasureText(tag, ft).Width + S(14);
                int x = r.X + S(14), w = r.Width - S(24);
                Theme.Text(g, Line1(o), f1, new Rectangle(x, r.Y + S(8), w - tagW, S(22)), Theme.Foam, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                Theme.Text(g, Line2(o), f2, new Rectangle(x, r.Y + S(30), w, S(18)), Theme.Mist, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                if (tag != "") Theme.Text(g, tag, ft, new Rectangle(r.Right - tagW - S(4), r.Y + S(10), tagW, S(18)), Theme.Sodium, TextFormatFlags.Right);
            }
            using (var pen = new Pen(Color.FromArgb(22, 50, 59))) g.DrawLine(pen, r.X + S(14), r.Bottom - 1, r.Right - S(10), r.Bottom - 1);
        }
    }

    // Pide un texto (nombre de partida).
    static class AskBox
    {
        public static string Show(IWin32Window owner, float scale, string title, string label, string value)
        {
            Func<float, int> S = px => (int)Math.Round(px * scale);
            using (var f = new Form())
            {
                Theme.Apply(f);
                f.Text = title; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent; f.AutoScaleMode = AutoScaleMode.None;
                int w = 460;
                using (var fl = Theme.Body(9.5f))
                {
                    int lh = TextRenderer.MeasureText(label, fl, new Size(S(w - 56), 1000), TextFormatFlags.WordBreak).Height;
                    Theme.Label(f, label, new Rectangle(S(28), S(24), S(w - 56), lh + S(4)), Theme.Body(9.5f), Theme.Foam);
                    var box = new Panel { Bounds = new Rectangle(S(28), S(34) + lh, S(w - 56), S(38)), BackColor = Theme.Well };
                    var tb = new TextBox
                    {
                        Text = value, BorderStyle = BorderStyle.None, BackColor = Theme.Well, ForeColor = Theme.Foam, Font = Theme.Body(10.5f),
                        Bounds = new Rectangle(S(10), S(9), S(w - 76), S(22))
                    };
                    box.Controls.Add(tb);
                    f.Controls.Add(box);
                    var ok = new Btn("Aceptar", ButtonKind.Outline) { Bounds = new Rectangle(S(w - 28 - 120), S(90) + lh, S(120), S(36)) };
                    var no = new Btn("Cancelar", ButtonKind.Ghost) { Bounds = new Rectangle(S(w - 28 - 120 - 90), S(90) + lh, S(80), S(36)) };
                    ok.Click += (s, e) => { f.DialogResult = DialogResult.OK; f.Close(); };
                    no.Click += (s, e) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
                    f.Controls.Add(ok); f.Controls.Add(no);
                    f.ClientSize = new Size(S(w), S(146) + lh);
                    f.KeyPreview = true;
                    f.KeyDown += (s, e) =>
                    {
                        if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; f.Close(); }
                        if (e.KeyCode == Keys.Escape) { f.DialogResult = DialogResult.Cancel; f.Close(); }
                    };
                    f.Shown += (s, e) => { tb.Focus(); tb.SelectAll(); };
                    if (f.ShowDialog(owner) != DialogResult.OK) return null;
                    string v = tb.Text.Trim();
                    return v == "" ? null : v;
                }
            }
        }
    }
}
