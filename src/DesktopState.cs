using System;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private sealed class WindowLayout
        {
            public int X, Y, Width, Height, Sort, MiniX, MiniY;
            public bool Maximized, Compact;
        }

        private WindowLayout savedLayout;
        private bool listening;
        private readonly Timer reconnect = new Timer { Interval = 1800 };

        internal static Rectangle FitScreen(Rectangle bounds, Rectangle area, Size minimum)
        {
            int width = Math.Max(minimum.Width, Math.Min(bounds.Width, area.Width));
            int height = Math.Max(minimum.Height, Math.Min(bounds.Height, area.Height));
            return new Rectangle(Math.Max(area.Left, Math.Min(bounds.X, area.Right - width)),
                Math.Max(area.Top, Math.Min(bounds.Y, area.Bottom - height)), width, height);
        }

        private void RestoreLayout()
        {
            try
            {
                string file = DataPath("window.json");
                if (!File.Exists(file)) return;
                var state = new JavaScriptSerializer().Deserialize<WindowLayout>(File.ReadAllText(file));
                if (state == null || state.Width < 100 || state.Height < 100) return;
                var area = Screen.FromPoint(new Point(state.X, state.Y)).WorkingArea;
                StartPosition = FormStartPosition.Manual;
                Bounds = FitScreen(new Rectangle(state.X, state.Y, state.Width, state.Height), area, MinimumSize);
                if (state.Maximized) WindowState = FormWindowState.Maximized;
                if (state.Sort >= 0 && state.Sort <= 3) order = state.Sort;
                if (order != 0) filter.Text = "Sorted";
                savedLayout = state;
            }
            catch (Exception) { Log("Warning", null, "Could not restore window layout"); }
        }

        private void RestoreCompact()
        {
            if (savedLayout == null || !savedLayout.Compact || Recovering || !Visible || mini != null) return;
            var location = new Point(savedLayout.MiniX, savedLayout.MiniY);
            ShowQuickSwitch(true);
            if (mini != null) mini.Bounds = FitScreen(new Rectangle(location, mini.Size),
                Screen.FromPoint(location).WorkingArea, mini.Size);
        }

        private void SaveLayout()
        {
            var rect = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (rect.Width < 100 || rect.Height < 100) return;
            var state = new WindowLayout { X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height,
                Maximized = WindowState == FormWindowState.Maximized, Sort = order, Compact = MiniVisible && mini.Compact };
            if (state.Compact) { state.MiniX = mini.Left; state.MiniY = mini.Top; }
            try
            {
                string file = DataPath("window.json");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file + ".tmp", new JavaScriptSerializer().Serialize(state));
                if (File.Exists(file)) File.Replace(file + ".tmp", file, null);
                else File.Move(file + ".tmp", file);
            }
            catch (Exception) { Log("Warning", null, "Could not save window layout"); }
        }

        private bool TrayOnly
        {
            get { return !MiniVisible && !preferences.Alerts && !preferences.ResetAlerts &&
                (!Visible || WindowState == FormWindowState.Minimized); }
        }

        private void StartMonitoring()
        {
            if (listening) return;
            listening = true;
            NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
            reconnect.Tick += async delegate
            {
                if (!refreshTimer.Enabled || busy || refreshing || resizing || !Enabled) return;
                reconnect.Stop();
                if (exiting || Recovering || !Online()) return;
                bool limited = TrayOnly;
                if (limited && !AutoEnabled && !preferences.DynamicIcon) return;
                await CheckCurrentWindow(false);
                if (!IsDisposed && !busy && !refreshing && !exiting)
                    await RefreshQuotas(null, false, true, true, limited);
            };
        }

        private void NetworkChanged(object sender, NetworkAvailabilityEventArgs args)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => ConnectionChanged(false)));
            }
            catch (InvalidOperationException) { } // Handle closed while Windows delivered the event.
        }

        private void ConnectionChanged(bool resumed)
        {
            if (!listening || IsDisposed || exiting) return;
            reconnect.Stop();
            CancelCountdown(false, resumed ? "Windows resumed" : "Network changed");
            if (refreshing) InterruptChecks();
            if (resumed) Log("System", null, "Windows resumed · refreshing account state");
            if (!Online()) return;
            lastRead.Clear();
            lastWindowCheck = DateTime.MinValue;
            UpdateQuotaRows();
            reconnect.Start();
        }
    }
}
