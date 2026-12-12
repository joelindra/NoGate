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
        private readonly Timer refreshTimer = new Timer { Interval = 60000 };
        private List<Profile> profiles;
        private Guid? currentId;
        private Guid? pendingLogin;
        private DateTime lastWindowCheck;
        private readonly Dictionary<Guid, DateTime> lastRead = new Dictionary<Guid, DateTime>();
        private int windowCheck;
        private bool busy;
        private bool refreshing;
        private bool refreshCurrentAfterward;
        private bool exiting;
        private readonly System.Threading.EventWaitHandle updateRequested =
            new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset,
                @"Local\NoGate.Update." + System.Diagnostics.Process.GetCurrentProcess().Id);

        public MainWindow(ProfileStore store)
        {
            this.store = store;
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
                if (Visible) UpdateCountdown();
            };
            Shown += async delegate
            {
                clock.Start();
                if (!string.IsNullOrEmpty(preferences.CodexPath))
                    await Task.Run(() => InstalledApps.Detect());
                if (IsDisposed) return;
                if (store.Session.Pending)
                {
                    busy = true;
                    UpdateButtons();
                    try
                    {
                        var snapshot = profiles.ToArray();
                        await Task.Run(() => provider.Recover(snapshot));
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
                await CheckCurrentWindow(false);
                if (!IsDisposed && currentId.HasValue && profiles.Any(p => p.Id == currentId && IsDue(p)))
                    await RefreshQuotas(currentId, false, true);
            };
            refreshTimer.Tick += async delegate
            {
                if (busy || refreshing || (!preferences.Alerts && (!Visible || WindowState == FormWindowState.Minimized))) return;
                if (profiles.Any(IsDue)) await RefreshQuotas(null, false, true);
            };

            trayMenu = new ContextMenuStrip();
            foreach (var menu in new[] { trayMenu, filters, accountMenu })
            {
                menu.BackColor = Theme.Raised;
                menu.ForeColor = Theme.Ink;
                menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
            }
            trayMenu.Opening += delegate { BuildTrayMenu(); };
            tray = new NotifyIcon { Text = "NoGate · AI account manager", Icon = Icon, ContextMenuStrip = trayMenu, Visible = true };
            tray.DoubleClick += delegate { ShowManager(); };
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
            else if (!string.IsNullOrWhiteSpace(profile.Email)) currentName.Text = profile.DisplayName;
            else if (!quotas.TryGetValue(profile.Id, out quota)) currentName.Text = "Checking account…";
            else currentName.Text = "Email unavailable";
            hints.SetToolTip(currentName, currentName.Text);
        }

        private bool IsDue(Profile profile)
        {
            DateTime previous;
            bool waiting = NeedsLoginCheck(profile) && Visible && WindowState != FormWindowState.Minimized;
            return !lastRead.TryGetValue(profile.Id, out previous) ||
                DateTime.UtcNow - previous >= TimeSpan.FromMinutes(waiting ? 1 : preferences.Minutes);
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
            try { active = await Task.Run(() => provider.Current(registered)); }
            catch (Exception)
            {
                if (!IsDisposed && request == windowCheck) currentName.Text = "Account unavailable";
                return;
            }
            if (IsDisposed || request != windowCheck || busy) return;
            currentId = active;
            UpdateDuplicates();
            ShowCurrentAccount();
            if (!refreshAccount || (!active.HasValue && !profiles.Any(NeedsLoginCheck))) return;
            if (refreshing) refreshCurrentAfterward = true;
            else await RefreshQuotas(active, true);
        }

        private async Task RefreshQuotas(Guid? only = null, bool includeLogins = false, bool automatic = false)
        {
            if (refreshing || busy) return;
            if (store.Session.Pending) { status.Text = "Quit Codex, then click Open Codex to recover."; return; }
            refreshing = true;
            UpdateButtons();
            refresh.Text = "Checking…";
            UpdateQuotaRows();
            try
            {
                if (!only.HasValue && !includeLogins) await CheckCurrentWindow(false);
                if (IsDisposed || busy) return;
                foreach (var profile in profiles.Where(p => (!only.HasValue && !includeLogins) ||
                    p.Id == only || (includeLogins && p.LoginOnly && string.IsNullOrEmpty(p.Email)))
                    .OrderByDescending(p => p.LoginOnly).ToArray())
                {
                    if (automatic && !IsDue(profile)) continue;
                    lastRead[profile.Id] = DateTime.UtcNow;
                    Quota result;
                    try { result = await Task.Run(delegate { lock (store.Session) return provider.ReadQuota(profile); }); }
                    catch (Exception error) { result = Quota.Missing(CodexService.RequiresLogin(error) ? "Sign-in required" : "Usage unavailable"); }
                    if (IsDisposed || busy) return;
                    if (!profiles.Exists(entry => entry.Id == profile.Id)) continue;
                    if (profile.AwaitingLogin && result.Status == "Sign-in required" && await CleanupCancelled(profile)) continue;
                    if (busy || IsDisposed) return;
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
                    quotas[profile.Id] = result;
                    UpdateDuplicates();
                    CheckAlert(profile, result);
                    if (duplicates.Contains(profile.Id) && profile.LoginOnly)
                        status.Text = "Duplicate sign-in detected. Use the existing account or remove the extra shortcut.";
                    ShowCurrentAccount();
                    UpdateQuotaRows();
                }
            }
            finally
            {
                refreshing = false;
                if (!IsDisposed)
                {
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

        private void UpdateQuotaRows()
        {
            accounts.Invalidate();
            UpdateQuotaDetails();
        }

        private void BuildTrayMenu()
        {
            while (trayMenu.Items.Count > 0) trayMenu.Items[0].Dispose();
            foreach (var profile in profiles)
            {
                var item = new ToolStripMenuItem(profile.DisplayName.Replace("&", "&&")) { Enabled = !busy };
                item.Click += async delegate { await OpenProfile(profile, false); };
                trayMenu.Items.Add(item);
            }
            trayMenu.Items.Add(new ToolStripSeparator());
            var apps = InstalledApps.Current ?? new InstalledApps();
            AddShortcut("Gemini", string.IsNullOrEmpty(preferences.GeminiPath) ? apps.Gemini : preferences.GeminiPath);
            AddShortcut("Claude", string.IsNullOrEmpty(preferences.ClaudePath) ? apps.Claude : preferences.ClaudePath);
            trayMenu.Items.Add("Manage accounts", null, delegate { ShowManager(); });
            trayMenu.Items.Add("Close idle profile processes", null, async delegate { await CleanupIdle(); }).Enabled = !busy;
            trayMenu.Items.Add("Settings", null, delegate { EditPreferences(); }).Enabled = !busy;
            var quit = trayMenu.Items.Add("Quit NoGate", null, delegate { QuitNoGate(); });
            quit.Enabled = !busy;
        }

        private async Task OpenProfile(Profile profile, bool firstLaunch)
        {
            if (busy || profile == null) return;
            if (!firstLaunch && duplicates.Contains(profile.Id) && profile.LoginOnly && !store.Session.Pending)
            {
                ShowManager();
                status.Text = "This account and workspace are already saved. Select the original account.";
                return;
            }
            busy = true;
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
                IntPtr handle = await Task.Run(delegate
                {
                    lock (store.Session)
                    {
                        return provider.Open(profile, available, replace, firstLaunch, progress.Report);
                    }
                });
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
                if (!IsDisposed) UpdateButtons();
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
            profiles = revised;
            foreach (var id in quotas.Keys.Where(id => !profiles.Any(p => p.Id == id)).ToArray())
            {
                quotas.Remove(id);
                notified.Remove(id);
                closedSince.Remove(id);
            }
            UpdateDuplicates();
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
                filters.Dispose();
                clock.Dispose();
                updateRequested.Dispose();
                refreshTimer.Dispose();
                tray.Dispose();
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
                numberFont.Dispose();
                brandFont.Dispose();
                brandIcon.Dispose();
            }
        }
    }
}
