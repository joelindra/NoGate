using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NoGate
{
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(15, 21, 27);
        public static readonly Color Surface = Color.FromArgb(23, 32, 40);
        public static readonly Color Raised = Color.FromArgb(30, 42, 52);
        public static readonly Color Selected = Color.FromArgb(29, 56, 55);
        public static readonly Color Line = Color.FromArgb(47, 63, 72);
        public static readonly Color Ink = Color.FromArgb(241, 246, 245);
        public static readonly Color Muted = Color.FromArgb(160, 177, 185);
        public static readonly Color Accent = Color.FromArgb(129, 231, 194);
        public static readonly Color AccentInk = Color.FromArgb(13, 39, 31);
        public static readonly Color Warning = Color.FromArgb(248, 183, 121);

        public static Icon CreateIcon()
        {
            using (var stream = typeof(Theme).Assembly.GetManifestResourceStream("NoGate.ico"))
                return new Icon(stream, 48, 48);
        }

        public static void Rounded(Graphics graphics, Rectangle bounds, int radius, Color fill, Color? stroke = null)
        {
            if (bounds.Width < 2 || bounds.Height < 2) return;
            var smoothing = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int corner = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            using (var path = new GraphicsPath())
            {
                path.AddArc(bounds.Left, bounds.Top, corner, corner, 180, 90);
                path.AddArc(bounds.Right - corner, bounds.Top, corner, corner, 270, 90);
                path.AddArc(bounds.Right - corner, bounds.Bottom - corner, corner, corner, 0, 90);
                path.AddArc(bounds.Left, bounds.Bottom - corner, corner, corner, 90, 90);
                path.CloseFigure();
                using (var brush = new SolidBrush(fill)) graphics.FillPath(brush, path);
                if (stroke.HasValue)
                    using (var pen = new Pen(stroke.Value)) graphics.DrawPath(pen, path);
            }
            graphics.SmoothingMode = smoothing;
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
            Theme.Rounded(args.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), 14, BackColor, Theme.Line);
        }
    }

    internal sealed class ActionButton : Button
    {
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
            Color fill = !Enabled ? Theme.Surface : primary ?
                (hovering || pressed ? Color.FromArgb(163, 244, 215) : Theme.Accent) :
                (hovering || pressed ? Theme.Line : Theme.Raised);
            Color color = !Enabled ? Theme.Muted : primary ? Theme.AccentInk : Theme.Ink;
            Theme.Rounded(args.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), 9, fill,
                Focused ? (Color?)Theme.Accent : primary && Enabled ? null : (Color?)Theme.Line);
            TextRenderer.DrawText(args.Graphics, Text, Font, ClientRectangle, color,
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

    internal sealed class LoadingCard : Control
    {
        private readonly Timer animation = new Timer { Interval = 40 };

        public LoadingCard()
        {
            Height = 78;
            Margin = new Padding(0, 0, 0, 7);
            DoubleBuffered = true;
            AccessibleName = "Loading usage";
            animation.Tick += delegate { Invalidate(); };
            VisibleChanged += delegate { animation.Enabled = Visible; };
            animation.Start();
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            Theme.Rounded(args.Graphics, ClientRectangle, 12, Theme.Raised);
            int light = (int)(6 * Math.Sin(Environment.TickCount / 230.0));
            var shade = Color.FromArgb(52 + light, 72 + light, 79 + light);
            Theme.Rounded(args.Graphics, new Rectangle(14, 15, Width / 3, 12), 6, shade);
            Theme.Rounded(args.Graphics, new Rectangle(14, 39, Width - 28, 7), 3, shade);
            Theme.Rounded(args.Graphics, new Rectangle(14, 56, Width / 2, 8), 4, shade);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) animation.Dispose();
            base.Dispose(disposing);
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
            int width = Math.Min(37, Width - 4);
            var track = new Rectangle(2, (Height - 20) / 2, width, 20);
            Color fill = Checked ? (Enabled ? Theme.Accent : Theme.Selected) : Theme.Raised;
            Theme.Rounded(args.Graphics, track, 10, fill, Focused || !Checked ? (Color?)Theme.Accent : null);
            var previous = args.Graphics.SmoothingMode;
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(Checked ? Theme.AccentInk : Theme.Muted))
                args.Graphics.FillEllipse(brush, track.Left + 3 + position * (track.Width - 19), track.Y + 3, 14, 14);
            args.Graphics.SmoothingMode = previous;
        }
    }
}
