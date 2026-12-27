using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        // Only fixed application messages and local profile IDs enter the log.
        private sealed class ActivityEntry
        {
            public DateTime Time { get; set; }
            public string Category { get; set; }
            public Guid? Account { get; set; }
            public string Detail { get; set; }
        }

        private readonly List<ActivityEntry> activity = new List<ActivityEntry>();
        private bool logDirty;
        private string DataPath(string file) { return Path.Combine(Path.GetDirectoryName(store.SettingsPath), file); }

        private void LoadLog()
        {
            try
            {
                string file = DataPath("activity.dat");
                if (!File.Exists(file)) return;
                var data = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                var rows = new JavaScriptSerializer().Deserialize<List<ActivityEntry>>(Encoding.UTF8.GetString(data));
                activity.AddRange(rows.Where(r => r != null).Take(250));
            }
            catch (Exception) { Log("System", null, "Earlier activity could not be loaded."); }
        }

        private void Log(string category, Guid? id, string detail)
        {
            activity.Insert(0, new ActivityEntry { Time = DateTime.UtcNow, Category = category, Account = id, Detail = detail });
            if (activity.Count > 250) activity.RemoveAt(250);
            logDirty = true;
        }

        private void FlushLog()
        {
            if (!logDirty) return;
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(activity));
                string file = DataPath("activity.dat");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(file + ".tmp", ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
                if (File.Exists(file)) File.Replace(file + ".tmp", file, null);
                else File.Move(file + ".tmp", file);
                logDirty = false;
            }
            catch (Exception) { logDirty = false; status.Text = "Activity could not be saved."; }
        }

        private Form ReportWindow(string title, int height)
        {
            var dialog = new Form { Text = title, BackColor = Theme.Background, ForeColor = Theme.Ink, Icon = Icon,
                Font = Font, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, KeyPreview = true,
                ClientSize = new Size(Px(760), Px(height)), AutoScaleMode = AutoScaleMode.None };
            PrepareDialog(dialog);
            dialog.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) dialog.Close(); };
            return dialog;
        }

        private ListView ReportTable(Form dialog, string[] columns, int[] widths)
        {
            var table = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
                BorderStyle = BorderStyle.None, ForeColor = Theme.Ink, BackColor = Theme.Surface, Font = smallFont,
                HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true, AccessibleName = dialog.Text };
            table.OwnerDraw = true;
            table.DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e)
            {
                using (var bg = new SolidBrush(Theme.Raised)) e.Graphics.FillRectangle(bg, e.Bounds);
                var bounds = e.Bounds;
                bounds.Inflate(-Px(6), 0);
                DrawText(e.Graphics, e.Header.Text, smallFont, bounds, Theme.Muted);
            };
            table.DrawSubItem += delegate(object sender, DrawListViewSubItemEventArgs e)
            {
                using (var bg = new SolidBrush(e.Item.Selected ? Theme.Selected : Theme.Surface))
                    e.Graphics.FillRectangle(bg, e.Bounds);
                var bounds = e.Bounds;
                bounds.Inflate(-Px(6), 0);
                DrawText(e.Graphics, e.SubItem.Text, smallFont, bounds, e.Item.ForeColor);
            };
            table.SetBounds(Px(16), Px(60), Px(728), dialog.ClientSize.Height - Px(76));
            for (int i = 0; i < columns.Length; i++) table.Columns.Add(columns[i], Px(widths[i]));
            dialog.Controls.Add(table);
            dialog.Shown += delegate
            {
                if (!table.IsDisposed) table.Columns[columns.Length - 1].Width = -2;
            };
            return table;
        }

        private string ActivityName(Guid? id)
        {
            if (!id.HasValue) return "—";
            var profile = profiles.Find(p => p.Id == id);
            return profile == null ? "Removed account" : profile.DisplayName;
        }

        private void ShowActivity()
        {
            using (var dialog = ReportWindow("Activity log", 444))
            {
                var table = ReportTable(dialog, new[] { "Local time", "Event", "Profile", "Details" }, new[] { 117, 78, 168, 340 });
                var filterLog = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Event type",
                    BackColor = Theme.Raised, ForeColor = Theme.Ink, FlatStyle = FlatStyle.Flat, DrawMode = DrawMode.OwnerDrawFixed };
                filterLog.DrawItem += delegate(object sender, DrawItemEventArgs e)
                {
                    if (e.Index < 0) return;
                    using (var bg = new SolidBrush((e.State & DrawItemState.Selected) != 0 ? Theme.Selected : Theme.Raised))
                        e.Graphics.FillRectangle(bg, e.Bounds);
                    DrawText(e.Graphics, filterLog.Items[e.Index].ToString(), smallFont, e.Bounds, Theme.Ink);
                };
                filterLog.SetBounds(Px(16), Px(17), Px(166), Px(28));
                filterLog.Items.Add("All events");
                filterLog.Items.AddRange(activity.Select(a => a.Category).Distinct().OrderBy(x => x).ToArray());
                var clear = new ActionButton("Clear log", false) { AutoSize = false };
                clear.SetBounds(Px(623), Px(10), Px(121), Px(40));
                dialog.Controls.AddRange(new Control[] { filterLog, clear });
                filterLog.SelectedIndexChanged += delegate
                {
                    table.BeginUpdate();
                    table.Items.Clear();
                    foreach (var a in activity.Where(a => filterLog.SelectedIndex == 0 || a.Category == filterLog.Text))
                    {
                        string name = ActivityName(a.Account);
                        table.Items.Add(new ListViewItem(new[] { a.Time.ToLocalTime().ToString("MMM d  HH:mm:ss"),
                            a.Category, name, a.Detail }) { ToolTipText = name + " · " + a.Detail,
                            ForeColor = a.Category == "Warning" ? Theme.Warning : a.Category == "Switch" ? Theme.Accent : Theme.Ink });
                    }
                    table.EndUpdate();
                    table.Columns[3].Width = -2;
                };
                clear.Click += delegate
                {
                    if (MessageBox.Show(dialog, "Clear all local activity entries?", "Activity log", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    activity.Clear();
                    logDirty = true;
                    FlushLog();
                    table.Items.Clear();
                };
                filterLog.SelectedIndex = 0;
                dialog.ShowDialog(this);
            }
        }

        private sealed class PhaseTimer
        {
            private readonly Stopwatch elapsed = Stopwatch.StartNew();
            private long started;
            private string phase = "Waiting for quota checks";
            public readonly List<string> Times = new List<string>();
            public void Next(string next)
            {
                long now = elapsed.ElapsedMilliseconds;
                Times.Add(phase.TrimEnd('…') + " · " + (now - started) + " ms");
                phase = next;
                started = now;
            }
            public long Milliseconds { get { return elapsed.ElapsedMilliseconds; } }
        }

        private readonly Dictionary<string, DateTime> recentAlerts = new Dictionary<string, DateTime>();
        private readonly Dictionary<Guid, bool> quotaAlerts = new Dictionary<Guid, bool>();
        private void Notify(string key, string title, string message, ToolTipIcon priority, int duration = 5000)
        {
            DateTime previous;
            var now = DateTime.UtcNow;
            if (recentAlerts.TryGetValue(key, out previous) && now - previous < TimeSpan.FromMinutes(2)) return;
            if (recentAlerts.Count >= 128) recentAlerts.Clear();
            recentAlerts[key] = now;
            if (tray.Visible) tray.ShowBalloonTip(duration, title, message, priority);
        }

        private void QueueQuotaAlert(Profile profile, bool low)
        {
            quotaAlerts[profile.Id] = low;
            if (!refreshing) SendQuotaAlerts();
        }

        private void SendQuotaAlerts()
        {
            if (quotaAlerts.Count == 0) return;
            var rows = profiles.Where(p => quotaAlerts.ContainsKey(p.Id) && !duplicates.Contains(p.Id) && Usage(p) != null)
                .OrderByDescending(p => quotaAlerts[p.Id]).ThenBy(p => Usage(p).Remaining).ToList();
            int low = rows.Count(p => quotaAlerts[p.Id]);
            quotaAlerts.Clear();
            if (rows.Count == 0) return;
            var first = rows[0];
            var percent = Usage(first).Remaining;
            string message = rows.Count == 1 ? first.DisplayName + (low > 0 ? " · " + (percent ?? 0).ToString("0.##") + "% left" : " is available again.") :
                low + " low or empty · " + (rows.Count - low) + " available again";
            Notify("quota-" + first.Id + "-" + low + "-" + AlertLevel(percent ?? 100, preferences.Threshold),
                low == 0 ? "Quota restored" : percent <= 0 ? "Quota exhausted" : "Low Codex quota", message,
                low > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
    }
}
