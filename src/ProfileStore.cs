using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace NoGate
{
    [DataContract]
    internal sealed class Profile
    {
        [DataMember] public Guid Id { get; set; }
        [DataMember] public string Name { get; set; }

        [DataMember(EmitDefaultValue = false)] public bool LoginOnly { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool AwaitingLogin { get; set; }
        public string Alias { get; set; }
        public bool Pinned { get; set; }
        public bool Masked { get; set; }
        public string Email { get; set; }
        public string DisplayName
        {
            get
            {
                if (Masked) return IsDefault ? "Default account" : "Account " + Id.ToString("N").Substring(0, 5);
                if (!string.IsNullOrWhiteSpace(Alias)) return Alias;
                if (!string.IsNullOrWhiteSpace(Email)) return Email;
                Guid oldId;
                return Guid.TryParse(Name, out oldId) ? "Saved account" : Name;
            }
        }

        public bool IsDefault { get { return Id == Guid.Empty; } }
    }

    internal sealed class ProfileStore
    {
        private readonly string root;
        private readonly string index;
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(List<Profile>));

        public readonly MainSession Session;

        public ProfileStore(string root)
        {
            this.root = root;
            index = Path.Combine(root, "profiles.json");
            Session = new MainSession(root, CodexHome(new Profile()), id => CodexHome(new Profile { Id = id }));
        }

        public List<Profile> Load()
        {
            var profiles = new List<Profile>();
            if (File.Exists(index))
            {
                using (var stream = File.OpenRead(index))
                    profiles = (List<Profile>)serializer.ReadObject(stream);

                if (profiles == null) throw new InvalidDataException("The account list is empty or corrupted.");
                var ids = new HashSet<Guid>();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Akun saat ini" };
                foreach (var profile in profiles)
                {
                    if (profile == null || profile.IsDefault || !IsValidName(profile.Name) ||
                        !ids.Add(profile.Id) || !names.Add(profile.Name))
                        throw new InvalidDataException("The account list contains invalid entries.");
                }
            }

            string defaultName = "Default account";
            for (int suffix = 2; profiles.Exists(profile => StringComparer.OrdinalIgnoreCase.Equals(profile.Name, defaultName)); suffix++)
                defaultName = "Default account (" + suffix + ")";
            profiles.Insert(0, new Profile { Name = defaultName });
            return profiles;
        }

        public static Profile NewAccount(List<Profile> existing)
        {
            int number = 1;
            string name;
            do { name = "Account " + number++; }
            while (existing.Exists(profile => StringComparer.OrdinalIgnoreCase.Equals(profile.Name, name)));
            return new Profile { Id = Guid.NewGuid(), Name = name, LoginOnly = true, AwaitingLogin = true };
        }

        public static bool IsValidName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 48 || name != name.Trim()) return false;
            foreach (var character in name)
                if (char.IsControl(character)) return false;
            return true;
        }

        public string ProfileDirectory(Profile profile)
        {
            if (profile.IsDefault) throw new ArgumentException("The default profile uses Codex's own storage location.");
            return Path.Combine(root, "profiles", profile.Id.ToString("N"));
        }

        public string CodexHome(Profile profile)
        {
            return profile.IsDefault
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex")
                : Path.Combine(ProfileDirectory(profile), "codex");
        }

        public IEnumerable<Profile> StoredProfiles(IEnumerable<Profile> registered)
        {
            var known = new HashSet<Guid>();
            foreach (var entry in registered)
                if (!entry.IsDefault && known.Add(entry.Id)) yield return entry;

            string directory = Path.Combine(root, "profiles");
            if (!Directory.Exists(directory)) yield break;
            foreach (string path in Directory.EnumerateDirectories(directory))
            {
                Guid id;
                if (Guid.TryParseExact(Path.GetFileName(path), "N", out id) && id != Guid.Empty && known.Add(id))
                    yield return new Profile { Id = id, Name = "Saved account" };
            }
        }

        public string SettingsPath { get { return Path.Combine(root, "settings.json"); } }

        public bool SingleWindow
        {
            get { return File.Exists(Path.Combine(root, "single-window")); }
            set
            {
                string setting = Path.Combine(root, "single-window");
                if (value)
                {
                    Directory.CreateDirectory(root);
                    using (File.Open(setting, FileMode.OpenOrCreate)) { }
                }
                else File.Delete(setting);
            }
        }

        public void Save(List<Profile> profiles)
        {
            Directory.CreateDirectory(root);
            var entries = profiles.FindAll(profile => !profile.IsDefault);
            string temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    serializer.WriteObject(stream, entries);
                    stream.Flush(true);
                }
                if (File.Exists(index)) File.Replace(temporary, index, null);
                else File.Move(temporary, index);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
