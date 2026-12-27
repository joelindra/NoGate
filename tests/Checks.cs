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
            SetCurrentName("alex.long-name+desktop@example.com", true);
            Assert(currentIdentified && hints.GetToolTip(currentName) == currentName.Text, "full current name in tooltip");
            SetCurrentName("Waiting for sign-in");
            Assert(!currentIdentified && !hints.GetToolTip(currentName).Contains("@"), "header clears previous identity");
            ShowCurrentAccount();
            var tabs = Controls.OfType<Control>().Where(c => c.AccessibleRole == AccessibleRole.PageTab).ToArray();
            var actions = new[] { privacy, compact, settings, refresh };
            for (int i = 0; i < 12; i++)
            {
                Size = new System.Drawing.Size(Px(820 + i * 64), Px(608 + i * 32));
                if (accountCard.Right > usageCard.Left || usageCard.Bottom > footer.Top ||
                    footer.Bottom > ClientSize.Height || search.Right > filter.Left || selectedName.Bounds.IntersectsWith(manage.Bounds) || selectedName.Bounds.IntersectsWith(chartButton.Bounds) ||
                    chartButton.Right > manage.Left)
                    throw new Exception("Window layout overlap");
                if (healthSummary.Right >= resetSummary.Left || resetSummary.Right >= activityButton.Left ||
                    activityButton.Bottom > accountCard.Top || healthSummary.Top < refresh.Bottom ||
                    currentName.Right >= PanoramaBounds.Left || PanoramaBounds.Right != ClientSize.Width - inset ||
                    currentName.Bottom >= privacy.Top || PanoramaBounds.Bottom >= privacy.Top ||
                    tabs.Any(t => t.Right >= privacy.Left) || actions.Any(a => a.Top != refresh.Top || a.Height != refresh.Height) ||
                    privacy.Right >= compact.Left || compact.Right >= settings.Left || settings.Right >= refresh.Left ||
                    refresh.Right != ClientSize.Width - inset || refresh.Bottom >= accountCard.Top)
                    throw new Exception("Header bounds at " + ClientSize);

                UpdateQuotaRows();
            }
            Assert(SelectedProfile.Id == selected && saved == displayedQuota && quotaDetails.Controls.Count == 0,
                "resize preserves selection and reuses the quota view");
            Assert(actions.All(a => a.Glyph != PixelGlyph.None &&
                TextRenderer.MeasureText(a.Text, a.Font).Width + Px(25) <= a.Width), "header action labels fit beside icons");
            Assert(tabs.Select(c => c.Name).SequenceEqual(new[] { "Codex", "Gemini" }), "provider tabs");
            Assert(accountCard.Visible && usageCard.Visible && refresh.Visible, "Codex account controls");
            using (var dialog = new SettingsDialog(preferences, false))
            {
                var paths = dialog.Controls.Cast<Control>().SelectMany(c => c.Controls.OfType<TextBox>())
                    .Select(field => field.AccessibleName);
                Assert(paths.SequenceEqual(new[] { "Codex Desktop", "Gemini" }), "application path fields");
            }
            Hide();
        }

        private static void CheckSettings(string root)
        {
            string path = Path.Combine(root, "delay-test.json");
            File.WriteAllText(path, "{\"Minutes\":3,\"AutoSwitch\":true}");
            var saved = Preferences.Load(path);
            Assert(saved.AutoSwitchDelaySeconds == 5 && saved.AutoSwitch && saved.Minutes == 3,
                "previous preferences retain account settings and get five-second delay");
            foreach (int bad in new[] { -1, 0, 61 })
            {
                saved.AutoSwitchDelaySeconds = bad;
                saved.Save(path);
                saved = Preferences.Load(path);
                Assert(saved.AutoSwitchDelaySeconds == 5 && saved.AutoSwitch && saved.Minutes == 3,
                    "invalid switch delay falls back independently " + bad);
            }
            saved.AutoSwitchDelaySeconds = 7;
            using (var dialog = new SettingsDialog(saved, true))
            {
                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new System.Drawing.Point(-4000, -4000);
                dialog.Opacity = 0;
                dialog.Show();
                var sections = dialog.Controls.OfType<SurfacePanel>().ToArray();
                var delay = sections.SelectMany(c => c.Controls.OfType<Panel>())
                    .SelectMany(c => c.Controls.OfType<TextBox>()).Single(c => c.AccessibleName == "Auto switch delay (seconds)");
                Assert(delay.Text == "7" && delay.Enabled, "switch delay independent of alerts");
                var minus = delay.Parent.Controls.OfType<Button>().Single(c => c.Text != "+");
                var plus = delay.Parent.Controls.OfType<Button>().Single(c => c.Text == "+");
                delay.Text = "60";
                plus.PerformClick();
                Assert(delay.Text == "60", "switch delay upper bound");
                delay.Text = "1";
                minus.PerformClick();
                Assert(delay.Text == "1", "switch delay lower bound");
                plus.PerformClick();
                var themes = sections.SelectMany(c => c.Controls.OfType<RadioButton>()).ToArray();
                themes[2].Checked = true;
                ((Button)dialog.AcceptButton).PerformClick();
                Assert(dialog.Result != null && dialog.Result.Palette == 2 && dialog.Result.AutoSwitch &&
                    dialog.Result.Minutes == 3 && dialog.Startup, "save settings keeps other options");
                dialog.Result.Save(path);
                Assert(Preferences.Load(path).AutoSwitchDelaySeconds == 2, "switch delay round trip");
            }
            File.Delete(path);
        }

        private static void CheckPortableBackup(string root)
        {
            string path = Path.Combine(root, "portable.json");
            var p = new Preferences { CodexPath = "private-path", GeminiPath = "hidden-app", AutoSwitch = true,
                Minutes = 3, AutoSwitchDelaySeconds = 7, Palette = 3, Threshold = 25, MaskEmails = true };
            p.Aliases["A"] = "private-email";
            p.Groups["A"] = "private-project";
            p.SwitchAccounts["A"] = "private-token";
            SettingsBackup.From(p).Export(path);
            string raw = File.ReadAllText(path);
            Assert(!raw.Contains("private") && !raw.Contains("hidden") && !raw.Contains("SwitchAccounts") &&
                !raw.Contains("AutoSwitch") && !raw.Contains("Path"), "portable allowlist excludes local data and permissions");
            var result = SettingsBackup.Import(path);
            Assert(result.Minutes == 3 && result.Delay == 7 && result.MaskEmails && result.Palette == 3 &&
                result.Threshold == 25, "portable options round trip");
            int rejected = 0;
            foreach (var bad in new[] { "{}", raw.Replace("\"Delay\":7", "\"Delay\":61"),
                raw.Replace("\"Minutes\":3", "\"Minutes\":true"), raw.Insert(1, "\"CodexPath\":\"other\",") })
            {
                File.WriteAllText(path, bad);
                try { SettingsBackup.Import(path); } catch (InvalidDataException) { rejected++; }
            }
            Assert(rejected == 4, "reject unknown, missing, mistyped or out-of-range backup values");
            File.Delete(path);
        }

        private static void CheckForecast()
        {
            var q = Reading(10);
            var points = Enumerable.Range(0, 5).Select(i => new UsageSample { Hour = UsageSample.HourNow - i,
                SampleTicks = DateTime.UtcNow.AddHours(-i).Ticks, Low = 10 + 10 * i,
                ResetTicks = q.Windows[0].Reset.Value.ToUniversalTime().Ticks }).ToList();
            string prediction = UsageSample.Forecast(points, q);
            Assert(prediction.Contains("Estimated limit") && prediction.Contains("High"), "steady depletion forecast");
            Assert(UsageSample.Forecast(points.Take(2), q).Contains("needs"), "insufficient history");
            points[1].ResetTicks++;
            Assert(UsageSample.Forecast(points, q).Contains("needs"), "forecast never crosses resets");
            points[1].ResetTicks--;
            points[1].Low = 0;
            Assert(UsageSample.Forecast(points, q).Contains("needs"), "forecast rejects increases");
            points[1].Low = 20;
            points.RemoveAt(1);
            Assert(UsageSample.Forecast(points, q).Contains("needs"), "forecast rejects gaps");
        }

        private void CheckImprovements()
        {
            var a = profiles[0];
            var b = profiles[1];
            string id = b.Id.ToString("N");
            preferences.Groups[id] = "Research";
            preferences.Avatars[id] = 19;
            preferences.Save(store.SettingsPath);
            groupFilter = "research";
            Assert(VisibleProfiles().SequenceEqual(new[] { b }) && AvatarSeed(b) == 19, "group filter and custom avatar");
            preferences.MaskEmails = true;
            ApplyPreferences();
            UpdateOverview();
            Assert(GroupNames().Length == 0 && groupFilter == null && !ActivityName(b.Id).Contains("Office") &&
                !resetSummary.Text.Contains("@"), "privacy masks groups, activity and reset text");
            preferences.MaskEmails = false;
            ApplyPreferences();
            Assert(Condition(a) == "Ready" && Condition(b) == "Ready", "fresh account health");
            Assert(checkStatus.Text.Contains("Next check") && !IsDue(a), "active check label matches scheduler");
            duplicates.Add(b.Id);
            Assert(Condition(b) == "Duplicate" && !NextReset(b).HasValue, "duplicate health excluded from reset");
            duplicates.Remove(b.Id);
            var original = quotas[b.Id];
            var empty = Reading(0);
            empty.Windows.Add(new QuotaWindow { Remaining = 0, IsGeneral = true, Reset = DateTime.Now.AddHours(4) });
            quotas[b.Id] = empty;
            Assert(Condition(b) == "Limited" && NextReset(b) == empty.Windows[1].Reset, "last blocking reset");
            quotas[b.Id] = Quota.Missing("Sign-in required");
            Assert(Condition(b) == "Sign in", "sign-in health");
            quotas[b.Id] = original;
            failures[b.Id] = 1;
            Assert(Condition(b) == "Check failed", "network failure health");
            failures.Clear();
            for (int i = 0; i < 255; i++) Log("Usage", b.Id, "Fixture " + i);
            FlushLog();
            var file = DataPath("activity.dat");
            Assert(activity.Count == 250 && !File.ReadAllText(file).Contains("Fixture"), "protected bounded activity log");
            activity.Clear();
            LoadLog();
            Assert(activity.Count == 250 && activity[0].Detail == "Fixture 254", "activity restored newest first");
            tray.Visible = false;
            Notify("same", "Test", "Check", ToolTipIcon.Info);
            var last = recentAlerts["same"];
            Notify("same", "Test", "Check", ToolTipIcon.Info);
            Assert(recentAlerts["same"] == last, "identical notification suppressed");
            refreshing = true;
            QueueQuotaAlert(a, true);
            QueueQuotaAlert(b, false);
            QueueQuotaAlert(a, true);
            Assert(quotaAlerts.Count == 2, "one pending alert per account");
            refreshing = false;
            SendQuotaAlerts();
            Assert(quotaAlerts.Count == 0 && recentAlerts.Count == 2, "one consolidated notification");
            var area = new System.Drawing.Rectangle(-1280, 0, 1280, 900);
            var fit = FitScreen(new System.Drawing.Rectangle(3000, -900, 2000, 30), area, MinimumSize);
            Assert(area.Contains(fit) && fit.Height >= MinimumSize.Height, "window clamped to visible monitor");
            order = 2;
            SaveLayout();
            order = 0;
            RestoreLayout();
            Assert(order == 2 && Bounds.Width >= MinimumSize.Width, "window and sorting restored");
            order = 0;
            filter.Text = "Filter / sort";
            StartMonitoring();
            offline = true;
            ConnectionChanged(true);
            Assert(!offline && reconnect.Enabled && lastRead.Count == 0, "resume invalidates old quota checks and schedules refresh");
            reconnect.Stop();
            lastRead[a.Id] = lastRead[b.Id] = DateTime.UtcNow;
            UpdateQuotaRows();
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

        private static void CheckRecovery(string root)
        {
            var main = Path.Combine(root, "main");
            var target = Path.Combine(root, "second");
            var outgoing = Path.Combine(root, "default-session");
            Directory.CreateDirectory(main);
            Directory.CreateDirectory(target);
            string source = Path.Combine(main, "auth.json"), incoming = Path.Combine(target, "auth.json");
            File.WriteAllText(source, "original fixture");
            File.WriteAllText(incoming, "incoming fixture");
            var id = Guid.NewGuid();
            var session = new MainSession(root, main, unused => target);
            session.BeginSwitch(id);
            Assert(session.Pending && File.ReadAllText(source) == "incoming fixture", "synthetic switch before commit");
            string index = Path.Combine(root, "main-session.json");
            File.WriteAllText(index, "{");
            Assert(session.Pending, "corrupted journal reads matching checkpoint");
            File.WriteAllText(index + ".writing", "");
            bool guarded = false;
            try { var pending = session.Pending; }
            catch (Exception) { guarded = true; }
            Assert(guarded, "incomplete journal write cannot use older mirror");
            File.Delete(index + ".writing");
            File.Delete(index);
            Assert(session.Pending, "missing primary journal reads mirror");
            File.WriteAllText(incoming, "unexpected fixture");
            bool blocked = false;
            try { session.Recover(); } catch (IOException) { blocked = true; }
            Assert(blocked && session.Pending && File.ReadAllText(incoming) == "unexpected fixture" &&
                File.ReadAllText(source) == "incoming fixture", "recovery preserves conflicting files");
            File.Delete(incoming);
            session.Recover();
            session.Recover();
            Assert(!session.Pending && session.Active == Guid.Empty && File.ReadAllText(source) == "original fixture" &&
                File.ReadAllText(incoming) == "incoming fixture", "idempotent rollback after interrupted launch");
            session.BeginSwitch(id);
            File.Move(source, incoming);
            session.Recover();
            Assert(File.ReadAllText(source) == "original fixture" && !session.Pending, "resume interrupted rollback");
            session.BeginSwitch(id);
            session.Commit();
            Assert(session.Active == id && !session.Pending, "verified synthetic commit");
            session.BeginSwitch(Guid.Empty);
            session.Commit();
            Assert(session.Active == Guid.Empty && File.ReadAllText(source) == "original fixture", "return to original profile");
            File.Delete(source);
            File.Delete(incoming);
            Directory.Delete(outgoing);
            Directory.Delete(main);
            Directory.Delete(target);
        }

        private static void CheckPolicy(DateTime now)
        {
            int falling = UsagePolicy.Trend(Reading(81), Reading(48), 0);
            Assert(UsagePolicy.Next(now, Reading(48), 1, true, false, 0, falling) == now.AddSeconds(30),
                "active quota drop triggers earlier check");
            Assert(UsagePolicy.Next(now, Reading(48), 1, false, false, 0, 3) == now.AddMinutes(15),
                "idle unchanged profiles back off");
            Assert(UsagePolicy.Next(now, Reading(48), 10, true, false, 0, falling) == now.AddMinutes(10),
                "custom interval preserved");
            var weekly = Reading(80);
            weekly.Windows.Add(new QuotaWindow { IsGeneral = true, Remaining = 30, Label = "7-day window" });
            Assert(UsagePolicy.Score(weekly, now) < UsagePolicy.Score(Reading(60), now), "weekly bottleneck");
            var soon = Reading(60);
            soon.Windows[0].Reset = now.AddMinutes(10);
            Assert(UsagePolicy.Score(soon, now) > UsagePolicy.Score(Reading(60), now), "soonest reset bonus");
            var points = new[] { new UsageSample { Hour = UsageSample.HourNow, Low = 0 },
                new UsageSample { Hour = UsageSample.HourNow - 25, Low = 15 } };
            var daily = UsageSample.Series(points, now, false);
            Assert(daily.Count(x => x.HasValue) == 1 && daily.Last() == 0, "distinguish missing and zero quota");
            Assert(UsageSample.Series(points, now, true).Last() == 0, "weekly local calendar");
        }

        private void CheckTray(Profile active)
        {
            BuildTrayMenu();
            var items = trayMenu.Items.OfType<TrayEntry>().Where(row => row.Percent != null).ToArray();
            Assert(tray.ContextMenuStrip == trayMenu && trayMenu.Items[0].Text == "Codex accounts",
                "native tray menu opens with the dashboard command");
            Assert(items.Length == profiles.Count && items[0].Text.Contains("Office"), "tray ordering");
            Assert(items.All(row => row.Width <= Px(320) && row.Height <= Px(24)),
                "compact tray account rows");
            Assert(items.Single(row => row.Checked).Percent == "67%" && items[0].Detail == "Best",
                "current tray row and recommendation");
            Assert(trayMenu.ShowItemToolTips && items.All(row => row.Width == trayMenu.MinimumSize.Width && row.AccessibleName == row.ToolTipText),
                "tray rows fit the menu and expose their full descriptions");
            Assert(tray.Icon == trayRobot && tray.Icon.Width == 16, "pixel tray icon at native size");
            var original = quotas[active.Id];
            quotas[active.Id] = Reading(1);
            UpdateTrayIcon();
            Assert(tray.Icon == trayLow, "low quota robot");
            quotas[active.Id] = Reading(0);
            UpdateTrayIcon();
            Assert(tray.Icon == trayLimit, "depleted quota robot");
            preferences.DynamicIcon = false;
            UpdateTrayIcon();
            Assert(tray.Icon == trayRobot, "static tray icon");
            quotas[active.Id] = original;
            preferences.DynamicIcon = true;
            preferences.MaskEmails = true;
            ApplyPreferences();
            BuildTrayMenu();
            Assert(trayMenu.Items.OfType<TrayEntry>().Where(row => row.Percent != null).All(row =>
                !row.Text.Contains("@") && !row.AccessibleName.Contains("Office") && !row.ToolTipText.Contains("@")),
                "tray privacy covers names, tooltips and accessibility");
            preferences.MaskEmails = false;
            ApplyPreferences();
            BuildTrayMenu();
        }

        private void CheckDashboard()
        {
            var a = profiles[0];
            var b = profiles[1];
            var c = new Profile { Id = Guid.NewGuid(), Name = "Third" };
            profiles.Add(c);
            Reorder(c, a);
            Assert(VisibleProfiles().SequenceEqual(new[] { b, c, a }), "manual order honors pins");
            var saved = Preferences.Load(store.SettingsPath);
            Assert(saved.ManualOrder[0] == c.Id.ToString("N"), "manual sort persisted");
            profiles.Remove(c);
            preferences.ManualOrder.Clear();
            TogglePrivacy();
            Assert(!currentName.Text.Contains("@") && !selectedName.Text.Contains("@") && profiles.All(p => p.Masked),
                "one-click privacy masks accounts");
            TogglePrivacy();
            Assert(!preferences.MaskEmails, "restore visible names");
            for (int i = 0; i < Theme.Names.Length; i++)
            {
                preferences.Palette = i;
                RefreshTheme();
                Assert(BackColor == Theme.Background && accounts.BackColor == Theme.Surface, "palette " + Theme.Names[i]);
            }
            preferences.Palette = 0;
            RefreshTheme();
            using (var view = new MiniDashboard(this, true))
            {
                view.RefreshRows();
                Assert(view.Compact && view.Controls.OfType<ScrollViewport>().Single().Controls.OfType<ListBox>().Single().Items.Count == profiles.Count,
                    "compact dashboard includes all accounts");
            }
            preferences.Hotkey = true;
            ConfigureHotkey();
            Assert(registeredHotkey || status.Text.Contains("in use"), "shortcut registration or conflict warning");
            preferences.Hotkey = false;
            ConfigureHotkey();
            Assert(!registeredHotkey, "shortcut release");
            SwitchDisplay(true);
            ShowPhase("Verifying…");
            Assert(phase > 0 && modeTitle.Text == "Verifying…", "switch progress");
            SwitchDisplay(false);
            Assert(!switching && modeTitle.Text == "Single-window mode", "progress resets");
            var token = quotaReads = new CancellationTokenSource();
            InterruptChecks();
            Assert(token.IsCancellationRequested, "switch preempts quota RPCs");
            token.Dispose();
            quotaReads = null;
        }

        // Exercise the countdown and exclusive open path without launching Codex.
        private sealed class SimulatedProvider : IAccountProvider
        {
            public Quota Source, Target;
            public int Reads, Checks;
            public Guid? Opened;
            public IntPtr Open(Profile selected, Profile[] all, bool single, bool adding, Action<string> report, SwitchRequest request)
            {
                if (!single || adding || request == null) throw new InvalidOperationException();
                request.VerifySource(Source);
                request.VerifyTarget(Target);
                Opened = selected.Id;
                return IntPtr.Zero;
            }
            public Guid? Current(Profile[] profiles) { Interlocked.Increment(ref Checks); return null; }
            public Quota ReadQuota(Profile p, CancellationToken token)
            {
                Interlocked.Increment(ref Reads);
                return p.IsDefault ? Source : Target;
            }
            public void Recover(Profile[] profiles) { throw new NotSupportedException(); }
            public void SignIn(Profile p, CancellationToken token) { throw new NotSupportedException(); }
            public bool HasWindow(Profile p) { return false; }
            public bool ClearCancelledLogin(Profile p) { return false; }
            public int CleanupIdle(Profile[] registered) { return 0; }
            public void CheckRemovable(Profile p) { throw new NotSupportedException(); }
        }

        private MainWindow(ProfileStore store, SimulatedProvider simulated) : this(store)
        {
            provider = simulated;
            tray.Visible = false;
        }

        private static void CheckDesktopRecovery(ProfileStore store)
        {
            var fake = new SimulatedProvider { Source = Reading(45), Target = Reading(87) };
            fake.Target.Email = "other@example.invalid";
            using (var w = new MainWindow(store, fake))
            {
                w.Opacity = 0;
                w.ShowInTaskbar = false;
                w.Show();
                w.StartMonitoring();
                w.refreshTimer.Start();
                w.ConnectionChanged(true);
                w.ConnectionChanged(true);
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                while ((w.reconnect.Enabled || w.refreshing || fake.Reads < 2) && elapsed.ElapsedMilliseconds < 6000)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                Assert(fake.Checks == 1 && fake.Reads == 2 && !w.reconnect.Enabled && !w.refreshing,
                    "repeated wake events produce one refresh pass");
                w.refreshTimer.Stop();
                w.mini = new MiniDashboard(w, true) { Opacity = 0, Location = new System.Drawing.Point(-4000, -4000) };
                w.mini.Show();
                w.SaveLayout();
                w.mini.Close();
                w.mini = null;
                w.RestoreLayout();
                Assert(w.savedLayout.Compact && w.savedLayout.MiniX == -4000, "compact view and position saved");
                w.lastWindowCheck = DateTime.UtcNow;
                w.RestoreCompact();
                Assert(w.MiniVisible && w.mini.Compact && !w.Visible &&
                    System.Windows.Forms.Screen.FromControl(w.mini).WorkingArea.IntersectsWith(w.mini.Bounds),
                    "compact view restored on a visible monitor");
                w.ShowManager();
                w.preferences.Motion = false;
                w.UpdateAnimation();
                w.BeginReveal();
                Assert(!w.animation.Enabled && !w.transition.Enabled, "reduced motion leaves animation timers idle");
                w.SaveLayout();
            }
        }

        private static void CheckAutomaticOpen(ProfileStore store)
        {
            var sim = new SimulatedProvider { Source = Reading(0), Target = Reading(70) };
            sim.Source.HasCredits = false;
            sim.Target.Email = "alternative@example.invalid";
            sim.Target.IncludedAllowed = true;
            using (var form = new MainWindow(store, sim))
            {
                var a = form.profiles[0];
                var b = form.profiles[1];
                form.currentId = a.Id;
                form.preferences.AutoSwitch = true;
                form.singleWindow.Checked = true;
                a.Email = sim.Source.Email;
                b.Email = sim.Target.Email;
                form.quotas[a.Id] = sim.Source;
                form.quotas[b.Id] = sim.Target;
                form.lastRead[a.Id] = form.lastRead[b.Id] = DateTime.UtcNow;
                form.preferences.SwitchAccounts[a.Id.ToString("N")] = SwitchRequest.Identity(sim.Source);
                form.preferences.SwitchAccounts[b.Id.ToString("N")] = SwitchRequest.Identity(sim.Target);
                form.preferences.AutoSwitchDelaySeconds = 60;
                form.ScheduleSwitch();
                Assert(form.switchTimer.Enabled && form.switchAt > DateTime.UtcNow.AddSeconds(58) &&
                    form.modeDescription.Text.Contains("60s"), "maximum switch delay shown immediately");
                form.CancelCountdown();
                Assert(!form.switchTimer.Enabled && !sim.Opened.HasValue, "cancellation stops switch timer");
                form.preferences.AutoSwitchDelaySeconds = 1;
                var started = DateTime.UtcNow;
                form.ScheduleSwitch();
                Assert(form.switchAt >= started.AddSeconds(1) && form.switchAt <= DateTime.UtcNow.AddSeconds(1) &&
                    form.modeDescription.Text.Contains("1s"), "one-second switch delay");
                Assert(form.pendingSwitch != null && form.pendingSwitch.To == b.Id && !sim.Opened.HasValue,
                    "countdown before automatic open");
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while ((!sim.Opened.HasValue || form.busy) && watch.ElapsedMilliseconds < 5000)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                Assert(DateTime.UtcNow >= started.AddSeconds(1) && !form.switchTimer.Enabled &&
                    sim.Opened == b.Id && form.pendingSwitch == null &&
                    form.nextSwitch > DateTime.UtcNow.AddMinutes(4), "simulated auto switch and cooldown");
                Assert(form.activity.Any(row => row.Category == "Timing" && row.Detail.Contains("ms")) &&
                    form.activity.Any(row => row.Detail.Contains("ms total")), "per-phase and total switch times");
                form.singleWindow.Checked = false;
            }
        }

        private void CheckAutoSwitch()
        {
            var a = profiles[0];
            var b = profiles[1];
            var old = quotas[a.Id];
            var target = quotas[b.Id];
            var source = Quota.Missing("Usage unavailable");
            source.Email = old.Email;
            source.Read(new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(
                "{\"ordinaryUsageAllowed\":false,\"rateLimitsByLimitId\":{\"codex\":{\"primary\":{\"usedPercent\":100}," +
                "\"rateLimitReachedType\":\"rate_limit_reached\",\"credits\":{\"hasCredits\":false,\"unlimited\":false,\"balance\":\"0\"}}}}"));
            Assert(SwitchRequest.Exhausted(source) && source.CreditBalance == 0, "confirmed zero credits and depleted window");
            source.HasCredits = null;
            Assert(!SwitchRequest.Exhausted(source), "unknown credit data blocks auto switch");
            source.HasCredits = true;
            Assert(!SwitchRequest.Exhausted(source), "remaining credits block auto switch");
            source.HasCredits = false;
            source.SpendBlocked = true;
            Assert(!SwitchRequest.Exhausted(source), "spend controls block auto switch");
            source.SpendBlocked = false;
            source.Unlimited = true;
            Assert(!SwitchRequest.Exhausted(source), "unlimited credit account stays active");
            source.Unlimited = false;
            source.Windows[0].Reset = DateTime.Now.AddSeconds(-2);
            Assert(!SwitchRequest.Exhausted(source), "expired quota reading rejected");
            source.Windows[0].Reset = DateTime.Now.AddHours(2);
            quotas[a.Id] = source;
            a.Email = old.Email;
            b.Email = target.Email;
            Assert(!AutoEnabled && !Included(a) && !Included(b), "automatic switching defaults off");
            ToggleIncluded(a);
            Assert(PickAlternative(a) == null, "unchecked target excluded");
            ToggleIncluded(b);
            Assert(PickAlternative(a) == null, "missing permission for ordinary usage");
            target.IncludedAllowed = true;
            Assert(PickAlternative(a) == b && Preferences.Load(store.SettingsPath).SwitchAccounts.Count == 2,
                "checked profiles persisted and eligible");
            cached.Add(b.Id);
            Assert(PickAlternative(a) == null, "cached target excluded");
            cached.Remove(b.Id);
            duplicates.Add(b.Id);
            Assert(PickAlternative(a) == null, "duplicate excluded");
            duplicates.Remove(b.Id);
            var request = new SwitchRequest(a.Id, source, b.Id, target);
            request.VerifyTarget(target);
            request.VerifySource(source);
            target.Workspace = "other";
            bool blocked = false;
            try { request.VerifyTarget(target); } catch (InvalidOperationException) { blocked = true; }
            Assert(blocked && !Included(b), "changed workspace revokes permission");
            target.Workspace = null;
            source.CreditBalance = 0.25m;
            blocked = false;
            try { request.VerifySource(source); } catch (InvalidOperationException) { blocked = true; }
            Assert(blocked, "fresh credit balance cancels pending switch");
            source.CreditBalance = 0;
            pendingSwitch = request;
            ToggleIncluded(a);
            Assert(pendingSwitch == null && PickAlternative(a) == null, "unchecking cancels countdown");
            ToggleIncluded(b);
            quotas[a.Id] = old;
            UpdateQuotaRows();
            Assert(AlertLevel(10, 15) < AlertLevel(5, 15) && AlertLevel(5, 15) < AlertLevel(1, 15) &&
                AlertLevel(10, 5) == 0, "escalating warnings respect threshold");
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
            CheckPolicy(now);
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
            CheckForecast();
            CheckPortableBackup(root);
            CheckSettings(root);
            CheckRecovery(root);
            var store = new ProfileStore(root);
            var list = store.Load();
            list.Add(new Profile { Name = "Second", Id = Guid.NewGuid() });
            store.Save(list);
            var simulationRoot = Path.Combine(root, "simulated");
            var simulation = new ProfileStore(simulationRoot);
            simulation.Save(list);
            var resumeRoot = Path.Combine(root, "resume");
            var resume = new ProfileStore(resumeRoot);
            resume.Save(list);
            CheckDesktopRecovery(resume);
            foreach (var file in Directory.GetFiles(resumeRoot)) File.Delete(file);
            Directory.Delete(resumeRoot);
            CheckAutomaticOpen(simulation);
            foreach (var file in Directory.GetFiles(simulationRoot)) File.Delete(file);
            Directory.Delete(simulationRoot);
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
                Assert(form.bestId == b.Id && form.tray.Icon == form.trayRobot, "recommendation and tray icon");
                form.CheckLayout();
                form.CheckScheduling(a, b);
                form.CheckDashboard();
                form.CheckImprovements();
                form.CheckAutoSwitch();
                form.CheckTray(a);
                var entries = form.trayMenu.Items.Cast<ToolStripItem>().ToArray();
                Assert(!entries.OfType<ToolStripMenuItem>().Any(item => item.HasDropDownItems) &&
                    !entries.Skip(1).Where((item, i) => item is ToolStripSeparator && entries[i] is ToolStripSeparator).Any(),
                    "flat tray menu without duplicate separators");
                form.offline = true;
                form.UpdateQuotaRows();
                Assert(form.bestId == null && form.tray.Icon == form.trayIdle, "offline");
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
                Assert(form.GroupName(b) == "Research" && form.AvatarSeed(b) == 19, "group and avatar round trip");
                Assert(form.preferences.Minutes == 1, "one-minute interval round trip");
                Assert(b.DisplayName == "Office" && b.Pinned, "preferences round trip");
                Assert(form.history[b.Id].Single().Low == 92, "protected history round trip");
                Assert(form.cached.Count == 2 && form.Usage(b).Remaining == 92 && form.Usage(b).Windows[0].Reset.Value.Kind == DateTimeKind.Local && form.Usage(b).Windows[0].Reset > DateTime.Now, "cache round trip");
                form.preferences.MaskEmails = true;
                form.ApplyPreferences();
                Assert(b.DisplayName != "Office" && !b.DisplayName.Contains("@"), "masked alias");
                form.AcceptReading(b, Quota.Missing("Sign-in required"));
                Assert(!form.history.ContainsKey(b.Id), "history removed on sign-out");
                Assert(!form.cached.Contains(b.Id) && form.Usage(b).Remaining == null, "clear invalid login");
                File.WriteAllText(form.CachePath, "bad cache");
            }
            using (var form = new MainWindow(store)) Assert(form.cached.Count == 0, "corrupt cache");
            foreach (var file in Directory.GetFiles(root)) File.Delete(file);
            Directory.Delete(root);
        }
    }
}
