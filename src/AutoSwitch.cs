using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NoGate
{
    // Carry the user's choice across the countdown. Verify both logins again
    // under exclusive session access before asking Desktop to close.
    internal sealed class SwitchRequest
    {
        public readonly Guid From, To;
        private readonly string source, target;

        public SwitchRequest(Guid from, Quota current, Guid to, Quota candidate)
        {
            From = from;
            To = to;
            source = Identity(current);
            target = Identity(candidate);
        }

        public static string Identity(Quota q)
        {
            if (q == null || string.IsNullOrWhiteSpace(q.Email)) return null;
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(
                    q.Email.Trim().ToUpperInvariant() + "\n" + q.Workspace)));
        }

        public static bool Exhausted(Quota q)
        {
            return q != null && !q.SpendBlocked && !q.Unlimited && q.HasCredits == false &&
                (!q.CreditBalance.HasValue || q.CreditBalance == 0) && q.Remaining == 0 &&
                (q.LimitReason == "rate_limit_reached" || !q.IsRestricted && q.Status == "Limit reached") &&
                !q.Windows.Any(w => w.IsGeneral && w.Reset <= DateTime.Now);
        }

        public static bool Available(Quota q)
        {
            return UsagePolicy.Usable(q) && q.IncludedAllowed == true && !q.SpendBlocked &&
                string.IsNullOrEmpty(q.LimitReason) && q.Status == "Usage available";
        }

        public void VerifySource(Quota q)
        {
            if (source == null || source != Identity(q) || !Exhausted(q))
                throw new InvalidOperationException("Auto switch stopped. The current account or its limits changed.");
        }

        public void VerifyTarget(Quota q)
        {
            if (target == null || target == source || target != Identity(q) || !Available(q))
                throw new InvalidOperationException("Auto switch stopped. The selected account is no longer available.");
        }
    }

    internal sealed partial class MainWindow
    {
        private readonly CheckBox autoSwitch = new CheckBox { AutoCheck = false, Cursor = Cursors.Hand,
            AccessibleName = "Auto switch checked accounts", UseMnemonic = false };
        private SwitchRequest pendingSwitch;
        private readonly Timer switchTimer = new Timer();
        private DateTime switchAt, nextSwitch;
        private bool AutoEnabled { get { return preferences.AutoSwitch && singleWindow.Checked; } }

        private bool Included(Profile p)
        {
            string identity;
            return p != null && preferences.SwitchAccounts.TryGetValue(p.Id.ToString("N"), out identity)
                && !string.IsNullOrEmpty(identity) && identity == SwitchRequest.Identity(Usage(p));
        }

        private bool Selectable(Profile p)
        {
            return p != null && !p.LoginOnly && !p.AwaitingLogin && !duplicates.Contains(p.Id) &&
                !string.IsNullOrWhiteSpace(p.Email) && Fresh(p);
        }

        private bool Eligible(Profile p)
        {
            return Selectable(p) && Included(p);
        }

        private void UpdateAutoControl()
        {
            autoSwitch.Checked = AutoEnabled;
            autoSwitch.Enabled = !busy && !Recovering;
            autoSwitch.ForeColor = AutoEnabled ? Theme.Accent : Theme.Ink;
            autoSwitch.Text = "Auto switch (" + profiles.Count(Included) + ")";
        }

        private void ConfigureAutoSwitch()
        {
            switchTimer.Tick += async delegate { await TickAutoSwitch(); };
            autoSwitch.Font = labelFont;
            autoSwitch.Click += async delegate
            {
                SetAutomatic(!AutoEnabled);
                if (AutoEnabled && !refreshing) await RefreshQuotas(null, false, true);
            };
            hints.SetToolTip(autoSwitch, "Check the current account and at least one alternative. Single-window mode required.\n" +
                "Change the countdown in Settings → Usage & alerts.");
            footer.Controls.Add(autoSwitch);
            WireCheckboxes(accounts);
        }

        private void SetAutomatic(bool enable)
        {
            if (busy || Recovering) return;
            if (enable)
            {
                if (!singleWindow.Checked || profiles.Count(Included) < 2)
                {
                    status.Text = !singleWindow.Checked ? "Turn on Single-window mode first." :
                        "Check the current account and at least one alternative in Accounts.";
                    return;
                }
                if (MessageBox.Show(this, "Allow NoGate to restart the idle main Codex window when the selected account runs out of quota and credits?\n\n" +
                    "Only checked accounts are eligible. They share local chats and projects. Use only accounts authorized for this work. " +
                    "Interrupted tasks must be resumed manually.\n\nCountdown: " + preferences.AutoSwitchDelaySeconds +
                    "s (Settings → Usage & alerts).", "Enable auto switch?", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
            bool old = preferences.AutoSwitch;
            preferences.AutoSwitch = enable;
            try { preferences.Save(store.SettingsPath); }
            catch (Exception) { preferences.AutoSwitch = old; status.Text = "Could not save auto switch."; return; }
            CancelCountdown();
            nextSwitch = DateTime.MinValue;
            status.Text = !enable ? "Auto switch off." : profiles.Any(p => p.Id == currentId && Included(p))
                ? "Auto switch on. Only checked accounts can be used." : "Auto switch on. Check the current account to include it.";
            UpdateAutoControl();
            UpdateQuotaRows();
        }

        private void ToggleIncluded(Profile profile)
        {
            if (busy || Recovering || profile == null) return;
            string key = profile.Id.ToString("N");
            var previous = preferences.SwitchAccounts;
            var revised = new Dictionary<string, string>(previous);
            bool include = !Included(profile);
            if (include && !Selectable(profile))
            {
                status.Text = "Open this account once and refresh usage before selecting it. Duplicate accounts are skipped.";
                return;
            }
            if (include) revised[key] = SwitchRequest.Identity(Usage(profile));
            else revised.Remove(key);
            preferences.SwitchAccounts = revised;
            try { preferences.Save(store.SettingsPath); }
            catch (Exception) { preferences.SwitchAccounts = previous; status.Text = "Could not save the selection."; return; }
            CancelCountdown();
            status.Text = include ? "Account included in auto switch." : "Account excluded from auto switch.";
            UpdateAutoControl();
            UpdateQuotaRows();
        }

        private bool CheckboxHit(ListBox list, Point point)
        {
            int index = list.IndexFromPoint(point);
            if (index < 0) return false;
            var row = list.GetItemRectangle(index);
            return point.X >= list.ClientSize.Width - Px(43) && point.Y - row.Top < Px(33);
        }

        private void WireCheckboxes(ListBox list)
        {
            list.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && e.Clicks == 1 && CheckboxHit(list, e.Location))
                    ToggleIncluded(list.Items[list.IndexFromPoint(e.Location)] as Profile);
            };
            list.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Space) return;
                e.SuppressKeyPress = true;
                ToggleIncluded(list.SelectedItem as Profile);
            };
        }

        private void DrawCheckbox(Graphics g, Rectangle row, Profile p)
        {
            var r = new Rectangle(row.Right - Px(29), row.Y + Px(9), Px(17), Px(17));
            bool on = Included(p);
            var color = on ? Theme.Accent : Selectable(p) ? Theme.Muted : Theme.Line;
            Theme.Box(g, r, Px(5), on ? color : Theme.Background, color);
            if (on)
                using (var pen = new Pen(Theme.AccentInk, Math.Max(2, Px(2))))
                    g.DrawLines(pen, new[] { new Point(r.X + Px(4), r.Y + Px(8)),
                        new Point(r.X + Px(7), r.Y + Px(11)), new Point(r.X + Px(13), r.Y + Px(5)) });
        }

        private Profile PickAlternative(Profile source)
        {
            var now = DateTime.Now;
            if (!Eligible(source) || !SwitchRequest.Exhausted(Usage(source))) return null;
            return ManualRows(profiles).Where(p => p != source && Eligible(p) &&
                !UsagePolicy.SameAccount(Usage(source), Usage(p)) && SwitchRequest.Available(Usage(p)))
                .OrderByDescending(p => UsagePolicy.Score(Usage(p), now)).ThenByDescending(p => p.Pinned).FirstOrDefault();
        }

        private void CancelCountdown(bool completed = false, string reason = "Account or settings changed")
        {
            switchTimer.Stop();
            if (pendingSwitch == null) return;
            if (!completed) Log("Switch", pendingSwitch.To, "Cancelled · " + reason);
            pendingSwitch = null;
            modeDescription.Text = "Keep chats and projects in one Codex window.";
            if (!busy && !completed) status.Text = "Auto switch cancelled.";
        }

        private void ScheduleSwitch()
        {
            if (!AutoEnabled || !currentId.HasValue || pendingSwitch != null || busy || refreshing || !Enabled || resizing ||
                IsDisposed || exiting || offline || Recovering || DateTime.UtcNow < nextSwitch) return;
            var source = profiles.Find(p => p.Id == currentId);
            if (!Eligible(source) || !SwitchRequest.Exhausted(Usage(source))) return;
            try
            {
                if (store.Session.Pending || store.Session.Active != source.Id) return;
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException ||
                    error is System.Runtime.Serialization.SerializationException)) throw;
                status.Text = "Auto switch paused. Unable to confirm the main session.";
                return;
            }
            var target = PickAlternative(source);
            if (target == null)
            {
                nextSwitch = DateTime.UtcNow.AddSeconds(60);
                status.Text = "No checked account has confirmed available quota. Check usage or wait for reset.";
                return;
            }
            pendingSwitch = new SwitchRequest(source.Id, Usage(source), target.Id, Usage(target));
            int delay = preferences.AutoSwitchDelaySeconds;
            switchAt = DateTime.UtcNow.AddSeconds(delay);
            Log("Switch", target.Id, "Countdown started · " + delay + "s");
            ShowSwitchCountdown(target, delay);
            // Anchor ticks to the start of this countdown, independent of the dashboard clock.
            switchTimer.Interval = 1000;
            switchTimer.Start();
            string title = "Auto switch in " + delay + (delay == 1 ? " second" : " seconds");
            tray.ShowBalloonTip(Math.Min(8000, delay * 1000), title, "Switching to " + target.DisplayName +
                " if Codex is idle. Turn off Auto switch in the tray to cancel.", ToolTipIcon.Info);
        }

        private void ShowSwitchCountdown(Profile target, int seconds)
        {
            modeDescription.Text = "Switching in " + seconds + "s · Turn off Auto switch to cancel";
            status.Text = "Quota exhausted. Next account: " + target.DisplayName;
        }

        private async Task TickAutoSwitch()
        {
            var request = pendingSwitch;
            if (request == null) return;
            var target = profiles.Find(p => p.Id == request.To);
            var source = profiles.Find(p => p.Id == request.From);
            if (!AutoEnabled || !Enabled || busy || exiting || offline || Recovering || currentId != request.From ||
                !Eligible(source) || !Eligible(target) || !SwitchRequest.Exhausted(Usage(source)) || !SwitchRequest.Available(Usage(target)))
            {
                CancelCountdown(false, offline ? "Offline" : !Enabled || busy ? "NoGate busy" :
                    !AutoEnabled ? "Auto switch off" : "Session or quota changed");
                return;
            }
            TimeSpan remaining = switchAt - DateTime.UtcNow;
            if (remaining > TimeSpan.Zero)
            {
                int seconds = (int)Math.Ceiling(remaining.TotalSeconds);
                // A slightly early Windows tick should not add a full second.
                switchTimer.Interval = Math.Max(10, (int)Math.Ceiling(remaining.TotalMilliseconds - (seconds - 1) * 1000));
                ShowSwitchCountdown(target, seconds);
                return;
            }
            if (refreshing)
            {
                switchTimer.Interval = 1000;
                modeDescription.Text = "Waiting for usage check…";
                return;
            }
            if (remaining.TotalSeconds < -30 || !Online()) { CancelCountdown(false, "Expired or offline"); return; }
            CancelCountdown(true);
            nextSwitch = DateTime.UtcNow.AddMinutes(5);
            await OpenProfile(target, false, request);
        }
    }
}
