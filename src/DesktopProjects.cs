using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace NoGate
{
    internal static class DesktopProjects
    {
        private const string Catalog = "local-projects";
        private const string Order = "project-order";
        private const string Mapping = "app-server-project-id-by-legacy-project-id-by-host";
        public static int Merge(string home, List<CodexProject> projects, Func<bool> isRunning)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 16777216 };
            string database = Path.Combine(home, ".codex-global-state.sqlite");
            if (File.Exists(database))
            {
                using (var state = new DesktopStateDatabase(database))
                {
                    if (state.Read("PRAGMA user_version") != "1")
                        throw new InvalidOperationException("This Codex Desktop sidebar storage version is unsupported.");

                    state.Write("BEGIN IMMEDIATE");
                    var values = new Dictionary<string, object>();
                    foreach (string key in new[] { Catalog, Order, Mapping })
                    {
                        string stored = state.Read("SELECT value FROM settings WHERE scope = 'global' AND key = ?1", key);
                        if (stored != null) values.Add(key, json.DeserializeObject(stored));
                    }
                    int count = AddProjects(home, values, projects);
                    if (count == 0) return 0;
                    EnsureStopped(isRunning);
                    foreach (var entry in values)
                        state.Write("INSERT OR REPLACE INTO settings (scope, key, value) VALUES ('global', ?1, ?2)",
                            entry.Key, json.Serialize(entry.Value));
                    state.Write("COMMIT");
                    return count;
                }
            }

            string path = Path.Combine(home, ".codex-global-state.json");
            var legacy = File.Exists(path) ? json.DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>
                : new Dictionary<string, object>();
            if (legacy == null) throw new InvalidDataException("The Codex Desktop sidebar state could not be read.");
            int added = AddProjects(home, legacy, projects);
            if (added == 0) return 0;
            EnsureStopped(isRunning);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, json.Serialize(legacy), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            return added;
        }

        private static void EnsureStopped(Func<bool> isRunning)
        {
            if (isRunning()) throw new DestinationInUseException();
        }

        private static int AddProjects(string home, IDictionary<string, object> values, IEnumerable<CodexProject> projects)
        {
            var catalog = ObjectSetting(values, Catalog);
            var mappings = ObjectSetting(ObjectSetting(values, Mapping), "local:" + Path.GetFullPath(home));
            var ordered = new List<object>(Json.Items(values, Order).Cast<object>());
            if (values.ContainsKey(Order) && values[Order] != null && !(values[Order] is System.Collections.IList))
                throw new InvalidDataException("The Codex project order format is unrecognized.");
            var folders = new HashSet<string>(catalog.Values.Select(entry =>
                CodexProject.KeyFor(Json.Items(entry, "rootPaths").Cast<object>().OfType<string>())), StringComparer.OrdinalIgnoreCase);
            int added = 0;
            foreach (var project in projects)
            {
                string legacyId = mappings.FirstOrDefault(pair => object.Equals(pair.Value, project.Id)).Key;
                if ((legacyId != null && catalog.ContainsKey(legacyId)) || !folders.Add(project.FolderKey)) continue;
                // A Desktop sidebar ID and its App Server ID are separate identifiers.
                if (legacyId == null) legacyId = Guid.NewGuid().ToString();
                catalog.Add(legacyId, new
                {
                    id = legacyId, name = project.Name, rootPaths = project.Roots,
                    createdAt = project.CreatedAt, updatedAt = project.UpdatedAt
                });
                mappings[legacyId] = project.Id;
                if (!ordered.Contains(legacyId)) ordered.Add(legacyId);
                added++;
            }
            values[Order] = ordered.ToArray();
            return added;
        }

        private static Dictionary<string, object> ObjectSetting(IDictionary<string, object> values, string key)
        {
            object current;
            if (!values.TryGetValue(key, out current) || current == null)
            {
                var empty = new Dictionary<string, object>();
                values[key] = empty;
                return empty;
            }
            var parsed = current as Dictionary<string, object>;
            if (parsed == null) throw new InvalidDataException("The Codex project list format is unrecognized.");
            return parsed;
        }
    }

    internal sealed class DestinationInUseException : InvalidOperationException
    {
        public DestinationInUseException() : base("The destination profile must reload before its sidebar can be updated.") { }
    }

    internal sealed class DesktopStateDatabase : IDisposable
    {
        private readonly IntPtr database;
        private const int Row = 100;
        private const int Done = 101;

        public DesktopStateDatabase(string file)
        {
            int status = sqlite3_open16(file, out database);
            if (status != 0)
            {
                Dispose();
                throw new IOException("The Codex sidebar database could not be opened.");
            }
            sqlite3_busy_timeout(database, 2500);
        }

        public string Read(string sql, params string[] args)
        {
            return Query(sql, args, true);
        }

        public void Write(string sql, params string[] args)
        {
            Query(sql, args, false);
        }

        private string Query(string sql, string[] args, bool read)
        {
            IntPtr statement;
            Check(sqlite3_prepare16_v2(database, sql, -1, out statement, IntPtr.Zero), 0);
            try
            {
                for (int i = 0; i < args.Length; i++)
                    Check(sqlite3_bind_text16(statement, i + 1, args[i], -1, new IntPtr(-1)), 0);
                int status = sqlite3_step(statement);
                if (read && status == Row) return Marshal.PtrToStringUni(sqlite3_column_text16(statement, 0));
                Check(status, Done);
                return null;
            }
            finally { sqlite3_finalize(statement); }
        }

        private static void Check(int actual, int expected)
        {
            if (actual != expected) throw new IOException("The Codex sidebar database could not be updated (SQLite " + actual + ").");
        }

        public void Dispose()
        {
            if (database != IntPtr.Zero) sqlite3_close(database);
        }

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_open16(string name, out IntPtr database);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr database);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_busy_timeout(IntPtr database, int milliseconds);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_prepare16_v2(IntPtr database, string sql, int bytes, out IntPtr statement, IntPtr tail);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int sqlite3_bind_text16(IntPtr statement, int index, string value, int bytes, IntPtr destructor);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text16(IntPtr statement, int column);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr statement);
    }
}
