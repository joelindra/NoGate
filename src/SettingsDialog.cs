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
        private readonly ToolTip tips = new ToolTip { InitialDelay = 350, AutoPopDelay = 10000 };
        private readonly Font heading = new Font("Segoe UI", 11, FontStyle.Bold);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { heading.Dispose(); tips.Dispose(); }
        }

        public SettingsDialog(Preferences settings, bool launchAtStartup)
        {
            SuspendLayout();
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

            var general = Section("General", PixelGlyph.Settings, 18, 16, 356);
            var mask = Option(general, "Hide email addresses", settings.MaskEmails, 46);
            var tray = Option(general, "Minimize to the system tray", settings.MinimizeToTray, 77);
            startup = Option(general, "Start NoGate with Windows", launchAtStartup, 108);
            var icon = Option(general, "Show quota color on tray icon", settings.DynamicIcon, 139);
            var updates = Option(general, "Check GitHub daily for updates", settings.CheckUpdates, 170);

            var usage = Section("Usage & alerts", PixelGlyph.Refresh, 18, 242, 356);
            var minutes = Number(usage, "Active refresh (minutes)", 1, 120, settings.Minutes, 47);
            var delay = Number(usage, "Auto switch delay (seconds)", Preferences.MinSwitchDelay,
                Preferences.MaxSwitchDelay, settings.AutoSwitchDelaySeconds, 79);
            var alerts = Option(usage, "Low quota notifications", settings.Alerts, 109);
            var limit = Number(usage, "Alert at or below (%)", 1, 100, settings.Threshold, 141);
            limit.Enabled = alerts.Checked;
            alerts.CheckedChanged += delegate { limit.Enabled = alerts.Checked; };
            var reset = Option(usage, "Notify when quota returns", settings.ResetAlerts, 171);

            var apps = Section("Application paths", PixelGlyph.Launch, 388, 16, 444);
            var codex = FileField(apps, "Codex Desktop", settings.CodexPath, 49);
            var gemini = FileField(apps, "Gemini", settings.GeminiPath, 125);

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

            var view = Section("Dashboard", PixelGlyph.Compact, 388, 242, 444);
            var themes = new ThemeChoice[Theme.Names.Length];
            for (int i = 0; i < themes.Length; i++)
            {
                var choice = themes[i] = new ThemeChoice(i);
                choice.SetBounds(18 + i * 103, 54, 99, 34);
                view.Controls.Add(choice);
                choice.Checked = i == settings.Palette;
            }
            var hotkey = Option(view, "Mini dashboard   ·   Ctrl + Alt + N", settings.Hotkey, 104);
            var motion = Option(view, "Pixel animations", settings.Motion, 137);
            var adaptive = Option(view, "Adaptive quota checks", settings.Adaptive, 170);
            var export = new ActionButton("Export…", false) { AutoSize = false, Left = 18, Top = 471, Width = 93 };
            var import = new ActionButton("Import…", false) { AutoSize = false, Left = 117, Top = 471, Width = 93 };
            Controls.AddRange(new Control[] { export, import });
            error = Caption(this, "", 222, 457, 350, 64, Theme.Warning);
            tips.SetToolTip(export, "Save current display, alert and timing choices. Accounts, paths and sessions stay on this PC.");
            tips.SetToolTip(import, "Load portable preferences for review. Click Save settings to apply.");
            tips.SetToolTip(adaptive, "Check sooner when quota drops and less often when inactive accounts stay unchanged.");
            tips.SetToolTip(icon, "Mint means available, orange means low, red means limited and gray means unknown.");
            tips.SetToolTip(motion, "Animate the skyline, account changes and the switch progress indicator.");
            tips.SetToolTip(mask, "Hide emails, aliases and custom groups in NoGate.");
            tips.SetToolTip(reset, "Notify when an exhausted account has quota again.");
            tips.SetToolTip(hotkey, "Open the mini dashboard from another app with Ctrl + Alt + N.");
            var save = new ActionButton("Save settings", true) { Left = 694, Top = 471, Width = 138, AutoSize = false };
            var cancel = new ActionButton("Cancel", false) { Left = 584, Top = 471, Width = 100, AutoSize = false, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { cancel, save });
            AcceptButton = save;
            CancelButton = cancel;
            Func<Preferences> collect = delegate
            {
                return new Preferences { MaskEmails = mask.Checked, MinimizeToTray = tray.Checked,
                    ResetAlerts = reset.Checked, DynamicIcon = icon.Checked, CheckUpdates = updates.Checked,
                    AutoSwitch = settings.AutoSwitch, SwitchAccounts = settings.SwitchAccounts,
                    AutoSwitchDelaySeconds = delay.Value,
                    Groups = settings.Groups, Avatars = settings.Avatars,
                    Pins = settings.Pins, Aliases = settings.Aliases, ManualOrder = settings.ManualOrder,
                    Palette = Array.FindIndex(themes, choice => choice.Checked), Hotkey = hotkey.Checked, Motion = motion.Checked, Adaptive = adaptive.Checked,
                    Alerts = alerts.Checked, Minutes = minutes.Value, Threshold = limit.Value,
                    CodexPath = codex.ManualPath, GeminiPath = gemini.ManualPath };
            };
            export.Click += delegate
            {
                using (var picker = new SaveFileDialog { FileName = "NoGate-settings.json", Filter = "NoGate preferences|*.json" })
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    try
                    {
                        SettingsBackup.From(collect()).Export(picker.FileName);
                        error.ForeColor = Theme.Accent;
                        error.Text = "Preferences exported without accounts or paths.";
                    }
                    catch (Exception) { error.ForeColor = Theme.Warning; error.Text = "Could not export preferences."; }
                }
            };
            import.Click += delegate
            {
                using (var picker = new OpenFileDialog { Filter = "NoGate preferences|*.json" })
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    try
                    {
                        var loaded = SettingsBackup.Import(picker.FileName);
                        minutes.Value = loaded.Minutes;
                        limit.Value = loaded.Threshold;
                        delay.Value = loaded.Delay;
                        themes[loaded.Palette].Checked = true;
                        alerts.Checked = loaded.Alerts;
                        mask.Checked = loaded.MaskEmails;
                        tray.Checked = loaded.MinimizeToTray;
                        reset.Checked = loaded.ResetAlerts;
                        icon.Checked = loaded.DynamicIcon;
                        updates.Checked = loaded.CheckUpdates;
                        hotkey.Checked = loaded.Hotkey;
                        motion.Checked = loaded.Motion;
                        adaptive.Checked = loaded.Adaptive;
                        error.ForeColor = Theme.Accent;
                        error.Text = "Review imported preferences, then save to apply.";
                    }
                    catch (Exception) { error.ForeColor = Theme.Warning; error.Text = "Invalid or unsupported preferences file."; }
                }
            };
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
                Result = collect();
                DialogResult = DialogResult.OK;
            };
            ResumeLayout(true);
        }

        private Control Section(string title, PixelGlyph glyph, int x, int y, int width)
        {
            var panel = new SurfacePanel { AccessibleName = title };
            panel.SetBounds(x, y, width, 212);
            Controls.Add(panel);
            Caption(panel, title, 44, 7, width - 64, 30, Theme.Ink).Font = heading;
            panel.Paint += delegate(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                float scale = (float)panel.Width / width;
                int pad = (int)Math.Round(18 * scale), line = (int)Math.Round(41 * scale);
                PixelArt.DrawGlyph(g, glyph, new Rectangle(pad, (int)(13 * scale), pad, pad), Theme.Accent);
                using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, pad, line, panel.Width - pad, line);
            };
            return panel;
        }

        private static Label Caption(Control parent, string text, int x, int y, int w, int h, Color color)
        {
            var label = new Label { Text = text, ForeColor = color, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
            label.SetBounds(x, y, w, h);
            parent.Controls.Add(label);
            return label;
        }

        private static CheckBox Option(Control parent, string text, bool value, int y)
        {
            var check = new ToggleControl { Checked = value, AccessibleName = text };
            check.SetBounds(parent.Width - 57, y, 41, 30);
            var label = Caption(parent, text, 17, y, parent.Width - 80, 30, Theme.Ink);
            label.Cursor = Cursors.Hand;
            label.Click += delegate { check.Focus(); check.Checked = !check.Checked; };
            parent.Controls.Add(check);
            return check;
        }

        private SettingNumber Number(Control parent, string text, int min, int max, int value, int y)
        {
            var label = Caption(parent, text, 17, y, parent.Width - 143, 27, Theme.Ink);
            var number = new SettingNumber(text, min, max, value);
            number.SetBounds(parent.Width - 115, y, 97, 27);
            number.EnabledChanged += delegate { label.ForeColor = number.Enabled ? Theme.Ink : Theme.Muted; };
            string hint = text + " · " + min + "–" + max + ". Type a value or use the arrow keys.";
            tips.SetToolTip(label, hint);
            foreach (Control part in number.Controls) tips.SetToolTip(part, hint);
            parent.Controls.Add(number);
            return number;
        }

        private sealed class ThemeChoice : RadioButton
        {
            private readonly Color accent;

            public ThemeChoice(int index)
            {
                Text = AccessibleName = Theme.Names[index];
                accent = Theme.PaletteAccent(index);
                Cursor = Cursors.Hand;
                AutoSize = false;
                DoubleBuffered = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Surface);
                Theme.Box(e.Graphics, new Rectangle(0, 0, Width, Height), 8,
                    Checked ? Theme.Selected : Theme.Raised, Focused && ShowFocusCues ? Theme.Ink : Checked ? accent : Theme.Line);
                int dot = Height / 4;
                Theme.Box(e.Graphics, new Rectangle(dot, (Height - dot) / 2, dot, dot), 4, accent);
                TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(dot * 2, 0, Width - dot * 2, Height),
                    Checked ? Theme.Ink : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }
        }

        private sealed class SettingNumber : Panel
        {
            private readonly TextBox input;
            private readonly int min, max;
            private int value;

            public int Value
            {
                get
                {
                    int parsed;
                    return int.TryParse(input.Text, out parsed) ? Math.Max(min, Math.Min(max, parsed)) : value;
                }
                set
                {
                    this.value = Math.Max(min, Math.Min(max, value));
                    input.Text = this.value.ToString();
                }
            }

            public SettingNumber(string name, int min, int max, int initial)
            {
                this.min = min;
                this.max = max;
                DoubleBuffered = true;
                BackColor = Theme.Raised;
                input = new TextBox { AccessibleName = name, AccessibleDescription = min + " to " + max,
                    BackColor = Theme.Raised, ForeColor = Theme.Ink, BorderStyle = BorderStyle.None,
                    TextAlign = HorizontalAlignment.Center, MaxLength = max.ToString().Length };
                input.SetBounds(28, 5, 41, 20);
                input.KeyPress += delegate(object sender, KeyPressEventArgs e)
                {
                    e.Handled = !char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar);
                };
                input.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down) return;
                    Value += e.KeyCode == Keys.Up ? 1 : -1;
                    e.SuppressKeyPress = true;
                };
                input.Leave += delegate { Value = this.Value; };
                input.Enter += delegate { input.SelectAll(); };
                Enter += delegate { Invalidate(); };
                Leave += delegate { Invalidate(); };
                Value = initial;
                Controls.Add(input);
                foreach (int delta in new[] { -1, 1 })
                {
                    var step = new Button { Text = delta < 0 ? "−" : "+", TabStop = false, Cursor = Cursors.Hand,
                        AccessibleName = (delta < 0 ? "Decrease " : "Increase ") + name,
                        FlatStyle = FlatStyle.Flat, ForeColor = Theme.Accent, BackColor = Theme.Raised };
                    step.FlatAppearance.BorderSize = 0;
                    step.FlatAppearance.MouseOverBackColor = Theme.Line;
                    step.SetBounds(delta < 0 ? 2 : 70, 1, 25, 25);
                    step.Click += delegate { Value += delta; };
                    Controls.Add(step);
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Surface);
                Theme.Box(e.Graphics, ClientRectangle, 4, Theme.Raised, ContainsFocus ? Theme.Accent : Theme.Line);
            }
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
            Caption(parent, name, 17, y, 180, 23, Theme.Ink);
            var source = Caption(parent, "", 203, y, 224, 23, Theme.Muted);
            source.TextAlign = ContentAlignment.MiddleRight;
            var field = new PathField(source, path) { AccessibleName = name, BackColor = Theme.Raised,
                ForeColor = Theme.Ink, BorderStyle = BorderStyle.None };
            field.SetBounds(27, y + 35, 292, 23);
            parent.Paint += delegate(object sender, PaintEventArgs e)
            {
                int pad = (int)Math.Round(9 * field.Width / 292f);
                var box = field.Bounds;
                box.Inflate(pad, pad - 1);
                Theme.Box(e.Graphics, box, 8, Theme.Raised, field.Focused ? Theme.Accent : Theme.Line);
            };
            field.GotFocus += delegate { parent.Invalidate(); };
            field.LostFocus += delegate { parent.Invalidate(); };
            var browse = new ActionButton("Browse", false) { AutoSize = false, Width = 91, Left = 336, Top = y + 26 };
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
