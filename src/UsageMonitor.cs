using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NoGate
{
    internal static class UsagePolicy
    {
        public static DateTime Next(DateTime last, Quota quota, int minutes, bool active, bool waiting, int failures)
        {
            if (waiting) return last.AddMinutes(1);
            if (failures > 0)
                return last.AddMinutes(new[] { 5, 15, 30, 60 }[Math.Min(failures, 4) - 1]);
            DateTime normal = last.AddMinutes(active ? minutes : Math.Max(5, minutes));
            if (quota == null || quota.IsRestricted) return normal;
            DateTime next = normal;
            DateTime? exhausted = null;
            foreach (var window in quota.Windows)
            {
                if (!window.IsGeneral || !window.Reset.HasValue) continue;
                var reset = window.Reset.Value.ToUniversalTime();
                if (reset <= last) continue;
                var recheck = reset.AddSeconds(5);
                if (window.Remaining <= 0 && (!exhausted.HasValue || recheck < exhausted.Value)) exhausted = recheck;
                if (recheck < next) next = recheck;
            }
            // Wait for an exhausted limit to reset, but check at least daily.
            if (exhausted.HasValue) return exhausted.Value < last.AddDays(1) ? exhausted.Value : last.AddDays(1);
            return next;
        }

        public static bool Recovered(Quota previous, Quota result)
        {
            return SameAccount(previous, result) && previous.Remaining == 0 && Usable(result);
        }

        public static bool Usable(Quota quota)
        {
            return quota != null && !quota.IsRestricted && quota.Remaining > 0 &&
                !quota.Windows.Any(w => w.IsGeneral && w.Reset <= DateTime.Now);
        }

        public static bool SameAccount(Quota a, Quota b)
        {
            return a != null && b != null && !string.IsNullOrEmpty(a.Email) &&
                string.Equals(a.Email, b.Email, StringComparison.OrdinalIgnoreCase) && a.Workspace == b.Workspace;
        }
    }

    internal sealed partial class MainWindow
    {
        private readonly HashSet<Guid> cached = new HashSet<Guid>();
        private readonly Dictionary<Guid, int> failures = new Dictionary<Guid, int>();
        private bool offline;
        private Guid? bestId;
        private string CachePath { get { return Path.Combine(Path.GetDirectoryName(store.SettingsPath), "usage.dat"); } }

        private void LoadUsage()
        {
            try
            {
                if (!File.Exists(CachePath)) return;
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(CachePath), null, DataProtectionScope.CurrentUser);
                var data = new JavaScriptSerializer().Deserialize<Dictionary<string, Quota>>(System.Text.Encoding.UTF8.GetString(bytes));
                if (data == null) return;
                foreach (var profile in profiles.Where(p => !p.AwaitingLogin))
                {
                    Quota q;
                    if (!data.TryGetValue(profile.Id.ToString("N"), out q) || q == null ||
                        q.Windows == null || q.Windows.Any(w => w == null) || !q.Remaining.HasValue ||
                        q.CheckedAt.ToLocalTime() < DateTime.Now.AddDays(-7) || q.CheckedAt.ToLocalTime() > DateTime.Now.AddMinutes(1)) continue;
                    q.CheckedAt = q.CheckedAt.ToLocalTime();
                    foreach (var window in q.Windows)
                        if (window.Reset.HasValue) window.Reset = window.Reset.Value.ToLocalTime();
                    quotas[profile.Id] = q;
                    profile.Email = q.Email;
                    cached.Add(profile.Id);
                }
            }
            catch (Exception) { status.Text = "Saved usage unavailable. Waiting for a fresh reading."; }
        }

        private void SaveUsage()
        {
            try
            {
                var data = quotas.Where(pair => pair.Value.Remaining.HasValue)
                    .ToDictionary(pair => pair.Key.ToString("N"), pair => pair.Value);
                var bytes = System.Text.Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(data));
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                string temp = CachePath + ".tmp";
                File.WriteAllBytes(temp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
                if (File.Exists(CachePath)) File.Replace(temp, CachePath, null);
                else File.Move(temp, CachePath);
            }
            catch (Exception) { status.Text = "Could not save the local usage cache."; }
        }

        private void ForgetReading(Profile profile)
        {
            var id = profile.Id;
            profile.Email = null;
            quotas.Remove(id);
            cached.Remove(id);
            lastRead.Remove(id);
            failures.Remove(id);
            notified.Remove(id);
            closedSince.Remove(id);
            SaveUsage();
            UpdateQuotaRows();
        }

        private bool Online()
        {
            bool lost = !NetworkInterface.GetIsNetworkAvailable();
            if (offline != lost)
            {
                offline = lost;
                status.Text = lost ? "Offline. Showing saved usage." : "Connected. Checking usage…";
                if (!lost) lastRead.Clear();
                UpdateQuotaRows();
            }
            return !lost;
        }

        private void AcceptReading(Profile profile, Quota result)
        {
            var previous = Usage(profile);
            Guid id = profile.Id;
            if (result.Status == "Usage unavailable")
            {
                int count;
                failures.TryGetValue(id, out count);
                failures[id] = Math.Min(4, count + 1);
                if (previous != null && previous.Remaining.HasValue &&
                    (result.Email == null || UsagePolicy.SameAccount(previous, result)))
                {
                    cached.Add(id);
                    UpdateDuplicates();
                    return;
                }
            }
            else failures.Remove(id);
            cached.Remove(id);
            quotas[id] = result;
            UpdateDuplicates();
            if (preferences.ResetAlerts && UsagePolicy.Recovered(previous, result) && !duplicates.Contains(id))
            {
                if (result.Remaining > preferences.Threshold) notified.Remove(id);
                tray.ShowBalloonTip(5000, "Codex quota available", profile.DisplayName + " can be used again.", ToolTipIcon.Info);
            }
            else CheckAlert(profile, result);
        }

        private bool Fresh(Profile p)
        {
            Quota q = Usage(p);
            return !offline && q != null && !cached.Contains(p.Id) && !IsDue(p) &&
                !q.Windows.Any(w => w.IsGeneral && w.Reset <= DateTime.Now);
        }

        private void Recommend()
        {
            bestId = profiles.Where(p => !p.AwaitingLogin && !duplicates.Contains(p.Id) &&
                Fresh(p) && UsagePolicy.Usable(Usage(p)))
                .OrderByDescending(p => Usage(p).Remaining).ThenByDescending(p => p.Id == currentId)
                .ThenByDescending(p => p.Pinned).Select(p => (Guid?)p.Id).FirstOrDefault();
        }

        private string Health(Profile p)
        {
            var q = Usage(p);
            if (offline) return q == null || !q.Remaining.HasValue ? "Offline" : "Offline · Cached";
            if (q == null) return refreshing ? "Checking…" : "Not checked";
            if (cached.Contains(p.Id)) return failures.ContainsKey(p.Id) ? "Cached · Retry pending" : "Cached";
            if (duplicates.Contains(p.Id)) return "Duplicate account";
            if (q.Status != "Usage available") return q.Status;
            if (!Fresh(p)) return "Refresh due";
            return p.Id == bestId ? "Best account" : "Ready";
        }
    }
}
