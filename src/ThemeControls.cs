using System;
using System.Drawing;
using System.Windows.Forms;

namespace NoGate
{
    internal static class Theme
    {
        public static readonly string[] Names = { "Midnight", "Cyberpunk", "Forest", "Sunset" };
        public static Color Background, Surface, Raised, Selected, Line, Accent, Violet, Muted;
        public static readonly Color Ink = Color.FromArgb(244, 246, 255);
        public static readonly Color AccentInk = Color.FromArgb(10, 26, 38);
        public static readonly Color Warning = Color.FromArgb(255, 178, 117);
        private static readonly int[][] Palettes = {
            new[] { 0x0d1021, 0x171c33, 0x222946, 0x193b48, 0x394469, 0x5cf0c7, 0xb69bff, 0xadbad9 },
            new[] { 0x100b22, 0x201333, 0x32204c, 0x203b5c, 0x574277, 0x58eaff, 0xff80de, 0xc7b3ed },
            new[] { 0x091917, 0x102824, 0x1b3730, 0x285039, 0x36594d, 0x98ed92, 0x72dcd7, 0xacccc2 },
            new[] { 0x21121d, 0x311f2c, 0x442c3a, 0x553440, 0x674254, 0xffcc89, 0xff92b0, 0xe3bdc8 }
        };
        static Theme() { Select(0); }

        public static Color PaletteAccent(int index)
        {
            return Color.FromArgb(255, Color.FromArgb(Palettes[index][5]));
        }

        public static void Select(int index)
        {
            var colors = Array.ConvertAll(Palettes[index], c => Color.FromArgb(255, Color.FromArgb(c)));
            Background = colors[0]; Surface = colors[1]; Raised = colors[2]; Selected = colors[3];
            Line = colors[4]; Accent = colors[5]; Violet = colors[6]; Muted = colors[7];
        }

        public static Icon CreateIcon()
        {
            using (var stream = typeof(Theme).Assembly.GetManifestResourceStream("NoGate.ico"))
                return new Icon(stream, 48, 48);
        }

        public static void Box(Graphics g, Rectangle bounds, int corner, Color fill, Color? stroke = null)
        {
            if (bounds.Width < 1 || bounds.Height < 1) return;
            int step = Math.Min(corner / 4, Math.Min(bounds.Width, bounds.Height) / 5);
            if (stroke.HasValue)
            {
                Block(g, bounds, step, stroke.Value);
                bounds.Inflate(-1, -1);
            }
            Block(g, bounds, step, fill);
        }

        private static void Block(Graphics g, Rectangle r, int step, Color color)
        {
            using (var brush = new SolidBrush(color))
            {
                g.FillRectangle(brush, r.X, r.Y + step * 2, r.Width, r.Height - step * 4);
                if (step == 0) return;
                for (int i = 0; i < 2; i++)
                {
                    int cut = (2 - i) * step;
                    g.FillRectangle(brush, r.X + cut, r.Top + i * step, r.Width - cut * 2, step);
                    g.FillRectangle(brush, r.X + cut, r.Bottom - (i + 1) * step, r.Width - cut * 2, step);
                }
            }
        }
    }

