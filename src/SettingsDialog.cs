using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace NoGate
{
    internal static class AppPaths
    {
        public static string Validate(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            string path = Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));
            if (path.Length < 4 || path[1] != ':' || path[2] != '\\' ||
                !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new ArgumentException("Choose an existing local .exe file or clear the field.");
            return Path.GetFullPath(path);
        }

        public static string BundledCli(string desktop)
        {
            desktop = Validate(desktop);
            string file = Path.GetFileName(desktop);
            if (!string.Equals(file, "ChatGPT.exe", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(file, "Codex.exe", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose Codex Desktop (Codex.exe or ChatGPT.exe).");
            string cli = Path.Combine(Path.GetDirectoryName(desktop), "resources", "codex.exe");
            if (!File.Exists(cli)) throw new ArgumentException(@"Missing resources\codex.exe beside Codex Desktop.");
            return cli;
        }
    }

    internal sealed class SettingsDialog : Form
    {
        public Preferences Result { get; private set; }
        public bool Startup { get { return startup.Checked; } }
        private readonly CheckBox startup;
        private readonly Label error;

        public SettingsDialog(Preferences settings, bool launchAtStartup)
        {
            Text = "NoGate settings";
            Font = new Font("Segoe UI", 10);
            BackColor = Theme.Background;
            ForeColor = Theme.Ink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(850, 526);

            var general = Section("General", 20, 18, 330, 215);
            var mask = Option(general, "Hide email addresses", settings.MaskEmails, 40);
            var tray = Option(general, "Minimize to the system tray", settings.MinimizeToTray, 73);
            startup = Option(general, "Start NoGate with Windows", launchAtStartup, 106);

            var icon = Option(general, "Show quota color on tray icon", settings.DynamicIcon, 139);
            var updates = Option(general, "Check GitHub daily for updates", settings.CheckUpdates, 172);

            var usage = Section("Usage & alerts", 20, 245, 330, 190);
            var minutes = Number(usage, "Active refresh (minutes)", 1, 120, settings.Minutes, 43);
            var alerts = Option(usage, "Low quota notifications", settings.Alerts, 76);
            var limit = Number(usage, "Alert at or below (%)", 1, 100, settings.Threshold, 113);
            limit.Enabled = alerts.Checked;
            alerts.CheckedChanged += delegate { limit.Enabled = alerts.Checked; };
            var reset = Option(usage, "Notify when quota returns", settings.ResetAlerts, 149);

            var apps = Section("Application paths", 364, 18, 466, 288);
            var codex = FileField(apps, "Codex Desktop", settings.CodexPath, 70);
            var gemini = FileField(apps, "Gemini", settings.GeminiPath, 192);

            Action<InstalledApps> populate = delegate(InstalledApps found)
            {
                codex.SetDetected(found.Codex);
                gemini.SetDetected(found.Gemini);
            };
            if (InstalledApps.Current != null) populate(InstalledApps.Current);
            Shown += async delegate
            {
                var found = await System.Threading.Tasks.Task.Run(() => InstalledApps.Detect());
                if (!IsDisposed) populate(found);
            };

            var note = Section("Single-window mode", 364, 318, 466, 117);
            Caption(note, "Accounts share local chats and projects on this computer.", 18, 47, 430, 58, Theme.Muted);
            error = Caption(this, "", 22, 450, 525, 58, Theme.Warning);
            var save = new ActionButton("Save settings", true) { Left = 692, Top = 462, Width = 138, AutoSize = false };
            var cancel = new ActionButton("Cancel", false) { Left = 582, Top = 462, Width = 100, AutoSize = false, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { cancel, save });
            AcceptButton = save;
            CancelButton = cancel;
            save.Click += delegate
            {
                foreach (var field in new[] { codex, gemini })
                {
                    try
                    {
                        if (field.ManualPath.Length == 0) continue;
                        field.Text = AppPaths.Validate(field.Text);
                        if (field == codex && field.TextLength > 0) AppPaths.BundledCli(field.Text);
                    }
                    catch (ArgumentException ex)
                    {
                        error.ForeColor = Theme.Warning;
                        error.Text = field.AccessibleName + "  •  " + ex.Message;
                        field.Focus();
                        return;
                    }
                }
                Result = new Preferences { MaskEmails = mask.Checked, MinimizeToTray = tray.Checked,
                    ResetAlerts = reset.Checked, DynamicIcon = icon.Checked, CheckUpdates = updates.Checked,
                    Pins = settings.Pins, Aliases = settings.Aliases,
                    Alerts = alerts.Checked, Minutes = (int)minutes.Value, Threshold = (int)limit.Value,
                    CodexPath = codex.ManualPath, GeminiPath = gemini.ManualPath };
                DialogResult = DialogResult.OK;
            };
        }

        private Control Section(string title, int x, int y, int width, int height)
        {
            var panel = new SurfacePanel();
            panel.SetBounds(x, y, width, height);
            Controls.Add(panel);
            Caption(panel, title, 18, 13, width - 36, 26, Theme.Accent);
            return panel;
        }

        private static Label Caption(Control parent, string text, int x, int y, int w, int h, Color color)
        {
            var label = new Label { Text = text, ForeColor = color, UseMnemonic = false };
            label.SetBounds(x, y, w, h);
            parent.Controls.Add(label);
            return label;
        }

        private static CheckBox Option(Control parent, string text, bool value, int y)
        {
            var check = new CheckBox { Text = text, Checked = value };
            check.SetBounds(18, y, 294, 30);
            parent.Controls.Add(check);
            return check;
        }

        private static NumericUpDown Number(Control parent, string text, int min, int max, int value, int y)
        {
            Caption(parent, text, 18, y + 2, 207, 26, Theme.Ink);
            var number = new NumericUpDown { Minimum = min, Maximum = max, Value = value,
                BackColor = Theme.Raised, ForeColor = Theme.Ink, AccessibleName = text };
            number.SetBounds(228, y, 82, 28);
            parent.Controls.Add(number);
            return number;
        }

        private sealed class PathField : TextBox
        {
            private readonly Label source;
            private readonly ToolTip tip = new ToolTip();
            private string detected;
            private bool ready;
            private bool manual;

            public PathField(Label source, string saved)
            {
                this.source = source;
                Text = saved;
                manual = !string.IsNullOrWhiteSpace(saved);
                TextChanged += delegate
                {
                    manual = !string.IsNullOrWhiteSpace(Text) &&
                        !string.Equals(Text, detected, StringComparison.OrdinalIgnoreCase);
                    UpdateSource();
                };
                Leave += delegate { if (!manual) Text = detected ?? ""; };
                UpdateSource();
            }

            public string ManualPath { get { return manual ? Text : ""; } }

            public void SetDetected(string path)
            {
                ready = true;
                detected = path;
                if (!manual) Text = path ?? "";
                UpdateSource();
            }

            private void UpdateSource()
            {
                source.Text = manual ? "Manual" : !ready ? "Detecting..." :
                    string.IsNullOrEmpty(detected) ? "Not detected" : "Auto-detected";
                source.ForeColor = manual || detected == null ? Theme.Muted : Theme.Accent;
                tip.SetToolTip(this, Text);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) tip.Dispose();
                base.Dispose(disposing);
            }
        }

        private static PathField FileField(Control parent, string name, string path, int y)
        {
            Caption(parent, name, 18, y, 180, 24, Theme.Ink);
            var source = Caption(parent, "", 198, y, 142, 24, Theme.Muted);
            source.TextAlign = ContentAlignment.TopRight;
            var field = new PathField(source, path) { AccessibleName = name, BackColor = Theme.Raised,
                ForeColor = Theme.Ink, BorderStyle = BorderStyle.FixedSingle };
            field.SetBounds(18, y + 28, 322, 28);
            var browse = new ActionButton("Browse", false) { AutoSize = false, Width = 99, Left = 349, Top = y + 21 };
            browse.Click += delegate
            {
                using (var picker = new OpenFileDialog { Title = "Select " + name, Filter = "Applications (*.exe)|*.exe" })
                    if (picker.ShowDialog(parent) == DialogResult.OK) field.Text = picker.FileName;
            };
            parent.Controls.AddRange(new Control[] { field, browse });
            return field;
        }
    }
}
