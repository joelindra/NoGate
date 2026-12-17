using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;

namespace NoGate
{
    internal sealed partial class MainWindow
    {
        // Keep the test window independent of real providers and startup recovery.
        protected override void OnShown(EventArgs args) { }

        private void CheckLayout()
        {
            StartPosition = FormStartPosition.Manual;
            Location = new System.Drawing.Point(-4000, -4000);
            ShowInTaskbar = false;
            Opacity = 0;
            Show();
            Application.DoEvents();
            Guid selected = SelectedProfile.Id;
            var saved = displayedQuota;
            for (int i = 0; i < 12; i++)
            {
                Size = new System.Drawing.Size(Px(820 + i * 64), Px(608 + i * 32));
                if (accountCard.Right > usageCard.Left || usageCard.Bottom > footer.Top ||
                    footer.Bottom > ClientSize.Height || search.Right > filter.Left || selectedName.Right > manage.Left)
                    throw new Exception("Window layout overlap");
                UpdateQuotaRows();
            }
            Assert(SelectedProfile.Id == selected && saved == displayedQuota && quotaDetails.Controls.Count == 0,
                "resize preserves selection and reuses the quota view");
            Assert(Controls.OfType<Control>().Where(c => c.AccessibleRole == AccessibleRole.PageTab)
                .Select(c => c.Name).SequenceEqual(new[] { "Codex", "Gemini" }), "provider tabs");
            Assert(accountCard.Visible && usageCard.Visible && refresh.Visible, "Codex account controls");
            using (var dialog = new SettingsDialog(preferences, false))
            {
                var paths = dialog.Controls.Cast<Control>().SelectMany(c => c.Controls.OfType<TextBox>())
                    .Select(field => field.AccessibleName);
                Assert(paths.SequenceEqual(new[] { "Codex Desktop", "Gemini" }), "application path fields");
            }
            Hide();
        }

        private void CheckScheduling(Profile current, Profile selected)
        {
            var extra = new Profile { Id = Guid.NewGuid(), Name = "Extra" };
            profiles.Insert(0, extra);
            ReloadList(selected.Id);
            Assert(PendingChecks(null, false, false, false).SequenceEqual(new[] { current, selected, extra }),
                "current then selected before other profiles");
            Assert(PendingChecks(null, false, true, false).SequenceEqual(new[] { extra }), "skip fresh profiles");
            Assert(PendingChecks(null, false, false, true).SequenceEqual(new[] { current }), "tray refresh scope");
            profiles.Remove(extra);
            ReloadList(selected.Id);

            using (var started = new CountdownEvent(2))
            using (var release = new ManualResetEventSlim())
            {
                int reading = 0;
                Action read = delegate
                {
                    Interlocked.Increment(ref reading);
                    started.Signal();
                    release.Wait(5000);
                    Interlocked.Decrement(ref reading);
                };
                var first = readers.StartNew(read);
                var second = readers.StartNew(read);
                Assert(started.Wait(5000), "two simultaneous quota reads");
                var change = writer.StartNew(() => Volatile.Read(ref reading));
                Assert(!change.Wait(50), "switch waits for in-flight checks");
                release.Set();
                Assert(Task.WaitAll(new Task[] { first, second, change }, 5000) && change.Result == 0,
                    "exclusive access for session changes");
            }
        }

        private static void Assert(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("Passed  " + name);
        }

