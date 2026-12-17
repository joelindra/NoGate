using System;
using System.Drawing;
using System.Windows.Forms;

namespace NoGate
{
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(13, 16, 33);
        public static readonly Color Surface = Color.FromArgb(23, 28, 51);
        public static readonly Color Raised = Color.FromArgb(34, 41, 70);
        public static readonly Color Selected = Color.FromArgb(25, 59, 72);
        public static readonly Color Line = Color.FromArgb(57, 68, 105);
        public static readonly Color Ink = Color.FromArgb(244, 246, 255);
        public static readonly Color Muted = Color.FromArgb(173, 186, 217);
        public static readonly Color Accent = Color.FromArgb(92, 240, 199);
        public static readonly Color AccentInk = Color.FromArgb(10, 35, 44);
        public static readonly Color Warning = Color.FromArgb(255, 178, 117);
        public static readonly Color Violet = Color.FromArgb(182, 155, 255);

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
            int depth = Enabled && !pressed ? 3 : 0;
            var face = new Rectangle(1, 1, Width - 3, Height - 3);
            if (depth > 0) Theme.Box(args.Graphics, face, 8, primary ? Color.FromArgb(31, 154, 151) : Theme.Background);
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
            int width = Math.Min(37, Width - 4);
            var track = new Rectangle(2, (Height - 20) / 2, width, 20);
            Color fill = Checked ? (Enabled ? Theme.Accent : Theme.Selected) : Theme.Raised;
            Theme.Box(args.Graphics, track, 10, fill, Focused || !Checked ? (Color?)Theme.Accent : null);
            Theme.Box(args.Graphics, new Rectangle(track.Left + 3 + (int)(position * (track.Width - 20)),
                track.Y + 3, 14, 14), 4, Checked ? Theme.AccentInk : Theme.Muted);
        }
    }
}
