using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private readonly ListBox accounts = new ListBox();
        private readonly PaintPanel quotaDetails = new PaintPanel();
        private readonly PaintPanel accountCard = new PaintPanel();
        private readonly PaintPanel usageCard = new PaintPanel();
        private readonly PaintPanel footer = new PaintPanel();
        private readonly ActionButton settings = new ActionButton("Settings", false);
        private readonly Label modeTitle = new Label();
        private readonly Label modeDescription = new Label();
        private Rectangle searchBox;
        private float scale = 1;
        private bool resizing;
        private bool layoutReady;
        private Size arrangedSize;
        private bool revealOnRestore;
        private int inset;
        private int cardStep;
        private int overviewHeight;
        private Quota displayedQuota;
        private bool loading;
        private int displayedThreshold;
        private bool stale;
        private ScrollViewport accountScroll;
        private ScrollViewport usageScroll;
        private Guid? usageProfile;
        private readonly Label currentName = new Label();
        private readonly Label selectedName = new Label();
        private readonly Label selectedStatus = new Label();
        private readonly ActionButton manage = new ActionButton("···", false);
        private readonly ContextMenuStrip accountMenu = new ContextMenuStrip();
        private readonly ToolTip hints = new ToolTip();

        private Font headingFont;
        private Font labelFont;
        private Font smallFont;
        private Bitmap skyline;

        private void BuildLayout()
        {
            headingFont = new Font("Segoe UI", 16, FontStyle.Bold);
            labelFont = new Font("Segoe UI", 10, FontStyle.Bold);
            smallFont = new Font("Segoe UI", 9);
            SuspendLayout();
            DoubleBuffered = true;
            SetStyle(ControlStyles.Opaque, true);
            using (var graphics = CreateGraphics()) scale = graphics.DpiX / 96f;
            skyline = PixelArt.Skyline((int)(2 * scale));
            MinimumSize = new Size(Px(820), Px(608));
            settings.Click += delegate { EditPreferences(); };
            currentName.Text = "Checking Codex…";
            StyleLabel(currentName, labelFont, Theme.Ink);
            StyleLabel(selectedName, headingFont, Theme.Ink);
            StyleLabel(selectedStatus, smallFont, Theme.Muted);
            StyleLabel(status, smallFont, Theme.Muted);
            StyleLabel(modeTitle, labelFont, Theme.Ink);
            StyleLabel(modeDescription, smallFont, Theme.Muted);
            modeTitle.Text = "Single-window mode";
            modeDescription.Text = "Keep chats and projects in one Codex window.";
            singleWindow.AccessibleName = modeTitle.Text;
            singleWindow.AccessibleDescription = modeDescription.Text;
            foreach (var label in new[] { modeTitle, modeDescription })
            {
                label.Cursor = Cursors.Hand;
                label.Click += delegate { if (singleWindow.Enabled) singleWindow.Checked = !singleWindow.Checked; };
            }
            foreach (var button in new[] { settings, refresh, add, filter, manage, open })
            {
                button.AutoSize = false;
                button.MinimumSize = Size.Empty;
            }
            accountCard.BackColor = usageCard.BackColor = footer.BackColor = quotaDetails.BackColor = Theme.Surface;
            accountCard.Paint += PaintAccounts;
            usageCard.Paint += PaintUsage;
            footer.Paint += delegate(object sender, PaintEventArgs e) { DrawSurface(e.Graphics, footer); };
            quotaDetails.Paint += PaintWindows;
            ConfigureSearch();
            accounts.AccessibleName = "Accounts";
            accountScroll = new ScrollViewport(accounts);
            accounts.BackColor = Theme.Surface;
            accounts.ForeColor = Theme.Ink;
            accounts.BorderStyle = BorderStyle.None;
            accounts.DrawMode = DrawMode.OwnerDrawFixed;
            accounts.ItemHeight = Px(66);
            accounts.IntegralHeight = false;
            accounts.DisplayMember = "DisplayName";
            accounts.DrawItem += DrawAccount;
            int lastWidth = 0;
            accounts.SizeChanged += delegate
            {
                if (lastWidth != accounts.Width) accounts.Invalidate();
                lastWidth = accounts.Width;
            };
            accounts.SelectedIndexChanged += delegate { RevealAccount(); };
            accountCard.Controls.AddRange(new Control[] { add, search, filter, accountScroll });
            manage.AccessibleName = "Account actions";
            manage.Font = headingFont;
            open.Font = labelFont;
            hints.SetToolTip(manage, "Account actions");
            accountMenu.Items.Add("Edit alias…", null, delegate { EditAlias(); });
            var pin = accountMenu.Items.Add("Pin account", null, delegate { TogglePin(); });
            accountMenu.Items.Add(new ToolStripSeparator());
            var signIn = accountMenu.Items.Add("Sign in again…", null, async delegate { await SignInAgain(); });
            var remove = accountMenu.Items.Add("Remove shortcut…", null, delegate { RemoveSelected(); });
            var delete = accountMenu.Items.Add("Remove local profile…", null, async delegate { await DeleteProfile(); });
            accountMenu.Opening += delegate
            {
                pin.Text = SelectedProfile != null && SelectedProfile.Pinned ? "Unpin account" : "Pin account";
                signIn.Enabled = !busy;
                remove.Visible = delete.Visible = SelectedProfile != null && !SelectedProfile.IsDefault;
                delete.Enabled = !refreshing;
            };
            manage.Click += delegate { accountMenu.Show(manage, new Point(0, manage.Height)); };
            usageScroll = new ScrollViewport(quotaDetails);
            usageCard.Controls.AddRange(new Control[] { selectedName, selectedStatus, manage, usageScroll });
            footer.Controls.AddRange(new Control[] { singleWindow, modeTitle, modeDescription, open });
            Controls.AddRange(new Control[] { currentName, settings, refresh, accountCard, usageCard, footer, status });
            int left = 0;
            foreach (var entry in catalog)
            {
                var tab = ProviderTab(entry.Name, entry.Color, entry.Service != null);
                tab.Tag = left;
                left += entry.Service == null ? 161 : 108;
                Controls.Add(tab);
            }
            layoutReady = true;
            ResumeLayout(true);
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }

        protected override void OnResizeBegin(EventArgs args)
        {
            revealOnRestore = SelectionVisible();
            resizing = true;
            base.OnResizeBegin(args);
        }

        protected override void OnResizeEnd(EventArgs args)
        {
            resizing = false;
            base.OnResizeEnd(args);
            if (revealOnRestore) RevealAccount();
            UpdateCountdown();
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs args)
        {
            base.OnLayout(args);
            if (!layoutReady || WindowState == FormWindowState.Minimized || ClientSize.Width < 1 ||
                ClientSize == arrangedSize) return;
            arrangedSize = ClientSize;
            // One pass over fixed child bounds, without nested layout negotiation.
            int w = ClientSize.Width, h = ClientSize.Height;
            int previousInset = inset;
            inset = Math.Max(Px(20), (w - Px(1440)) / 2);
            if (inset != previousInset) Invalidate();
            else Invalidate(new Rectangle(0, 0, w, Px(118)));
            int span = w - inset * 2;
            int left = Math.Min(Px(410), (int)(span * 0.425));
            int right = span - left - Px(16);
            int height = Math.Max(Px(220), h - Px(234));
            settings.SetBounds(w - inset - Px(100), Px(17), Px(100), Px(38));
            currentName.SetBounds(inset + Px(210), Px(32), Math.Max(Px(242), span - Px(375) - skyline.Width), Px(24));
            foreach (Control item in Controls)
                if (item.Tag is int) item.SetBounds(inset + Px((int)item.Tag), Px(71),
                    Px((int)item.Tag == 0 ? 104 : 160), Px(46));
            refresh.SetBounds(w - inset - Px(140), Px(73), Px(140), Px(37));
            accountCard.SetBounds(inset, Px(132), left, height);
            usageCard.SetBounds(inset + left + Px(16), Px(132), right, height);
            add.SetBounds(left - Px(144), Px(13), Px(128), Px(36));
            searchBox = new Rectangle(Px(16), Px(61), left - Px(157), Px(38));
            search.SetBounds(searchBox.Left + Px(33), searchBox.Top + (searchBox.Height - search.PreferredHeight) / 2,
                Math.Max(1, searchBox.Width - Px(43)), search.PreferredHeight);
            filter.SetBounds(left - Px(131), Px(61), Px(115), Px(38));
            if (!resizing) revealOnRestore = SelectionVisible();
            accountScroll.SetBounds(Px(15), Px(110), left - Px(30), height - Px(124));
            if (!resizing && revealOnRestore) RevealAccount();
            manage.SetBounds(right - Px(63), Px(23), Px(43), Px(36));
            selectedName.SetBounds(Px(21), Px(36), right - Px(96), Px(33));
            selectedStatus.SetBounds(Px(21), Px(69), right - Px(42), Px(22));
            usageScroll.SetBounds(Px(20), Px(102), right - Px(40), height - Px(118));
            LayoutWindows(false);
            footer.SetBounds(inset, h - Px(90), span, Px(66));
            singleWindow.SetBounds(Px(16), Px(18), Px(46), Px(29));
            modeTitle.SetBounds(Px(71), Px(10), span - Px(245), Px(23));
            modeDescription.SetBounds(Px(71), Px(33), span - Px(245), Px(22));
            open.SetBounds(span - Px(158), Px(13), Px(141), Px(40));
            status.SetBounds(inset, h - Px(24), span, Px(24));
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            base.OnPaint(args);
            var g = args.Graphics;
            g.Clear(Theme.Background);
            if (args.ClipRectangle.Top > Px(118)) return;
            g.DrawImageUnscaled(skyline, refresh.Left - Px(12) - skyline.Width, Px(117) - skyline.Height);
            PixelArt.Avatar(g, new Rectangle(inset, Px(14), Px(44), Px(44)), 0);
            PixelArt.Text(g, "NoGate", new Rectangle(inset + Px(56), Px(24), Px(116), Px(24)), Theme.Ink);
            DrawText(g, "Current account", smallFont, new Rectangle(inset + Px(210), Px(12), Px(168), Px(21)), Theme.Muted);
            using (var pen = new Pen(Theme.Line))
            {
                g.DrawLine(pen, inset + Px(183), Px(19), inset + Px(183), Px(54));
                g.DrawLine(pen, inset, Px(117), ClientSize.Width - inset, Px(117));
            }
        }

        private void DrawSurface(Graphics g, Control panel)
        {
            g.Clear(Theme.Background);
            Theme.Box(g, new Rectangle(1, 1, panel.Width - 3, panel.Height - 3), Px(15), Theme.Surface, Theme.Line);
        }

        private void PaintAccounts(object sender, PaintEventArgs args)
        {
            var g = args.Graphics;
            DrawSurface(g, accountCard);
            DrawText(g, "Accounts", labelFont, new Rectangle(Px(18), Px(12), Px(77), Px(37)), Theme.Ink);
            var count = new Rectangle(Px(96), Px(20), Px(38), Px(22));
            Theme.Box(g, count, Px(10), Theme.Raised);
            DrawText(g, accounts.Items.Count.ToString(), smallFont, count, Theme.Muted, TextFormatFlags.HorizontalCenter);
            Theme.Box(g, searchBox, Px(9), Theme.Raised, search.Focused ? Theme.Accent : Theme.Line);
            using (var pen = new Pen(Theme.Muted, 1.6f * scale))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.DrawEllipse(pen, Px(28), Px(73), Px(10), Px(10));
                g.DrawLine(pen, Px(37), Px(82), Px(42), Px(87));
            }
        }

        private void PaintUsage(object sender, PaintEventArgs args)
        {
            DrawSurface(args.Graphics, usageCard);
            DrawText(args.Graphics, "Remaining usage", smallFont, new Rectangle(Px(21), Px(13), Px(192), Px(24)), Theme.Muted);
        }

        private Control ProviderTab(string name, Color tint, bool available)
        {
            var tab = new Button
            {
                Margin = Padding.Empty,
                Name = name, AccessibleName = available ? name + " (selected)" : name + " (Coming Soon)",
                Cursor = Cursors.Default, TabStop = false,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Background,
                AccessibleRole = AccessibleRole.PageTab, Enabled = available
            };
            tab.FlatAppearance.BorderSize = 0;
            tab.FlatAppearance.MouseOverBackColor = Theme.Surface;
            tab.FlatAppearance.MouseDownBackColor = Theme.Raised;
            tab.Paint += delegate(object sender, PaintEventArgs args)
            {
                var graphics = args.Graphics;
                int center = tab.Height / 2;
                float scale = graphics.DpiX / 96f;
                var state = graphics.Save();
                graphics.TranslateTransform(19 * scale, center);
                graphics.ScaleTransform(scale, scale);
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(tint, 2))
                {
                    if (name == "Codex")
                    {
                        graphics.DrawLines(pen, new[] { new Point(-8, -6), new Point(-2, 0), new Point(-8, 6) });
                        graphics.DrawLine(pen, 0, 6, 9, 6);
                    }
                    else if (name == "Gemini")
                    {
                        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                        using (var brush = new SolidBrush(tint))
                        {
                            path.AddBezier(0, -11, 1, -4, 4, -1, 11, 0);
                            path.AddBezier(11, 0, 4, 1, 1, 4, 0, 11);
                            path.AddBezier(0, 11, -1, 4, -4, 1, -11, 0);
                            path.AddBezier(-11, 0, -4, -1, -1, -4, 0, -11);
                            graphics.FillPath(brush, path);
                        }
                    }
                }
                graphics.Restore(state);
                int left = (int)(36 * scale);
                DrawText(graphics, name, labelFont, new Rectangle(left, 0, tab.Width - left, tab.Height),
                    available ? tint : Theme.Muted);
                if (available)
                    Theme.Box(graphics, new Rectangle(0, tab.Height - 3, (int)(95 * scale), 3), 1, tint);
                else
                {
                    int start = left + TextRenderer.MeasureText(name, labelFont).Width + (int)(4 * scale);
                    int height = (int)(23 * scale);
                    var badge = new Rectangle(start, center - height / 2, (int)(53 * scale), height);
                    Theme.Box(graphics, badge, height / 2, Theme.Raised);
                    DrawText(graphics, "Soon", smallFont, badge, Theme.Muted, TextFormatFlags.HorizontalCenter);
                }
            };
            return tab;
        }

        private bool SelectionVisible()
        {
            int top = accounts.Top + accounts.SelectedIndex * accounts.ItemHeight;
            return accounts.SelectedIndex >= 0 && top >= 0 && top + accounts.ItemHeight <= accountScroll.Height;
        }

        private void RevealAccount()
        {
            if (accounts.SelectedIndex >= 0)
                accountScroll.Reveal(accounts.SelectedIndex * accounts.ItemHeight, accounts.ItemHeight);
        }

        private void DrawAccount(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= accounts.Items.Count) return;
            var profile = (Profile)accounts.Items[args.Index];
            var bounds = new Rectangle(args.Bounds.X, args.Bounds.Y, accounts.ClientSize.Width, args.Bounds.Height);
            using (var background = new SolidBrush(Theme.Surface)) args.Graphics.FillRectangle(background, bounds);
            bool selected = (args.State & DrawItemState.Selected) != 0;
            var row = new Rectangle(bounds.X + 1, bounds.Y + 2, bounds.Width - 4, bounds.Height - 7);
            Theme.Box(args.Graphics, row, 10, selected ? Theme.Selected : Theme.Surface,
                selected ? (Color?)Theme.Accent : null);

            var avatar = new Rectangle(row.X + Px(11), row.Y + (row.Height - Px(36)) / 2, Px(36), Px(36));
            PixelArt.Avatar(args.Graphics, avatar, profile.Id.GetHashCode() & int.MaxValue);
            int textLeft = avatar.Right + Px(11);
            int quotaWidth = Px(66);
            int availableWidth = Math.Max(1, row.Right - textLeft - quotaWidth);
            DrawText(args.Graphics, (profile.Pinned ? "★  " : "") + profile.DisplayName, labelFont, new Rectangle(textLeft, row.Y + Px(9), availableWidth + quotaWidth - Px(10), Px(21)), Theme.Ink);

            Quota quota;
            quotas.TryGetValue(profile.Id, out quota);
            QuotaWindow lowest = null;
            if (quota != null)
                foreach (var window in quota.Windows)
                    if (window.IsGeneral && (lowest == null || window.Remaining < lowest.Remaining)) lowest = window;
            string descriptor = Health(profile);
            if (lowest != null) descriptor += "  ·  " + quota.CheckedAt.ToString(quota.CheckedAt.Date == DateTime.Today ? "HH:mm" : "MMM d");
            DrawText(args.Graphics, descriptor, smallFont, new Rectangle(textLeft, row.Y + Px(31), availableWidth, Px(20)),
                profile.Id == bestId ? Theme.Accent : Theme.Muted);
            string summary = lowest != null && !quota.IsRestricted ? lowest.Percent : "—";
            Color color = lowest == null || quota.IsRestricted ? Theme.Muted : !Fresh(profile) ? Theme.Muted : lowest.Remaining <= preferences.Threshold ? Theme.Warning : Theme.Accent;
            DrawText(args.Graphics, summary, labelFont, new Rectangle(row.Right - quotaWidth, row.Y + Px(30), quotaWidth - Px(11), Px(21)),
                color, TextFormatFlags.Right);
        }

        private void LayoutWindows(bool reset)
        {
            int count = loading ? 2 : displayedQuota == null ? 0 : displayedQuota.Windows.Count;
            int extra = usageScroll.Height - Px(26) - count * Px(124);
            int overview = !loading && count > 1 && displayedQuota.Remaining.HasValue &&
                !displayedQuota.IsRestricted && extra >= Px(120) && usageScroll.Width >= Px(510)
                ? Math.Min(Px(180), extra) : 0;
            if (overviewHeight != overview) quotaDetails.Invalidate();
            overviewHeight = overview;
            int step = Math.Max(Px(92), Math.Min(Px(136), (usageScroll.Height - overview - Px(26)) / Math.Max(1, count)));
            if (step != cardStep) quotaDetails.Invalidate();
            cardStep = step;
            usageScroll.SetExtent(overview + count * step + Px(26), reset);
        }

        private void UpdateQuotaDetails()
        {
            var profile = SelectedProfile;
            var quota = profile == null ? null : Usage(profile);
            selectedName.Text = profile == null ? "No matching accounts" : profile.DisplayName;
            string hint = profile != null && !profile.Masked && !string.IsNullOrEmpty(profile.Alias) && profile.Email != null
                ? profile.Email : selectedName.Text;
            if (hints.GetToolTip(selectedName) != hint) hints.SetToolTip(selectedName, hint);
            string tier = quota == null || string.IsNullOrEmpty(quota.Plan) ? "" : quota.Plan.ToUpperInvariant() + "  ·  ";
            selectedStatus.Text = profile == null ? "" : tier + Health(profile) + (profile.Id == currentId ? "  ·  Current" : "");
            selectedStatus.ForeColor = profile != null && profile.Id == bestId ? Theme.Accent : Theme.Muted;
            Guid? selected = profile == null ? (Guid?)null : profile.Id;
            bool pending = profile != null && quota == null && refreshing;
            bool muted = profile != null && !Fresh(profile);
            if (selected == usageProfile && quota == displayedQuota && loading == pending &&
                stale == muted && displayedThreshold == preferences.Threshold) return;
            loading = pending;
            displayedQuota = quota;
            stale = muted;
            displayedThreshold = preferences.Threshold;
            LayoutWindows(selected != usageProfile);
            usageProfile = selected;
            quotaDetails.AccessibleName = quota == null ? selectedStatus.Text :
                string.Join(", ", quota.Windows.Select(w => w.Label + " " + w.Percent + " remaining, " + ResetText(w)));
            quotaDetails.Invalidate();
        }

        private static string ResetText(QuotaWindow window)
        {
            if (!window.Reset.HasValue) return "Reset time unavailable";
            var left = window.Reset.Value - DateTime.Now;
            string time = left.TotalSeconds <= 0 ? "Refresh usage" :
                (left.Days > 0 ? left.Days + "d " : "") + left.ToString(@"hh\:mm\:ss");
            return "Resets " + window.Reset.Value.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture) + "   ·   " + time;
        }

        private void UpdateCountdown()
        {
            if (displayedQuota == null) return;
            for (int i = 0; i < displayedQuota.Windows.Count; i++)
                if (displayedQuota.Windows[i].Reset.HasValue)
                    quotaDetails.Invalidate(new Rectangle(0, overviewHeight + (i + 1) * cardStep - Px(43), quotaDetails.Width, Px(26)));
        }

        private void PaintOverview(Graphics g, int width)
        {
            var lowest = displayedQuota.Windows.Where(w => w.IsGeneral).OrderBy(w => w.Remaining).First();
            Color color = stale ? Theme.Muted : lowest.Remaining <= displayedThreshold ? Theme.Warning : Theme.Accent;
            int center = (overviewHeight - Px(12)) / 2;
            PixelArt.Text(g, lowest.Percent, new Rectangle(Px(10), center - Px(20), Px(120), Px(40)), color, true);
            int x = Px(164);
            DrawText(g, "Lowest remaining quota", headingFont, new Rectangle(x, center - Px(31), width - x, Px(34)), Theme.Ink);
            DrawText(g, lowest.Label + (stale ? "  ·  Last reading" : "  ·  General limit"), Font,
                new Rectangle(x, center + Px(6), width - x, Px(24)), Theme.Muted);
        }

        private void PaintWindows(object sender, PaintEventArgs args)
        {
            var g = args.Graphics;
            g.Clear(Theme.Surface);
            int width = quotaDetails.Width - 2;
            if (width < Px(120) || cardStep == 0) return;
            int count = loading ? 2 : displayedQuota == null ? 0 : displayedQuota.Windows.Count;
            if (overviewHeight > 0 && args.ClipRectangle.Top < overviewHeight) PaintOverview(g, width);
            for (int index = 0; index < count; index++)
            {
                int top = overviewHeight + index * cardStep;
                int bottom = top + cardStep - Px(10);
                var box = new Rectangle(1, top, width, bottom - top);
                if (!args.ClipRectangle.IntersectsWith(box)) continue;
                Theme.Box(g, box, Px(12), Theme.Raised);
                int pad = Px(16);
                int middle = top + (bottom - top - Px(31)) / 2;
                var track = new Rectangle(pad, bottom - Px(50), width - pad * 2, Px(14));
                if (loading)
                {
                    PixelArt.Meter(g, track, 0, Theme.Muted);
                    Theme.Box(g, new Rectangle(pad, middle - Px(6), width / 3, Px(12)), Px(5), Theme.Line);
                    continue;
                }
                var window = displayedQuota.Windows[index];
                Color color = stale || displayedQuota.IsRestricted ? Theme.Muted :
                    window.Remaining <= displayedThreshold ? Theme.Warning : index % 2 == 0 ? Theme.Accent : Theme.Violet;
                var title = new Rectangle(pad, top, width - Px(135), bottom - top - Px(50));
                DrawText(g, window.Label, labelFont, title, Theme.Ink);
                int digits = Math.Min(Px(28), Math.Max(Px(18), title.Height - Px(14)));
                PixelArt.Text(g, window.Percent, new Rectangle(width - pad - Px(96), top + (title.Height - digits) / 2, Px(96), digits), color, true);
                PixelArt.Meter(g, track, window.Remaining, color);
                DrawText(g, ResetText(window), smallFont, new Rectangle(pad, bottom - Px(32), width - pad * 2, Px(23)), Theme.Muted);
            }
            if (displayedQuota != null)
            {
                string stamp = (displayedQuota.Remaining.HasValue ? "Last updated  " : "Last checked  ") +
                    displayedQuota.CheckedAt.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
                DrawText(g, stamp, smallFont, new Rectangle(Px(2), overviewHeight + count * cardStep, width - Px(4), Px(26)), Theme.Muted);
            }
        }

        private static void DrawText(Graphics graphics, string text, Font font, Rectangle bounds, Color color,
            TextFormatFlags alignment = TextFormatFlags.Left)
        {
            TextRenderer.DrawText(graphics, text, font, bounds, color, alignment | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static void StyleLabel(Label label, Font font, Color color)
        {
            label.Font = font;
            label.ForeColor = color;
            label.AutoSize = false;
            label.Margin = Padding.Empty;
            label.AutoEllipsis = true;
            label.UseMnemonic = false;
            label.TextAlign = ContentAlignment.MiddleLeft;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetCaptionTheme(Handle);
        }

        private static void SetCaptionTheme(IntPtr handle)
        {
            const int captionColor = 35;
            const int textColor = 36;
            int background = ColorTranslator.ToWin32(Theme.Background);
            int text = ColorTranslator.ToWin32(Theme.Ink);
            DwmSetWindowAttribute(handle, captionColor, ref background, sizeof(int));
            DwmSetWindowAttribute(handle, textColor, ref text, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