        private static Quota Reading(double percent)
        {
            var quota = Quota.Missing(percent == 0 ? "Limit reached" : "Usage available");
            quota.Email = "example@example.invalid";
            quota.Plan = "plus";
            quota.Windows.Add(new QuotaWindow { Label = "5-hour window", IsGeneral = true,
                Remaining = percent, Reset = DateTime.Now.AddHours(2) });
            return quota;
        }

        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            var now = DateTime.UtcNow;
            var good = Reading(67);
            Assert(CodexLauncher.DesktopKey(new[] { "Codex.exe" }) == "", "main window key");
            Assert(CodexLauncher.DesktopKey(new[] { "Codex.exe", "--user-data-dir=a b", "--type=renderer" }) == null,
                "ignore child process");
            Assert(CodexLauncher.DesktopKey(new[] { "Codex.exe", "--user-data-dir=a b" }) == "a b" &&
                CodexLauncher.DesktopKey(new[] { "Codex.exe", "--user-data-dir", "a b" }) == "a b", "isolated window keys");
            var nearlyReset = Reading(50);
            nearlyReset.Windows[0].Reset = now.AddSeconds(20);
            Assert(UsagePolicy.Next(now, nearlyReset, 5, false, false, 0) == now.AddSeconds(25), "refresh just after reset");
            Assert(UsagePolicy.Next(now, good, 1, true, false, 0) == now.AddMinutes(1), "active");
            Assert(UsagePolicy.Next(now, good, 1, false, false, 0) == now.AddMinutes(5), "idle");
            Assert(UsagePolicy.Next(now, good, 15, false, false, 0) == now.AddMinutes(15), "custom interval");
            Assert(new Preferences().Minutes == 1, "default refresh");
            Assert(UsagePolicy.Next(now, good, 10, false, true, 0) == now.AddMinutes(1), "pending sign-in");
            Assert(UsagePolicy.Next(now, Reading(0), 10, true, false, 0) > now.AddHours(1), "quota reset");
            Assert(UsagePolicy.Next(now, null, 10, false, false, 4) == now.AddHours(1), "backoff");
            string json = "{\"tag_name\":\"v9.0.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{" +
                "\"browser_download_url\":\"https://github.com/joelindra/NoGate/releases/download/v9.0.0/NoGate.exe\"," +
                "\"digest\":\"sha256:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855\"}]}";
            Assert(UsagePolicy.Recovered(Reading(0), good) && !UsagePolicy.Recovered(good, good), "reset alert transition");
            var other = Reading(30);
            other.Email = "other@example.invalid";
            Assert(!UsagePolicy.Recovered(Reading(0), other), "no reset alert after identity change");
            var release = Release.Parse(json);
            Assert(release.Verify(new byte[0]) && !release.Verify(new byte[1]), "update digest");
            Assert(Release.Parse(json.Replace("9.0.0", "0.0.1")) == null, "reject downgrade");
            Assert(Release.Parse(json.Replace("false", "true")) == null, "reject drafts");
            bool invalid = false;
            try { Release.Parse(json.Replace("github.com", "example.invalid")); }
            catch (InvalidDataException) { invalid = true; }
            Assert(invalid, "reject foreign asset");
            string root = Path.Combine(Path.GetTempPath(), "NoGate-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string target = Path.Combine(root, "test.exe");
            string staged = target + ".next";
            File.WriteAllText(target, "old");
            File.WriteAllText(staged, "new");
            Release.Install(staged, target);
            Assert(File.ReadAllText(target) == "new" && File.ReadAllText(target + ".previous") == "old", "replace with backup");
            try { Release.Install(staged, target); } catch (FileNotFoundException) { }
            Assert(File.ReadAllText(target) == "new", "restore on failed replacement");
            var store = new ProfileStore(root);
            var list = store.Load();
            list.Add(new Profile { Name = "Second", Id = Guid.NewGuid() });
            store.Save(list);
            using (var form = new MainWindow(store))
            {
                var a = form.profiles[0];
                var b = form.profiles[1];
                form.SaveAccountOptions(b, "Office", true);
                Assert(form.VisibleProfiles()[0] == b && b.DisplayName == "Office", "pin and alias");
                form.lastRead[a.Id] = form.lastRead[b.Id] = now;
                var better = Reading(92);
                better.Email = "second@example.invalid";
                form.AcceptReading(a, good);
                form.AcceptReading(b, better);
                form.currentId = a.Id;
                form.UpdateQuotaRows();
                Assert(form.bestId == b.Id && form.quotaIcon != null, "recommendation and tray icon");
                form.CheckLayout();
                form.CheckScheduling(a, b);
                form.BuildTrayMenu();
                Assert(form.trayMenu.Items[0].Text.Contains("Office"), "tray ordering");
                var entries = form.trayMenu.Items.Cast<ToolStripItem>().ToArray();
                Assert(!entries.OfType<ToolStripMenuItem>().Any(item => item.HasDropDownItems) &&
                    !entries.Skip(1).Where((item, i) => item is ToolStripSeparator && entries[i] is ToolStripSeparator).Any(),
                    "flat tray menu without duplicate separators");
                form.offline = true;
                form.UpdateQuotaRows();
                Assert(form.bestId == null && form.quotaIcon == null, "offline");
                form.offline = false;
                form.AcceptReading(b, Quota.Missing("Usage unavailable"));
                form.UpdateQuotaRows();
                Assert(form.bestId == a.Id && form.cached.Contains(b.Id), "exclude stale reading");
                form.SaveUsage();
                Assert(File.Exists(form.CachePath) && !File.ReadAllText(form.CachePath).Contains(good.Email), "protected cache");
            }
            using (var form = new MainWindow(store))
            {
                var b = form.profiles[1];
                Assert(form.preferences.Minutes == 1, "one-minute interval round trip");
                Assert(b.DisplayName == "Office" && b.Pinned, "preferences round trip");
                Assert(form.cached.Count == 2 && form.Usage(b).Remaining == 92 && form.Usage(b).Windows[0].Reset.Value.Kind == DateTimeKind.Local && form.Usage(b).Windows[0].Reset > DateTime.Now, "cache round trip");
                form.preferences.MaskEmails = true;
                form.ApplyPreferences();
                Assert(b.DisplayName != "Office" && !b.DisplayName.Contains("@"), "masked alias");
                form.AcceptReading(b, Quota.Missing("Sign-in required"));
                Assert(!form.cached.Contains(b.Id) && form.Usage(b).Remaining == null, "clear invalid login");
                File.WriteAllText(form.CachePath, "bad cache");
            }
            using (var form = new MainWindow(store)) Assert(form.cached.Count == 0, "corrupt cache");
            foreach (var file in Directory.GetFiles(root)) File.Delete(file);
            Directory.Delete(root);
        }
    }
}
