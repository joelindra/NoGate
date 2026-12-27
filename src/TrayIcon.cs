using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private readonly Icon trayRobot = CreateTrayRobot(Color.FromArgb(92, 240, 199));
        private readonly Icon trayIdle = CreateTrayRobot(Color.FromArgb(178, 189, 217));
        private readonly Icon trayLow = CreateTrayRobot(Theme.Warning);
        private readonly Icon trayLimit = CreateTrayRobot(Color.Tomato);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        // A native 16-pixel silhouette with an opaque visor stays legible on light and dark taskbars.
        private static Icon CreateTrayRobot(Color color)
        {
            using (var image = new Bitmap(16, 16))
            using (var g = Graphics.FromImage(image))
            using (var ink = new SolidBrush(Color.FromArgb(13, 16, 33)))
            using (var body = new SolidBrush(color))
            {
                g.FillRectangle(ink, 6, 0, 4, 4);
                g.FillRectangle(ink, 3, 3, 10, 12);
                g.FillRectangle(ink, 1, 4, 14, 10);
                g.FillRectangle(ink, 0, 6, 16, 6);
                g.FillRectangle(body, 7, 1, 2, 3);
                g.FillRectangle(body, 4, 4, 8, 10);
                g.FillRectangle(body, 2, 5, 12, 8);
                g.FillRectangle(body, 1, 7, 14, 4);
                g.FillRectangle(Brushes.White, 4, 4, 8, 1);
                g.FillRectangle(ink, 3, 6, 10, 6);
                g.FillRectangle(body, 5, 7, 2, 4);
                g.FillRectangle(body, 9, 7, 2, 4);
                IntPtr handle = image.GetHicon();
                try { return (Icon)Icon.FromHandle(handle).Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        private void UpdateTrayIcon()
        {
            if (tray == null || IsDisposed) return;
            var active = profiles.FirstOrDefault(p => p.Id == currentId);
            var q = active == null ? null : Usage(active);
            Icon quotaIcon = null;
            string summary = "NoGate";
            if (offline) summary += " · Offline";
            else if (active != null)
            {
                summary += " · " + Health(active);
                if (Fresh(active) && (q.IsRestricted || q.Remaining.HasValue))
                {
                    if (!q.IsRestricted) summary += " · " + Math.Floor(q.Remaining.Value) + "%";
                    if (preferences.DynamicIcon)
                        quotaIcon = q.IsRestricted || q.Remaining <= 0 ? trayLimit :
                            q.Remaining <= preferences.Threshold ? trayLow : trayRobot;
                }
            }
            if (tray.Text != summary) tray.Text = summary;
            var icon = quotaIcon ?? (preferences.DynamicIcon ? trayIdle : trayRobot);
            if (tray.Icon != icon) tray.Icon = icon;
        }
    }
}
