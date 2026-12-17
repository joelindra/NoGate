using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed partial class MainWindow : Form
    {
        private readonly ProfileStore store;
        private readonly ProviderEntry[] catalog;
        private readonly IAccountProvider provider;
        private readonly NotifyIcon tray;
        private readonly Icon brandIcon;
        private readonly ContextMenuStrip trayMenu;
        private readonly ToggleControl singleWindow = new ToggleControl();
        private readonly Dictionary<Guid, Quota> quotas = new Dictionary<Guid, Quota>();
        private readonly Label status = new Label();
        private readonly Button open = new ActionButton("Open Codex", true);
        private readonly Button add = new ActionButton("+ Add account", false);
        private readonly Button refresh = new ActionButton("Refresh usage", false);
        private readonly Timer refreshTimer = new Timer { Interval = 10000 };
        private List<Profile> profiles;
        private Guid? currentId;
        private Guid? pendingLogin;
        private DateTime lastWindowCheck;
        private readonly Dictionary<Guid, DateTime> lastRead = new Dictionary<Guid, DateTime>();
        private int windowCheck;
        // Two independent homes may read together. Session changes get exclusive access.
        private readonly ConcurrentExclusiveSchedulerPair sessions =
            new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 2);
        private readonly TaskFactory readers;
        private readonly TaskFactory writer;
        private volatile int quotaGeneration;
        private bool busy;
        private bool refreshing;
        private bool refreshCurrentAfterward;
        private bool exiting;
        private readonly System.Threading.EventWaitHandle updateRequested =
            new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset,
                @"Local\NoGate.Update." + System.Diagnostics.Process.GetCurrentProcess().Id);

        private static TaskFactory SessionTasks(TaskScheduler scheduler)
        {
            // Keep nested I/O continuations on the pool, outside our session scheduler.
            return new TaskFactory(System.Threading.CancellationToken.None, TaskCreationOptions.HideScheduler,
                TaskContinuationOptions.None, scheduler);
        }

        public MainWindow(ProfileStore store)
        {
            this.store = store;
            readers = SessionTasks(sessions.ConcurrentScheduler);
            writer = SessionTasks(sessions.ExclusiveScheduler);
            catalog = ProviderEntry.Catalog(store);
            provider = catalog.First(entry => entry.Service != null).Service;
            preferences = Preferences.Load(store.SettingsPath);
            profiles = store.Load();
            if (!store.Session.Pending)
            {
                var active = profiles.FirstOrDefault(p => p.Id == store.Session.Active);
                if (active != null && active.LoginOnly)
                {
                    active.LoginOnly = false;
                    active.AwaitingLogin = false;
                    store.Save(profiles);
                }
            }

            LoadUsage();
            UpdateDuplicates();
            ApplyPreferences();
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape && signingIn != null) signingIn.Cancel();
            };
            Text = "NoGate";
            brandIcon = Theme.CreateIcon();
            Icon = brandIcon;
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(956, 665);
            MinimumSize = new Size(820, 608);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Background;
            ForeColor = Theme.Ink;

            BuildLayout();
            accounts.SelectedIndexChanged += delegate { UpdateButtons(); UpdateQuotaDetails(); };
            accounts.MouseDoubleClick += async delegate(object sender, MouseEventArgs args)
            {
                if (accounts.IndexFromPoint(args.Location) != ListBox.NoMatches) await OpenProfile(SelectedProfile, false);
            };
            accounts.KeyDown += async delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                await OpenProfile(SelectedProfile, false);
            };

            open.Click += async delegate { await OpenProfile(SelectedProfile, false); };
            add.Click += async delegate
            {
                if (store.Session.Pending)
                {
                    status.Text = "Recover the previous switch before adding an account.";
                    return;
                }
                plan = null;
                search.Clear();
                ApplyFilter();
                var profile = ProfileStore.NewAccount(profiles);
                profile.Masked = preferences.MaskEmails;
                var revised = new List<Profile>(profiles) { profile };
                if (SaveProfiles(revised, profile.Id)) await OpenProfile(profile, true);
            };
            singleWindow.Checked = store.SingleWindow;
            singleWindow.CheckedChanged += SaveWindowMode;
            refresh.Click += async delegate { await RefreshQuotas(); };
            clock.Tick += delegate
            {
                if (!busy && !refreshing && Enabled && Application.OpenForms.Count == 1 && updateRequested.WaitOne(0))
                {
                    QuitNoGate();
                    return;
                }
                if (Visible && WindowState != FormWindowState.Minimized && !resizing) UpdateCountdown();
            };
            Shown += async delegate
            {
                clock.Start();
                CheckForUpdate(false);
                if (!Online() || !string.IsNullOrEmpty(preferences.CodexPath))
                    await Task.Run(() => InstalledApps.Detect());
                if (IsDisposed) return;
                if (store.Session.Pending)
                {
                    busy = true;
                    UpdateButtons();
                    try
                    {
                        var snapshot = profiles.ToArray();
                        await writer.StartNew(() => provider.Recover(snapshot));
                        status.Text = "Previous account restored after an interrupted switch.";
                    }
                    catch (Exception error) { status.Text = error.Message; }
                    finally { busy = false; UpdateButtons(); }
                }
                await RefreshQuotas();
                if (!IsDisposed) refreshTimer.Start();
            };
            Activated += async delegate
            {
                if (!refreshTimer.Enabled || busy || refreshing ||
                    DateTime.UtcNow - lastWindowCheck < TimeSpan.FromSeconds(30)) return;
                if (!Online()) return;
                await CheckCurrentWindow(false);
                if (!IsDisposed && profiles.Any(IsDue)) await RefreshQuotas(null, false, true, true);
            };
            refreshTimer.Tick += async delegate
            {
                if (busy || refreshing || resizing) return;
                CheckForUpdate(false);
                bool trayOnly = !preferences.Alerts && !preferences.ResetAlerts &&
                    (!Visible || WindowState == FormWindowState.Minimized);
                if ((trayOnly && !preferences.DynamicIcon) || !Online()) return;
                if (trayOnly && !currentId.HasValue && DateTime.UtcNow - lastWindowCheck >= TimeSpan.FromMinutes(1))
                    await CheckCurrentWindow(false);
                if (IsDisposed || busy || refreshing) return;
                if (profiles.Any(p => (!trayOnly || p.Id == currentId) && IsDue(p)))
                    await RefreshQuotas(null, false, true, false, trayOnly);
                else
                {
                    var previous = bestId;
                    Recommend();
                    UpdateTrayIcon();
                    if (bestId != previous) UpdateQuotaRows();
                }
            };

            trayMenu = new ContextMenuStrip();
            foreach (var menu in new[] { trayMenu, filters, accountMenu, quickMenu })
            {
                menu.BackColor = Theme.Raised;
                menu.ForeColor = Theme.Ink;
                menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
            }
            trayMenu.Opening += delegate { BuildTrayMenu(); };
            tray = new NotifyIcon { Text = "NoGate · AI account manager", Icon = Icon, ContextMenuStrip = trayMenu, Visible = true };
            tray.DoubleClick += delegate { quickMenu.Close(); ShowManager(); };
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && !busy && Enabled) ShowQuickSwitch();
            };
            ReloadList(Guid.Empty);
            ActiveControl = accounts;
        }

        private Profile SelectedProfile { get { return accounts.SelectedItem as Profile; } }

        private void ReloadList(Guid selected)
        {
            accounts.BeginUpdate();
            accounts.Items.Clear();
            var rows = VisibleProfiles();
            accounts.Items.AddRange(rows);
            int index = Array.FindIndex(rows, profile => profile.Id == selected);
            accounts.SelectedIndex = rows.Length == 0 ? -1 : Math.Max(0, index);
            accounts.EndUpdate();
            accountCard.Invalidate(new Rectangle(0, 0, accountCard.Width, Px(60)));
            accountScroll.SetExtent(accounts.Items.Count * accounts.ItemHeight, false);
            RevealAccount();

            UpdateButtons();
            UpdateQuotaDetails();
        }

        private void UpdateButtons()
        {
            var profile = SelectedProfile;
            open.Enabled = !busy && profile != null;
            add.Enabled = !busy;
            singleWindow.Enabled = !busy;
            refresh.Enabled = !refreshing && !busy;
            manage.Visible = profile != null;
            manage.Enabled = !busy && profile != null;
        }

        private void SaveWindowMode(object sender, EventArgs args)
        {
            try { store.SingleWindow = singleWindow.Checked; }
            catch (Exception error)
            {
                singleWindow.CheckedChanged -= SaveWindowMode;
                singleWindow.Checked = !singleWindow.Checked;
                singleWindow.CheckedChanged += SaveWindowMode;
                MessageBox.Show(this, error.Message, "NoGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            status.Text = "Select an account and click Open Codex to apply this mode.";
        }

        private void ShowCurrentAccount()
        {
            var profile = profiles.FirstOrDefault(p => p.Id == currentId);
            Quota quota;
            if (profile == null) currentName.Text = "No open Codex window";
            else if (quotas.TryGetValue(profile.Id, out quota) && quota.Status == "Sign-in required")
                currentName.Text = "Waiting for sign-in";
            else if (!string.IsNullOrWhiteSpace(profile.Email) || !string.IsNullOrWhiteSpace(profile.Alias)) currentName.Text = profile.DisplayName;
            else if (!quotas.TryGetValue(profile.Id, out quota)) currentName.Text = "Checking account…";
            else currentName.Text = "Email unavailable";
            hints.SetToolTip(currentName, currentName.Text);
        }

        private bool IsDue(Profile profile)
        {
            DateTime previous;
            bool waiting = NeedsLoginCheck(profile) && Visible && WindowState != FormWindowState.Minimized;
            int count;
            failures.TryGetValue(profile.Id, out count);
            return !lastRead.TryGetValue(profile.Id, out previous) ||
                DateTime.UtcNow >= UsagePolicy.Next(previous, Usage(profile), preferences.Minutes,
                    profile.Id == currentId, waiting, count);
        }

        private bool NeedsLoginCheck(Profile profile)
        {
            Quota quota;
            return (profile.AwaitingLogin || profile.Id == pendingLogin) &&
                (!quotas.TryGetValue(profile.Id, out quota) || quota.Status == "Sign-in required");
        }

        private async Task CheckCurrentWindow(bool refreshAccount)
        {
            lastWindowCheck = DateTime.UtcNow;
            int request = ++windowCheck;
            var registered = profiles.Where(p => !p.LoginOnly).ToArray();
            Guid? active;
            try { active = await readers.StartNew(() => provider.Current(registered)); }
            catch (Exception)
            {
                if (!IsDisposed && request == windowCheck) currentName.Text = "Account unavailable";
                return;
            }
            if (IsDisposed || request != windowCheck || busy) return;
            currentId = active;
            UpdateDuplicates();
            UpdateQuotaRows();
            ShowCurrentAccount();
            if (!refreshAccount || (!active.HasValue && !profiles.Any(NeedsLoginCheck))) return;
            if (refreshing) refreshCurrentAfterward = true;
            else await RefreshQuotas(active, true);
        }

        private async Task RefreshQuotas(Guid? only = null, bool includeLogins = false, bool automatic = false, bool windowChecked = false, bool activeOnly = false)
        {
            if (refreshing || busy) return;
            if (!Online()) { status.Text = "Offline. Usage checks paused."; return; }
            if (store.Session.Pending) { status.Text = "Quit Codex, then click Open Codex to recover."; return; }
            int generation = quotaGeneration;
            refreshing = true;
            UpdateButtons();
            refresh.Text = "Checking…";
            UpdateQuotaRows();
            try
            {
                if (!windowChecked && !only.HasValue && !includeLogins) await CheckCurrentWindow(false);
                if (IsDisposed || busy || generation != quotaGeneration) return;
                var queue = PendingChecks(only, includeLogins, automatic, activeOnly);
                // Both continuations dequeue on the UI thread. Only RPC calls run concurrently.
                await Task.WhenAll(ReadQuotas(queue, generation), ReadQuotas(queue, generation));
            }
            finally
            {
                refreshing = false;
                if (!IsDisposed)
                {
                    SaveUsage();
                    if (status.Text == "Connected. Checking usage…") status.Text = "";
                    if (order != 0 || plan != null || search.TextLength > 0) ApplyFilter();
                    refresh.Text = "Refresh usage";
                    UpdateButtons();
                    UpdateQuotaRows();
                }
            }
            if (refreshCurrentAfterward && !IsDisposed && !busy)
            {
                refreshCurrentAfterward = false;
                await RefreshQuotas(currentId, true);
            }
        }

        private Queue<Profile> PendingChecks(Guid? only, bool includeLogins, bool automatic, bool activeOnly)
        {
            IEnumerable<Profile> pending = profiles;
            if (only.HasValue || includeLogins)
                pending = pending.Where(p => p.Id == only || (includeLogins && p.LoginOnly && string.IsNullOrEmpty(p.Email)));
            if (activeOnly) pending = pending.Where(p => p.Id == currentId);
            if (automatic) pending = pending.Where(IsDue);
            var selected = SelectedProfile;
            return new Queue<Profile>(pending.OrderByDescending(p => p.Id == currentId)
                .ThenByDescending(p => p == selected).ThenByDescending(p => p.LoginOnly));
        }

        private async Task ReadQuotas(Queue<Profile> queue, int generation)
        {
            while (queue.Count > 0 && !IsDisposed && !busy && generation == quotaGeneration && Online())
            {
                var profile = queue.Dequeue();
                if (!profiles.Contains(profile)) continue;
                Quota result;
                try
                {
                    result = await readers.StartNew(() => generation == quotaGeneration ? provider.ReadQuota(profile) : null);
                }
                catch (Exception error)
                {
                    result = Quota.Missing(CodexService.RequiresLogin(error) ? "Sign-in required" : "Usage unavailable");
                }
                if (IsDisposed || busy || generation != quotaGeneration) return;
                if (!profiles.Contains(profile)) continue;
                lastRead[profile.Id] = DateTime.UtcNow;
                if (profile.AwaitingLogin && result.Status == "Sign-in required" && await CleanupCancelled(profile, generation)) continue;
                if (busy || IsDisposed || generation != quotaGeneration) return;
                if (!profiles.Contains(profile)) continue;
                if (!string.IsNullOrEmpty(result.Email) && profile.AwaitingLogin)
                {
                    profile.AwaitingLogin = false;
                    try { store.Save(profiles); }
                    catch (Exception) { profile.AwaitingLogin = true; status.Text = "Could not save sign-in status."; }
                }
                if (result.Status != "Sign-in required") closedSince.Remove(profile.Id);
                if (profile.Email != result.Email && result.Email != null) notified.Remove(profile.Id);
                if (result.Email != null || result.Status == "Sign-in required") profile.Email = result.Email;
                if (profile.Id == pendingLogin && !string.IsNullOrWhiteSpace(result.Email) && result.Status != "Sign-in required")
                {
                    pendingLogin = null;
                    status.Text = "Signed in as " + profile.DisplayName + ". Choose Open Codex to use this account.";
                }
                AcceptReading(profile, result);
                if (duplicates.Contains(profile.Id) && profile.LoginOnly)
                    status.Text = "Duplicate sign-in detected. Use the existing account or remove the extra shortcut.";
                ShowCurrentAccount();
                UpdateQuotaRows();
            }
        }

        private void UpdateQuotaRows()
        {
            Recommend();
            UpdateTrayIcon();
            accounts.Invalidate();
            UpdateQuotaDetails();
        }

        private void BuildTrayMenu()
        {
            while (trayMenu.Items.Count > 0) trayMenu.Items[0].Dispose();
            AddAccounts(trayMenu);
            trayMenu.Items.Add(new ToolStripSeparator());
            var apps = InstalledApps.Current ?? new InstalledApps();
            string gemini = string.IsNullOrEmpty(preferences.GeminiPath) ? apps.Gemini : preferences.GeminiPath;
            if (!string.IsNullOrEmpty(gemini))
            {
                AddShortcut("Gemini", gemini);
                trayMenu.Items.Add(new ToolStripSeparator());
            }
            trayMenu.Items.Add("Codex accounts", null, delegate { ShowManager(); });
            trayMenu.Items.Add("Close idle profile processes", null, async delegate { await CleanupIdle(); }).Enabled = !busy;
            trayMenu.Items.Add("Settings", null, delegate { EditPreferences(); }).Enabled = !busy;
            trayMenu.Items.Add(updateLabel, null, delegate { CheckForUpdate(true); }).Enabled = !busy && !checkingUpdate && Enabled;
            var quit = trayMenu.Items.Add("Quit NoGate", null, delegate { QuitNoGate(); });
            quit.Enabled = !busy;
        }

        private async Task OpenProfile(Profile profile, bool firstLaunch)
        {
            if (busy || profile == null || !Enabled) return;
            if (!firstLaunch && duplicates.Contains(profile.Id) && profile.LoginOnly && !store.Session.Pending)
            {
                ShowManager();
                status.Text = "This account and workspace are already saved. Select the original account.";
                return;
            }
            busy = true;
            quotaGeneration++;
            open.Text = "Opening…";
            windowCheck++;
            refreshCurrentAfterward = false;
            pendingLogin = firstLaunch ? (Guid?)profile.Id : null;
            if (!firstLaunch) currentName.Text = "Checking Codex…";
            UpdateButtons();
            bool replace = !firstLaunch && singleWindow.Checked;
            var available = profiles.ToArray();
            status.UseMnemonic = false;
            status.Text = replace ? "Opening the main Codex window…" : "Opening " + profile.DisplayName + "…";
            try
            {
                IProgress<string> progress = new Progress<string>(message => { if (!IsDisposed && busy) status.Text = message; });
                IntPtr handle = await writer.StartNew(() =>
                    provider.Open(profile, available, replace, firstLaunch, progress.Report));
                if (IsDisposed) return;
                if (!firstLaunch && profile.LoginOnly)
                {
                    profile.LoginOnly = false;
                    profile.AwaitingLogin = false;
                    try { store.Save(profiles); }
                    catch (Exception)
                    {
                        CodexLauncher.Focus(handle);
                        status.Text = "Codex opened. NoGate could not save the account status.";
                        return;
                    }
                }
                CodexLauncher.Focus(handle);
                status.Text = firstLaunch ? "Sign in using the separate window, then choose Open Codex." :
                    profile.DisplayName + (replace ? " is open in the main window." : " is open.");
                if (firstLaunch)
                    tray.ShowBalloonTip(3000, "Sign in to Codex", status.Text, ToolTipIcon.Info);
            }
            catch (Exception error)
            {
                if (IsDisposed) return;
                ShowManager();
                status.Text = error is InvalidOperationException || error is TimeoutException ? error.Message :
                    "Could not open this profile. Check Codex and retry.";
                hints.SetToolTip(status, status.Text);
                tray.ShowBalloonTip(5000, "Account switch stopped", status.Text, ToolTipIcon.Warning);
            }
            finally
            {
                busy = false;
                if (!IsDisposed) { open.Text = "Open Codex"; UpdateButtons(); }
            }
            if (!IsDisposed) await CheckCurrentWindow(true);
        }

        private void RemoveSelected()
        {
            var profile = SelectedProfile;
            if (busy || profile == null || profile.IsDefault) return;
            if (store.Session.Pending || store.Session.Active == profile.Id)
            {
                MessageBox.Show(this, "Open the default account before removing this shortcut.", "NoGate");
                return;
            }
            var answer = MessageBox.Show(this,
                "Remove the shortcut for \"" + profile.DisplayName + "\"? Local session data will be kept. " +
                "To end the session, sign out from the Codex account menu before removing the shortcut.",
                "Remove account shortcut", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK) return;
            var revised = new List<Profile>(profiles);
            revised.Remove(profile);
            if (SaveProfiles(revised, Guid.Empty)) status.Text = "Account shortcut removed.";
        }

        private bool SaveProfiles(List<Profile> revised, Guid selected)
        {
            try { store.Save(revised); }
            catch (Exception error)
            {
                MessageBox.Show(this, "Could not save the account. " + error.Message, "NoGate",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            foreach (var removed in profiles.Except(revised))
            {
                string key = removed.Id.ToString("N");
                preferences.Aliases.Remove(key);
                preferences.Pins.Remove(key);
                try { preferences.Save(store.SettingsPath); }
                catch (Exception) { status.Text = "Could not clear saved alias."; }
                ForgetReading(removed);
            }
            profiles = revised;
            UpdateDuplicates();
            Recommend();
            ReloadList(selected);
            ShowCurrentAccount();
            return true;
        }

        private void QuitNoGate()
        {
            exiting = true;
            Close();
        }

        private void ShowManager()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs args)
        {
            if (busy && args.CloseReason == CloseReason.UserClosing && signingIn != null) signingIn.Cancel();
            if (!exiting && args.CloseReason == CloseReason.UserClosing)
            {
                args.Cancel = true;
                Hide();
            }
            base.OnFormClosing(args);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                quotaGeneration++;
                sessions.Complete();
                filters.Dispose();
                clock.Dispose();
                updateRequested.Dispose();
                refreshTimer.Dispose();
                tray.Dispose();
                quickMenu.Dispose();
                if (quotaIcon != null) quotaIcon.Dispose();
                trayMenu.Dispose();
                accountMenu.Dispose();
                hints.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                headingFont.Dispose();
                labelFont.Dispose();
                smallFont.Dispose();
                if (skyline != null) skyline.Dispose();
                brandIcon.Dispose();
            }
        }
    }
}
