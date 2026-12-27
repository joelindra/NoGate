using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace NoGate
{
    // Explicit portable allowlist. Profiles, identities, executable paths, launch
    // policy and the auto-switch permission never cross machines.
    internal sealed class SettingsBackup
    {
        public int Version, Palette, Minutes, Threshold, Delay;
        public bool MaskEmails, MinimizeToTray, ResetAlerts, DynamicIcon, CheckUpdates,
            Hotkey, Motion, Adaptive, Alerts;

        public static SettingsBackup From(Preferences p)
        {
            return new SettingsBackup { Version = 1, Palette = p.Palette, Minutes = p.Minutes,
                Threshold = p.Threshold, Delay = p.AutoSwitchDelaySeconds, MaskEmails = p.MaskEmails,
                MinimizeToTray = p.MinimizeToTray, ResetAlerts = p.ResetAlerts, DynamicIcon = p.DynamicIcon,
                CheckUpdates = p.CheckUpdates, Hotkey = p.Hotkey, Motion = p.Motion, Adaptive = p.Adaptive, Alerts = p.Alerts };
        }

        public void Export(string path)
        {
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(this));
        }

        public static SettingsBackup Import(string path)
        {
            if (new FileInfo(path).Length > 16384) throw new InvalidDataException();
            var json = new JavaScriptSerializer { RecursionLimit = 3, MaxJsonLength = 16384 };
            var fields = json.DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>;
            var schema = typeof(SettingsBackup).GetFields();
            if (fields == null || fields.Count != schema.Length) throw new InvalidDataException();
            foreach (var field in schema)
            {
                object value;
                if (!fields.TryGetValue(field.Name, out value) || value == null || value.GetType() != field.FieldType)
                    throw new InvalidDataException();
            }
            var result = json.ConvertToType<SettingsBackup>(fields);
            if (result.Version != 1 || result.Palette < 0 || result.Palette >= Theme.Names.Length ||
                result.Minutes < 1 || result.Minutes > 120 || result.Threshold < 1 || result.Threshold > 100 ||
                result.Delay < Preferences.MinSwitchDelay || result.Delay > Preferences.MaxSwitchDelay)
                throw new InvalidDataException();
            return result;
        }
    }
}
