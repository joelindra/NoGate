using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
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
            UpdateOverview();
        }

        private string groupFilter;

        private string GroupName(Profile profile)
        {
            string group;
            return !preferences.MaskEmails && preferences.Groups.TryGetValue(profile.Id.ToString("N"), out group) &&
                ProfileStore.IsValidName(group) ? group : "";
        }

        private string[] GroupNames()
        {
            return profiles.Select(GroupName).Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToArray();
        }

        private int AvatarSeed(Profile profile)
        {
            int seed;
            return preferences.Avatars.TryGetValue(profile.Id.ToString("N"), out seed) && seed >= 0 && seed < 25
                ? seed : profile.Id.GetHashCode() & int.MaxValue;
        }

        private void EditAppearance()
        {
            var profile = SelectedProfile;
            if (profile == null || busy) return;
            string key = profile.Id.ToString("N");
            using (var dialog = new Form { Text = "Group & avatar", Icon = Icon, Font = Font,
                ClientSize = new Size(Px(420), Px(332)), FormBorderStyle = FormBorderStyle.FixedDialog,
                AutoScaleMode = AutoScaleMode.None, StartPosition = FormStartPosition.CenterParent,
                BackColor = Theme.Background, ForeColor = Theme.Ink, ShowInTaskbar = false,
                MaximizeBox = false, MinimizeBox = false })
            {
                var label = new Label();
                StyleLabel(label, labelFont, Theme.Ink);
                label.Text = preferences.MaskEmails ? "Groups hidden in privacy mode" : "Group   ·   Choose or type a name";
                label.SetBounds(Px(20), Px(12), Px(378), Px(27));
                var field = new ComboBox { AccessibleName = "Group", MaxLength = 32, BackColor = Theme.Raised,
                    ForeColor = Theme.Ink, FlatStyle = FlatStyle.Flat, Enabled = !preferences.MaskEmails };
                field.Items.AddRange(new[] { "Personal", "Work", "Project" }.Concat(GroupNames())
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                field.Text = GroupName(profile);
                field.SetBounds(Px(20), Px(44), Px(380), Px(30));
                int choice = preferences.Avatars.ContainsKey(key) ? AvatarSeed(profile) % 25 : -1;
                var icons = new ListBox { AccessibleName = "Pixel avatar", DrawMode = DrawMode.OwnerDrawFixed,
                    BackColor = Theme.Surface, BorderStyle = BorderStyle.None, IntegralHeight = false,
                    MultiColumn = true, ColumnWidth = Px(76), ItemHeight = Px(36) };
                icons.SetBounds(Px(20), Px(84), Px(380), Px(182));
                for (int i = 0; i < 25; i++) icons.Items.Add("Avatar " + (i + 1));
                icons.DrawItem += delegate(object sender, DrawItemEventArgs e)
                {
                    if (e.Index < 0) return;
                    bool selected = (e.State & DrawItemState.Selected) != 0;
                    Theme.Box(e.Graphics, e.Bounds, 4, selected ? Theme.Selected : Theme.Surface, selected ? Theme.Accent : Theme.Surface);
                    PixelArt.Avatar(e.Graphics, new Rectangle(e.Bounds.X + (e.Bounds.Width - Px(30)) / 2,
                        e.Bounds.Y + (e.Bounds.Height - Px(30)) / 2, Px(30), Px(30)), e.Index);
                };
                icons.SelectedIndex = choice;
                var reset = new ActionButton("Auto avatar", false) { AutoSize = false };
                var save = new ActionButton("Save", true) { AutoSize = false };
                var cancel = new ActionButton("Cancel", false) { AutoSize = false, DialogResult = DialogResult.Cancel };
                reset.SetBounds(Px(18), Px(281), Px(117), Px(39));
                cancel.SetBounds(Px(201), Px(281), Px(92), Px(39));
                save.SetBounds(Px(299), Px(281), Px(102), Px(39));
                reset.Click += delegate { icons.ClearSelected(); };
                save.Click += delegate
                {
                    string group = field.Text.Trim();
                    if (group.Length > 0 && !ProfileStore.IsValidName(group)) { field.Focus(); return; }
                    var groups = new System.Collections.Generic.Dictionary<string, string>(preferences.Groups);
                    var avatars = new System.Collections.Generic.Dictionary<string, int>(preferences.Avatars);
                    if (field.Enabled)
                    {
                        if (group.Length == 0) preferences.Groups.Remove(key);
                        else preferences.Groups[key] = group;
                    }
                    if (icons.SelectedIndex < 0) preferences.Avatars.Remove(key);
                    else preferences.Avatars[key] = icons.SelectedIndex;
                    try { preferences.Save(store.SettingsPath); }
                    catch (Exception)
                    {
                        preferences.Groups = groups;
                        preferences.Avatars = avatars;
                        label.Text = "Could not save changes.";
                        return;
                    }
                    dialog.DialogResult = DialogResult.OK;
                };
                dialog.Controls.AddRange(new Control[] { label, field, icons, reset, cancel, save });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                PrepareDialog(dialog);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    if (groupFilter != null) groupFilter = GroupName(profile);
                    ApplyFilter();
                    UpdateQuotaRows();
                }
            }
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
    }
}
