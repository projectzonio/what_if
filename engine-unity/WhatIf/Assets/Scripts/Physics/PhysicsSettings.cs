using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>A user override of one plugin's handling file (RG-022). <see cref="file"/> is relative to the UserData folder or absolute.</summary>
    [Serializable]
    public class PhysicsHandlingOverride
    {
        public string plugin = "";
        public string file = "";
    }

    /// <summary>
    /// Content of physics.default.json / UserData/physics.json (RG-022). Same layering and rules as the input / camera / HUD settings: an invalid
    /// layer is rejected as a whole and the previous layer stays. Selects the physics plugin of the drive mode; `--plugin &lt;id&gt;` overrides it.
    /// </summary>
    [Serializable]
    public class PhysicsSettings
    {
        public const int CurrentVersion = 1;
        public int version = CurrentVersion;
        /// <summary>Plugin id (plugin.json "id") the drive mode uses.</summary>
        public string plugin = "arcade-u2";
        /// <summary>Optional handling file per plugin; replaces the plugin's manifest "config" file (see HandlingCarrier).</summary>
        public PhysicsHandlingOverride[] handling = new PhysicsHandlingOverride[0];

        static readonly Regex IdPattern = new Regex("^[a-z0-9]+(-[a-z0-9]+)*$");

        public PhysicsSettings Clone() { return JsonUtility.FromJson<PhysicsSettings>(JsonUtility.ToJson(this)); }

        /// <summary>The compiled-in defaults; physics.default.json must say the same (the physics unit test compares them).</summary>
        public static PhysicsSettings BuiltIn() { return new PhysicsSettings { version = CurrentVersion, plugin = "arcade-u2", handling = new PhysicsHandlingOverride[0] }; }

        public static bool ValidId(string id) { return id != null && id.Length >= 2 && id.Length <= 48 && IdPattern.IsMatch(id); }

        public List<string> Validate()
        {
            var e = new List<string>();
            if (version != CurrentVersion) e.Add("version must be " + CurrentVersion + " (is " + version + ")");
            if (!ValidId(plugin)) e.Add("plugin must be a plugin id (2-48 characters a-z 0-9 -), is '" + plugin + "'");
            if (handling == null) handling = new PhysicsHandlingOverride[0];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < handling.Length; i++)
            {
                PhysicsHandlingOverride h = handling[i];
                if (h == null) { e.Add("handling[" + i + "]: missing"); continue; }
                if (!ValidId(h.plugin)) e.Add("handling[" + i + "].plugin must be a plugin id, is '" + h.plugin + "'");
                else if (!seen.Add(h.plugin)) e.Add("handling[" + i + "].plugin '" + h.plugin + "' appears twice");
                if (string.IsNullOrEmpty(h.file) || !h.file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) e.Add("handling[" + i + "].file must name a .json file, is '" + h.file + "'");
            }
            return e;
        }

        /// <summary>The user's handling file for <paramref name="id"/> as an absolute path (relative entries resolve against <paramref name="userDir"/>), or null.</summary>
        public string HandlingFileFor(string id, string userDir)
        {
            if (handling == null) return null;
            foreach (PhysicsHandlingOverride h in handling)
                if (h != null && h.plugin == id && !string.IsNullOrEmpty(h.file)) return Path.IsPathRooted(h.file) ? h.file : Path.GetFullPath(Path.Combine(userDir, h.file));
            return null;
        }
    }

    /// <summary>Result of loading the physics settings (see <see cref="PhysicsSettingsLoader.Load"/>).</summary>
    public sealed class PhysicsSettingsResult
    {
        public PhysicsSettings Settings;
        /// <summary>"built-in", "defaults-file" or "defaults-file+user" (the last layer that was accepted).</summary>
        public string Source = "built-in";
        public bool DefaultsFileUsed, UserFileUsed;
        /// <summary>The plugin id of the shipped layers only (built-in or defaults file, never the user file): the fallback when the selection is unavailable.</summary>
        public string DefaultPlugin = "arcade-u2";
        public readonly List<string> Messages = new List<string>();
    }

    public static class PhysicsSettingsLoader
    {
        public const string DefaultsRelativePath = "Settings/physics.default.json";
        public const string UserFileName = "physics.json";

        /// <summary>StreamingAssets/Settings/physics.default.json</summary>
        public static string DefaultsPath => Path.Combine(Application.streamingAssetsPath, DefaultsRelativePath);

        /// <summary>&lt;player folder&gt;/UserData (next to the executable, portable, ADR-014; same rule as input.json, camera.json and hud.json).</summary>
        public static string UserDir => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "UserData");

        public static string UserPath => Path.Combine(UserDir, UserFileName);

        static PhysicsSettings Layer(PhysicsSettings baseline, string json, string label, out string error)
        {
            error = null;
            PhysicsSettings candidate = baseline.Clone();
            if (string.IsNullOrWhiteSpace(json)) { error = label + ": empty"; return null; }
            try { JsonUtility.FromJsonOverwrite(json, candidate); }
            catch (Exception e) { error = label + ": not valid JSON (" + e.Message + ")"; return null; }
            List<string> errors = candidate.Validate();
            if (errors.Count > 0) { error = label + ": " + string.Join("; ", errors); return null; }
            return candidate;
        }

        /// <summary>Pure parsing. Null json = that layer is absent. An invalid layer is rejected as a whole, the previous layer stays. Never throws.</summary>
        public static PhysicsSettingsResult Parse(string defaultsJson, string userJson)
        {
            var res = new PhysicsSettingsResult { Settings = PhysicsSettings.BuiltIn() };
            res.DefaultPlugin = res.Settings.plugin;
            if (defaultsJson == null) res.Messages.Add("defaults file missing: using the built-in defaults");
            else
            {
                PhysicsSettings d = Layer(res.Settings, defaultsJson, "defaults file", out string err);
                if (d == null) res.Messages.Add(err + " -> using the built-in defaults");
                else { res.Settings = d; res.Source = "defaults-file"; res.DefaultsFileUsed = true; res.DefaultPlugin = d.plugin; }
            }
            if (userJson != null)
            {
                PhysicsSettings u = Layer(res.Settings, userJson, "user file", out string err);
                if (u == null) res.Messages.Add(err + " -> ignoring the user file, using " + res.Source);
                else { res.Settings = u; res.Source = res.Source + "+user"; res.UserFileUsed = true; }
            }
            return res;
        }

        static string ReadOrNull(string path, PhysicsSettingsResult messages, string label)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch (Exception e) { messages.Messages.Add(label + " cannot be read (" + e.Message + ")"); return null; }
        }

        /// <summary>Reads both files, parses and logs ONE warning line per rejected layer. A missing user file is normal and silent. Never throws.</summary>
        public static PhysicsSettingsResult Load(string defaultsPath, string userPath)
        {
            var io = new PhysicsSettingsResult();
            string d = ReadOrNull(defaultsPath, io, "defaults file");
            string u = ReadOrNull(userPath, io, "user file");
            PhysicsSettingsResult res = Parse(d, u);
            res.Messages.InsertRange(0, io.Messages);
            foreach (string m in res.Messages) Debug.LogWarning("[NightRacer] physics settings: " + m);
            Debug.Log("[NightRacer] physics settings: source " + res.Source + ", plugin '" + res.Settings.plugin + "' (defaults " + defaultsPath + ", user " + userPath + (u == null ? " not present" : "") + ")");
            return res;
        }

        /// <summary>
        /// RG-037: stores <paramref name="plugin"/> as the user's plugin choice in UserData/physics.json (the other user keys, e.g. handling overrides, are kept).
        /// Returns "" on success, else the reason. Never throws; an unreadable or invalid existing user file is replaced as a whole by the new choice.
        /// </summary>
        public static string SaveUserPlugin(string plugin)
        {
            try
            {
                if (!PhysicsSettings.ValidId(plugin)) return "not a plugin id: " + plugin;
                PhysicsSettings s = PhysicsSettings.BuiltIn();
                if (File.Exists(UserPath))
                {
                    PhysicsSettings old = Layer(s, File.ReadAllText(UserPath), "user file", out string err);
                    if (old != null) s = old;
                }
                s.plugin = plugin;
                Directory.CreateDirectory(UserDir);
                File.WriteAllText(UserPath, JsonUtility.ToJson(s, true));
                return "";
            }
            catch (Exception e) { return e.Message; }
        }

        public static PhysicsSettingsResult LoadDefaultLocations() { return Load(DefaultsPath, UserPath); }
    }
}
