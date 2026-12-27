using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        private readonly Label healthSummary = new Label(), resetSummary = new Label();
        private readonly ActionButton activityButton = new ActionButton("Activity log", false);
        private readonly Label checkStatus = new Label();
        private DateTime? upcoming;
        private Guid? resetProfile;

        private void ConfigureOverview()
        {
            StyleLabel(checkStatus, smallFont, Theme.Muted);
            checkStatus.TextAlign = ContentAlignment.MiddleRight;
            hints.SetToolTip(checkStatus, "Active account. The next check starts on the first scheduler tick after it becomes due.");
            StyleLabel(healthSummary, smallFont, Theme.Accent);
            StyleLabel(resetSummary, smallFont, Theme.Muted);
            healthSummary.Cursor = resetSummary.Cursor = Cursors.Hand;
            healthSummary.Click += delegate { ShowHealth(); };
            resetSummary.Click += delegate { ShowHealth(); };
            activityButton.AutoSize = false;
            activityButton.MinimumSize = Size.Empty;
            activityButton.Click += delegate { ShowActivity(); };
            hints.SetToolTip(healthSummary, "Open account health for login, restriction, duplicate and network details");
            hints.SetToolTip(activityButton, "Local events and switch timings. The newest 250 entries are kept.");
            hints.SetToolTip(refresh, "Check remaining quota for all saved accounts");
            hints.SetToolTip(filter, "Filter by group or plan, or sort accounts");
            hints.SetToolTip(open, "Open the selected account using the current window mode");
            hints.SetToolTip(singleWindow, "Use the main Codex window and keep local projects and recent chats visible");
            Controls.AddRange(new Control[] { healthSummary, resetSummary, activityButton, checkStatus });
        }

        private void LayoutOverview(int span)
        {
            int split = Math.Min(Px(410), span * 48 / 100);
            healthSummary.SetBounds(inset + Px(3), Px(124), split - Px(9), Px(33));
            resetSummary.SetBounds(inset + split, Px(124), span - split - Px(121), Px(33));
            activityButton.SetBounds(inset + span - Px(108), Px(125), Px(108), Px(32));
        }

        private string Condition(Profile p)
        {
            var q = Usage(p);
            if (p.AwaitingLogin || q != null && q.Status == "Sign-in required") return "Sign in";
            if (duplicates.Contains(p.Id)) return "Duplicate";
            if (offline) return "Offline";
            if (failures.ContainsKey(p.Id)) return "Check failed";
            if (!Fresh(p)) return "Waiting";
            if (q.IsRestricted || q.Remaining <= 0) return "Limited";
            if (p.LoginOnly) return "Open once";
            return UsagePolicy.Usable(q) ? "Ready" : "Waiting";
        }

        private DateTime? NextReset(Profile p)
        {
            var q = Usage(p);
            if (!Fresh(p) || duplicates.Contains(p.Id) || p.AwaitingLogin || q.SpendBlocked || !q.Remaining.HasValue) return null;
            // A profile with multiple exhausted windows needs all of them to reset.
            var blocked = q.Windows.Where(w => w.IsGeneral && w.Remaining <= 0).ToArray();
            if (blocked.Length != 0) return blocked.Any(w => !w.Reset.HasValue) ? null : blocked.Max(w => w.Reset);
            return q.Windows.Where(w => w.IsGeneral && w.Reset > DateTime.Now).Min(w => w.Reset);
        }

        private void UpdateOverview()
        {
            var counts = profiles.Select(Condition).ToLookup(c => c);
            int ready = counts["Ready"].Count(), limited = counts["Limited"].Count();
            int review = profiles.Count - ready - limited;
            healthSummary.ForeColor = offline ? Theme.Warning : Theme.Accent;
            healthSummary.AccessibleName = "Account health";
            healthSummary.Text = (offline ? "Offline" : profiles.Count + (profiles.Count == 1 ? " account" : " accounts")) + "    ·    " +
                ready + " ready    ·    " + limited + " limited    ·    " + review + " to review";
            var first = profiles.Select(p => new { Profile = p, Time = NextReset(p) })
                .Where(r => r.Time.HasValue).OrderBy(r => r.Time).FirstOrDefault();
            upcoming = first == null ? null : first.Time;
            resetProfile = first == null ? (Guid?)null : first.Profile.Id;
            resetSummary.ForeColor = Theme.Muted;
            UpdateResetLabel();
            UpdateCheckLabel();
        }

        private void UpdateCheckLabel()
        {
            var p = profiles.Find(item => item.Id == currentId);
            checkStatus.ForeColor = offline ? Theme.Warning : Theme.Muted;
            if (p == null || offline || switching || Recovering || pendingSwitch != null)
            {
                checkStatus.Text = offline ? "Offline" : "";
                return;
            }
            string connection = failures.ContainsKey(p.Id) ? "Retry" : "Online";
            if (refreshing) { checkStatus.Text = "Checking usage…"; return; }
            var q = Usage(p);
            var left = NextCheckUtc(p) - DateTime.UtcNow;
            string due = left.TotalSeconds <= 0 ? "Check due" : left.TotalMinutes >= 1
                ? "Next check " + DateTime.Now.Add(left).ToString("HH:mm")
                : "Next check in " + Math.Ceiling(left.TotalSeconds) + "s";
            string last = q == null ? "" : (cached.Contains(p.Id) ? "Saved " : "Checked ") + q.CheckedAt.ToString("HH:mm") + "   ·   ";
            checkStatus.Text = connection + "   ·   " + last + due;
        }

        private void UpdateResetLabel()
        {
            if (upcoming.HasValue && upcoming <= DateTime.Now) { upcoming = null; resetProfile = null; }
            var profile = profiles.Find(p => p.Id == resetProfile);
            string detail = !upcoming.HasValue || profile == null ? "Next reset  ·  Waiting for a reading" :
                "Next reset  ·  " + upcoming.Value.ToString(upcoming.Value.Date == DateTime.Today ? "HH:mm" : "MMM d, HH:mm") +
                "  ·  " + profile.DisplayName;
            if (resetSummary.Text != detail)
            {
                resetSummary.Text = detail;
                hints.SetToolTip(resetSummary, detail + "\nOpen account health to see all reset times");
            }
        }

        private string Guidance(Profile p)
        {
            switch (Condition(p))
            {
                case "Sign in": return "Complete sign-in or use Sign in again.";
                case "Duplicate": return "Use the original profile in this workspace.";
                case "Check failed": return "Check the network and refresh usage.";
                case "Offline": return "Checks resume when connected.";
                case "Limited": return Usage(p).SpendBlocked ? "Workspace spending limit." :
                    Usage(p).IsRestricted ? "Usage restricted · Check workspace." : Usage(p).CreditLabel;
                case "Waiting": return "Refresh usage for a current reading.";
                case "Open once": return "Open this new profile once.";
                default:
                    var q = Usage(p);
                    return (p.Id == currentId ? "Current · " : p.Id == bestId ? "Best · " : "") +
                        Math.Floor(q.Remaining.Value) + "% left · Checked " + q.CheckedAt.ToString("HH:mm");
            }
        }

        private void ShowHealth()
        {
            using (var dialog = ReportWindow("Account health", 424))
            {
                var caption = new Label();
                StyleLabel(caption, labelFont, Theme.Accent);
                caption.Text = "Account health    ·    Double-click to view an account";
                caption.SetBounds(Px(16), Px(10), Px(720), Px(40));
                dialog.Controls.Add(caption);
                var table = ReportTable(dialog, new[] { "Account", "Status", "Next reset", "Details" }, new[] { 190, 96, 115, 302 });
                foreach (var p in profiles.OrderBy(p => NextReset(p) ?? DateTime.MaxValue))
                {
                    var reset = NextReset(p);
                    var row = new ListViewItem(new[] { p.DisplayName, Condition(p),
                        reset.HasValue ? reset.Value.ToString("MMM d, HH:mm") : "—", Guidance(p) });
                    row.ForeColor = HealthColor(p);
                    row.ToolTipText = p.DisplayName + " · " + Guidance(p);
                    row.Tag = p;
                    table.Items.Add(row);
                }
                table.ItemActivate += delegate
                {
                    if (table.SelectedItems.Count == 0) return;
                    var profile = (Profile)table.SelectedItems[0].Tag;
                    if (!profiles.Contains(profile)) return;
                    plan = groupFilter = null;
                    search.Clear();
                    ApplyFilter();
                    accounts.SelectedItem = profile;
                    dialog.Close();
                };
                dialog.ShowDialog(this);
            }
        }
    }
}
