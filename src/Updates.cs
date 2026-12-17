using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NoGate
{
    internal sealed class Release
    {
        private const string Endpoint = "https://api.github.com/repos/joelindra/NoGate/releases/latest";
        private const string Download = "https://github.com/joelindra/NoGate/releases/download/";
        public Version Version;
        public string Url;
        public string Digest;
        public static readonly Version Current = typeof(Release).Assembly.GetName().Version;

        private static byte[] Fetch(string url, int limit)
        {
            if ((int)ServicePointManager.SecurityProtocol != 0)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "NoGate/" + Current.ToString(3);
            request.Timeout = 15000;
            request.ReadWriteTimeout = 20000;
            using (var response = request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var data = new MemoryStream())
            {
                if (response.ResponseUri.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException();
                var buffer = new byte[65536];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (data.Length + read > limit) throw new InvalidDataException();
                    data.Write(buffer, 0, read);
                }
                return data.ToArray();
            }
        }

        public static Release Latest()
        {
            try { return Parse(System.Text.Encoding.UTF8.GetString(Fetch(Endpoint, 1024 * 1024))); }
            catch (WebException error)
            {
                using (var response = error.Response as HttpWebResponse)
                {
                    if (response != null && response.StatusCode == HttpStatusCode.NotFound) return null;
                    throw;
                }
            }
        }

        public static Release Parse(string json)
        {
            var data = new JavaScriptSerializer().DeserializeObject(json);
            string tag = Json.Text(data, "tag_name") ?? "";
            Version version;
            if (!Version.TryParse(tag.TrimStart('v'), out version) || version <= Current ||
                (tag != "v" + version && tag != version.ToString()) ||
                !object.Equals(Json.Field(data, "draft"), false) || !object.Equals(Json.Field(data, "prerelease"), false)) return null;
            foreach (var asset in Json.Items(data, "assets"))
            {
                string url = Download + tag + "/NoGate.exe";
                string hash = Json.Text(asset, "digest") ?? "";
                if (Json.Text(asset, "browser_download_url") == url && hash.StartsWith("sha256:", StringComparison.Ordinal)
                    && hash.Length == 71 && hash.Substring(7).All(Uri.IsHexDigit))
                    return new Release { Url = url, Version = version, Digest = hash.Substring(7) };
            }
            throw new InvalidDataException("Missing verified NoGate.exe asset.");
        }

        public bool Verify(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return string.Equals(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""), Digest,
                    StringComparison.OrdinalIgnoreCase);
        }

        public string Stage()
        {
            byte[] bytes = Fetch(Url, 32 * 1024 * 1024);
            if (!Verify(bytes)) throw new InvalidDataException();
            string path = Application.ExecutablePath + "." + Guid.NewGuid().ToString("N") + ".exe";
            try
            {
                File.WriteAllBytes(path, bytes);
                Version actual = System.Reflection.AssemblyName.GetAssemblyName(path).Version;
                if (actual != new Version(Version.Major, Version.Minor, Math.Max(Version.Build, 0), Math.Max(Version.Revision, 0)))
                    throw new InvalidDataException();
                return path;
            }
            catch { File.Delete(path); throw; }
        }

        public static void Install(string staged, string target)
        {
            string backup = target + ".previous";
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(target, backup);
            try { File.Move(staged, target); }
            catch { File.Move(backup, target); throw; }
        }
    }

    internal sealed partial class MainWindow
    {
        private bool checkingUpdate;
        private DateTime nextCheck;
        private string updateLabel = "Check for updates…";
        public bool Restart { get; private set; }

        private async void CheckForUpdate(bool manual)
        {
            if (checkingUpdate || busy || (!manual && (!preferences.CheckUpdates || DateTime.UtcNow < nextCheck))) return;
            if (!NetworkInterface.GetIsNetworkAvailable())
            {
                if (manual) tray.ShowBalloonTip(4000, "NoGate", "Offline. Try again when connected.", ToolTipIcon.Info);
                return;
            }
            string stamp = Path.Combine(Path.GetDirectoryName(store.SettingsPath), "release-check");
            if (!manual && File.Exists(stamp))
            {
                nextCheck = File.GetLastWriteTimeUtc(stamp).AddDays(1);
                if (nextCheck > DateTime.UtcNow && nextCheck <= DateTime.UtcNow.AddDays(1)) return;
            }
            checkingUpdate = true;
            nextCheck = DateTime.UtcNow.AddDays(1);
            try
            {
                var release = await Task.Run(() => Release.Latest());
                if (IsDisposed) return;
                if (release == null || preferences.CheckUpdates)
                {
                    try { File.WriteAllText(stamp, ""); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                updateLabel = release == null ? "Check for updates…" : "Update to " + release.Version + "…";
                if (release == null)
                {
                    if (manual) MessageBox.Show(this, "No newer stable release was found. Current version " + Release.Current.ToString(3), "NoGate");
                    return;
                }
                if (!manual || busy || refreshing || !Enabled || store.Session.Pending)
                {
                    tray.ShowBalloonTip(6000, "NoGate " + release.Version + " available",
                        "Choose Update in the tray menu when NoGate is idle.", ToolTipIcon.Info);
                    return;
                }
                if (MessageBox.Show(this, "Download NoGate " + release.Version +
                    " from github.com/joelindra/NoGate and restart now?", "Update NoGate",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                if (busy || refreshing || IsDisposed || store.Session.Pending) return;
                busy = true;
                UpdateButtons();
                status.Text = "Downloading and verifying NoGate…";
                try
                {
                    string staged = await Task.Run(() => release.Stage());
                    if (IsDisposed) { File.Delete(staged); return; }
                    Release.Install(staged, Application.ExecutablePath);
                    Restart = true;
                    QuitNoGate();
                }
                finally
                {
                    busy = false;
                    if (!IsDisposed) { UpdateButtons(); status.Text = ""; }
                }
            }
            catch (Exception)
            {
                if (!IsDisposed && manual) MessageBox.Show(this,
                    "Could not check, verify or install this release. Check your connection and folder permissions.", "NoGate");
            }
            finally { checkingUpdate = false; }
        }
    }
}
