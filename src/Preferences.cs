using System;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NoGate
{
    internal sealed class Preferences
    {
        public bool MaskEmails { get; set; }
        public bool Alerts { get; set; }
        public int Threshold { get; set; }
        public int Minutes { get; set; }
        public bool MinimizeToTray { get; set; }

        public Preferences()
        {
            Threshold = 15;
            Minutes = 5;
        }

        public static Preferences Load(string path)
        {
            if (!File.Exists(path)) return new Preferences();
            Preferences settings;
            try { settings = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path)); }
            catch (ArgumentException) { return new Preferences { MaskEmails = true }; }
            catch (InvalidOperationException) { return new Preferences { MaskEmails = true }; }
            if (settings == null || settings.Minutes < 1 || settings.Minutes > 120 ||
                settings.Threshold < 1 || settings.Threshold > 100) return new Preferences();
            return settings;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
        }
    }

    internal sealed partial class MainWindow
    {
        private Preferences preferences;
        private const string StartupPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private void ApplyPreferences()
        {
            refreshTimer.Interval = preferences.Minutes * 60000;
            foreach (var profile in profiles) profile.Masked = preferences.MaskEmails;
        }

        private void EditPreferences()
        {
            if (busy) return;
            try
            {
                using (var dialog = new Form {
                    Text = "NoGate settings", Icon = Icon, BackColor = Theme.Background, ForeColor = Theme.Ink,
                    ClientSize = new Size(435, 377), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog,
                    StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false,
                    ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Dpi })
                {
                    var mask = new CheckBox { Text = "Hide email addresses", Checked = preferences.MaskEmails };
                    var trayMode = new CheckBox { Text = "Minimize to the system tray", Checked = preferences.MinimizeToTray };
                    var startup = new CheckBox { Text = "Start NoGate with Windows" };
                    using (var key = Registry.CurrentUser.OpenSubKey(StartupPath))
                        startup.Checked = key != null && key.GetValue("NoGate") != null;
                    bool wasEnabled = startup.Checked;
                    var alerts = new CheckBox { Text = "Low quota notifications", Checked = preferences.Alerts };
                    int top = 14;
                    foreach (var check in new[] { mask, trayMode, startup, alerts })
                    {
                        check.SetBounds(22, top, 390, 32);
                        dialog.Controls.Add(check);
                        top += 34;
                    }
                    var threshold = new NumericUpDown { Minimum = 1, Maximum = 100, Value = preferences.Threshold };
                    var frequency = new NumericUpDown { Minimum = 1, Maximum = 120, Value = preferences.Minutes };
                    foreach (var number in new[] { threshold, frequency })
                    {
                        var label = new Label { Text = number == threshold ? "Alert at or below (%)" : "Refresh every (minutes)" };
                        label.SetBounds(23, top + 4, 260, 25);
                        number.SetBounds(322, top, 85, 27);
                        number.BackColor = Theme.Raised;
                        number.ForeColor = Theme.Ink;
                        dialog.Controls.AddRange(new Control[] { label, number });
                        top += 37;
                    }
                    var notice = new Label { Text = "Single-window mode shares local chat history and projects across accounts on this computer.", ForeColor = Theme.Muted };
                    notice.SetBounds(23, 235, 385, 58);
                    var save = new ActionButton("Save settings", true) { Left = 276, Top = 314, DialogResult = DialogResult.OK };
                    var cancel = new ActionButton("Cancel", false) { Left = 170, Top = 314, DialogResult = DialogResult.Cancel };
                    dialog.Controls.AddRange(new Control[] { notice, save, cancel });
                    dialog.AcceptButton = save;
                    dialog.CancelButton = cancel;
                    dialog.Shown += delegate { SetCaptionTheme(dialog.Handle); };
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;

                    var updated = new Preferences { MaskEmails = mask.Checked, Alerts = alerts.Checked,
                        Threshold = (int)threshold.Value, Minutes = (int)frequency.Value, MinimizeToTray = trayMode.Checked };
                    updated.Save(store.SettingsPath);
                    preferences = updated;
                    ApplyPreferences();
                    notified.Clear();
                    search.Clear();
                    ReloadList(SelectedProfile == null ? Guid.Empty : SelectedProfile.Id);
                    ShowCurrentAccount();
                    hints.SetToolTip(status, "");
                    status.Text = "Settings saved.";
                    if (startup.Checked != wasEnabled)
                        using (var key = Registry.CurrentUser.CreateSubKey(StartupPath))
                        {
                            if (startup.Checked) key.SetValue("NoGate", "\"" + Application.ExecutablePath + "\"");
                            else key.DeleteValue("NoGate", false);
                        }
                }
            }
            catch (Exception) { status.Text = "Some settings could not be saved. Check Windows permissions."; }
        }

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (preferences != null && preferences.MinimizeToTray && WindowState == FormWindowState.Minimized && tray != null)
                Hide();
        }
    }
}
