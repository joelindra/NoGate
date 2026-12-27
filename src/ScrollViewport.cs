using System;
using System.Drawing;
using System.Windows.Forms;

namespace NoGate
{
    // Clip the full-height content so Windows never needs a native scrollbar.
    internal sealed class ScrollViewport : Panel
    {
        private readonly Control content;
        private int offset;
        private int extent;
        private int grab = -1;
        private bool hover;
        private int wheelRemainder;

        public ScrollViewport(Control content)
        {
            this.content = content;
            BackColor = Theme.Surface;
            // The child already buffers the visible content. Only the scroll gutter
            // needs repainting here.
            SetStyle(ControlStyles.Opaque, true);

            Controls.Add(content);
            content.MouseWheel += delegate(object sender, MouseEventArgs args)
            {
                var handled = args as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
                ScrollWheel(args.Delta);
            };
        }

        private int Maximum { get { return Math.Max(0, extent - Height); } }
        private int ThumbHeight { get { return Math.Min(Height, Math.Max(26, (int)((long)Height * Height / Math.Max(1, extent)))); } }
        private int Travel { get { return Height - ThumbHeight; } }
        private int ThumbTop { get { return (int)((long)offset * Travel / Math.Max(1, Maximum)); } }

        public void SetExtent(int height, bool reset)
        {
            if (height == extent && !reset) return;
            extent = height;
            if (reset) offset = 0;
            Arrange();
        }

        protected override void OnSizeChanged(EventArgs args)
        {
            base.OnSizeChanged(args);
            if (content != null) Arrange();
        }

        private void Arrange()
        {
            offset = Math.Min(offset, Maximum);
            int width = Math.Max(1, Width - (Maximum > 0 ? 14 : 0));
            content.SetBounds(0, -offset, width, Math.Max(Height, extent));
            Invalidate(new Rectangle(Math.Max(0, Width - 14), 0, 14, Height));
        }

        public void Reveal(int top, int height)
        {
            if (top < offset) ScrollTo(top);
            else if (top + height > offset + Height) ScrollTo(top + height - Height);
        }

        private void ScrollTo(int position)
        {
            int next = Math.Max(0, Math.Min(position, Maximum));
            if (next == offset) return;
            offset = next;
            content.Top = -offset;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs args)
        {
            ScrollWheel(args.Delta);
        }

        private void ScrollWheel(int delta)
        {
            int lines = SystemInformation.MouseWheelScrollLines;
            int step = lines < 0 ? Height : lines * 20;
            wheelRemainder += delta * step;
            ScrollTo(offset - wheelRemainder / SystemInformation.MouseWheelScrollDelta);
            wheelRemainder %= SystemInformation.MouseWheelScrollDelta;
        }

        protected override void OnMouseDown(MouseEventArgs args)
        {
            base.OnMouseDown(args);
            if (args.Button != MouseButtons.Left || Maximum == 0) return;
            if (args.Y < ThumbTop || args.Y >= ThumbTop + ThumbHeight)
                ScrollTo(offset + (args.Y < ThumbTop ? -Height : Height));
            else
            {
                grab = args.Y - ThumbTop;
                Capture = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs args)
        {
            base.OnMouseMove(args);
            if (grab >= 0 && Travel > 0)
                ScrollTo((int)((long)(args.Y - grab) * Maximum / Travel));
            if (!hover) { hover = true; Invalidate(); }
        }

        protected override void OnMouseCaptureChanged(EventArgs args)
        {
            base.OnMouseCaptureChanged(args);
            if (!Capture) { grab = -1; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs args)
        {
            base.OnMouseLeave(args);
            hover = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            base.OnPaint(args);
            using (var brush = new SolidBrush(BackColor)) args.Graphics.FillRectangle(brush, args.ClipRectangle);
            if (Maximum == 0) return;
            bool active = hover || grab >= 0;
            int width = active ? 7 : 5;
            int left = Width - width - 1;
            Theme.Box(args.Graphics, new Rectangle(left, 0, width, Height), 4, Theme.Raised);
            Theme.Box(args.Graphics, new Rectangle(left, ThumbTop, width, ThumbHeight), 4,
                active ? Theme.Accent : Color.FromArgb(83, 119, 123));
        }
    }
}
