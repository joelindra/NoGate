using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private bool Recovering { get { return recoveryDue.HasValue; } }
        private bool MiniVisible { get { return mini != null && mini.Visible; } }

        private void ShowQuickSwitch(bool compactMode)
        {
            if (!Enabled || busy || exiting) return;
            if (mini != null)
            {
                if (mini.Compact == compactMode || mini.Compact) { mini.Activate(); return; }
                mini.Close();
            }
            var position = compactMode && Visible ? Location : Cursor.Position;
            if (compactMode) Hide();
            mini = new MiniDashboard(this, compactMode);
            var screen = Screen.FromPoint(position).WorkingArea;
            if (!compactMode) position.Offset(-mini.Width, -mini.Height);
            mini.Location = new Point(Math.Max(screen.Left, Math.Min(position.X, screen.Right - mini.Width)),
                Math.Max(screen.Top, Math.Min(position.Y, screen.Bottom - mini.Height)));
            mini.FormClosed += delegate { mini = null; if (!exiting && !Disposing) UpdateAnimation(); };
            mini.Show();
            if (mini == null) return;
            mini.Activate();
            if (!refreshing && DateTime.UtcNow - lastWindowCheck >= TimeSpan.FromSeconds(30))
                RefreshDashboard();
        }

        private async void RefreshDashboard()
        {
            if (Recovering || !Online() || store.Session.Pending) return;
            await CheckCurrentWindow(false);
            if (!IsDisposed && MiniVisible && profiles.Any(IsDue)) await RefreshQuotas(null, false, true, true);
        }

        private sealed class MiniDashboard : Form
        {
            private readonly MainWindow host;
            private readonly ListBox rows = new ListBox();
            private readonly ScrollViewport viewport;
            private readonly ActionButton launch = new ActionButton("Open Codex", true);
            private readonly ActionButton sync = new ActionButton("Refresh", false);
            private readonly ActionButton hideNames = new ActionButton("Privacy", false);
            private readonly ActionButton expand = new ActionButton("Expand", false);
            public readonly bool Compact;
            private int P(int value) { return host.Px(value); }

            public MiniDashboard(MainWindow parent, bool compact)
            {
                host = parent;
                Compact = compact;
                Text = "NoGate";
                Font = host.Font;
                Icon = host.brandIcon;
                BackColor = Theme.Background;
                ForeColor = Theme.Ink;
                DoubleBuffered = KeyPreview = true;
                StartPosition = FormStartPosition.Manual;
                FormBorderStyle = compact ? FormBorderStyle.FixedToolWindow : FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = !compact;
                int n = Math.Max(1, Math.Min(5, Math.Min(host.profiles.Count,
                    (Screen.FromPoint(Cursor.Position).WorkingArea.Height - P(210)) / P(64))));
                ClientSize = new Size(P(403), P(166) + n * P(64));
                viewport = new ScrollViewport(rows);
                viewport.SetBounds(P(12), P(104), ClientSize.Width - P(24), n * P(64));
                rows.BorderStyle = BorderStyle.None;
                rows.IntegralHeight = false;
                rows.DrawMode = DrawMode.OwnerDrawFixed;
                rows.ItemHeight = P(64);
                rows.BackColor = Theme.Surface;
                rows.ForeColor = Theme.Ink;
                rows.DisplayMember = "DisplayName";
                rows.AccessibleName = "Choose a Codex account";
                rows.DrawItem += host.DrawAccount;
                host.WireCheckboxes(rows);
                rows.SelectedIndexChanged += delegate
                {
                    if (rows.SelectedIndex >= 0) viewport.Reveal(rows.SelectedIndex * rows.ItemHeight, rows.ItemHeight);
                    Invalidate();
                };
                rows.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
                {
                    if (!host.CheckboxHit(rows, e.Location) && rows.IndexFromPoint(e.Location) >= 0) launch.PerformClick();
                };
                foreach (var b in new[] { launch, sync, hideNames, expand })
                {
                    b.AutoSize = false;
                    b.MinimumSize = Size.Empty;
                }
                expand.SetBounds(P(304), P(12), P(87), P(35));
                hideNames.SetBounds(P(208), P(12), P(90), P(35));
                sync.SetBounds(P(12), viewport.Bottom + P(11), P(119), P(40));
                launch.SetBounds(P(141), sync.Top, P(250), sync.Height);
                launch.Font = host.labelFont;
                Controls.AddRange(new Control[] { viewport, expand, hideNames, sync, launch });
                AcceptButton = launch;
                expand.Click += delegate { host.ShowManager(); };
                hideNames.Click += delegate { host.TogglePrivacy(); RefreshRows(); };
                sync.Click += async delegate
                {
                    if (host.Recovering) host.ShowManager();
                    else await host.RefreshQuotas();
                };
                launch.Click += async delegate
                {
                    var selected = rows.SelectedItem as Profile;
                    if (selected == null || !host.profiles.Contains(selected)) return;
                    await host.OpenProfile(selected, false);
                    if (!Compact && !IsDisposed) Close();
                };
                KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Escape) Close();
                    if (e.KeyCode == Keys.Enter && rows.Focused)
                    {
                        e.SuppressKeyPress = true;
                        launch.PerformClick();
                    }
                };
                Deactivate += delegate { if (!Compact && !Disposing && !IsDisposed) Close(); };
                Shown += delegate { SetCaptionTheme(Handle); rows.Focus(); };
                RefreshRows();
            }

            public void RefreshRows()
            {
                if (IsDisposed) return;
                var selected = rows.SelectedItem as Profile;
                var list = host.ManualRows(host.profiles).OrderByDescending(p => p.Pinned).ToArray();
                if (!list.SequenceEqual(rows.Items.Cast<Profile>()))
                {
                    rows.BeginUpdate();
                    rows.Items.Clear();
                    rows.Items.AddRange(list);
                    viewport.SetExtent(list.Length * rows.ItemHeight, false);
                    rows.SelectedIndex = Math.Max(0, Array.FindIndex(list, p =>
                        selected != null ? p == selected : p.Id == host.currentId));
                    rows.EndUpdate();
                }
                hideNames.Text = host.preferences.MaskEmails ? "Unmask" : "Privacy";
                launch.Enabled = !host.busy && rows.SelectedIndex >= 0;
                launch.Text = host.switching ? "Opening…" : "Open Codex";
                sync.Enabled = !host.busy && !host.refreshing;
                sync.Text = host.Recovering ? "Recover" : host.refreshing ? "Checking…" : "Refresh";
                hideNames.Enabled = !host.busy;
                rows.Invalidate();
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                Theme.Box(g, ClientRectangle, 0, Theme.Background, Theme.Line);
                PixelArt.Avatar(g, new Rectangle(P(16), P(12), P(34), P(34)), 0, Theme.Accent);
                PixelArt.Text(g, "NoGate", new Rectangle(P(59), P(15), P(112), P(28)), Theme.Ink);
                var current = host.profiles.Find(p => p.Id == host.currentId);
                var q = current == null ? null : host.Usage(current);
                string title = host.switching ? host.status.Text : host.Recovering ? "Recovery pending" :
                    current == null ? "No open Codex window" : "Current   " + current.DisplayName;
                DrawText(g, title, host.labelFont, new Rectangle(P(16), P(50), P(308), P(24)), Theme.Ink);
                if (!host.switching && q != null && !q.IsRestricted && q.Remaining.HasValue)
                {
                    DrawText(g, Math.Floor(q.Remaining.Value) + "%", host.labelFont,
                        new Rectangle(P(325), P(50), P(60), P(24)), host.HealthColor(current), TextFormatFlags.Right);
                }
                double amount = host.switching ? 100.0 * host.phase / 24 :
                    q == null || q.IsRestricted ? 0 : q.Remaining ?? 0;
                PixelArt.Meter(g, new Rectangle(P(16), P(80), P(370), P(9)), amount,
                    host.switching ? Theme.Accent : current == null ? Theme.Line : host.HealthColor(current));
                if (host.switching && host.preferences.Motion)
                    Theme.Box(g, new Rectangle(P(16) + host.frame % 25 * P(370) / 25, P(80), P(10), P(9)), 0, Theme.Ink);
            }
        }
    }
}
