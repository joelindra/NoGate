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
        public static DateTime Next(DateTime last, Quota quota, int minutes, bool active, bool waiting, int failures, int trend = 0)
        {
            if (waiting) return last.AddMinutes(1);
            if (failures > 0)
                return last.AddMinutes(new[] { 5, 15, 30, 60 }[Math.Min(failures, 4) - 1]);
            // Negative means recently falling. Back off only idle, unchanged profiles.
            int interval = active ? minutes : Math.Max(trend >= 3 ? 15 : 5, minutes);
            DateTime normal = active && minutes == 1 && trend < 0 ? last.AddSeconds(30) : last.AddMinutes(interval);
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

        public static int Trend(Quota previous, Quota current, int trend)
        {
            if (!SameAccount(previous, current) || !current.Remaining.HasValue || previous.Windows.Count != current.Windows.Count)
                return 0;
            bool unchanged = true;
            foreach (var window in current.Windows.Where(w => w.IsGeneral))
            {
                var old = previous.Windows.Find(w => w.IsGeneral && w.Label == window.Label);
                if (old == null) return 0;
                if (window.Remaining < old.Remaining) return -1;
                if (window.Remaining != old.Remaining) unchanged = false;
            }
            return unchanged ? Math.Min(3, Math.Max(0, trend) + 1) : 0;
        }

        public static double Score(Quota q, DateTime now)
        {
            // Favor the lowest limit. A reset within an hour is worth up to 5 extra points.
            var general = q.Windows.Where(w => w.IsGeneral).ToArray();
            if (general.Length == 0) return 0;
            var lowest = general.OrderBy(w => w.Remaining).ThenByDescending(w => w.Reset).First();
            double bonus = lowest.Reset.HasValue ? Math.Min(1, Math.Max(0, 1 - (lowest.Reset.Value - now).TotalHours)) : 0;
            return lowest.Remaining * 0.8 + general.Average(w => w.Remaining) * 0.2 + bonus * 5;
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
        private readonly Dictionary<Guid, int> trends = new Dictionary<Guid, int>();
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
                    if (q.History != null)
                    {
                        history[profile.Id] = q.History.Where(h => h != null && h.Hour >= UsageSample.HourNow - 167 &&
                            h.Hour <= UsageSample.HourNow && h.Low >= 0 && h.Low <= 100).Take(168).ToList();
                        q.History = null;
                    }
                    profile.Email = q.Email;
                    cached.Add(profile.Id);
                }
            }
            catch (Exception) { status.Text = "Saved usage unavailable. Waiting for a fresh reading."; }
        }

        private bool usageDirty;
        private void SaveUsage()
        {
            if (!usageDirty) return;
            try
            {
                var data = quotas.Where(pair => pair.Value.Remaining.HasValue)
                    .ToDictionary(pair => pair.Key.ToString("N"), pair => pair.Value);
                foreach (var pair in quotas)
                {
                    List<UsageSample> list;
                    if (history.TryGetValue(pair.Key, out list)) pair.Value.History = list;
                }
                byte[] bytes;
                try { bytes = System.Text.Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(data)); }
                finally { foreach (var q in quotas.Values) q.History = null; }
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                string temp = CachePath + ".tmp";
                File.WriteAllBytes(temp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
                if (File.Exists(CachePath)) File.Replace(temp, CachePath, null);
                else File.Move(temp, CachePath);
                usageDirty = false;
            }
            catch (Exception) { status.Text = "Could not save the local usage cache."; }
        }

        private void ForgetReading(Profile profile)
        {
            var id = profile.Id;
            profile.Email = null;
            trends.Remove(id);
            history.Remove(id);
            usageDirty = true;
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
                Log("System", null, lost ? "Connection lost" : "Connection restored");
                if (lost) CancelCountdown(false, "Offline");
                InvalidateIndicator();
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
            bool read = result.Remaining.HasValue && !result.IsRestricted;
            Log(read ? "Usage" : "Warning", id, read ? result.Remaining.Value.ToString("0.##") + "% remaining" :
                result.Status == "Sign-in required" ? "Sign-in required" : result.IsRestricted ? "Usage restricted" : "Usage unavailable");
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
            int trend;
            trends.TryGetValue(id, out trend);
            trends[id] = UsagePolicy.Trend(previous, result, trend);
            if (!UsagePolicy.SameAccount(previous, result)) history.Remove(id);
            usageDirty = true;
            RecordUsage(id, result);
            quotas[id] = result;
            UpdateDuplicates();
            if (preferences.ResetAlerts && UsagePolicy.Recovered(previous, result) && !duplicates.Contains(id))
            {
                if (result.Remaining > preferences.Threshold) notified.Remove(id);
                QueueQuotaAlert(profile, false);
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
            var now = DateTime.Now;
            bestId = profiles.Where(p => !p.AwaitingLogin && !duplicates.Contains(p.Id) &&
                Fresh(p) && UsagePolicy.Usable(Usage(p)))
                .OrderByDescending(p => UsagePolicy.Score(Usage(p), now)).ThenByDescending(p => p.Id == currentId)
                .ThenByDescending(p => p.Pinned).Select(p => (Guid?)p.Id).FirstOrDefault();
        }

        private string Health(Profile p)
        {
            var q = Usage(p);
            if (offline) return q == null || !q.Remaining.HasValue ? "Offline" : "Offline · Cached";
            if (q == null) return refreshing ? "Checking…" : "Not checked";
            if (cached.Contains(p.Id)) return failures.ContainsKey(p.Id) ? "Cached · Retry pending" : "Cached";
            if (duplicates.Contains(p.Id)) return "Duplicate account";
            if (q.SpendBlocked) return "Workspace limit";
            if (SwitchRequest.Exhausted(q)) return "Limit reached";
            if (q.Status == "Sign-in required") return p.AwaitingLogin ? "Waiting for login" : "Sign in again";
            if (q.Status == "Usage unavailable") return "Unavailable · Retry pending";
            if (q.Status != "Usage available") return q.Status;
            if (!Fresh(p)) return "Refresh due";
            if (q.Remaining <= preferences.Threshold) return p.Id == bestId ? "Best · Low quota" : "Low quota";
            return p.Id == bestId ? "Best account" : "Ready";
        }
    }
}
