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

        public string CodexPath { get; set; }
        public string GeminiPath { get; set; }
        public string ClaudePath { get; set; }

        public Preferences()
        {
            Threshold = 15;
            Minutes = 10;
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
            settings.Minutes = Math.Max(5, settings.Minutes);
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
            CodexRpc.DesktopPath = preferences.CodexPath;
            foreach (var profile in profiles) profile.Masked = preferences.MaskEmails;
        }

        private void EditPreferences()
        {
            if (busy) return;
            try
            {
                bool wasEnabled;
                using (var key = Registry.CurrentUser.OpenSubKey(StartupPath))
                    wasEnabled = key != null && key.GetValue("NoGate") != null;
                using (var dialog = new SettingsDialog(preferences, wasEnabled) { Icon = Icon })
                {
                    dialog.Shown += delegate { SetCaptionTheme(dialog.Handle); };
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    var updated = dialog.Result;
                    updated.Save(store.SettingsPath);
                    preferences = updated;
                    ApplyPreferences();
                    notified.Clear();
                    search.Clear();
                    ReloadList(SelectedProfile == null ? Guid.Empty : SelectedProfile.Id);
                    ShowCurrentAccount();
                    hints.SetToolTip(status, "");
                    status.Text = "Settings saved.";
                    if (dialog.Startup != wasEnabled)
                        using (var key = Registry.CurrentUser.CreateSubKey(StartupPath))
                        {
                            if (dialog.Startup) key.SetValue("NoGate", "\"" + Application.ExecutablePath + "\"");
                            else key.DeleteValue("NoGate", false);
                        }
                }
            }
            catch (Exception) { status.Text = "Some settings could not be saved. Check Windows permissions."; }
        }

        private void AddShortcut(string name, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            trayMenu.Items.Add("Open " + name, null, delegate
            {
                try
                {
                    string exe = AppPaths.Validate(path);
                    using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) {
                        WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false })) { }
                }
                catch (Exception)
                {
                    tray.ShowBalloonTip(5000, "Cannot open " + name, "Check the application path in Settings.", ToolTipIcon.Warning);
                }
            });
        }

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (preferences != null && preferences.MinimizeToTray && WindowState == FormWindowState.Minimized && tray != null)
                Hide();
        }
    }
}
