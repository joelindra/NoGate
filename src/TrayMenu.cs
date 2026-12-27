using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private const int TrayWidth = 312;

        private void BuildTrayMenu()
        {
            trayMenu.SuspendLayout();
            try
            {
                while (trayMenu.Items.Count > 0) trayMenu.Items[0].Dispose();
                trayMenu.BackColor = Theme.Background;
                trayMenu.MinimumSize = new Size(Px(TrayWidth), 0);
                trayMenu.MaximumSize = new Size(Px(TrayWidth), 0);
                var dashboard = AddTrayCommand("Codex accounts", PixelGlyph.Launch, delegate { ShowManager(); });
                dashboard.Detail = profiles.Count + (profiles.Count == 1 ? " account" : " accounts");
                if (offline) dashboard.Detail += " · Offline";
                dashboard.AccessibleName = "Open NoGate dashboard, " + dashboard.Detail;
                if (profiles.Count != 0)
                {
                    trayMenu.Items.Add(new ToolStripSeparator());
                    AddTrayAccounts();
                }
                trayMenu.Items.Add(new ToolStripSeparator());
                AddTrayCommand(AutoEnabled ? "Turn off auto switch" : "Set up auto switch…", PixelGlyph.Switch, delegate
                {
                    if (AutoEnabled) SetAutomatic(false);
                    else { ShowManager(); autoSwitch.Focus(); }
                }, Enabled && !busy).Detail = AutoEnabled ? "On" : "Off";
                AddTrayCommand("Activity log", PixelGlyph.Refresh, delegate { ShowActivity(); }, Enabled && !busy);
                AddTrayCommand("Compact mode", PixelGlyph.Compact, delegate { ShowQuickSwitch(true); }, !busy && Enabled);
                var apps = InstalledApps.Current ?? new InstalledApps();
                AddShortcut("Gemini", string.IsNullOrEmpty(preferences.GeminiPath) ? apps.Gemini : preferences.GeminiPath);
                AddTrayCommand("Close idle profile processes", PixelGlyph.Cleanup, async delegate { await CleanupIdle(); }, !busy);
                AddTrayCommand("Settings", PixelGlyph.Settings, delegate { EditPreferences(); }, !busy);
                AddTrayCommand(updateLabel, PixelGlyph.Download, delegate { CheckForUpdate(true); }, !busy && !checkingUpdate && Enabled);
                trayMenu.Items.Add(new ToolStripSeparator());
                AddTrayCommand("Quit NoGate", PixelGlyph.Power, delegate { QuitNoGate(); }, !busy);
            }
            finally { trayMenu.ResumeLayout(true); }
        }

        private TrayEntry AddTrayCommand(string text, PixelGlyph glyph, EventHandler handler, bool enabled = true)
        {
            var item = new TrayEntry(this, text, glyph) { Enabled = enabled };
            item.Click += handler;
            trayMenu.Items.Add(item);
            return item;
        }

        private void AddTrayAccounts()
        {
            Recommend();
            foreach (var p in ManualRows(profiles).OrderByDescending(p => p.Pinned).ThenByDescending(p => p.Id == bestId))
            {
                var q = Usage(p);
                bool current = p.Id == currentId;
                string state = Health(p);
                string percent = q != null && q.Remaining.HasValue && !q.IsRestricted ?
                    Math.Floor(q.Remaining.Value) + "%" : "—";
                string full = (p.Pinned ? "Pinned · " : "") + p.DisplayName + (current ? " · Current" : "") +
                    " · " + state + " · " + percent;
                var item = new TrayEntry(this, (p.Pinned ? "★  " : "") + p.DisplayName, PixelGlyph.None)
                {
                    Enabled = !busy && Enabled, Checked = current, AccessibleName = full, ToolTipText = full,
                    Seed = AvatarSeed(p), Percent = percent,
                    Detail = TrayStatus(state, current),
                    Tone = !Fresh(p) ? Theme.Muted : q.IsRestricted || q.Remaining <= 0 ? Color.Salmon :
                        q.Remaining <= preferences.Threshold ? Theme.Warning : Theme.Accent
                };
                item.Click += async delegate { if (profiles.Contains(p)) await OpenProfile(p, false); };
                trayMenu.Items.Add(item);
            }
        }

        private static string TrayStatus(string state, bool current)
        {
            switch (state)
            {
                case "Ready": return current ? "Current" : "";
                case "Best account": return current ? "Current" : "Best";
                case "Best · Low quota": case "Low quota": return current ? "Current" : "Low";
                case "Offline": case "Offline · Cached": return current ? "Current" : "";
                case "Cached · Retry pending": return "Cached";
                case "Duplicate account": return "Duplicate";
                case "Workspace limit": case "Usage restricted": return "Restricted";
                case "Limit reached": return "Limit";
                case "Waiting for login": case "Sign in again": return "Sign in";
                case "Unavailable · Retry pending": return "Retry";
                case "Refresh due": return "Stale";
                default: return state;
            }
        }

        private sealed class TrayRenderer : ToolStripProfessionalRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                e.Graphics.Clear(Theme.Background);
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (var pen = new Pen(Theme.Line))
                    e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (var pen = new Pen(Theme.Line))
                    e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        // Native menu items retain Windows keyboard navigation, scrolling and checked state.
        private sealed class TrayEntry : ToolStripMenuItem
        {
            private readonly MainWindow host;
            private readonly PixelGlyph glyph;
            private readonly string caption;
            public int Seed;
            public string Detail, Percent;
            public Color Tone;

            public TrayEntry(MainWindow host, string caption, PixelGlyph glyph)
                : base(caption.Replace("&", "&&"))
            {
                this.host = host;
                this.glyph = glyph;
                this.caption = caption;
                AutoSize = false;
                Margin = Padding.Empty;
                Size = new Size(P(TrayWidth), P(glyph == PixelGlyph.Launch ? 26 : 22));
            }

            private int P(int value) { return host.Px(value); }

            private void Label(Graphics g, string text, int start, int end, Color color, bool right = false)
            {
                if (string.IsNullOrEmpty(text) || end <= start) return;
                TextRenderer.DrawText(g, text, host.smallFont, new Rectangle(start, 0, end - start, Height),
                    Enabled ? color : Theme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    (right ? TextFormatFlags.Right : TextFormatFlags.Left));
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                bool hover = Enabled && Selected;
                int mid = Height / 2, end = Width - P(10);
                var icon = new Rectangle(P(9), mid - P(6), P(12), P(12));
                var face = new Rectangle(P(3), 0, Width - P(6), Height);
                if (hover || Checked)
                    Theme.Box(g, face, P(4), Checked ? Theme.Selected : Theme.Raised, hover ? (Color?)Theme.Line : null);
                if (glyph == PixelGlyph.Launch)
                {
                    PixelArt.Avatar(g, icon, 0, Theme.Accent);
                    Label(g, "NoGate", P(27), P(78), Theme.Ink);
                    Label(g, Detail, P(80), end - P(88), host.offline ? Theme.Warning : Theme.Muted);
                    Label(g, "Dashboard", end - P(84), end - P(15), Theme.Accent, true);
                    PixelArt.DrawGlyph(g, glyph, new Rectangle(end - P(12), icon.Y, icon.Width, icon.Height), Theme.Accent);
                }
                else if (glyph == PixelGlyph.None)
                {
                    if (Checked) Theme.Box(g, new Rectangle(P(3), mid - P(7), P(2), P(14)), 0, Theme.Accent);
                    PixelArt.Avatar(g, icon, Seed, Enabled ? (Color?)null : Theme.Muted);
                    int tagEnd = end - P(42);
                    int tagWidth = string.IsNullOrEmpty(Detail) ? 0 : Math.Min(P(74),
                        TextRenderer.MeasureText(g, Detail, host.smallFont, new Size(int.MaxValue, int.MaxValue),
                            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + P(5));
                    Label(g, caption, P(27), tagEnd - tagWidth, Checked ? Theme.Accent : Theme.Ink);
                    Color tag = Detail == "Best" ? Theme.Violet : Detail == "Current" ? Theme.Accent :
                        Detail == "Low" || Detail == "Limit" || Detail == "Restricted" ? Theme.Warning : Theme.Muted;
                    Label(g, Detail, tagEnd - tagWidth, tagEnd, tag, true);
                    Label(g, Percent, end - P(37), end, Tone, true);
                }
                else
                {
                    Color color = glyph == PixelGlyph.Power ? Color.Salmon : Theme.Ink;
                    PixelArt.DrawGlyph(g, glyph, icon,
                        !Enabled ? Theme.Line : hover || glyph == PixelGlyph.Power ? color : Theme.Muted);
                    Label(g, caption, P(27), end - P(40), color);
                    Label(g, Detail, end - P(38), end, Detail == "On" ? Theme.Accent : Theme.Muted, true);
                }
            }
        }
    }
}