    internal sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Raised; } }
        public override Color MenuItemSelected { get { return Theme.Selected; } }
        public override Color MenuItemBorder { get { return Theme.Accent; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
    }

    internal sealed class SurfacePanel : Panel
    {
        public SurfacePanel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Surface;
        }

        protected override void OnPaintBackground(PaintEventArgs args)
        {
            args.Graphics.Clear(Parent == null ? Theme.Background : Parent.BackColor);
            Theme.Box(args.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), 14, BackColor, Theme.Line);
        }
    }

    internal sealed class ActionButton : Button
    {
        public PixelGlyph Glyph { get; set; }

        private void PaintToolbar(Graphics g)
        {
            bool accent = Glyph == PixelGlyph.Refresh && Enabled;
            bool hot = Enabled && (hovering || pressed);
            var face = new Rectangle(1, 1, Width - 2, Height - 2);
            Color ink = !Enabled ? Theme.Muted : accent ? Theme.Accent : Theme.Ink;
            Color fill = pressed ? Theme.Line : hot ? Theme.Raised : accent ? Theme.Selected : Theme.Background;
            Theme.Box(g, face, 8, fill, Focused && ShowFocusCues ? Theme.Ink :
                accent ? Theme.Accent : hot || !Enabled ? Theme.Line : fill);
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            int textWidth = TextRenderer.MeasureText(g, Text, Font, new Size(int.MaxValue, int.MaxValue), flags & ~TextFormatFlags.EndEllipsis).Width;
            int pixel = Math.Max(1, (int)Math.Round(g.DpiX / 48f));
            int gap = (int)Math.Round(g.DpiX * 7 / 96f);
            int side = pixel * 9;
            int x = Math.Max(4, (Width - side - gap - textWidth) / 2);
            int y = (Height - side) / 2 + (pressed ? 1 : 0);
            PixelArt.DrawGlyph(g, Glyph, new Rectangle(x, y, side, side), accent || hot ? ink : Theme.Muted);
            x += side + gap;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, pressed ? 1 : 0, Width - x - 3, Height), ink, flags);
        }

        private readonly bool primary;
        private bool hovering;
        private bool pressed;

        public ActionButton(string text, bool primary)
        {
            this.primary = primary;
            Text = text;
            AutoSize = true;
            MinimumSize = new Size(0, 38);
            Padding = new Padding(13, 0, 13, 0);
            Margin = Padding.Empty;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            Color background = Parent == null ? Theme.Background : Parent.BackColor;
            args.Graphics.Clear(background);
            if (Glyph != PixelGlyph.None)
            {
                PaintToolbar(args.Graphics);
                return;
            }
            Color fill = !Enabled ? Theme.Surface : primary ?
                (hovering || pressed ? ControlPaint.Light(Theme.Accent) : Theme.Accent) :
                (hovering || pressed ? Theme.Line : Theme.Raised);
            Color color = !Enabled ? Theme.Muted : primary ? Theme.AccentInk : Theme.Ink;
            int depth = Enabled && !pressed ? 3 : 0;
            var face = new Rectangle(1, 1, Width - 3, Height - 3);
            if (depth > 0) Theme.Box(args.Graphics, face, 8, primary ? ControlPaint.Dark(Theme.Accent) : Theme.Background);
            face.Y += pressed ? 2 : 0;
            face.Height -= pressed ? 2 : depth;
            Theme.Box(args.Graphics, face, 8, fill, Focused ? (Color?)Theme.Ink : primary && Enabled ? null : (Color?)Theme.Line);
            TextRenderer.DrawText(args.Graphics, Text, Font, face, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    internal sealed class PaintPanel : Panel
    {
        public PaintPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(ControlStyles.Opaque, true);
        }
    }

    internal sealed class ToggleControl : CheckBox
    {
        private readonly Timer slide = new Timer { Interval = 16 };
        private float position;

        protected override void Dispose(bool disposing)
        {
            if (disposing) slide.Dispose();
            base.Dispose(disposing);
        }

        public ToggleControl()
        {
            AutoSize = false;
            Size = new Size(46, 29);
            CheckedChanged += delegate
            {
                if (!IsHandleCreated) position = Checked ? 1 : 0;
                else slide.Start();
            };
            slide.Tick += delegate
            {
                position = Math.Max(0, Math.Min(1, position + (Checked ? 0.16f : -0.16f)));
                if (position == 0 || position == 1) slide.Stop();
                Invalidate();
            };
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            args.Graphics.Clear(Parent == null ? Theme.Surface : Parent.BackColor);
            float scale = args.Graphics.DpiX / 96f;
            int pad = (int)Math.Round(2 * scale);
            int width = Math.Min((int)Math.Round(37 * scale), Width - 2 * pad);
            int height = (int)Math.Round(18 * scale);
            int gap = (int)Math.Round(3 * scale);
            var track = new Rectangle(pad, (Height - height) / 2, width, height);
            Color fill = Checked ? (Enabled ? Theme.Accent : Theme.Selected) : Theme.Raised;
            Theme.Box(args.Graphics, track, 8, fill, Focused && ShowFocusCues ? Theme.Ink : Checked ? fill : Theme.Line);
            Theme.Box(args.Graphics, new Rectangle(track.Left + gap + (int)(position * (track.Width - height)),
                track.Y + gap, height - gap * 2, height - gap * 2), 4, Checked ? Theme.AccentInk : Theme.Muted);
        }
    }
}
