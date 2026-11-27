using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// Content of hud.default.json / UserData/hud.json (RG-033). Same layering and rules as the input and camera settings:
    /// an invalid layer is rejected as a whole, the previous layer stays (broken user file -> defaults file -> built-in).
    /// </summary>
    [Serializable]
    public class HudSettings
    {
        public const int CurrentVersion = 1;
        public int version = CurrentVersion;
        /// <summary>HUD on/off. Off draws nothing (the debug overlay included).</summary>
        public bool enabled = true;
        /// <summary>"kmh" or "mph".</summary>
        public string units = "kmh";
        /// <summary>KeyCode name that toggles the debug overlay.</summary>
        public string overlayKey = "F3";
        /// <summary>Runtime switch for the debug overlay. false = the overlay can neither be shown nor toggled (the retail build also removes the code, see HudController.OverlayCompiledIn).</summary>
        public bool overlayAllowed = true;
        /// <summary>The overlay is visible at start. Default off in drive mode.</summary>
        public bool overlayStartsOn = false;
        /// <summary>"dial" (round gauge) or "bar" (segmented bar).</summary>
        public string tachometer = "dial";
        /// <summary>Multiplier on the HUD size, which already follows the screen height (1.0 at 720 px).</summary>
        public float scale = 1f;
        /// <summary>Tachometer range end and start of the red zone (rpm). Only used when the plugin reports GearboxTelemetry.</summary>
        public float rpmGaugeMax = 8000f;
        public float rpmRedline = 7000f;

        public HudSettings Clone() { return JsonUtility.FromJson<HudSettings>(JsonUtility.ToJson(this)); }

        public bool Mph => units == "mph";
        public bool Dial => tachometer == "dial";

        /// <summary>The compiled-in defaults. hud.default.json must say the same (a test compares them); last resort when the file is missing or broken.</summary>
        public static HudSettings BuiltIn() { return new HudSettings(); }

        static bool Fin(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
        static string S(float v) { return v.ToString(CultureInfo.InvariantCulture); }

        /// <summary>Checks ranges and names. An empty list means valid.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (version != CurrentVersion) errors.Add("version must be " + CurrentVersion + " (is " + version + ")");
            if (units != "kmh" && units != "mph") errors.Add("units must be kmh or mph (is '" + units + "')");
            if (tachometer != "dial" && tachometer != "bar") errors.Add("tachometer must be dial or bar (is '" + tachometer + "')");
            if (!TryKey(overlayKey, out _)) errors.Add("overlayKey: unknown key '" + overlayKey + "'");
            if (!Fin(scale) || scale < 0.5f || scale > 3f) errors.Add("scale must be 0.5..3 (is " + S(scale) + ")");
            if (!Fin(rpmGaugeMax) || rpmGaugeMax < 1000f || rpmGaugeMax > 20000f) errors.Add("rpmGaugeMax must be 1000..20000 (is " + S(rpmGaugeMax) + ")");
            if (!Fin(rpmRedline) || rpmRedline < 500f || rpmRedline > 20000f) errors.Add("rpmRedline must be 500..20000 (is " + S(rpmRedline) + ")");
            if (Fin(rpmGaugeMax) && Fin(rpmRedline) && rpmRedline > rpmGaugeMax) errors.Add("rpmRedline must be <= rpmGaugeMax");
            return errors;
        }

        /// <summary>Same rule as the input settings (KeyCode name, numbers refused).</summary>
        public static bool TryKey(string name, out KeyCode key) { return InputSettings.TryKey(name, out key); }
    }

    /// <summary>Result of loading the HUD settings (see <see cref="HudSettingsLoader.Load"/>).</summary>
    public sealed class HudSettingsResult
    {
        public HudSettings Settings;
        /// <summary>"built-in", "defaults-file" or "defaults-file+user" (the last layer that was accepted).</summary>
        public string Source = "built-in";
        public bool DefaultsFileUsed, UserFileUsed;
        public readonly List<string> Messages = new List<string>();
    }

    public static class HudSettingsLoader
    {
        public const string DefaultsRelativePath = "Settings/hud.default.json";
        public const string UserFileName = "hud.json";

        /// <summary>StreamingAssets/Settings/hud.default.json</summary>
        public static string DefaultsPath => Path.Combine(Application.streamingAssetsPath, DefaultsRelativePath);

        /// <summary>&lt;player folder&gt;/UserData/hud.json (next to the executable, portable, ADR-014; same rule as input.json and camera.json).</summary>
        public static string UserPath => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "UserData", UserFileName);

        static HudSettings Layer(HudSettings baseline, string json, string label, out string error)
        {
            error = null;
            HudSettings candidate = baseline.Clone();
            if (string.IsNullOrWhiteSpace(json)) { error = label + ": empty"; return null; }
            try { JsonUtility.FromJsonOverwrite(json, candidate); }
            catch (Exception e) { error = label + ": not valid JSON (" + e.Message + ")"; return null; }
            List<string> errors = candidate.Validate();
            if (errors.Count > 0) { error = label + ": " + string.Join("; ", errors); return null; }
            return candidate;
        }

        /// <summary>Pure parsing. Null json = that layer is absent. An invalid layer is rejected as a whole, the previous layer stays. Never throws.</summary>
        public static HudSettingsResult Parse(string defaultsJson, string userJson)
        {
            var res = new HudSettingsResult { Settings = HudSettings.BuiltIn() };
            if (defaultsJson == null) res.Messages.Add("defaults file missing: using the built-in defaults");
            else
            {
                HudSettings d = Layer(res.Settings, defaultsJson, "defaults file", out string err);
                if (d == null) res.Messages.Add(err + " -> using the built-in defaults");
                else { res.Settings = d; res.Source = "defaults-file"; res.DefaultsFileUsed = true; }
            }
            if (userJson != null)
            {
                HudSettings u = Layer(res.Settings, userJson, "user file", out string err);
                if (u == null) res.Messages.Add(err + " -> ignoring the user file, using " + res.Source);
                else { res.Settings = u; res.Source = res.Source + "+user"; res.UserFileUsed = true; }
            }
            return res;
        }

        static string ReadOrNull(string path, HudSettingsResult messages, string label)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch (Exception e) { messages.Messages.Add(label + " cannot be read (" + e.Message + ")"); return null; }
        }

        /// <summary>Reads both files, parses and logs ONE warning line per rejected layer. A missing user file is normal and silent. Never throws.</summary>
        public static HudSettingsResult Load(string defaultsPath, string userPath)
        {
            var io = new HudSettingsResult();
            string d = ReadOrNull(defaultsPath, io, "defaults file");
            string u = ReadOrNull(userPath, io, "user file");
            HudSettingsResult res = Parse(d, u);
            res.Messages.InsertRange(0, io.Messages);
            foreach (string m in res.Messages) Debug.LogWarning("[NightRacer] hud settings: " + m);
            Debug.Log("[NightRacer] hud settings: source " + res.Source + " (defaults " + defaultsPath + ", user " + userPath + (u == null ? " not present" : "") + ")");
            return res;
        }

        public static HudSettingsResult LoadDefaultLocations() { return Load(DefaultsPath, UserPath); }
    }
}
