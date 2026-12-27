using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.NetworkInformation;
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
        private readonly ActionButton refresh = new ActionButton("Refresh usage", false);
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
        private System.Threading.CancellationTokenSource quotaReads;

        private void InterruptChecks()
        {
            quotaGeneration++;
            if (quotaReads != null) quotaReads.Cancel();
        }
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
            preferences = Preferences.Load(store.SettingsPath);
            Theme.Select(preferences.Palette);
            catalog = ProviderEntry.Catalog(store);
            provider = catalog.First(entry => entry.Service != null).Service;
            profiles = store.Load();
            if (!store.Session.Pending)
            {
                Guid activeId = store.Session.Active;
                var active = profiles.FirstOrDefault(p => p.Id == activeId);
                if (active != null && active.LoginOnly)
                {
                    active.LoginOnly = false;
                    active.AwaitingLogin = false;
                    store.Save(profiles);
                }
            }

            LoadLog();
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
            RestoreLayout();
            accounts.SelectedIndexChanged += delegate { UpdateButtons(); UpdateQuotaDetails(); };
            accounts.MouseDoubleClick += async delegate(object sender, MouseEventArgs args)
            {
                if (!CheckboxHit(accounts, args.Location) && accounts.IndexFromPoint(args.Location) != ListBox.NoMatches) await OpenProfile(SelectedProfile, false);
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
                groupFilter = plan = null;
                search.Clear();
                ApplyFilter();
                var profile = ProfileStore.NewAccount(profiles);
                profile.Masked = preferences.MaskEmails;
                var revised = new List<Profile>(profiles) { profile };
                if (SaveProfiles(revised, profile.Id)) await OpenProfile(profile, true);
            };
            singleWindow.Checked = store.SingleWindow;
            singleWindow.CheckedChanged += SaveWindowMode;
            refresh.Click += async delegate
            {
                if (store.Session.Pending) await TryRecover();
                if (!IsDisposed && !store.Session.Pending) await RefreshQuotas();
            };
            clock.Tick += delegate
            {
                if (!busy && !refreshing && Enabled && Application.OpenForms.Count == (MiniVisible ? 2 : 1) && updateRequested.WaitOne(0))
                {
                    QuitNoGate();
                    return;
                }
                if (!refreshing && !busy) FlushLog();
                if (Visible && WindowState != FormWindowState.Minimized && !resizing && Enabled)
                {
                    UpdateCountdown();
                    UpdateResetLabel();
                    UpdateCheckLabel();
                    AnimateSky();
                }
            };
            Shown += async delegate
            {
                StartMonitoring();
                clock.Start();
                ConfigureHotkey();
                UpdateAnimation();
                CheckForUpdate(false);
                if (!Online() || !string.IsNullOrEmpty(preferences.CodexPath))
                    await Task.Run(() => InstalledApps.Detect());
                if (IsDisposed) return;
                if (store.Session.Pending) await TryRecover();
                if (IsDisposed) return;
                if (!store.Session.Pending) await RefreshQuotas();
                if (!IsDisposed)
                {
                    refreshTimer.Start();
                    RestoreCompact();
                }
            };
            Activated += async delegate
            {
                if (!refreshTimer.Enabled || reconnect.Enabled || busy || refreshing || recoveryDue.HasValue ||
                    DateTime.UtcNow - lastWindowCheck < TimeSpan.FromSeconds(30)) return;
                if (!Online()) return;
                await CheckCurrentWindow(false);
                if (!IsDisposed && profiles.Any(IsDue)) await RefreshQuotas(null, false, true, true);
            };
            refreshTimer.Tick += async delegate
            {
                if (busy || refreshing || resizing || exiting) return;
                if (recoveryDue.HasValue)
                {
                    if (DateTime.UtcNow >= recoveryDue.Value && Enabled) await TryRecover();
                    return;
                }
                CheckForUpdate(false);
                if (reconnect.Enabled) return;
                bool trayOnly = TrayOnly;
                if ((trayOnly && !AutoEnabled && !preferences.DynamicIcon) || !Online()) return;
                bool checkedNow = DateTime.UtcNow - lastWindowCheck >= TimeSpan.FromMinutes(1);
                if (checkedNow) await CheckCurrentWindow(false);
                if (IsDisposed || busy || refreshing) return;
                if (trayOnly && !currentId.HasValue) return;
                if (profiles.Any(p => (!trayOnly || p.Id == currentId || AutoEnabled && Included(p)) && IsDue(p)))
                    await RefreshQuotas(null, false, true, DateTime.UtcNow - lastWindowCheck < TimeSpan.FromSeconds(15), trayOnly);
                else
                {
                    if (AutoEnabled) ScheduleSwitch();
                    var previous = bestId;
                    Recommend();
                    UpdateTrayIcon();
                    if (bestId != previous) UpdateQuotaRows();
                    else if (Visible && WindowState != FormWindowState.Minimized && !resizing) UpdateOverview();
                }
            };

            trayMenu = new ContextMenuStrip
            {
                ShowImageMargin = false, ShowCheckMargin = false, ShowItemToolTips = true,
                Font = smallFont, Renderer = new TrayRenderer()
            };
            foreach (var menu in new[] { filters, accountMenu })
            {
                menu.BackColor = Theme.Raised;
                menu.ForeColor = Theme.Ink;
                menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
            }
            trayMenu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                BuildTrayMenu();
                e.Cancel = false;
            };
            // WinForms opens the context menu on right-click. Other clicks are intentionally ignored.
            tray = new NotifyIcon { Text = "NoGate", ContextMenuStrip = trayMenu };
            UpdateTrayIcon();
            tray.Visible = true;
            ReloadList(Guid.Empty);
            UpdateOverview();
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
            UpdateAutoControl();
            if (mini != null) mini.RefreshRows();
            chartButton.Enabled = !busy && profile != null;
            privacy.Enabled = compact.Enabled = settings.Enabled = !busy;
            open.Enabled = !busy && profile != null;
            add.Enabled = !busy;
            singleWindow.Enabled = !busy;
            refresh.Enabled = !refreshing && !busy;
            if (!refreshing) refresh.Text = recoveryDue.HasValue ? "Retry recovery" : "Refresh usage";
            manage.Visible = profile != null;
            manage.Enabled = !busy && profile != null;
        }

        private DateTime? recoveryDue;
        private int recoveryAttempts;

        private void ExplainRecovery()
        {
            recoveryDue = recoveryAttempts >= 4 ? DateTime.MaxValue : DateTime.UtcNow.AddSeconds(30);
            currentId = null;
            SetCurrentName("Recovery pending");
            status.Text = recoveryAttempts >= 4 ? "Recovery paused. Keep all profiles intact. Quit Codex and retry recovery." :
                "Quit Codex to restore the previous sign-in. NoGate will retry in 30 seconds.";
            UpdateButtons();
            UpdateTrayIcon();
        }

        private async Task TryRecover()
        {
            if (busy || refreshing) return;
            busy = true;
            InterruptChecks();
            UpdateButtons();
            try
            {
                var snapshot = profiles.ToArray();
                await writer.StartNew(() => provider.Recover(snapshot));
                recoveryDue = null;
                recoveryAttempts = 0;
                Log("Recovery", null, "Previous session restored");
                lastRead.Clear();
                status.Text = "Previous sign-in restored. Choose Open Codex when ready.";
                ShowCurrentAccount();
            }
            catch (Exception error)
            {
                recoveryAttempts = error is InvalidOperationException ? recoveryAttempts + 1 : 4;
                ExplainRecovery();
                Log("Warning", null, "Recovery paused · " + error.GetType().Name);
                if (error is System.IO.IOException) status.Text = "Recovery paused. Check the session files before retrying.";
            }
            finally { busy = false; UpdateButtons(); }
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
            if (!singleWindow.Checked && preferences.AutoSwitch) SetAutomatic(false);
            UpdateAutoControl();
            status.Text = "Select an account and click Open Codex to apply this mode.";
        }

        private void ShowCurrentAccount()
        {
            var profile = profiles.FirstOrDefault(p => p.Id == currentId);
            Quota quota;
            if (profile == null) SetCurrentName("No open Codex window");
            else if (quotas.TryGetValue(profile.Id, out quota) && quota.Status == "Sign-in required")
                SetCurrentName("Waiting for sign-in");
            else if (!string.IsNullOrWhiteSpace(profile.Email) || !string.IsNullOrWhiteSpace(profile.Alias)) SetCurrentName(profile.DisplayName, true);
            else if (!quotas.TryGetValue(profile.Id, out quota)) SetCurrentName("Checking account…");
            else SetCurrentName("Email unavailable");
        }

        private bool IsDue(Profile profile) { return DateTime.UtcNow >= NextCheckUtc(profile); }

        private DateTime NextCheckUtc(Profile profile)
        {
            DateTime previous;
            bool waiting = NeedsLoginCheck(profile) && (MiniVisible || Visible && WindowState != FormWindowState.Minimized);
            int count, trend;
            trends.TryGetValue(profile.Id, out trend);
            failures.TryGetValue(profile.Id, out count);
            if (!lastRead.TryGetValue(profile.Id, out previous)) return DateTime.MinValue;
            var q = Usage(profile);
            var next = UsagePolicy.Next(previous, q, preferences.Minutes,
                profile.Id == currentId, waiting, count, preferences.Adaptive ? trend : 0);
            // Keep tracking extra credits while the included quota waits for a reset.
            if (AutoEnabled && profile.Id == currentId && Included(profile) && count == 0 &&
                q != null && q.Remaining == 0 && !q.SpendBlocked)
            {
                var credits = previous.AddMinutes(preferences.Minutes);
                if (credits < next) return credits;
            }
            return next;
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
                if (!IsDisposed && request == windowCheck)
                {
                    currentId = null;
                    CancelCountdown();
                    SetCurrentName("Account unavailable");
                    UpdateQuotaRows();
                }
                return;
            }
            if (IsDisposed || request != windowCheck || busy || recoveryDue.HasValue) return;
            if (currentId == active && !refreshAccount)
            {
                ShowCurrentAccount();
                return;
            }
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
            if (refreshing || busy || recoveryDue.HasValue || IsDisposed) return;
            if (!Online()) { status.Text = "Offline. Usage checks paused."; return; }
            if (store.Session.Pending) { status.Text = "Quit Codex, then click Open Codex to recover."; return; }
            int generation = quotaGeneration;
            quotaReads = new System.Threading.CancellationTokenSource();
            refreshing = true;
            UpdateButtons();
            refresh.Text = "Checking…";
            UpdateQuotaRows();
            try
            {
                if (!windowChecked && !only.HasValue && !includeLogins) await CheckCurrentWindow(false);
                var queue = IsDisposed || busy || generation != quotaGeneration ? new Queue<Profile>() :
                    PendingChecks(only, includeLogins, automatic, activeOnly);
                // Both continuations dequeue on the UI thread. Only RPC calls run concurrently.
                await Task.WhenAll(ReadQuotas(queue, generation), ReadQuotas(queue, generation));
            }
            finally
            {
                quotaReads.Dispose();
                quotaReads = null;
                refreshing = false;
                if (!IsDisposed)
                {
                    if (quotaGeneration == generation || !busy) SaveUsage();
                    if (quotaGeneration == generation) SendQuotaAlerts();
                    else quotaAlerts.Clear();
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
            else if (!IsDisposed && generation == quotaGeneration && AutoEnabled) ScheduleSwitch();
        }

        private Queue<Profile> PendingChecks(Guid? only, bool includeLogins, bool automatic, bool activeOnly)
        {
            IEnumerable<Profile> pending = profiles;
            if (only.HasValue || includeLogins)
                pending = pending.Where(p => p.Id == only || (includeLogins && p.LoginOnly && string.IsNullOrEmpty(p.Email)));
            if (activeOnly) pending = pending.Where(p => p.Id == currentId || AutoEnabled && Included(p));
            if (automatic) pending = pending.Where(IsDue);
            var selected = SelectedProfile;
            return new Queue<Profile>(pending.OrderByDescending(p => p.Id == currentId)
                .ThenByDescending(p => p == selected).ThenByDescending(p => p.LoginOnly));
        }

        private async Task ReadQuotas(Queue<Profile> queue, int generation)
        {
            var token = quotaReads.Token;
            while (queue.Count > 0 && !IsDisposed && !busy && generation == quotaGeneration && Online())
            {
                var profile = queue.Dequeue();
                if (!profiles.Contains(profile)) continue;
                Quota result;
                try
                {
                    result = await readers.StartNew(() => generation == quotaGeneration ? provider.ReadQuota(profile, token) : null);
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
                if (profile.Id == currentId) ShowCurrentAccount();
                // Other results are painted together when the queue drains.
                if (profile == SelectedProfile || profile.Id == currentId || profile.AwaitingLogin)
                    UpdateQuotaRows();
                else if (Visible)
                {
                    int index = accounts.Items.IndexOf(profile);
                    if (index >= 0) accounts.Invalidate(accounts.GetItemRectangle(index));
                }
            }
        }

        private void UpdateQuotaRows()
        {
            Recommend();
            UpdateOverview();
            UpdateTrayIcon();
            accounts.Invalidate();
            if (mini != null) mini.RefreshRows();
            UpdateQuotaDetails();
        }

        private async Task OpenProfile(Profile profile, bool firstLaunch, SwitchRequest request = null)
        {
            if (busy || profile == null || !Enabled || !profiles.Contains(profile)) return;
            if (request == null)
            {
                CancelCountdown();
                nextSwitch = DateTime.UtcNow.AddSeconds(60);
            }
            if (recoveryDue.HasValue)
            {
                if (request != null) return;
                await TryRecover();
                if (IsDisposed || recoveryDue.HasValue) return;
            }
            if (!firstLaunch && duplicates.Contains(profile.Id) && profile.LoginOnly && !store.Session.Pending)
            {
                ShowManager();
                status.Text = "This account and workspace are already saved. Select the original account.";
                return;
            }
            busy = true;
            InterruptChecks();
            SwitchDisplay(true);
            open.Text = "Opening…";
            windowCheck++;
            refreshCurrentAfterward = false;
            pendingLogin = firstLaunch ? (Guid?)profile.Id : null;
            if (!firstLaunch) SetCurrentName("Checking Codex…");
            UpdateButtons();
            bool replace = !firstLaunch && singleWindow.Checked;
            var available = profiles.ToArray();
            status.UseMnemonic = false;
            var timing = new PhaseTimer();
            bool opened = false;
            Log("Switch", profile.Id, request != null ? "Automatic switch requested" : firstLaunch ? "Sign-in requested" : "Open requested");
            status.Text = replace ? "Opening the main Codex window…" : "Opening " + profile.DisplayName + "…";
            try
            {
                int generation = quotaGeneration;
                IProgress<string> progress = new Progress<string>(message =>
                {
                    if (generation == quotaGeneration) ShowPhase(message);
                });
                IntPtr handle = await writer.StartNew(() =>
                {
                    timing.Next("Finding installation");
                    return provider.Open(profile, available, replace, firstLaunch, message =>
                    {
                        timing.Next(message);
                        progress.Report(message);
                    }, request);
                });
                opened = true;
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
                if (request != null)
                {
                    status.Text = "Switched to " + profile.DisplayName + ". Review your chat and resume any interrupted task manually.";
                    tray.ShowBalloonTip(6000, "Codex account switched", status.Text, ToolTipIcon.Info);
                    if (accounts.Items.Contains(profile)) accounts.SelectedItem = profile;
                }
                if (firstLaunch)
                    tray.ShowBalloonTip(3000, "Sign in to Codex", status.Text, ToolTipIcon.Info);
            }
            catch (Exception error)
            {
                if (IsDisposed) return;
                string cause = error is TimeoutException ? "Timed out" :
                    error.Message.IndexOf("active", StringComparison.OrdinalIgnoreCase) >= 0 ? "Active task or session" :
                    error.Message.IndexOf("sign in", StringComparison.OrdinalIgnoreCase) >= 0 ? "Sign-in required" :
                    error.Message.IndexOf("quota", StringComparison.OrdinalIgnoreCase) >= 0 ? "Quota changed" : error.GetType().Name;
                Log("Warning", profile.Id, "Open stopped · " + cause);
                if (request == null) ShowManager();
                status.Text = error is InvalidOperationException || error is TimeoutException ? error.Message :
                    "Could not open this profile. Check Codex and retry.";
                hints.SetToolTip(status, status.Text);
                Notify("switch-failed-" + profile.Id, "Account switch stopped", status.Text, ToolTipIcon.Warning);
            }
            finally
            {
                timing.Next("");
                foreach (string time in timing.Times) Log("Timing", profile.Id, time);
                Log("Switch", profile.Id, (opened ? "Opened" : "Stopped") + " · " + timing.Milliseconds + " ms total");
                busy = false;
                if (!IsDisposed) { SwitchDisplay(false); open.Text = "Open Codex"; UpdateButtons(); }
            }
            if (!IsDisposed)
            {
                if (store.Session.Pending) ExplainRecovery();
                else await CheckCurrentWindow(true);
            }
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
                preferences.Groups.Remove(key);
                preferences.Avatars.Remove(key);
                preferences.Aliases.Remove(key);
                preferences.Pins.Remove(key);
                preferences.ManualOrder.Remove(key);
                preferences.SwitchAccounts.Remove(key);
                try { preferences.Save(store.SettingsPath); }
                catch (Exception) { status.Text = "Could not clear saved alias."; }
                ForgetReading(removed);
            }
            profiles = revised;
            if (groupFilter != null && !profiles.Any(p => GroupName(p) == groupFilter))
            {
                groupFilter = null;
                filter.Text = "Filter / sort";
            }
            UpdateOverview();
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
            if (mini != null) mini.Close();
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
            if (!args.Cancel && listening) SaveLayout();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (listening) NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
                listening = false;
                reconnect.Dispose();
                InterruptChecks();
                sessions.Complete();
                filters.Dispose();
                FlushLog();
                clock.Dispose();
                switchTimer.Dispose();
                updateRequested.Dispose();
                refreshTimer.Dispose();
                tray.Dispose();
                trayIdle.Dispose();
                trayRobot.Dispose();
                trayLimit.Dispose();
                trayLow.Dispose();
                if (mini != null) mini.Close();
                transition.Dispose();
                animation.Dispose();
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
