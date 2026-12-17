using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace NoGate
{
    // A snapshot is shared by settings, the tray and quota reads. Never persist versioned Store paths.
    internal sealed class InstalledApps
    {
        private static readonly object sync = new object();
        private static volatile InstalledApps cached;
        private DateTime expires;
        public string Codex, Cli, Gemini, CodexAppId;

        public static InstalledApps Current { get { return cached; } }

        public static InstalledApps Detect()
        {
            return Detect(false);
        }

        public static InstalledApps Detect(bool force)
        {
            lock (sync)
            {
                var result = cached;
                if (!force && result != null && DateTime.UtcNow < result.expires &&
                    (result.Cli == null || File.Exists(result.Cli))) return result;

                result = new InstalledApps();
                try { result.ReadPackages(); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
                catch (IOException) { }
                if (result.Codex == null && result.Cli != null)
                {
                    string app = Path.GetDirectoryName(Path.GetDirectoryName(result.Cli));
                    foreach (string file in new[] { "ChatGPT.exe", "Codex.exe" })
                    {
                        string path = Path.Combine(app, file);
                        if (File.Exists(path)) { result.Codex = path; break; }
                    }
                }
                result.Gemini = result.Gemini ?? FindShortcut("Gemini");
                result.expires = DateTime.UtcNow.AddMinutes(result.Cli == null ? 5 : 60);
                cached = result;
                return result;
            }
        }

        private static string FindShortcut(string name)
        {
            string exe = name + ".exe";
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                    {
                        string path = key == null ? null : key.GetValue(null) as string;
                        if (string.IsNullOrEmpty(path)) continue;
                        path = path.Trim('"');
                        if (File.Exists(path) && string.Equals(Path.GetFileName(path), exe, StringComparison.OrdinalIgnoreCase)
                            && path.IndexOf(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) < 0)
                            return Path.GetFullPath(path);
                    }
                }
                catch (ArgumentException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
                catch (IOException) { }
            }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var root in new[] { local, Path.Combine(local, "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                if (string.IsNullOrEmpty(root)) continue;
                string path = Path.Combine(root, name, exe);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        private void ReadPackages()
        {
            const string command = @"
[Console]::OutputEncoding=[Text.Encoding]::UTF8
$names = @{'OpenAI.Codex'='Codex';
           'Google.Gemini'='Gemini'}
Get-AppxPackage | Where-Object { $names.ContainsKey($_.Name) } |
    Sort-Object { [version]$_.Version } -Descending | ForEach-Object {
        $pkg = $_
        $name = $names[$pkg.Name]
        if ($name -eq 'Codex') { 'CLI|' + (Join-Path $pkg.InstallLocation 'app\resources\codex.exe') }
        $manifest = Get-AppxPackageManifest -Package $pkg.PackageFullName
        foreach ($app in $manifest.Package.Applications.Application) {
            if (!$app.Executable) { continue }
            if ($name -eq 'Codex') { if ($app.Id -ne 'App') { continue } }
            elseif ([IO.Path]::GetFileName($app.Executable) -ne ($name + '.exe')) { continue }
            $name + '|' + (Join-Path $pkg.InstallLocation $app.Executable) + '|' + $pkg.PackageFamilyName + '!' + $app.Id
            break
        }
    }";
            string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            string args = "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            using (var process = Process.Start(CodexRpc.NewProcess(shell, args)))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(6000)) { process.Kill(); return; }
                foreach (var line in output.GetAwaiter().GetResult().Split('\n'))
                {
                    var pair = line.Trim().Split('|');
                    if (pair.Length < 2 || pair.Length > 3) continue;
                    if (!File.Exists(pair[1])) continue;
                    string path = Path.GetFullPath(pair[1]);
                    switch (pair[0])
                    {
                        case "CLI": Cli = Cli ?? path; break;
                        case "Codex":
                            if (Codex == null)
                            {
                                Codex = path;
                                if (pair.Length == 3) CodexAppId = pair[2];
                            }
                            break;
                        case "Gemini": Gemini = Gemini ?? path; break;
                    }
                }
            }
        }
    }
}
