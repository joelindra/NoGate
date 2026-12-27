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
            ForeColor = Theme.Ink, AccessibleName = "Search accounts" };
        private readonly ContextMenuStrip filters = new ContextMenuStrip();
        private readonly ActionButton filter = new ActionButton("Filter / sort", false);
        private readonly Dictionary<Guid, int> notified = new Dictionary<Guid, int>();
        private readonly Dictionary<Guid, DateTime> closedSince = new Dictionary<Guid, DateTime>();
        private readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly HashSet<Guid> duplicates = new HashSet<Guid>();
        private CancellationTokenSource signingIn;
        private string plan;
        private int order;

        private void ConfigureSearch()
        {
            search.Enter += delegate { accountCard.Invalidate(searchBox); };
            search.Leave += delegate { accountCard.Invalidate(searchBox); };
            search.HandleCreated += delegate { SendMessage(search.Handle, 0x1501, new IntPtr(1), "Search accounts"); };
            search.TextChanged += delegate { ApplyFilter(); };
            filter.Click += delegate
            {
                while (filters.Items.Count > 0) filters.Items[0].Dispose();
                var sortNames = new[] { "Manual order", "Name A–Z", "Most quota left", "Least quota left" };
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
                if (!preferences.MaskEmails && GroupNames().Length != 0)
                {
                    filters.Items.Add(new ToolStripSeparator());
                    foreach (string group in new string[] { null, "" }.Concat(GroupNames()))
                    {
                        string text = group == null ? "All groups" : group == "" ? "Ungrouped" : "Group · " + group.Replace("&", "&&");
                        var item = new ToolStripMenuItem(text) { Checked = string.Equals(groupFilter, group, StringComparison.OrdinalIgnoreCase) };
                        item.Click += delegate { groupFilter = group; ApplyFilter(); };
                        filters.Items.Add(item);
                    }
                }
                filters.Show(filter, new Point(0, filter.Height));
            };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr value, string text);

        private void ApplyFilter()
        {
            filter.Text = groupFilter != null ? (groupFilter == "" ? "Ungrouped" : groupFilter) : plan != null ? plan.ToUpperInvariant() : order == 0 ? "Filter / sort" : "Sorted";
            ReloadList(SelectedProfile == null ? Guid.Empty : SelectedProfile.Id);
        }

        private Quota Usage(Profile profile)
        {
            Quota value;
            return quotas.TryGetValue(profile.Id, out value) ? value : null;
        }

        private Profile[] VisibleProfiles()
        {
            var rows = profiles.Where(p => (p.DisplayName.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0 ||
                (!p.Masked && p.Email != null && p.Email.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) &&
                (groupFilter == null || string.Equals(groupFilter, GroupName(p), StringComparison.OrdinalIgnoreCase)) &&
                (plan == null || (Usage(p) != null && Usage(p).Plan == plan)));
            if (order == 0) rows = ManualRows(rows);
            if (order == 1) rows = rows.OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase);
            else if (order >= 2)
                rows = rows.OrderBy(p => Usage(p) == null || !Usage(p).Remaining.HasValue)
                    .ThenBy(p => Usage(p) == null ? null : Usage(p).Remaining * (order == 2 ? -1 : 1));
            return rows.OrderByDescending(p => p.Pinned).ToArray();
        }

        private void UpdateDuplicates()
        {
            duplicates.Clear();
            foreach (var group in profiles.Where(p => !cached.Contains(p.Id) && !string.IsNullOrEmpty(p.Email) && Usage(p) != null)
                .GroupBy(p => p.Email.Trim() + "\n" + Usage(p).Workspace, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var extra in group.OrderByDescending(p => p.Id == currentId)
                    .ThenBy(p => p.LoginOnly).Skip(1))
                    duplicates.Add(extra.Id);
            }
        }

        private static int AlertLevel(double remaining, int threshold)
        {
            if (remaining > threshold) return 0;
            if (remaining <= 0) return 5;
            if (remaining <= 1) return 4;
            if (remaining <= 5) return 3;
            if (remaining <= 10) return 2;
            return 1;
        }

        private void CheckAlert(Profile profile, Quota result)
        {
            if (!preferences.Alerts || result.IsRestricted || !result.Remaining.HasValue || duplicates.Contains(profile.Id)) return;
            int level = AlertLevel(result.Remaining.Value, preferences.Threshold);
            int previous;
            notified.TryGetValue(profile.Id, out previous);
            notified[profile.Id] = level;
            if (level <= previous) return;
            QueueQuotaAlert(profile, true);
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
            InterruptChecks();
            UpdateButtons();
            status.Text = "Complete sign-in in your browser. Press Esc to cancel.";
            signingIn = new CancellationTokenSource();
            try
            {
                var token = signingIn.Token;
                await writer.StartNew(() => provider.SignIn(profile, token));
                ForgetReading(profile);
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

        private async Task<bool> CleanupCancelled(Profile profile, int generation)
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
            if (IsDisposed || busy || generation != quotaGeneration) return false;
            DateTime first;
            if (!closedSince.TryGetValue(profile.Id, out first))
            {
                closedSince[profile.Id] = DateTime.UtcNow;
                return false;
            }
            if ((DateTime.UtcNow - first).TotalSeconds < 30) return false;
            bool cancelled;
            try { cancelled = await writer.StartNew(() => generation == quotaGeneration && provider.ClearCancelledLogin(profile)); }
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
            InterruptChecks();
            UpdateButtons();
            var registered = profiles.ToArray();
            try
            {
                int closed = await writer.StartNew(() => provider.CleanupIdle(registered));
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
            InterruptChecks();
            UpdateButtons();
            try
            {
                await writer.StartNew(() => provider.CheckRemovable(profile));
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
