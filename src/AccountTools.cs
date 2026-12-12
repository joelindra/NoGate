using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private readonly TextBox search = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Raised,
            ForeColor = Theme.Ink, Dock = DockStyle.Fill, AccessibleName = "Search accounts" };
        private readonly ContextMenuStrip filters = new ContextMenuStrip();
        private readonly ActionButton filter = new ActionButton("Filter / sort", false);
        private readonly HashSet<Guid> notified = new HashSet<Guid>();
        private readonly Dictionary<Guid, DateTime> closedSince = new Dictionary<Guid, DateTime>();
        private readonly Dictionary<Label, DateTime> resets = new Dictionary<Label, DateTime>();
        private readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly HashSet<Guid> duplicates = new HashSet<Guid>();
        private CancellationTokenSource signingIn;
        private string plan;
        private int order;

        private Control BuildSearch()
        {
            var row = Table(2, 1);
            row.BackColor = Theme.Surface;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            var box = new SurfacePanel { BackColor = Theme.Raised, Dock = DockStyle.Fill,
                Padding = new Padding(12, 10, 9, 4), Margin = new Padding(0, 7, 7, 0) };
            box.Controls.Add(search);
            search.HandleCreated += delegate { SendMessage(search.Handle, 0x1501, new IntPtr(1), "Search accounts"); };
            search.TextChanged += delegate { ApplyFilter(); };
            filter.Anchor = AnchorStyles.Right;
            filter.Margin = new Padding(0, 7, 0, 0);
            filter.Click += delegate
            {
                while (filters.Items.Count > 0) filters.Items[0].Dispose();
                var sortNames = new[] { "Original order", "Email A–Z", "Most quota left", "Least quota left" };
                for (int i = 0; i < sortNames.Length; i++)
                {
                    int value = i;
                    var item = new ToolStripMenuItem(sortNames[i]) { Checked = order == value };
                    item.Click += delegate { order = value; ApplyFilter(); };
                    filters.Items.Add(item);
                }
                filters.Items.Add(new ToolStripSeparator());
                foreach (string type in new string[] { null }.Concat(quotas.Values.Select(q => q.Plan).Where(p => !string.IsNullOrEmpty(p))
                    .Distinct().OrderBy(p => p)))
                {
                    var item = new ToolStripMenuItem(type == null ? "All plans" : type.ToUpperInvariant()) { Checked = type == plan };
                    item.Click += delegate { plan = type; ApplyFilter(); };
                    filters.Items.Add(item);
                }
                filters.Show(filter, new Point(0, filter.Height));
            };
            row.Controls.Add(box, 0, 0);
            row.Controls.Add(filter, 1, 0);
            return row;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr value, string text);

        private void ApplyFilter()
        {
            filter.Text = plan != null ? plan.ToUpperInvariant() : order == 0 ? "Filter / sort" : "Sorted";
            ReloadList(SelectedProfile == null ? Guid.Empty : SelectedProfile.Id);
        }

        private Quota Usage(Profile profile)
        {
            Quota value;
            return quotas.TryGetValue(profile.Id, out value) ? value : null;
        }

        private Profile[] VisibleProfiles()
        {
            var rows = profiles.Where(p => p.DisplayName.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0 &&
                (plan == null || (Usage(p) != null && Usage(p).Plan == plan)));
            if (order == 1) rows = rows.OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase);
            else if (order >= 2)
                rows = rows.OrderBy(p => Usage(p) == null || !Usage(p).Remaining.HasValue)
                    .ThenBy(p => Usage(p) == null ? null : Usage(p).Remaining * (order == 2 ? -1 : 1));
            return rows.ToArray();
        }

        private void UpdateDuplicates()
        {
            duplicates.Clear();
            foreach (var group in profiles.Where(p => !string.IsNullOrEmpty(p.Email) && Usage(p) != null)
                .GroupBy(p => p.Email.Trim() + "\n" + Usage(p).Workspace, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var extra in group.OrderByDescending(p => p.Id == currentId)
                    .ThenBy(p => p.LoginOnly).Skip(1))
                    duplicates.Add(extra.Id);
            }
        }

        private void CheckAlert(Profile profile, Quota result)
        {
            if (!preferences.Alerts || !result.Remaining.HasValue || duplicates.Contains(profile.Id)) return;
            if (result.Remaining.Value > preferences.Threshold) notified.Remove(profile.Id);
            else if (notified.Add(profile.Id))
                tray.ShowBalloonTip(5000, "Low Codex quota", profile.DisplayName + " has " +
                    Math.Floor(result.Remaining.Value) + "% remaining.", ToolTipIcon.Warning);
        }

        private void UpdateCountdown()
        {
            foreach (var pair in resets)
            {
                var left = pair.Value - DateTime.Now;
                string remaining = left.TotalSeconds <= 0 ? "Refresh usage" :
                    (left.Days > 0 ? left.Days + "d " : "") + left.ToString(@"hh\:mm\:ss");
                pair.Key.Text = "Resets " + pair.Value.ToString("MMM d, HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                    + "   ·   " + remaining;
            }
        }

        private async Task SignInAgain()
        {
            var profile = SelectedProfile;
            if (busy || profile == null) return;
            if (profile.Email != null && Usage(profile) != null && Usage(profile).Status != "Sign-in required" &&
                MessageBox.Show(this, "Sign in again for " + profile.DisplayName +
                    "? Completing sign-in will replace this profile’s current login.", "Sign in again",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            busy = true;
            UpdateButtons();
            status.Text = "Complete sign-in in your browser. Press Esc to cancel.";
            signingIn = new CancellationTokenSource();
            try
            {
                var token = signingIn.Token;
                await Task.Run(delegate { lock (store.Session) provider.SignIn(profile, token); });
                status.Text = "Sign-in complete. Refreshing usage…";
            }
            catch (InvalidOperationException error) { status.Text = error.Message; }
            catch (OperationCanceledException) { status.Text = "Sign-in cancelled or timed out."; }
            catch (Exception) { status.Text = "Codex could not complete sign-in. Please try again."; }
            finally
            {
                signingIn.Dispose();
                signingIn = null;
                busy = false;
                UpdateButtons();
            }
            await RefreshQuotas(profile.Id);
        }

        private async Task<bool> CleanupCancelled(Profile profile)
        {
            try
            {
                if (await Task.Run(() => provider.HasWindow(profile)))
                {
                    closedSince.Remove(profile.Id);
                    return false;
                }
            }
            catch (Exception) { return false; }
            DateTime first;
            if (!closedSince.TryGetValue(profile.Id, out first))
            {
                closedSince[profile.Id] = DateTime.UtcNow;
                return false;
            }
            if ((DateTime.UtcNow - first).TotalSeconds < 30) return false;
            bool cancelled;
            try { cancelled = await Task.Run(delegate { lock (store.Session) return provider.ClearCancelledLogin(profile); }); }
            catch (Exception) { return false; }
            if (busy || IsDisposed || !cancelled || !profiles.Contains(profile)) return false;
            var remaining = profiles.Where(p => p != profile).ToList();
            if (!SaveProfiles(remaining, currentId ?? Guid.Empty)) return false;
            if (pendingLogin == profile.Id) pendingLogin = null;
            status.Text = "Cancelled sign-in removed from Accounts.";
            return true;
        }

        private async Task CleanupIdle()
        {
            if (busy) return;
            busy = true;
            UpdateButtons();
            var registered = profiles.ToArray();
            try
            {
                int closed = await Task.Run(delegate { lock (store.Session) return provider.CleanupIdle(registered); });
                status.Text = "Idle Codex processes closed: " + closed + ".";
                tray.ShowBalloonTip(3000, "NoGate", status.Text, ToolTipIcon.Info);
            }
            catch (Exception) { status.Text = "Could not finish checking idle profiles."; }
            finally { busy = false; UpdateButtons(); }
        }

        private async Task DeleteProfile()
        {
            var profile = SelectedProfile;
            if (busy || profile == null || profile.IsDefault) return;
            if (MessageBox.Show(this, "Move the separate profile for " + profile.DisplayName +
                " to the Windows Recycle Bin? This includes local chats and sign-in data.",
                "Remove local profile", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            busy = true;
            UpdateButtons();
            try
            {
                await Task.Run(delegate { lock (store.Session) provider.CheckRemovable(profile); });
                string directory = store.ProfileDirectory(profile);
                if (Directory.Exists(directory))
                {
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Cannot remove a linked directory.");
                    FileSystem.DeleteDirectory(directory, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin,
                        UICancelOption.ThrowException);
                }
                if (SaveProfiles(profiles.Where(p => p != profile).ToList(), Guid.Empty))
                {
                    quotas.Remove(profile.Id);
                    status.Text = "Local profile removed.";
                }
            }
            catch (Exception error) { status.Text = error.Message; }
            finally { busy = false; UpdateButtons(); }
        }
    }
}
