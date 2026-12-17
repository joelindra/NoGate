using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private readonly ContextMenuStrip quickMenu = new ContextMenuStrip();
        private Icon quotaIcon;
        private Color badge;

        private void SaveAccountOptions(Profile profile, string alias, bool pinned)
        {
            string key = profile.Id.ToString("N");
            if (string.IsNullOrEmpty(alias)) preferences.Aliases.Remove(key);
            else preferences.Aliases[key] = alias;
            preferences.Pins.Remove(key);
            if (pinned) preferences.Pins.Add(key);
            try { preferences.Save(store.SettingsPath); }
            catch (Exception)
            {
                preferences = Preferences.Load(store.SettingsPath);
                status.Text = "Could not save account preferences.";
                return;
            }
            ApplyPreferences();
            Recommend();
            search.Clear();
            ReloadList(profile.Id);
            ShowCurrentAccount();
        }

        private void TogglePin()
        {
            var p = SelectedProfile;
            if (p != null && !busy) SaveAccountOptions(p, p.Alias, !p.Pinned);
        }

        private void EditAlias()
        {
            var p = SelectedProfile;
            if (busy || p == null) return;
            string alias = PromptAlias(p.Alias, value => profiles.Any(other =>
                other != p && string.Equals(other.Alias, value, StringComparison.OrdinalIgnoreCase)));
            if (alias != null && profiles.Contains(p)) SaveAccountOptions(p, alias, p.Pinned);
        }

        private string PromptAlias(string current, Func<string, bool> duplicate)
        {
            using (var dialog = new Form { Text = "Account alias", Icon = Icon, Font = Font,
                ClientSize = new Size(410, 170), FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Background,
                ForeColor = Theme.Ink, ShowInTaskbar = false, MaximizeBox = false, MinimizeBox = false })
            {
                var label = new Label { Text = preferences.MaskEmails ? "Aliases are hidden in privacy mode." :
                    "Clear the name to remove the alias.", Left = 20, Top = 18, Width = 370, ForeColor = Theme.Muted };
                var input = new TextBox { Text = current, MaxLength = 48, Left = 20, Top = 51, Width = 370,
                    AccessibleName = "Alias", BackColor = Theme.Raised, ForeColor = Theme.Ink };
                var save = new ActionButton("Save", true) { Left = 305, Top = 107 };
                var cancel = new ActionButton("Cancel", false) { Left = 205, Top = 107, DialogResult = DialogResult.Cancel };
                save.Click += delegate
                {
                    string value = input.Text.Trim();
                    if (value.Length > 0 && (!ProfileStore.IsValidName(value) || duplicate(value)))
                    {
                        label.Text = "Choose a valid, unique name.";
                        label.ForeColor = Theme.Warning;
                        return;
                    }
                    dialog.DialogResult = DialogResult.OK;
                };
                dialog.Controls.AddRange(new Control[] { label, input, save, cancel });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                dialog.Shown += delegate { SetCaptionTheme(dialog.Handle); input.SelectAll(); };
                return dialog.ShowDialog(this) == DialogResult.OK ? input.Text.Trim() : null;
            }
        }

        private void AddAccounts(ContextMenuStrip menu)
        {
            Recommend();
            foreach (var p in profiles.OrderByDescending(p => p.Pinned).ThenByDescending(p => p.Id == bestId))
            {
                var q = Usage(p);
                string name = p.DisplayName;
                if (name.Length > 36) name = name.Substring(0, 35) + "…";
                string remaining = q != null && q.Remaining.HasValue && !q.IsRestricted ?
                    "  ·  " + Math.Floor(q.Remaining.Value) + "%" : "";
                var item = new ToolStripMenuItem((p.Pinned ? "★  " : "") + name.Replace("&", "&&") + remaining +
                    "  ·  " + Health(p)) { Enabled = !busy && Enabled, Checked = p.Id == currentId };
                item.Click += async delegate { if (profiles.Contains(p)) await OpenProfile(p, false); };
                menu.Items.Add(item);
            }
        }

        private void ShowQuickSwitch()
        {
            while (quickMenu.Items.Count > 0) quickMenu.Items[0].Dispose();
            AddAccounts(quickMenu);
            quickMenu.Items.Add(new ToolStripSeparator());
            quickMenu.Items.Add("Refresh Codex usage", null, async delegate { await RefreshQuotas(); }).Enabled = !refreshing;
            quickMenu.Items.Add("Codex accounts", null, delegate { ShowManager(); });
            quickMenu.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        private void UpdateTrayIcon()
        {
            if (tray == null || IsDisposed) return;
            var active = profiles.FirstOrDefault(p => p.Id == currentId);
            var q = active == null ? null : Usage(active);
            Color next = Color.Empty;
            string summary = "NoGate";
            if (offline) summary += " · Offline";
            else if (active != null)
            {
                summary += " · " + Health(active);
                if (Fresh(active) && q.Remaining.HasValue)
                {
                    if (!q.IsRestricted) summary += " · " + Math.Floor(q.Remaining.Value) + "%";
                    if (preferences.DynamicIcon)
                        next = q.IsRestricted || q.Remaining <= 0 ? Color.Tomato :
                            q.Remaining <= preferences.Threshold ? Theme.Warning : Theme.Accent;
                }
            }
            tray.Text = summary;
            if (next == badge) return;
            var old = quotaIcon;
            quotaIcon = null;
            if (!next.IsEmpty)
            {
                using (var bitmap = new Bitmap(32, 32))
                using (var g = Graphics.FromImage(bitmap))
                using (var brush = new SolidBrush(next))
                {
                    g.DrawIcon(brandIcon, new Rectangle(0, 0, 32, 32));
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.FillEllipse(Brushes.Black, 15, 15, 17, 17);
                    g.FillEllipse(brush, 17, 17, 13, 13);
                    IntPtr handle = bitmap.GetHicon();
                    try { quotaIcon = (Icon)Icon.FromHandle(handle).Clone(); }
                    finally { DestroyIcon(handle); }
                }
            }
            tray.Icon = quotaIcon ?? brandIcon;
            badge = next;
            if (old != null) old.Dispose();
        }
    }
}
