using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace NoGate
{
    internal sealed class CodexService
    {
        private readonly ProfileStore store;

        public CodexService(ProfileStore store)
        {
            this.store = store;
        }

        public Quota ReadQuota(Profile profile, CancellationToken token)
        {
            string home = store.Session.AccountHome(profile.Id);
            if (!Directory.Exists(home)) return Quota.Missing("Sign-in required");
            using (var server = new CodexRpc(home, token))
            {
                var account = Json.Field(server.Call("account/read", new { refreshToken = false }), "account");
                if (account == null) return Quota.Missing("Sign-in required");
                if (Json.Text(account, "type") != "chatgpt")
                    return Quota.Missing("ChatGPT usage does not apply");

                var quota = Quota.Missing("Usage unavailable");
                quota.Plan = Json.Text(account, "planType");
                quota.Workspace = Json.Text(account, "workspaceName");
                quota.Email = Json.Text(account, "email");
                try { quota.Read(server.Call("account/rateLimits/read", null)); }
                catch (Exception error)
                {
                    quota.Windows.Clear();
                    if (RequiresLogin(error)) quota.Status = "Sign-in required";
                }
                return quota;
            }
        }

        public static bool RequiresLogin(Exception error)
        {
            string message = error.Message.ToLowerInvariant();
            return new[] { "401", "unauthorized", "token expired", "token has expired", "invalid_grant",
                "refresh_token_reused", "please log in", "sign in again" }.Any(message.Contains);
        }

        public static string FileSessionIdentity(string home, bool validate = false, Action<Quota> confirm = null)
        {
            if (!Directory.Exists(home)) return null;
            using (var server = new CodexRpc(home))
            {
                var account = Json.Field(server.Call("account/read", new { refreshToken = false }), "account");
                if (account == null) return null;
                string email = Json.Text(account, "email");
                if (Json.Text(account, "type") != "chatgpt" || string.IsNullOrEmpty(email) ||
                    !File.Exists(Path.Combine(home, "auth.json")))
                    throw new InvalidOperationException("Single-window switching requires a file-backed ChatGPT sign-in.");
                if (validate)
                {
                    object limits;
                    try { limits = server.Call("account/rateLimits/read", null); }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException(RequiresLogin(error) ?
                            "Sign in again before switching." : "Unable to verify the session. Check your connection and retry.");
                    }
                    if (confirm != null)
                    {
                        var q = Quota.Missing("Usage unavailable");
                        q.Email = email;
                        q.Workspace = Json.Text(account, "workspaceName");
                        q.Read(limits);
                        confirm(q);
                    }
                }
                return email + "\n" + Json.Text(account, "workspaceName");
            }
        }

        public int SyncProjects(Profile source, Profile target, Func<bool> isDesktopRunning)
        {
            if (target.IsDefault || !Directory.Exists(store.CodexHome(source))) return 0;
            List<CodexProject> projects;
            using (var server = new CodexRpc(store.CodexHome(source)))
                projects = ListProjects(server);
            if (projects.Count == 0) return 0;

            string targetHome = Directory.CreateDirectory(store.CodexHome(target)).FullName;
            using (var server = new CodexRpc(targetHome))
            {
                var existing = ListProjects(server);
                var byFolder = new Dictionary<string, CodexProject>(StringComparer.OrdinalIgnoreCase);
                foreach (var project in existing)
                    if (!byFolder.ContainsKey(project.FolderKey)) byFolder.Add(project.FolderKey, project);
                var selected = new List<CodexProject>();
                var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var project in projects)
                {
                    if (!included.Add(project.FolderKey)) continue;
                    CodexProject local;
                    if (!byFolder.TryGetValue(project.FolderKey, out local))
                    {
                        var created = server.Call("project/create", new
                        {
                            idempotencyKey = project.ImportKey(),
                            name = project.Name,
                            roots = project.Roots.Select(path => new { path }).ToArray()
                        });
                        local = CodexProject.Read(Json.Field(created, "project"));
                        if (local == null) throw new InvalidDataException("Codex returned incomplete project data.");
                    }
                    selected.Add(local);
                }
                return DesktopProjects.Merge(targetHome, selected, isDesktopRunning);
            }
        }

        private static List<CodexProject> ListProjects(CodexRpc server)
        {
            var projects = new List<CodexProject>();
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            string cursor = null;
            do
            {
                var response = server.Call("project/list", new { cursor, limit = 100, sortKey = "position" });
                foreach (object value in Json.Items(response, "data"))
                {
                    var project = CodexProject.Read(value);
                    if (project != null) projects.Add(project);
                }
                cursor = Json.Text(response, "nextCursor");
            }
            while (!string.IsNullOrEmpty(cursor) && cursors.Add(cursor));
            return projects;
        }

    }

    internal sealed class CodexProject
    {
        public string Id;
        public string Name;
        public string[] Roots;
        public long CreatedAt;
        public long UpdatedAt;
        public string FolderKey { get { return KeyFor(Roots); } }

        public static CodexProject Read(object value)
        {
            var project = new CodexProject
            {
                Id = Json.Text(value, "id"),
                Name = Json.Text(value, "name"),
                Roots = Json.Items(value, "roots").Cast<object>().Select(root => Json.Text(root, "path"))
                    .Where(path => !string.IsNullOrEmpty(path) && Path.IsPathRooted(path)).ToArray(),
                CreatedAt = Convert.ToInt64(Json.Field(value, "createdAt")) * 1000,
                UpdatedAt = Convert.ToInt64(Json.Field(value, "updatedAt")) * 1000
            };
            return project.Roots.Length == 0 || string.IsNullOrWhiteSpace(project.Name) || string.IsNullOrWhiteSpace(project.Id)
                ? null : project;
        }

        public static string KeyFor(IEnumerable<string> roots)
        {
            return string.Join("\n", roots.Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path))
                .Select(path => Path.GetFullPath(path).TrimEnd('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
        }

        public string ImportKey()
        {
            using (var hash = SHA256.Create())
                return "nogate-" + Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(FolderKey.ToUpperInvariant())));
        }
    }

    internal sealed class Quota
    {
        public string Workspace;
        public string Email;
        public double? Remaining
        {
            get { return Windows.Where(w => w.IsGeneral).Select(w => (double?)w.Remaining).Min(); }
        }
        public string Plan;
        public string Status;
        public bool IsRestricted;
        public bool? IncludedAllowed;
        public bool? HasCredits;
        public bool Unlimited;
        public decimal? CreditBalance;
        public bool SpendBlocked;
        public string LimitReason;

        public string CreditLabel
        {
            get
            {
                if (Unlimited) return "Unlimited credits";
                if (CreditBalance.HasValue) return "Extra credits " + CreditBalance.Value.ToString("0.####", CultureInfo.CurrentCulture);
                if (HasCredits.HasValue) return HasCredits.Value ? "Credits available" : "No extra credits";
                return "Credits unknown";
            }
        }
        public DateTime CheckedAt;
        public List<UsageSample> History;
        public List<QuotaWindow> Windows = new List<QuotaWindow>();

        public static Quota Missing(string status)
        {
            return new Quota { Status = status, CheckedAt = DateTime.Now };
        }

        public void Read(object result)
        {
            var buckets = Json.Field(result, "rateLimitsByLimitId") as Dictionary<string, object>;
            if (buckets != null && buckets.Count > 0)
            {
                foreach (var bucket in buckets.OrderBy(pair => pair.Key == "codex" ? "" : pair.Key))
                    AddBucket(bucket.Value, bucket.Key);
            }
            if (Windows.Count == 0) AddBucket(Json.Field(result, "rateLimits"), "codex");

            object general;
            if (buckets == null || !buckets.TryGetValue("codex", out general))
                general = Json.Field(result, "rateLimits");
            var credits = Json.Field(general, "credits");
            HasCredits = Json.Field(credits, "hasCredits") as bool?;
            if (!(Json.Field(credits, "unlimited") is bool)) HasCredits = null;
            Unlimited = object.Equals(Json.Field(credits, "unlimited"), true);
            decimal balance;
            if (decimal.TryParse(Json.Text(credits, "balance"), NumberStyles.Float, CultureInfo.InvariantCulture, out balance)
                && balance >= 0) CreditBalance = balance;
            LimitReason = Json.Text(general, "rateLimitReachedType");
            SpendBlocked = object.Equals(Json.Field(general, "spendControlReached"), true) ||
                (!string.IsNullOrEmpty(LimitReason) && LimitReason != "rate_limit_reached");
            IncludedAllowed = Json.Field(result, "ordinaryUsageAllowed") as bool?;
            IsRestricted = IncludedAllowed == false || SpendBlocked;
            if (IsRestricted) Status = "Usage restricted";
            else if (Windows.Any(window => window.IsGeneral && window.Remaining <= 0))
                Status = "Limit reached";
            else if (Windows.Any(window => window.IsGeneral && window.Remaining > 0))
                Status = "Usage available";
        }

        private void AddBucket(object bucket, string id)
        {
            AddWindow(Json.Field(bucket, "primary"), id, Json.Text(bucket, "limitName"), "Primary");
            AddWindow(Json.Field(bucket, "secondary"), id, Json.Text(bucket, "limitName"), "Secondary");
        }

        private void AddWindow(object value, string id, string limitName, string fallback)
        {
            double used;
            if (!Json.Number(value, "usedPercent", out used) || used < 0 || used > 100) return;
            double minutes;
            DateTime? reset = null;
            double seconds;
            if (Json.Number(value, "resetsAt", out seconds) && seconds > 0 && seconds < 253402290000)
                reset = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime();

            string label = Json.Number(value, "windowDurationMins", out minutes) && minutes > 0
                ? (minutes % 1440 == 0 ? (minutes / 1440) + "-day window" : minutes % 60 == 0 ? (minutes / 60) + "-hour window" : minutes + "-minute window")
                : fallback;
            bool general = string.Equals(id, "codex", StringComparison.OrdinalIgnoreCase);
            if (!general) label = (string.IsNullOrWhiteSpace(limitName) ? id : limitName) + " · " + label;
            Windows.Add(new QuotaWindow { Label = label, IsGeneral = general, Remaining = 100 - used, Reset = reset });
        }
    }

    internal sealed class QuotaWindow
    {
        public string Label;
        public bool IsGeneral;
        public double Remaining;
        public DateTime? Reset;

        public string Percent
        {
            get { return Remaining > 0 && Remaining < 1 ? "<1%" : Math.Floor(Remaining).ToString(CultureInfo.CurrentCulture) + "%"; }
        }
    }

    internal static class Json
    {
        public static object Field(object value, string name)
        {
            var fields = value as Dictionary<string, object>;
            object result;
            return fields != null && fields.TryGetValue(name, out result) ? result : null;
        }

        public static string Text(object value, string name) { return Field(value, name) as string; }

        public static IEnumerable Items(object value, string name)
        {
            return Field(value, name) as IList ?? new object[0];
        }

        public static bool Number(object value, string name, out double result)
        {
            return double.TryParse(Convert.ToString(Field(value, name), CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out result) && !double.IsInfinity(result) && !double.IsNaN(result);
        }
    }

    internal sealed class CodexRpc : IDisposable
    {
        private readonly Process process;
        private readonly StreamWriter input;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8388608 };
        private int nextId;
        private readonly CancellationToken cancellation;


        public CodexRpc(string home, CancellationToken token = default(CancellationToken))
        {
            cancellation = token;
            token.ThrowIfCancellationRequested();
            string executable = ResolveExecutable();
            token.ThrowIfCancellationRequested();
            var options = NewProcess(executable, "app-server --stdio");
            options.RedirectStandardInput = true;
            options.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            options.EnvironmentVariables["CODEX_HOME"] = home;
            foreach (var key in new[] { "CODEX_SQLITE_HOME", "CODEX_API_KEY", "OPENAI_API_KEY", "CODEX_ACCESS_TOKEN" })
                options.EnvironmentVariables.Remove(key);
            process = Process.Start(options);
            input = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
            process.ErrorDataReceived += delegate { };
            process.BeginErrorReadLine();
            try
            {
                // .NET Framework can put an encoding preamble on a redirected stdin pipe.
                // A separate first line keeps it out of the JSON-RPC initialization message.
                input.WriteLine();
                Call("initialize", new
                {
                    clientInfo = new { name = "nogate", version = Release.Current.ToString(3) },
                    capabilities = new { experimentalApi = true }
                });
                input.WriteLine("{\"method\":\"initialized\"}");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal static ProcessStartInfo NewProcess(string file, string arguments)
        {
            return new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
        }

        public static void SignIn(string home, CancellationToken cancellation)
        {
            Directory.CreateDirectory(home);
            cancellation.ThrowIfCancellationRequested();
            var options = NewProcess(ResolveExecutable(), "login");
            options.EnvironmentVariables["CODEX_HOME"] = home;
            foreach (var key in new[] { "CODEX_SQLITE_HOME", "CODEX_API_KEY", "OPENAI_API_KEY", "CODEX_ACCESS_TOKEN" })
                options.EnvironmentVariables.Remove(key);
            using (var login = Process.Start(options))
            {
                login.BeginOutputReadLine();
                login.BeginErrorReadLine();
                var timer = Stopwatch.StartNew();
                while (!login.WaitForExit(250))
                {
                    if (!cancellation.IsCancellationRequested && timer.Elapsed.TotalMinutes < 5) continue;
                    if (!login.HasExited) login.Kill();
                    throw new OperationCanceledException("Sign-in cancelled or timed out.");
                }
                if (login.ExitCode != 0)
                    throw new InvalidOperationException("Codex sign-in did not complete. Finish any other login and retry.");
            }
        }

        public static volatile string DesktopPath;

        private static string ResolveExecutable()
        {
            string desktop = DesktopPath;
            if (!string.IsNullOrEmpty(desktop)) return AppPaths.BundledCli(desktop);
            string cli = InstalledApps.Detect().Cli;
            if (cli == null) throw new InvalidOperationException("The CLI bundled with Codex Desktop could not be found.");
            return cli;
        }

        public object Call(string method, object parameters)
        {
            cancellation.ThrowIfCancellationRequested();
            int id = ++nextId;
            Send(id, method, parameters);
            var timeout = Stopwatch.StartNew();
            while (timeout.ElapsedMilliseconds < 12000)
            {
                var message = ReadMessage(12000 - (int)timeout.ElapsedMilliseconds, method);
                if (!object.Equals(Json.Field(message, "id"), id)) continue;
                var error = Json.Field(message, "error");
                if (error != null)
                    throw new InvalidOperationException("Codex App Server rejected " + method + ": " + Json.Text(error, "message"));
                return Json.Field(message, "result");
            }
            throw new TimeoutException("Codex App Server did not respond to " + method + ".");
        }

        private object ReadMessage(int milliseconds, string operation)
        {
            if (milliseconds <= 0) throw new TimeoutException("Codex did not complete " + operation + ".");
            Task<string> read = process.StandardOutput.ReadLineAsync();
            if (!read.Wait(milliseconds, cancellation)) throw new TimeoutException("Codex did not complete " + operation + ".");
            if (read.Result == null) throw new IOException("Codex App Server closed before replying.");
            return json.DeserializeObject(read.Result);
        }

        private void Send(int id, string method, object parameters)
        {
            input.WriteLine(parameters == null
                ? json.Serialize(new { id, method })
                : json.Serialize(new { id, method, @params = parameters }));
        }

        public void Dispose()
        {
            try
            {
                input.Dispose();
                if (!process.WaitForExit(1000))
                {
                    process.Kill();
                    process.WaitForExit();
                }
            }
            catch (InvalidOperationException) { }
            finally { process.Dispose(); }
        }
    }

}
