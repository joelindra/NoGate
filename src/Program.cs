using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace NoGate
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--launch-profile")
            {
                try { CodexLauncher.LaunchInPackage(args[1]); }
                catch (Exception) { Environment.ExitCode = 1; }
                return;
            }

            if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal)) return;

            var english = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentUICulture = english;
            Thread.CurrentThread.CurrentUICulture = english;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool restart = false;
            bool first;
            using (var mutex = new Mutex(true, @"Local\NoGate.Desktop", out first))
            {
                if (!first)
                {
                    MessageBox.Show("NoGate is already running. Open it from the Windows system tray.", "NoGate");
                    return;
                }

                try
                {
                    string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NoGate");
                    using (var window = new MainWindow(new ProfileStore(root)))
                    {
                        Application.Run(window);
                        restart = window.Restart;
                    }
                }
                catch (Exception error)
                {
                    MessageBox.Show(error.Message, "NoGate", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                mutex.ReleaseMutex();
            }
            if (restart) System.Diagnostics.Process.Start(Application.ExecutablePath);
        }
    }
}
