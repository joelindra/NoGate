using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NoGate
{
    internal sealed class Preferences
    {
        public Dictionary<string, string> Groups { get; set; }
        public Dictionary<string, int> Avatars { get; set; }
        public int Palette { get; set; }
        public bool Motion { get; set; }
        public bool Hotkey { get; set; }
        public bool Adaptive { get; set; }
        public bool AutoSwitch { get; set; }
        public const int MinSwitchDelay = 1, MaxSwitchDelay = 60, DefaultSwitchDelay = 5;
        public int AutoSwitchDelaySeconds { get; set; }
        public Dictionary<string, string> SwitchAccounts { get; set; }
        public List<string> ManualOrder { get; set; }
        public bool MaskEmails { get; set; }
        public bool Alerts { get; set; }
        public int Threshold { get; set; }
        public int Minutes { get; set; }
        public bool MinimizeToTray { get; set; }

        public bool ResetAlerts { get; set; }
        public bool DynamicIcon { get; set; }
        public bool CheckUpdates { get; set; }
        public Dictionary<string, string> Aliases { get; set; }
        public List<string> Pins { get; set; }

        public string CodexPath { get; set; }
        public string GeminiPath { get; set; }

        public Preferences()
        {
            Motion = Hotkey = Adaptive = DynamicIcon = true;
            Groups = new Dictionary<string, string>();
            Avatars = new Dictionary<string, int>();
            ManualOrder = new List<string>();
            SwitchAccounts = new Dictionary<string, string>();
            AutoSwitchDelaySeconds = DefaultSwitchDelay;
            Aliases = new Dictionary<string, string>();
            Pins = new List<string>();
            Threshold = 15;
            Minutes = 1;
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
            if (settings.SwitchAccounts == null) settings.SwitchAccounts = new Dictionary<string, string>();
            if (settings.AutoSwitchDelaySeconds < MinSwitchDelay || settings.AutoSwitchDelaySeconds > MaxSwitchDelay)
                settings.AutoSwitchDelaySeconds = DefaultSwitchDelay;
            if (settings.Aliases == null) settings.Aliases = new Dictionary<string, string>();
            if (settings.ManualOrder == null) settings.ManualOrder = new List<string>();
            if (settings.Palette < 0 || settings.Palette >= Theme.Names.Length) settings.Palette = 0;
            if (settings.Groups == null) settings.Groups = new Dictionary<string, string>();
            if (settings.Avatars == null) settings.Avatars = new Dictionary<string, int>();
            if (settings.Pins == null) settings.Pins = new List<string>();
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
            if (preferences.MaskEmails && groupFilter != null) { groupFilter = null; filter.Text = "Filter / sort"; }
            privacy.Text = preferences.MaskEmails ? "Unmask" : "Privacy";
            foreach (var profile in profiles)
            {
                string key = profile.Id.ToString("N");
                string alias;
                preferences.Aliases.TryGetValue(key, out alias);
                profile.Alias = alias;
                profile.Pinned = preferences.Pins.Contains(key);
                profile.Masked = preferences.MaskEmails;
            }
            UpdateTrayIcon();
        }

        private void EditPreferences()
        {
            if (busy || !Enabled) return;
            try
            {
                if (mini != null) mini.Close();
                bool countdownWasPending = pendingSwitch != null;
                bool wasEnabled;
                using (var key = Registry.CurrentUser.OpenSubKey(StartupPath))
                    wasEnabled = key != null && key.GetValue("NoGate") != null;
                using (var dialog = new SettingsDialog(preferences, wasEnabled) { Icon = Icon })
                {
                    PrepareDialog(dialog);
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    var updated = dialog.Result;
                    updated.Save(store.SettingsPath);
                    bool themeChanged = preferences.Palette != updated.Palette;
                    bool delayChanged = preferences.AutoSwitchDelaySeconds != updated.AutoSwitchDelaySeconds;
                    preferences = updated;
                    if (themeChanged) RefreshTheme();
                    UpdateAnimation();
                    ApplyPreferences();
                    Recommend();
                    notified.Clear();
                    CheckForUpdate(false);
                    search.Clear();
                    ReloadList(SelectedProfile == null ? Guid.Empty : SelectedProfile.Id);
                    ShowCurrentAccount();
                    UpdateOverview();
                    hints.SetToolTip(status, "");
                    status.Text = "Settings saved.";
                    if (countdownWasPending && delayChanged)
                    {
                        CancelCountdown();
                        ScheduleSwitch();
                    }
                    ConfigureHotkey();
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
            AddTrayCommand("Open " + name, PixelGlyph.Gemini, delegate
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
