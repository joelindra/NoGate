using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private readonly ActionButton privacy = new ActionButton("Privacy", false);
        private readonly ActionButton compact = new ActionButton("Compact", false);
        private readonly ActionButton chartButton = new ActionButton("History", false);
        private readonly PaintPanel progressStrip = new PaintPanel();
        private readonly Timer animation = new Timer();
        private bool blinking, switching, registeredHotkey;
        private int phase, frame;
        private MiniDashboard mini;
        private const int HotkeyId = 0x4e47;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        private void ConfigureHotkey()
        {
            if (!IsHandleCreated || preferences.Hotkey == registeredHotkey) return;
            if (!preferences.Hotkey)
            {
                UnregisterHotKey(Handle, HotkeyId);
                registeredHotkey = false;
                return;
            }
            registeredHotkey = RegisterHotKey(Handle, HotkeyId, 0x4003, (uint)Keys.N);
            if (!registeredHotkey) status.Text = "Ctrl + Alt + N is in use. Open the dashboard from the tray.";
        }

        protected override void WndProc(ref Message m)
        {
            // PBT_APMRESUMEAUTOMATIC, delivered after sleep or hibernation.
            if (m.Msg == 0x0218 && m.WParam.ToInt32() == 18) ConnectionChanged(true);
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyId)
            {
                if (!busy && Enabled) ShowQuickSwitch(false);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (registeredHotkey && IsHandleCreated) UnregisterHotKey(Handle, HotkeyId);
            registeredHotkey = false;
            base.OnHandleDestroyed(e);
        }

        private void ConfigureDashboard()
        {
            transition.Tick += RevealFrame;
            Controls.AddRange(new Control[] { privacy, compact });
            privacy.Click += delegate { TogglePrivacy(); };
            compact.Click += delegate { ShowQuickSwitch(true); };
            chartButton.Click += delegate { ShowHistory(); };
            privacy.Text = preferences.MaskEmails ? "Unmask" : "Privacy";
            hints.SetToolTip(privacy, "Hide or show account emails and aliases");
            hints.SetToolTip(compact, "Keep a small account dashboard open");
            hints.SetToolTip(chartButton, "View the past 24 hours or 7 days");
            ConfigureDrag();
            progressStrip.Visible = false;
            progressStrip.Paint += delegate(object sender, PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Surface);
                int cell = Math.Max(1, progressStrip.Width / 24);
                for (int i = 0; i < 24; i++)
                {
                    Color c = i < phase ? Theme.Accent : Theme.Line;
                    if (preferences.Motion && i == frame % 24) c = Theme.Ink;
                    Theme.Box(e.Graphics, new Rectangle(i * cell, 0, cell - 2, progressStrip.Height), 0, c);
                }
            };
            footer.Controls.Add(progressStrip);
            progressStrip.BringToFront();
            animation.Tick += delegate
            {
                if (switching)
                {
                    frame++;
                    progressStrip.Invalidate();
                    if (mini != null) mini.Invalidate();
                    return;
                }
                blinking = !blinking;
                animation.Interval = blinking ? 145 : 4100;
                Invalidate(new Rectangle(inset, Px(14), Px(44), Px(44)));
                if (accounts.SelectedIndex >= 0) accounts.Invalidate(accounts.GetItemRectangle(accounts.SelectedIndex));
            };
            VisibleChanged += delegate { UpdateAnimation(); };
            Resize += delegate { if (!resizing && (WindowState == FormWindowState.Minimized || !animation.Enabled)) UpdateAnimation(); };
        }

        private void PrepareDialog(Form dialog)
        {
            dialog.Shown += delegate { SetCaptionTheme(dialog.Handle); };
            if (!preferences.Motion || SystemInformation.TerminalServerSession || SystemInformation.HighContrast) return;
            var fade = new Timer { Interval = 16 };
            int started = 0;
            dialog.Opacity = 0.86;
            dialog.Shown += delegate { started = Environment.TickCount; fade.Start(); };
            fade.Tick += delegate
            {
                double t = Math.Min(1, (uint)(Environment.TickCount - started) / 140.0);
                dialog.Opacity = 1 - 0.14 * (1 - t) * (1 - t);
                if (t >= 1) fade.Stop();
            };
            dialog.Disposed += delegate { fade.Dispose(); };
        }

        private int skyFrame, transitionStart;
        private readonly Timer transition = new Timer { Interval = 16 };
        private double reveal = 1;

        private void BeginReveal()
        {
            if (!preferences.Motion || resizing || !Visible || WindowState == FormWindowState.Minimized || switching) return;
            transitionStart = Environment.TickCount;
            reveal = 0;
            transition.Start();
        }

        private void RevealFrame(object sender, EventArgs args)
        {
            double t = Math.Min(1, (uint)(Environment.TickCount - transitionStart) / 175.0);
            if (!preferences.Motion || resizing || !Visible || WindowState == FormWindowState.Minimized) t = 1;
            reveal = 1 - Math.Pow(1 - t, 3);
            if (t >= 1) transition.Stop();
            quotaDetails.Invalidate();
        }

        private void AnimateSky()
        {
            if (!preferences.Motion || switching || !layoutReady || !Enabled) return;
            skyFrame = (skyFrame + 1) % 3600;
            Invalidate(PanoramaBounds);
        }

        private void DrawSkyMotion(Graphics g, Rectangle area)
        {
            int pixel = Px(2);
            using (var brush = new SolidBrush(Theme.Ink))
            {
                for (int i = 0; i < 12; i++)
                {
                    int x = area.Right - Px(34 + i * 76);
                    int y = Px(5 + i * 17 % 18);
                    brush.Color = Color.FromArgb((int)(125 + 110 * Math.Sin(i + skyFrame * 0.8)), Theme.Ink);
                    g.FillRectangle(brush, x, y, pixel, pixel);
                    if ((skyFrame + i) % 7 == 0)
                    {
                        g.FillRectangle(brush, x - pixel, y, pixel * 3, pixel);
                        g.FillRectangle(brush, x, y - pixel, pixel, pixel * 3);
                    }
                }
                for (int i = 0; i < 6; i++)
                {
                    int x = area.Right - Px(2 * ((skyFrame + 91 * i) % 600));
                    int y = Px(10 + i % 3 * 6);
                    brush.Color = Color.FromArgb(68, Theme.Violet);
                    g.FillRectangle(brush, x, y, Px(34), pixel);
                    g.FillRectangle(brush, x + Px(8), y - pixel, Px(14), pixel);
                }
                int sun = area.Right - Px(158);
                brush.Color = Color.FromArgb((int)(75 + 44 * Math.Sin(skyFrame * 0.4)), Theme.Warning);
                g.FillRectangle(brush, sun - Px(16), Px(19), Px(32), pixel);
                for (int i = 0; i < 4; i++)
                    g.FillRectangle(brush, sun - Px(26) + Px((i * 13 + skyFrame * 2) % 40), Px(54 + i * 4), Px(14), pixel);
            }
        }

        private void UpdateAnimation()
        {
            if (IsDisposed || Disposing || exiting) return;
            blinking = false;
            animation.Interval = switching ? 100 : 4100;
            animation.Enabled = preferences.Motion && !resizing &&
                ((Visible && WindowState != FormWindowState.Minimized) || (switching && mini != null));
        }

        private void ShowPhase(string message)
        {
            if (IsDisposed || !switching) return;
            phase = Math.Min(23, phase + 3);
            modeTitle.Text = status.Text = message;
            progressStrip.Invalidate();
            if (mini != null) mini.RefreshRows();
        }

        private void SwitchDisplay(bool active)
        {
            switching = active;
            InvalidateIndicator();
            frame = phase = 0;
            progressStrip.Visible = active;
            modeDescription.Visible = !active;
            if (active) ShowPhase("Preparing Codex…");
            else modeTitle.Text = "Single-window mode";
            UpdateAnimation();
        }

        private Color HealthColor(Profile profile)
        {
            var q = Usage(profile);
            if (offline || q == null) return Theme.Muted;
            if (duplicates.Contains(profile.Id) || failures.ContainsKey(profile.Id) || q.IsRestricted ||
                q.Status == "Sign-in required" || q.Remaining <= preferences.Threshold) return Theme.Warning;
            if (!Fresh(profile)) return Theme.Muted;
            return profile.Id == bestId || profile.Id == currentId ? Theme.Accent : Theme.Muted;
        }

        private void TogglePrivacy()
        {
            if (busy || !Enabled) return;
            preferences.MaskEmails = !preferences.MaskEmails;
            try { preferences.Save(store.SettingsPath); }
            catch (Exception)
            {
                preferences.MaskEmails = !preferences.MaskEmails;
                status.Text = "Could not save privacy mode.";
                return;
            }
            Guid selected = SelectedProfile == null ? Guid.Empty : SelectedProfile.Id;
            ApplyPreferences();
            search.Clear();
            ReloadList(selected);
            ShowCurrentAccount();
            UpdateOverview();
            hints.SetToolTip(status, "");
            status.Text = preferences.MaskEmails ? "Privacy on. Emails and aliases hidden." : "Privacy off.";
        }

        private void RefreshTheme()
        {
            Theme.Select(preferences.Palette);
            BackColor = Theme.Background;
            ForeColor = currentName.ForeColor = selectedName.ForeColor = modeTitle.ForeColor = accounts.ForeColor = Theme.Ink;
            modeDescription.ForeColor = status.ForeColor = Theme.Muted;
            accountCard.BackColor = usageCard.BackColor = accountScroll.BackColor = usageScroll.BackColor =
                footer.BackColor = progressStrip.BackColor = quotaDetails.BackColor = accounts.BackColor = Theme.Surface;
            search.BackColor = Theme.Raised;
            search.ForeColor = Theme.Ink;
            foreach (Control c in Controls)
                if (c.Tag is int)
                {
                    c.BackColor = Theme.Background;
                    var tab = (Button)c;
                    tab.FlatAppearance.MouseOverBackColor = Theme.Surface;
                    tab.FlatAppearance.MouseDownBackColor = Theme.Raised;
                }
            foreach (var menu in new[] { filters, accountMenu }) menu.BackColor = Theme.Raised;
            skyline.Dispose();
            skyline = PixelArt.Skyline(scale);
            SetCaptionTheme(Handle);
            Invalidate(true);
        }

        private IEnumerable<Profile> ManualRows(IEnumerable<Profile> items)
        {
            if (preferences.ManualOrder.Count == 0) return items;
            var ranks = new Dictionary<string, int>();
            foreach (var id in preferences.ManualOrder)
                if (!string.IsNullOrEmpty(id)) ranks[id] = ranks.Count;
            return items.OrderBy(p =>
            {
                int rank;
                return ranks.TryGetValue(p.Id.ToString("N"), out rank) ? rank : int.MaxValue;
            });
        }

        private void Reorder(Profile source, Profile destination)
        {
            if (busy || source == null || destination == null || source == destination ||
                !profiles.Contains(source) || !profiles.Contains(destination)) return;
            if (order != 0 || destination.Pinned != source.Pinned)
            {
                status.Text = "Choose Manual order and drag within the same pinned group.";
                return;
            }
            var list = ManualRows(profiles).ToList();
            int target = list.IndexOf(destination);
            list.Remove(source);
            list.Insert(target, source);
            var previous = preferences.ManualOrder;
            preferences.ManualOrder = list.Select(p => p.Id.ToString("N")).ToList();
            try { preferences.Save(store.SettingsPath); }
            catch (Exception) { preferences.ManualOrder = previous; status.Text = "Could not save account order."; return; }
            ReloadList(source.Id);
            status.Text = "Account order saved.";
        }

        private void ConfigureDrag()
        {
            Rectangle deadZone = Rectangle.Empty;
            Profile source = null;
            accounts.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                source = null;
                int index = accounts.IndexFromPoint(e.Location);
                if (index < 0 || busy || e.Button != MouseButtons.Left || e.Clicks > 1 || CheckboxHit(accounts, e.Location)) return;
                source = (Profile)accounts.Items[index];
                deadZone = new Rectangle(e.Location, Size.Empty);
                deadZone.Inflate(SystemInformation.DragSize);
            };
            accounts.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (source == null || e.Button != MouseButtons.Left || deadZone.Contains(e.Location)) return;
                accounts.Cursor = Cursors.SizeNS;
                var point = accountScroll.PointToClient(accounts.PointToScreen(e.Location));
                if (point.Y < Px(8)) accountScroll.Reveal(Math.Max(0, -accounts.Top - Px(22)), 1);
                if (point.Y > accountScroll.Height - Px(8))
                    accountScroll.Reveal(-accounts.Top + accountScroll.Height, Px(22));
            };
            accounts.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                var dragged = source;
                source = null;
                accounts.Cursor = Cursors.Default;
                int index = accounts.IndexFromPoint(e.Location);
                if (index >= 0 && dragged != null && !deadZone.Contains(e.Location))
                    Reorder(dragged, (Profile)accounts.Items[index]);
            };
        }
    }
}
