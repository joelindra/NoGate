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
        private readonly FlowLayoutPanel quotaDetails = new FlowLayoutPanel();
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
        private Font numberFont;
        private Font brandFont;

        private void BuildLayout()
        {
            headingFont = new Font("Segoe UI", 16, FontStyle.Bold);
            labelFont = new Font("Segoe UI", 10, FontStyle.Bold);
            smallFont = new Font("Segoe UI", 9);
            numberFont = new Font("Segoe UI", 19, FontStyle.Bold);
            brandFont = new Font("Segoe UI", 18, FontStyle.Bold);

            var layout = Table(1, 5);
            layout.Padding = new Padding(22, 15, 22, 10);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            Controls.Add(layout);

            var header = Table(3, 1);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125));
            var settings = new ActionButton("Settings", false) { Anchor = AnchorStyles.Right };
            settings.Click += delegate { EditPreferences(); };
            header.Controls.Add(settings, 2, 0);
            var mark = new Panel { Width = 41, Height = 41, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            mark.Paint += delegate(object sender, PaintEventArgs args)
            {
                args.Graphics.DrawIcon(brandIcon, mark.ClientRectangle);
            };
            header.Controls.Add(mark, 0, 0);
            var headerLabels = Table(1, 2);
            headerLabels.Padding = new Padding(0, 6, 0, 6);
            headerLabels.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
            headerLabels.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
            headerLabels.Controls.Add(TextLabel("NoGate", brandFont, Theme.Ink), 0, 0);
            headerLabels.Controls.Add(TextLabel("Manage your AI accounts and track usage.", smallFont, Theme.Muted), 0, 1);
            header.Controls.Add(headerLabels, 1, 0);
            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(BuildProviders(), 0, 1);

            var body = Table(2, 1);
            body.Margin = new Padding(0, 14, 0, 12);
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
            body.Controls.Add(BuildAccounts(), 0, 0);
            body.Controls.Add(BuildUsage(), 1, 0);
            layout.Controls.Add(body, 0, 2);

            var footer = new SurfacePanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(13, 9, 13, 9) };
            var mode = Table(3, 1);
            mode.BackColor = Theme.Surface;
            mode.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 53));
            mode.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            mode.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 138));
            singleWindow.Anchor = AnchorStyles.Left;
            singleWindow.AccessibleName = "Single-window mode";
            singleWindow.AccessibleDescription = "Restart the main Codex window with the selected account and its existing local history.";
            mode.Controls.Add(singleWindow, 0, 0);
            var modeLabels = Table(1, 2);
            modeLabels.BackColor = Theme.Surface;
            modeLabels.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            modeLabels.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            var modeTitle = TextLabel("Single-window mode", labelFont, Theme.Ink);
            var modeDescription = TextLabel("Accounts share local chats and projects in the main window.", smallFont, Theme.Muted);
            foreach (Label label in new[] { modeTitle, modeDescription })
            {
                label.Cursor = Cursors.Hand;
                label.Click += delegate
                {
                    if (singleWindow.Enabled) singleWindow.Checked = !singleWindow.Checked;
                };
            }
            modeLabels.Controls.Add(modeTitle, 0, 0);
            modeLabels.Controls.Add(modeDescription, 0, 1);
            mode.Controls.Add(modeLabels, 1, 0);
            open.Anchor = AnchorStyles.Right;
            mode.Controls.Add(open, 2, 0);
            footer.Controls.Add(mode);
            layout.Controls.Add(footer, 0, 3);

            status.Dock = DockStyle.Fill;
            status.Margin = new Padding(1, 6, 0, 0);
            status.Font = smallFont;
            status.ForeColor = Theme.Muted;
            status.AutoEllipsis = true;
            status.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(status, 0, 4);
        }

        private Control BuildProviders()
        {
            var bar = Table(4, 1);
            bar.AccessibleName = "AI services";
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 212));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 212));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.Resize += delegate { bar.Invalidate(); };
            bar.Paint += delegate(object sender, PaintEventArgs args)
            {
                using (var line = new Pen(Theme.Line))
                    args.Graphics.DrawLine(line, 0, bar.Height - 1, bar.Width, bar.Height - 1);
            };
            for (int i = 0; i < catalog.Length; i++)
            {
                var entry = catalog[i];
                bar.Controls.Add(ProviderTab(entry.Name, entry.Color, entry.Service != null), i, 0);
            }
            refresh.Anchor = AnchorStyles.Right;
            bar.Controls.Add(refresh, 3, 0);
            return bar;
        }

        private Control ProviderTab(string name, Color tint, bool active)
        {
            var tab = new Panel
            {
                Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 1),
                AccessibleName = active ? name + " (selected)" : name + " (Coming Soon)",
                AccessibleRole = AccessibleRole.PageTab, Enabled = active
            };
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
                    else
                    {
                        for (int i = 0; i < 12; i++)
                        {
                            graphics.DrawLine(pen, 0, 0, 0, -10);
                            graphics.RotateTransform(30);
                        }
                    }
                }
                graphics.Restore(state);
                int left = (int)(36 * scale);
                DrawText(graphics, name, labelFont, new Rectangle(left, 0, tab.Width - left, tab.Height),
                    active ? Theme.Accent : Theme.Ink);
                if (active)
                    Theme.Rounded(graphics, new Rectangle(0, tab.Height - 3, (int)(95 * scale), 3), 1, tint);
                else
                {
                    int start = left + TextRenderer.MeasureText(name, labelFont).Width + (int)(4 * scale);
                    int height = (int)(23 * scale);
                    var badge = new Rectangle(start, center - height / 2, (int)(95 * scale), height);
                    Theme.Rounded(graphics, badge, height / 2, Theme.Raised);
                    DrawText(graphics, "Coming Soon", smallFont, badge, Theme.Muted, TextFormatFlags.HorizontalCenter);
                }
            };
            return tab;
        }

        private Control BuildAccounts()
        {
            var card = new SurfacePanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 7, 0), Padding = new Padding(14, 11, 14, 13) };
            var inner = Table(1, 4);
            inner.BackColor = Theme.Surface;
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 47));
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var row = Table(2, 1);
            row.BackColor = Theme.Surface;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122));
            row.Controls.Add(TextLabel("Accounts", labelFont, Theme.Ink), 0, 0);
            add.Anchor = AnchorStyles.Right;
            row.Controls.Add(add, 1, 0);
            inner.Controls.Add(row, 0, 0);

            var current = new SurfacePanel { Dock = DockStyle.Fill, BackColor = Theme.Selected,
                Margin = new Padding(0, 5, 0, 0), Padding = new Padding(14, 7, 14, 7) };
            var labels = Table(1, 2);
            labels.BackColor = Theme.Selected;
            labels.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            labels.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            labels.Controls.Add(TextLabel("●  Current use", smallFont, Theme.Accent), 0, 0);
            StyleLabel(currentName, labelFont, Theme.Ink);
            currentName.Text = "Checking Codex…";
            labels.Controls.Add(currentName, 0, 1);
            current.Controls.Add(labels);
            inner.Controls.Add(current, 0, 1);

            accounts.AccessibleName = "Accounts";
            accountScroll = new ScrollViewport(accounts, 9);
            accounts.BackColor = Theme.Surface;
            accounts.ForeColor = Theme.Ink;
            accounts.BorderStyle = BorderStyle.None;
            accounts.DrawMode = DrawMode.OwnerDrawFixed;
            accounts.ItemHeight = 66;
            accounts.IntegralHeight = false;
            accounts.DisplayMember = "DisplayName";
            accounts.DrawItem += DrawAccount;
            accounts.SizeChanged += delegate { accounts.Invalidate(); };
            accounts.SelectedIndexChanged += delegate { RevealAccount(); };
            accountScroll.SizeChanged += delegate { RevealAccount(); };
            inner.Controls.Add(BuildSearch(), 0, 2);
            inner.Controls.Add(accountScroll, 0, 3);
            card.Controls.Add(inner);
            return card;
        }

        private void RevealAccount()
        {
            if (accounts.SelectedIndex >= 0)
                accountScroll.Reveal(accounts.SelectedIndex * accounts.ItemHeight, accounts.ItemHeight);
        }

        private Control BuildUsage()
        {
            var card = new SurfacePanel { Dock = DockStyle.Fill, Margin = new Padding(7, 0, 0, 0), Padding = new Padding(16, 13, 16, 10) };
            var inner = Table(1, 2);
            inner.BackColor = Theme.Surface;
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 75));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var header = Table(2, 3);
            header.BackColor = Theme.Surface;
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 19));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.Controls.Add(TextLabel("Remaining usage", smallFont, Theme.Muted), 0, 0);
            StyleLabel(selectedName, headingFont, Theme.Ink);
            StyleLabel(selectedStatus, smallFont, Theme.Muted);
            header.Controls.Add(selectedName, 0, 1);
            header.Controls.Add(selectedStatus, 0, 2);

            manage.Anchor = AnchorStyles.Right;
            manage.AccessibleName = "Account actions";
            manage.MinimumSize = new Size(41, 36);
            manage.Font = headingFont;
            hints.SetToolTip(manage, "Account actions");
            header.Controls.Add(manage, 1, 0);
            header.SetRowSpan(manage, 3);
            var signIn = accountMenu.Items.Add("Sign in again…", null, async delegate { await SignInAgain(); });
            var remove = accountMenu.Items.Add("Remove shortcut…", null, delegate { RemoveSelected(); });
            var delete = accountMenu.Items.Add("Remove local profile…", null, async delegate { await DeleteProfile(); });
            accountMenu.Opening += delegate
            {
                signIn.Enabled = !busy;
                remove.Visible = delete.Visible = SelectedProfile != null && !SelectedProfile.IsDefault;
                delete.Enabled = !refreshing;
            };
            manage.Click += delegate { accountMenu.Show(manage, new Point(0, manage.Height)); };
            inner.Controls.Add(header, 0, 0);

            usageScroll = new ScrollViewport(quotaDetails, 5);
            quotaDetails.WrapContents = false;
            quotaDetails.FlowDirection = FlowDirection.TopDown;
            quotaDetails.BackColor = Theme.Surface;
            quotaDetails.SizeChanged += delegate { ResizeQuotaDetails(); };
            inner.Controls.Add(usageScroll, 0, 1);
            card.Controls.Add(inner);
            return card;
        }

        private void DrawAccount(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= accounts.Items.Count) return;
            var profile = (Profile)accounts.Items[args.Index];
            var bounds = new Rectangle(args.Bounds.X, args.Bounds.Y, accounts.ClientSize.Width, args.Bounds.Height);
            using (var background = new SolidBrush(Theme.Surface)) args.Graphics.FillRectangle(background, bounds);
            bool selected = (args.State & DrawItemState.Selected) != 0;
            var row = new Rectangle(bounds.X + 1, bounds.Y + 2, bounds.Width - 4, bounds.Height - 7);
            Theme.Rounded(args.Graphics, row, 10, selected ? Theme.Selected : Theme.Raised,
                selected ? (Color?)Theme.Accent : Theme.Line);

            var avatar = new Rectangle(row.X + 11, row.Y + (row.Height - 34) / 2, 34, 34);
            Theme.Rounded(args.Graphics, avatar, 9, selected ? Theme.Accent : Theme.Surface);
            string initial = string.IsNullOrWhiteSpace(profile.DisplayName) ? "?" : StringInfo.GetNextTextElement(profile.DisplayName).ToUpperInvariant();
            DrawText(args.Graphics, initial, labelFont, avatar, selected ? Theme.AccentInk : Theme.Accent, TextFormatFlags.HorizontalCenter);
            int textLeft = avatar.Right + 11;
            int quotaWidth = 66;
            int availableWidth = Math.Max(1, row.Right - textLeft - quotaWidth);
            DrawText(args.Graphics, profile.DisplayName, labelFont, new Rectangle(textLeft, row.Y + 10, availableWidth + quotaWidth - 10, 21), Theme.Ink);

            Quota quota;
            quotas.TryGetValue(profile.Id, out quota);
            var windows = quota == null ? null : quota.Windows.Where(item => item.IsGeneral).ToList();
            var lowest = windows == null ? null : windows.OrderBy(item => item.Remaining).FirstOrDefault();
            string descriptor = profile.IsDefault ? "Default profile" : "Saved profile";
            if (quota != null && (lowest == null || quota.IsRestricted)) descriptor = quota.Status;
            if (quota != null && lowest != null && !quota.IsRestricted)
                descriptor += "  ·  " + quota.CheckedAt.ToString("HH:mm");
            if (duplicates.Contains(profile.Id)) descriptor = "Duplicate account";
            DrawText(args.Graphics, descriptor, smallFont, new Rectangle(textLeft, row.Y + 30, availableWidth, 20), Theme.Muted);
            string summary = lowest != null && !quota.IsRestricted ? lowest.Percent : "—";
            Color color = lowest == null || quota.IsRestricted ? Theme.Muted : lowest.Remaining <= 15 ? Theme.Warning : Theme.Accent;
            DrawText(args.Graphics, summary, labelFont, new Rectangle(row.Right - quotaWidth, row.Y + 29, quotaWidth - 11, 21),
                color, TextFormatFlags.Right);
        }

        private Control UsageCard(QuotaWindow window)
        {
            var card = new SurfacePanel { Height = 78, Margin = new Padding(0, 0, 0, 7), Padding = new Padding(12, 6, 12, 5), BackColor = Theme.Raised };
            var content = Table(2, 3);
            content.BackColor = Theme.Raised;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 13));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.Controls.Add(TextLabel(window.Label, labelFont, Theme.Ink), 0, 0);
            var amount = TextLabel(window.Percent, numberFont, window.Remaining <= 15 ? Theme.Warning : Theme.Accent);
            amount.TextAlign = ContentAlignment.MiddleRight;
            amount.AccessibleName = window.Percent + " remaining";
            content.Controls.Add(amount, 1, 0);
            var meter = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 3) };
            meter.Paint += delegate(object sender, PaintEventArgs args)
            {
                args.Graphics.Clear(Theme.Raised);
                var track = new Rectangle(0, 0, meter.Width - 1, meter.Height - 1);
                Theme.Rounded(args.Graphics, track, 3, Theme.Line);
                int width = (int)Math.Round(track.Width * window.Remaining / 100);
                if (width > 1)
                    Theme.Rounded(args.Graphics, new Rectangle(track.X, track.Y, width, track.Height),
                        3, window.Remaining <= 15 ? Theme.Warning : Theme.Accent);
            };
            meter.Resize += delegate { meter.Invalidate(); };
            content.Controls.Add(meter, 0, 1);
            content.SetColumnSpan(meter, 2);
            string reset = window.Reset.HasValue ? "Resets " + window.Reset.Value.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture) : "Reset time unavailable";
            var info = TextLabel(reset, smallFont, Theme.Muted);
            if (window.Reset.HasValue) resets[info] = window.Reset.Value;
            content.Controls.Add(info, 0, 2);
            content.SetColumnSpan(info, 2);
            card.Controls.Add(content);
            return card;
        }

        private void UpdateQuotaDetails()
        {
            resets.Clear();
            quotaDetails.SuspendLayout();
            try
            {
                while (quotaDetails.Controls.Count > 0) quotaDetails.Controls[0].Dispose();
                var profile = SelectedProfile;
                selectedName.Text = profile == null ? "No matching accounts" : profile.DisplayName;
                hints.SetToolTip(selectedName, selectedName.Text);
                selectedStatus.Text = "";
                if (profile == null) return;
                Quota quota;
                if (!quotas.TryGetValue(profile.Id, out quota))
                {
                    if (refreshing)
                    {
                        quotaDetails.Controls.Add(new LoadingCard());
                        quotaDetails.Controls.Add(new LoadingCard());
                    }
                    selectedStatus.Text = refreshing ? "Checking usage…" : "Usage not checked yet";
                    return;
                }
                string plan = string.IsNullOrEmpty(quota.Plan) ? "" : quota.Plan.ToUpperInvariant() + "  ·  ";
                selectedStatus.Text = plan + quota.Status + (duplicates.Contains(profile.Id) ? "  ·  Duplicate" : "");
                foreach (var window in quota.Windows) quotaDetails.Controls.Add(UsageCard(window));
                var checkedAt = TextLabel("Updated at " + quota.CheckedAt.ToString("HH:mm", CultureInfo.InvariantCulture), smallFont, Theme.Muted);
                checkedAt.Dock = DockStyle.None;
                checkedAt.Height = 23;
                checkedAt.Padding = new Padding(2, 0, 0, 0);
                quotaDetails.Controls.Add(checkedAt);
                UpdateCountdown();
            }
            finally
            {
                Guid? selected = SelectedProfile == null ? (Guid?)null : SelectedProfile.Id;
                int height = quotaDetails.Controls.Cast<Control>().Sum(item => item.Height + item.Margin.Vertical);
                usageScroll.SetExtent(height, selected != usageProfile);
                usageProfile = selected;
                ResizeQuotaDetails();
                quotaDetails.ResumeLayout();
            }
        }

        private void ResizeQuotaDetails()
        {
            int width = Math.Max(20, quotaDetails.ClientSize.Width - 2);
            foreach (Control item in quotaDetails.Controls) item.Width = width;
        }

        private static void DrawText(Graphics graphics, string text, Font font, Rectangle bounds, Color color,
            TextFormatFlags alignment = TextFormatFlags.Left)
        {
            TextRenderer.DrawText(graphics, text, font, bounds, color, alignment | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static TableLayoutPanel Table(int columns, int rows)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = columns, RowCount = rows };
            if (columns == 1) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (rows == 1) panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            return panel;
        }

        private static Label TextLabel(string text, Font font, Color color)
        {
            var label = new Label { Text = text };
            StyleLabel(label, font, color);
            return label;
        }

        private static void StyleLabel(Label label, Font font, Color color)
        {
            label.Font = font;
            label.ForeColor = color;
            label.Dock = DockStyle.Fill;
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
