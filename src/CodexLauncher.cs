using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace NoGate
{
    internal sealed class CodexLauncher
    {
        private const string DataArgument = "--user-data-dir=";
        private static readonly string PowerShell = Path.Combine(Environment.SystemDirectory,
            @"WindowsPowerShell\v1.0\powershell.exe");
        private readonly ProfileStore store;

        public CodexLauncher(ProfileStore store)
        {
            this.store = store;
        }

        public IntPtr Open(Profile profile)
        {
            string root = profile.IsDefault ? null : store.ProfileDirectory(profile);
            string data = root == null ? null : Path.Combine(root, "desktop");
            IntPtr window = FindWindow(data);
            if (window != IntPtr.Zero) return window;

            string manual = CodexRpc.DesktopPath;
            bool direct = !string.IsNullOrEmpty(manual) && !IsStoreDesktop(manual);
            if (!profile.IsDefault)
            {
                Directory.CreateDirectory(store.CodexHome(profile));
                Directory.CreateDirectory(data);
                if (direct) StartProfile(root, manual);
                else StartIsolated(root);
            }
            else if (direct)
            {
                using (Process.Start(new ProcessStartInfo(manual) {
                    UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(manual) })) { }
            }
            else
            {
                var apps = InstalledApps.Current;
                if (apps != null && !string.IsNullOrEmpty(apps.CodexAppId) && File.Exists(apps.Codex) &&
                    (string.IsNullOrEmpty(manual) || string.Equals(manual, apps.Codex, StringComparison.OrdinalIgnoreCase)))
                {
                    using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                        "explorer.exe"), @"shell:AppsFolder\" + apps.CodexAppId) { UseShellExecute = false })) { }
                }
                else RunPackageCommand("Start-Process -FilePath (Join-Path $env:SystemRoot 'explorer.exe') " +
                    "-ArgumentList ('shell:AppsFolder\\' + $package.PackageFamilyName + '!' + $app.Id)");
            }

            var timeout = Stopwatch.StartNew();
            // Once Electron is known, poll its window locally. Revalidate the desktop
            // key via WMI before returning a handle or when the launcher hands off.
            int candidate = 0;
            long rescan = 0;
            do
            {
                Thread.Sleep(timeout.ElapsedMilliseconds < 3000 ? 85 : 250);
                if (candidate != 0 && timeout.ElapsedMilliseconds < rescan)
                {
                    try
                    {
                        using (var process = Process.GetProcessById(candidate))
                            if (!process.HasExited && process.MainWindowHandle == IntPtr.Zero) continue;
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                }
                bool running;
                window = FindWindow(data, out running, out candidate);
                if (window != IntPtr.Zero) return window;
                rescan = timeout.ElapsedMilliseconds + 900;
            }
            while (timeout.Elapsed < TimeSpan.FromSeconds(22));

            throw new InvalidOperationException("The Codex profile window could not be found. Try opening it from NoGate again. " +
                "If this started after a Codex update, the new build may need a compatibility check.");
        }

        private static void StartIsolated(string root)
        {
            // A GUI process enters the package directly. A console host would appear
            // before a nested PowerShell could process its window-style options.
            string helper = typeof(CodexLauncher).Assembly.Location;
            string arguments = "--launch-profile \"" + root + "\"";
            RunPackageCommand("Invoke-CommandInDesktopPackage -PackageFamilyName $package.PackageFamilyName " +
                "-AppId $app.Id -Command " + Literal(helper) + " -Args " + Literal(arguments) + " -PreventBreakaway");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetCurrentPackagePath(ref int length, StringBuilder path);

        public static void LaunchInPackage(string directory)
        {
            string root = Path.GetFullPath(directory);
            Guid id;
            if (!Guid.TryParseExact(Path.GetFileName(root), "N", out id) || id == Guid.Empty) return;

            int length = 32768;
            var path = new StringBuilder(length);
            if (GetCurrentPackagePath(ref length, path) != 0 ||
                !Path.GetFileName(path.ToString()).StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase)) return;

            string app = Path.Combine(path.ToString(), "app");
            string exe = Path.Combine(app, "ChatGPT.exe");
            if (!File.Exists(exe)) exe = Path.Combine(app, "Codex.exe");
            StartProfile(root, exe);
        }

        private static void StartProfile(string root, string exe)
        {
            string data = Path.Combine(root, "desktop");
            var start = new ProcessStartInfo(exe, DataArgument + "\"" + data + "\"")
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe),
                CreateNoWindow = true
            };
            start.EnvironmentVariables["CODEX_HOME"] = Path.Combine(root, "codex");
            start.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"] = data;
            foreach (string key in new[] { "CODEX_SQLITE_HOME", "CODEX_API_KEY", "OPENAI_API_KEY", "CODEX_ACCESS_TOKEN" })
                start.EnvironmentVariables.Remove(key);
            using (Process.Start(start)) { }
        }

        private static void RunPackageCommand(string command)
        {
            string manual = CodexRpc.DesktopPath;
            string selection = string.IsNullOrEmpty(manual) ? "" :
                "Where-Object { $_.InstallLocation -eq " + Literal(Path.GetDirectoryName(Path.GetDirectoryName(manual))) + " } | ";
            string script = "$ErrorActionPreference = 'Stop'\n" +
                "$package = Get-AppxPackage -Name OpenAI.Codex | " + selection +
                "Sort-Object { [version]$_.Version } -Descending | Select-Object -First 1\n" +
                "if (-not $package) { exit 10 }\n" +
                "$manifest = Get-AppxPackageManifest -Package $package.PackageFullName\n" +
                "$app = $manifest.Package.Applications.Application | Where-Object { $_.Id -eq 'App' }\n" +
                "if (-not $app) { exit 11 }\n" +
                "$exe = Join-Path $package.InstallLocation $app.Executable\n" +
                "if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { exit 11 }\n" + command;
            string arguments = "-NoProfile -NonInteractive -EncodedCommand " +
                Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

            using (var process = Process.Start(new ProcessStartInfo(PowerShell, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            }))
            {
                if (!process.WaitForExit(18000))
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                    throw new InvalidOperationException("Windows did not finish launching Codex Desktop.");
                }

                switch (process.ExitCode)
                {
                    case 0: return;
                    case 10: throw new InvalidOperationException("Codex Desktop was not found. Install it from the Microsoft Store.");
                    case 11: throw new InvalidOperationException("This Codex Desktop package layout is unsupported.");
                    default: throw new InvalidOperationException("Windows could not launch Codex Desktop. " +
                        "Open Codex from the Start menu, then try again from NoGate.");
                }
            }
        }

        private static string Literal(string value)
        {
            return "'" + value.Replace("'", "''") + "'";
        }

        public Guid? CurrentAccount(Profile[] profiles)
        {
            if (store.Session.Pending) return null;
            var windows = new Dictionary<IntPtr, Guid>();
            var running = ScanDesktop();
            foreach (var profile in profiles)
            {
                DesktopProcess process;
                if (running.TryGetValue(DataKey(profile), out process) && process.Handle != IntPtr.Zero)
                    windows[process.Handle] = profile.IsDefault ? store.Session.Active : profile.Id;
            }
            if (windows.Count == 0) return null;

            // Windows enumerates top-level windows in Z order, including minimized ones.
            Guid? current = null;
            EnumWindows(delegate(IntPtr window, IntPtr unused)
            {
                Guid id;
                if (!windows.TryGetValue(window, out id)) return true;
                if (!current.HasValue || !IsIconic(window)) current = id;
                return IsIconic(window);
            }, IntPtr.Zero);
            return current;
        }

        private delegate bool WindowCallback(IntPtr window, IntPtr data);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowCallback callback, IntPtr data);

        public bool IsRunning(Profile profile)
        {
            string data = profile.IsDefault ? null : Path.Combine(store.ProfileDirectory(profile), "desktop");
            bool running;
            FindWindow(data, out running);
            return running;
        }

        private void CloseProfile(Profile profile, bool idleOnly = false, int expectedProcess = 0)
        {
            bool running;
            int id;
            string data = profile.IsDefault ? null : Path.Combine(store.ProfileDirectory(profile), "desktop");
            FindWindow(data, out running, out id);
            if (expectedProcess != 0 && (!running || id != expectedProcess))
                throw new InvalidOperationException("The main Codex window changed. Auto switch stopped.");
            if (!running) return;
            using (var process = Process.GetProcessById(id))
            {
                if (HasActiveTurn(store.CodexHome(profile), process.StartTime.ToUniversalTime()))
                    throw new InvalidOperationException("Wait for the active Codex turn in " + profile.DisplayName + " to finish, then try again.");
                if (process.MainWindowHandle != IntPtr.Zero)
                {
                    if (idleOnly) return;
                    process.CloseMainWindow();
                    if (process.WaitForExit(3500)) return;
                    process.Refresh();
                }
                if (process.MainWindowHandle != IntPtr.Zero)
                    throw new InvalidOperationException("The Codex window for " + profile.DisplayName + " is still open. Close any prompts and try again.");
                // Codex may keep an idle Electron process behind after its last window closes.
                if (HasActiveTurn(store.CodexHome(profile), process.StartTime.ToUniversalTime()))
                    throw new InvalidOperationException("Wait for the active Codex turn in " + profile.DisplayName + " to finish, then try again.");
                process.Refresh();
                if (process.HasExited) return;
                if (process.MainWindowHandle != IntPtr.Zero)
                    throw new InvalidOperationException("Codex is still visible. Close any prompts and retry.");
                process.Kill();
                if (!process.WaitForExit(5000)) throw new TimeoutException("Codex did not finish closing " + profile.DisplayName + ".");
            }
        }

        private static bool HasActiveTurn(string home, DateTime since)
        {
            string database = Path.Combine(home, "state_5.sqlite");
            if (!File.Exists(database))
                return Directory.Exists(home) && Directory.EnumerateFiles(home, "state_*.sqlite").Any();
            string rollouts;
            using (var state = new DesktopStateDatabase(database))
                rollouts = state.Read("SELECT group_concat(rollout_path, char(10)) FROM threads WHERE archived = 0");

            var json = new JavaScriptSerializer { MaxJsonLength = 2097152 };
            foreach (string path in (rollouts ?? "").Split('\n'))
            {
                if (path.Length == 0) continue;
                // Legacy .NET Framework silently returns false for extended Windows paths.
                string file = path;
                if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) file = @"\\" + path.Substring(8);
                else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) file = path.Substring(4);
                if (file.Length >= 260) return true;
                if (File.GetLastWriteTimeUtc(file) < since) continue;
                if (!file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) return true;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    const int span = 524288;
                    bool sliced = stream.Length > span;
                    if (sliced) stream.Seek(-span, SeekOrigin.End);
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        if (sliced) reader.ReadLine();
                        foreach (string line in reader.ReadToEnd().Split('\n').Reverse())
                        {
                            if (line.IndexOf("\"event_msg\"", StringComparison.Ordinal) < 0) continue;
                            object entry;
                            try { entry = json.DeserializeObject(line); }
                            catch (ArgumentException) { continue; }
                            var payload = Json.Field(entry, "payload");
                            var type = Json.Text(payload, "type");
                            if (type == "task_complete" || type == "turn_completed" || type == "turn_aborted" ||
                                type == "turn_interrupted") { sliced = false; break; }
                            if (type == "task_started" || type == "turn_started") return true;
                        }
                    }
                    if (sliced) return true;
                }
            }
            return false;
        }

        private static bool IsStoreDesktop(string executable)
        {
            return executable.IndexOf(@"\WindowsApps\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0 &&
                string.Equals(Path.GetFileName(Path.GetDirectoryName(executable)), "app", StringComparison.OrdinalIgnoreCase);
        }

        private static IntPtr FindWindow(string data)
        {
            bool running;
            return FindWindow(data, out running);
        }

        private static IntPtr FindWindow(string data, out bool running)
        {
            int processId;
            return FindWindow(data, out running, out processId);
        }

        private static IntPtr FindWindow(string data, out bool running, out int processId)
        {
            DesktopProcess process;
            running = ScanDesktop().TryGetValue(data ?? "", out process);
            processId = running ? process.Id : 0;
            return running ? process.Handle : IntPtr.Zero;
        }

        private sealed class DesktopProcess
        {
            public int Id;
            public IntPtr Handle;
        }

        private string DataKey(Profile profile)
        {
            return profile.IsDefault ? "" : Path.Combine(store.ProfileDirectory(profile), "desktop");
        }

        // WMI enumerates every process for each query. Take a single snapshot per
        // phase and recheck live processes before closing or moving a session.
        private static Dictionary<string, DesktopProcess> ScanDesktop()
        {
            var snapshot = new Dictionary<string, DesktopProcess>(StringComparer.OrdinalIgnoreCase);
            int sessionId;
            using (var self = Process.GetCurrentProcess()) sessionId = self.SessionId;
            string query = "SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process " +
                "WHERE (Name = 'ChatGPT.exe' OR Name = 'Codex.exe') AND SessionId = " +
                sessionId.ToString(CultureInfo.InvariantCulture);
            using (var searcher = new ManagementObjectSearcher(query))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject item in results)
                {
                    using (item)
                    {
                        string executable = item["ExecutablePath"] as string;
                        string commandLine = item["CommandLine"] as string;
                        if (executable == null || commandLine == null ||
                            (!string.Equals(executable, CodexRpc.DesktopPath, StringComparison.OrdinalIgnoreCase) &&
                                !IsStoreDesktop(executable))) continue;
                        string key = DesktopKey(CommandArguments(commandLine));
                        if (key == null) continue;

                        try
                        {
                            using (var process = Process.GetProcessById(Convert.ToInt32(item["ProcessId"])))
                            {
                                var handle = process.MainWindowHandle;
                                if (handle != IntPtr.Zero || !snapshot.ContainsKey(key))
                                    snapshot[key] = new DesktopProcess { Id = process.Id, Handle = handle };
                            }
                        }
                        catch (ArgumentException) { }
                        catch (InvalidOperationException) { }
                    }
                }
            }
            return snapshot;
        }

        internal static string DesktopKey(string[] arguments)
        {
            string actualData = "";
            for (int index = 1; index < arguments.Length; index++)
            {
                string argument = arguments[index];
                if (argument.StartsWith("--type=", StringComparison.OrdinalIgnoreCase)) return null;
                if (argument.StartsWith(DataArgument, StringComparison.OrdinalIgnoreCase))
                    actualData = argument.Substring(DataArgument.Length);
                else if (argument.Equals("--user-data-dir", StringComparison.OrdinalIgnoreCase) &&
                    index + 1 < arguments.Length)
                    actualData = arguments[++index];
            }
            return actualData;
        }

        private static string[] CommandArguments(string commandLine)
        {
            int count;
            IntPtr argv = CommandLineToArgvW(commandLine, out count);
            if (argv == IntPtr.Zero) throw new Win32Exception();
            try
            {
                var arguments = new string[count];
                for (int index = 0; index < arguments.Length; index++)
                    arguments[index] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, index * IntPtr.Size));
                return arguments;
            }
            finally { LocalFree(argv); }
        }

        public static void Focus(IntPtr window)
        {
            if (IsIconic(window)) ShowWindowAsync(window, 9);
            if (!SetForegroundWindow(window)) FlashWindow(window, true);
        }

        public bool HasWindow(Profile profile)
        {
            string data = profile.IsDefault ? null : Path.Combine(store.ProfileDirectory(profile), "desktop");
            return FindWindow(data) != IntPtr.Zero;
        }

        public void CloseIdle(Profile profile)
        {
            if (!profile.IsDefault) CloseProfile(profile, true);
        }

        public void CheckIdle(Profile profile)
        {
            bool running;
            int id;
            FindWindow(profile.IsDefault ? null : Path.Combine(store.ProfileDirectory(profile), "desktop"), out running, out id);
            if (running) CheckIdle(profile, id);
        }

        private void CheckIdle(Profile profile, int id)
        {
            using (var process = Process.GetProcessById(id))
                if (HasActiveTurn(store.CodexHome(profile), process.StartTime.ToUniversalTime()))
                    throw new InvalidOperationException("Finish active tasks in " + profile.DisplayName + " before switching.");
        }

        public void Recover(Profile[] profiles)
        {
            if (!store.Session.Pending) return;
            var running = ScanDesktop();
            if (store.StoredProfiles(profiles).Concat(profiles.Where(p => p.IsDefault)).Any(p => running.ContainsKey(DataKey(p))))
                throw new InvalidOperationException("Quit Codex Desktop and retry to recover the interrupted switch.");
            store.Session.Recover();
        }

        public IntPtr OpenAccount(Profile selected, Profile[] profiles, bool singleWindow, Action<string> report, SwitchRequest request)
        {
            var main = profiles.First(p => p.IsDefault);
            var sessions = store.Session;
            if (request != null)
            {
                if (!singleWindow || selected.LoginOnly || selected.AwaitingLogin || sessions.Pending ||
                    sessions.Active != request.From || selected.Id != request.To || selected.Id == sessions.Active)
                    throw new InvalidOperationException("Auto switch stopped. The main session changed.");
            }
            else Recover(profiles);
            if (selected.LoginOnly)
            {
                string identity = CodexService.FileSessionIdentity(sessions.AccountHome(selected.Id));
                if (identity == null)
                    throw new InvalidOperationException("Finish signing in before opening this account. Use Sign in again if needed.");
                report("Checking for duplicate accounts…");
                var existing = profiles.Where(p => p.Id != selected.Id && !p.LoginOnly);
                // Limit concurrent App Servers and finish all checks before moving any login.
                bool duplicate;
                try
                {
                    duplicate = existing.AsParallel().WithDegreeOfParallelism(2).Any(p =>
                        string.Equals(identity, CodexService.FileSessionIdentity(sessions.AccountHome(p.Id)),
                            StringComparison.OrdinalIgnoreCase));
                }
                catch (AggregateException)
                {
                    throw new InvalidOperationException("Could not verify all saved profiles. Refresh usage and retry.");
                }
                if (duplicate)
                    throw new InvalidOperationException("This account and workspace are already saved. Use the existing account.");
            }
            if (!singleWindow && !selected.IsDefault)
            {
                report("Opening the selected window…");
                return Open(selected.Id == sessions.Active ? main : selected);
            }
            if (sessions.Active == selected.Id)
            {
                report("Finding the main window…");
                if (singleWindow)
                {
                    var running = ScanDesktop();
                    var others = RunningProfiles(profiles, running);
                    foreach (var profile in others) CheckIdle(profile, running[DataKey(profile)].Id);
                    foreach (var profile in others) CloseProfile(profile);
                    DesktopProcess current;
                    if (running.TryGetValue("", out current) && current.Handle != IntPtr.Zero && others.Length == 0)
                        return current.Handle;
                }
                return Open(main);
            }

            report("Verifying the selected account…");
            // Distinct homes can be verified in parallel. Both checks must finish
            // before any window is closed or a sign-in is moved.
            string incomingHome = sessions.AccountHome(selected.Id);
            string outgoingHome = sessions.AccountHome(sessions.Active);
            Action<Quota> checkTarget = null, checkSource = null;
            if (request != null)
            {
                checkTarget = request.VerifyTarget;
                checkSource = request.VerifySource;
            }
            var incoming = Task.Run(() => CodexService.FileSessionIdentity(incomingHome, true, checkTarget));
            var outgoing = Task.Run(() => CodexService.FileSessionIdentity(outgoingHome, request != null, checkSource));
            Task.WhenAll(incoming, outgoing).GetAwaiter().GetResult();
            string expected = incoming.Result;
            if (expected == null)
                throw new InvalidOperationException("Complete sign-in before switching. Use Sign in again in the account menu.");
            report("Checking for active tasks…");
            var before = ScanDesktop();
            bool restore = before.ContainsKey("");
            if (request != null && (outgoing.Result == null || !restore || before[""].Handle == IntPtr.Zero ||
                before.Count != 1 || sessions.Active != request.From || sessions.Pending))
                throw new InvalidOperationException("Auto switch needs only the main Codex window open.");
            if (restore) CheckIdle(main, before[""].Id);
            foreach (var profile in RunningProfiles(profiles, before)) CheckIdle(profile, before[DataKey(profile)].Id);
            report("Closing Codex windows…");
            CloseProfile(main, false, request != null ? before[""].Id : 0);
            try
            {
                var after = ScanDesktop();
                if (request != null && (after.Count != 0 || sessions.Active != request.From || sessions.Pending))
                    throw new InvalidOperationException("Auto switch stopped because a Codex process changed.");
                var others = RunningProfiles(profiles, after);
                foreach (var profile in others) CloseProfile(profile);
                if (others.Length > 0) after = ScanDesktop();
                if (after.ContainsKey("") || after.ContainsKey(DataKey(selected)))
                    throw new InvalidOperationException("Codex restarted during the switch. Please retry.");
                report("Switching accounts…");
                sessions.BeginSwitch(selected.Id);
                CheckIdentity(main, expected);
                report("Reopening Codex…");
                IntPtr window = Open(main);
                report("Confirming the new session…");
                CheckIdentity(main, expected);
                sessions.Commit();
                return window;
            }
            catch
            {
                report("Restoring the previous account…");
                if (sessions.Pending)
                {
                    CloseProfile(main);
                    Recover(profiles);
                }
                if (restore) Open(main);
                throw;
            }
        }

        private void CheckIdentity(Profile main, string expected)
        {
            if (!string.Equals(expected, CodexService.FileSessionIdentity(store.CodexHome(main)),
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Codex could not confirm the selected account in the main profile.");
        }

        private Profile[] RunningProfiles(IEnumerable<Profile> profiles, Dictionary<string, DesktopProcess> running)
        {
            return store.StoredProfiles(profiles).Where(p => running.ContainsKey(DataKey(p))).ToArray();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr allocation);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")]
        private static extern bool FlashWindow(IntPtr window, bool invert);
    }
}
