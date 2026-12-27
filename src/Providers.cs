using System;
using System.Drawing;
using System.IO;
using System.Threading;

namespace NoGate
{
    internal interface IAccountProvider
    {
        Quota ReadQuota(Profile profile, CancellationToken token);
        Guid? Current(Profile[] profiles);
        IntPtr Open(Profile selected, Profile[] profiles, bool single, bool adding, Action<string> report, SwitchRequest request);
        void Recover(Profile[] profiles);
        void SignIn(Profile profile, CancellationToken cancellation);
        bool HasWindow(Profile profile);
        bool ClearCancelledLogin(Profile profile);
        int CleanupIdle(Profile[] registered);
        void CheckRemovable(Profile profile);
    }

    internal sealed class ProviderEntry
    {
        public string Name;
        public Color Color;
        public IAccountProvider Service;

        public static ProviderEntry[] Catalog(ProfileStore store)
        {
            return new[] {
                new ProviderEntry { Name = "Codex", Color = Theme.Accent, Service = new CodexProvider(store) },
                new ProviderEntry { Name = "Gemini", Color = Color.FromArgb(153, 178, 255) }
            };
        }
    }

    internal sealed class CodexProvider : IAccountProvider
    {
        private readonly ProfileStore store;
        private readonly CodexLauncher launcher;
        private readonly CodexService service;

        public CodexProvider(ProfileStore store)
        {
            this.store = store;
            launcher = new CodexLauncher(store);
            service = new CodexService(store);
        }

        public Quota ReadQuota(Profile profile, CancellationToken token) { return service.ReadQuota(profile, token); }
        public Guid? Current(Profile[] profiles) { return launcher.CurrentAccount(profiles); }
        public void Recover(Profile[] profiles) { launcher.Recover(profiles); }

        public IntPtr Open(Profile selected, Profile[] profiles, bool single, bool adding, Action<string> report, SwitchRequest request)
        {
            // Check the selected installation before closing windows or moving any sign-in.
            string manual = CodexRpc.DesktopPath;
            if (!string.IsNullOrEmpty(manual))
            {
                try { AppPaths.BundledCli(manual); }
                catch (ArgumentException ex) { throw new InvalidOperationException("Check Codex Desktop in Settings. " + ex.Message); }
            }
            if (adding) { report("Starting the sign-in window…"); return launcher.Open(selected); }
            return launcher.OpenAccount(selected, profiles, single, report, request);
        }

        public void SignIn(Profile profile, CancellationToken cancellation)
        {
            if (store.Session.Pending) throw new InvalidOperationException("Recover the interrupted switch first.");
            if (profile.Id == store.Session.Active) launcher.CheckIdle(new Profile { Name = "the main window" });
            else if (!profile.IsDefault) launcher.CheckIdle(profile);
            CodexRpc.SignIn(store.Session.AccountHome(profile.Id), cancellation);
        }

        public bool HasWindow(Profile profile) { return launcher.HasWindow(profile); }

        public int CleanupIdle(Profile[] registered)
        {
            int closed = 0;
            foreach (var profile in store.StoredProfiles(registered))
            {
                if (!launcher.IsRunning(profile) || launcher.HasWindow(profile)) continue;
                try
                {
                    launcher.CloseIdle(profile);
                    if (!launcher.IsRunning(profile)) closed++;
                }
                catch (InvalidOperationException) { } // Skip a profile that resumed work.
            }
            return closed;
        }

        public bool ClearCancelledLogin(Profile profile)
        {
            if (!profile.AwaitingLogin || profile.IsDefault || store.Session.Pending ||
                profile.Id == store.Session.Active || launcher.HasWindow(profile)) return false;
            string home = store.CodexHome(profile);
            if (File.Exists(Path.Combine(home, "auth.json")) || Directory.Exists(Path.Combine(home, "sessions")))
                return false;
            launcher.CloseIdle(profile);
            return !launcher.IsRunning(profile) && !File.Exists(Path.Combine(home, "auth.json"));
        }

        public void CheckRemovable(Profile profile)
        {
            if (profile.IsDefault || store.Session.Pending || profile.Id == store.Session.Active)
                throw new InvalidOperationException("Switch to another account first.");
            launcher.CloseIdle(profile);
            if (launcher.IsRunning(profile)) throw new InvalidOperationException("Close the separate Codex window first.");
        }
    }
}
