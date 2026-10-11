using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace NightRacer.Game
{
    [Serializable]
    public class KeyboardBindingsDto
    {
        // UnityEngine.KeyCode names. Several keys per action are allowed.
        public string[] throttle, brake, steerLeft, steerRight, handbrake, nitro, shiftUp, shiftDown, reset;
        // RG-032: camera-next and the free-look keys. All optional (an empty list = unbound).
        public string[] cameraNext, lookLeft, lookRight, lookUp, lookDown;
    }

    [Serializable]
    public class GamepadBindingsDto
    {
        // PadControl names. steer must be a stick axis; the other actions can use a trigger, a stick axis or a button.
        public string steer, throttle, brake, handbrake, nitro, shiftUp, shiftDown, reset;
        // RG-032: camera-next (button, optional) and the free-look sticks (lookX must be LeftStickX or RightStickX, lookY LeftStickY or RightStickY; empty = unbound).
        public string cameraNext, lookX, lookY;
    }

    [Serializable]
    public class AxisSettingsDto
    {
        /// <summary>0..0.9. Input below this is 0, the rest is rescaled to 0..1.</summary>
        public float deadzone;
        /// <summary>0.1..5. Multiplies the shaped value, the result is clamped (more than 1 saturates early).</summary>
        public float sensitivity;
        /// <summary>0.25..4. Response curve exponent: 1 linear, above 1 finer around the centre.</summary>
        public float curve;
        /// <summary>0..1 s. Time constant of an exponential smoothing; 0 = off.</summary>
        public float smoothingS;
        public bool invert;
    }

    [Serializable]
    public class DigitalSettingsDto
    {
        /// <summary>Units per second the keyboard steer moves away from the centre.</summary>
        public float steerRiseRate;
        /// <summary>Units per second the keyboard steer moves back toward the centre (also when the opposite key is pressed, until it crosses 0).</summary>
        public float steerReturnRate;
        /// <summary>Units per second a key / button pedal moves toward 1, and back toward 0.</summary>
        public float pedalRiseRate, pedalFallRate;
    }

    /// <summary>Content of input.default.json / UserData/input.json (RG-031). Public fields so JsonUtility fills them. A user file may contain only the members it overrides.</summary>
    [Serializable]
    public class InputSettings
    {
        public const int CurrentVersion = 1;
        public int version = CurrentVersion;
        /// <summary>"auto", "keyboard" or "gamepad".</summary>
        public string device = "auto";
        public KeyboardBindingsDto keyboard = new KeyboardBindingsDto();
        public GamepadBindingsDto gamepad = new GamepadBindingsDto();
        public AxisSettingsDto steer = new AxisSettingsDto();
        public AxisSettingsDto throttle = new AxisSettingsDto();
        public AxisSettingsDto brake = new AxisSettingsDto();
        public AxisSettingsDto handbrake = new AxisSettingsDto();
        /// <summary>RG-032: shaping of the free-look stick (the keyboard look keys are digital and bypass it). smoothingS is ignored.</summary>
        public AxisSettingsDto look = new AxisSettingsDto();
        public DigitalSettingsDto digital = new DigitalSettingsDto();

        /// <summary>The compiled-in defaults. input.default.json must say the same (a test compares them); this is the last resort when the file is missing or broken.</summary>
        public static InputSettings BuiltIn()
        {
            return new InputSettings
            {
                version = CurrentVersion,
                device = "auto",
                keyboard = new KeyboardBindingsDto
                {
                    throttle = new[] { "W", "UpArrow" }, brake = new[] { "S", "DownArrow" },
                    steerLeft = new[] { "A", "LeftArrow" }, steerRight = new[] { "D", "RightArrow" },
                    handbrake = new[] { "Space" }, nitro = new[] { "LeftShift" },
                    shiftUp = new[] { "E" }, shiftDown = new[] { "Q" }, reset = new[] { "R" },
                    cameraNext = new[] { "C" }, lookLeft = new[] { "J" }, lookRight = new[] { "L" }, lookUp = new[] { "I" }, lookDown = new[] { "K" },
                },
                gamepad = new GamepadBindingsDto
                {
                    steer = "LeftStickX", throttle = "RightTrigger", brake = "LeftTrigger", handbrake = "X",
                    nitro = "B", shiftUp = "RightShoulder", shiftDown = "LeftShoulder", reset = "Back",
                    cameraNext = "Y", lookX = "RightStickX", lookY = "RightStickY",
                },
                steer = new AxisSettingsDto { deadzone = 0.12f, sensitivity = 1f, curve = 1.4f, smoothingS = 0.04f, invert = false },
                throttle = new AxisSettingsDto { deadzone = 0.04f, sensitivity = 1f, curve = 1f, smoothingS = 0f, invert = false },
                brake = new AxisSettingsDto { deadzone = 0.04f, sensitivity = 1f, curve = 1f, smoothingS = 0f, invert = false },
                handbrake = new AxisSettingsDto { deadzone = 0.04f, sensitivity = 1f, curve = 1f, smoothingS = 0f, invert = false },
                look = new AxisSettingsDto { deadzone = 0.15f, sensitivity = 1f, curve = 1.4f, smoothingS = 0f, invert = false },
                digital = new DigitalSettingsDto { steerRiseRate = 2.5f, steerReturnRate = 4f, pedalRiseRate = 6f, pedalFallRate = 8f },
            };
        }

        public InputSettings Clone() { return JsonUtility.FromJson<InputSettings>(JsonUtility.ToJson(this)); }

        public InputDeviceMode DeviceMode
        {
            get
            {
                switch (device)
                {
                    case "keyboard": return InputDeviceMode.Keyboard;
                    case "gamepad": return InputDeviceMode.Gamepad;
                    default: return InputDeviceMode.Auto;
                }
            }
        }

        // ------------------------------------------------------------------ validation

        static bool Fin(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        static void CheckAxis(string name, AxisSettingsDto a, List<string> errors)
        {
            if (a == null) { errors.Add(name + ": missing"); return; }
            if (!Fin(a.deadzone) || a.deadzone < 0f || a.deadzone > 0.9f) errors.Add(name + ".deadzone must be 0..0.9 (is " + a.deadzone.ToString(CultureInfo.InvariantCulture) + ")");
            if (!Fin(a.sensitivity) || a.sensitivity < 0.1f || a.sensitivity > 5f) errors.Add(name + ".sensitivity must be 0.1..5 (is " + a.sensitivity.ToString(CultureInfo.InvariantCulture) + ")");
            if (!Fin(a.curve) || a.curve < 0.25f || a.curve > 4f) errors.Add(name + ".curve must be 0.25..4 (is " + a.curve.ToString(CultureInfo.InvariantCulture) + ")");
            if (!Fin(a.smoothingS) || a.smoothingS < 0f || a.smoothingS > 1f) errors.Add(name + ".smoothingS must be 0..1 (is " + a.smoothingS.ToString(CultureInfo.InvariantCulture) + ")");
        }

        static void CheckRate(string name, float v, List<string> errors)
        {
            if (!Fin(v) || v < 0.5f || v > 100f) errors.Add("digital." + name + " must be 0.5..100 (is " + v.ToString(CultureInfo.InvariantCulture) + ")");
        }

        static void CheckKeys(string name, string[] keys, bool required, List<string> errors)
        {
            if (keys == null || keys.Length == 0)
            {
                if (required) errors.Add("keyboard." + name + ": at least one key is required");
                return;
            }
            foreach (string k in keys)
                if (!TryKey(k, out _)) errors.Add("keyboard." + name + ": unknown key '" + k + "'");
        }

        /// <summary>Parses a KeyCode name. Numeric strings are refused (Enum.TryParse would accept "5").</summary>
        public static bool TryKey(string name, out KeyCode key)
        {
            key = KeyCode.None;
            if (string.IsNullOrEmpty(name) || !char.IsLetter(name[0])) return false;
            return Enum.TryParse(name, true, out key) && key != KeyCode.None;
        }

        static void CheckPad(string name, string control, bool mustBeStick, bool required, List<string> errors)
        {
            if (string.IsNullOrEmpty(control))
            {
                if (required) errors.Add("gamepad." + name + ": a control is required");
                return;
            }
            if (!XInputSource.TryControl(control, out PadControl c)) { errors.Add("gamepad." + name + ": unknown control '" + control + "'"); return; }
            if (mustBeStick && c != PadControl.LeftStickX && c != PadControl.RightStickX) errors.Add("gamepad." + name + " must be LeftStickX or RightStickX (is '" + control + "')");
        }

        static void CheckLookPad(string name, string control, PadControl a, PadControl b, List<string> errors)
        {
            if (string.IsNullOrEmpty(control)) return;   // unbound
            if (!XInputSource.TryControl(control, out PadControl c)) { errors.Add("gamepad." + name + ": unknown control '" + control + "'"); return; }
            if (c != a && c != b) errors.Add("gamepad." + name + " must be " + a + " or " + b + " (is '" + control + "')");
        }

        /// <summary>Checks ranges and that every binding name resolves. An empty list means valid.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (version != CurrentVersion) errors.Add("version must be " + CurrentVersion + " (is " + version + ")");
            if (device != "auto" && device != "keyboard" && device != "gamepad") errors.Add("device must be auto, keyboard or gamepad (is '" + device + "')");
            CheckAxis("steer", steer, errors); CheckAxis("throttle", throttle, errors); CheckAxis("brake", brake, errors); CheckAxis("handbrake", handbrake, errors); CheckAxis("look", look, errors);
            if (digital == null) errors.Add("digital: missing");
            else
            {
                CheckRate("steerRiseRate", digital.steerRiseRate, errors); CheckRate("steerReturnRate", digital.steerReturnRate, errors);
                CheckRate("pedalRiseRate", digital.pedalRiseRate, errors); CheckRate("pedalFallRate", digital.pedalFallRate, errors);
            }
            if (keyboard == null) errors.Add("keyboard: missing");
            else
            {
                CheckKeys("throttle", keyboard.throttle, true, errors); CheckKeys("brake", keyboard.brake, true, errors);
                CheckKeys("steerLeft", keyboard.steerLeft, true, errors); CheckKeys("steerRight", keyboard.steerRight, true, errors);
                CheckKeys("handbrake", keyboard.handbrake, false, errors); CheckKeys("nitro", keyboard.nitro, false, errors);
                CheckKeys("shiftUp", keyboard.shiftUp, false, errors); CheckKeys("shiftDown", keyboard.shiftDown, false, errors); CheckKeys("reset", keyboard.reset, false, errors);
                CheckKeys("cameraNext", keyboard.cameraNext, false, errors);
                CheckKeys("lookLeft", keyboard.lookLeft, false, errors); CheckKeys("lookRight", keyboard.lookRight, false, errors);
                CheckKeys("lookUp", keyboard.lookUp, false, errors); CheckKeys("lookDown", keyboard.lookDown, false, errors);
            }
            if (gamepad == null) errors.Add("gamepad: missing");
            else
            {
                CheckPad("steer", gamepad.steer, true, true, errors);
                CheckPad("throttle", gamepad.throttle, false, true, errors); CheckPad("brake", gamepad.brake, false, true, errors);
                CheckPad("handbrake", gamepad.handbrake, false, false, errors); CheckPad("nitro", gamepad.nitro, false, false, errors);
                CheckPad("shiftUp", gamepad.shiftUp, false, false, errors); CheckPad("shiftDown", gamepad.shiftDown, false, false, errors); CheckPad("reset", gamepad.reset, false, false, errors);
                CheckPad("cameraNext", gamepad.cameraNext, false, false, errors);
                CheckLookPad("lookX", gamepad.lookX, PadControl.LeftStickX, PadControl.RightStickX, errors);
                CheckLookPad("lookY", gamepad.lookY, PadControl.LeftStickY, PadControl.RightStickY, errors);
            }
            return errors;
        }
    }

    /// <summary>Result of loading the settings. Messages are what happened (all of them are logged by <see cref="InputSettingsLoader.Load"/>).</summary>
    public sealed class InputSettingsResult
    {
        public InputSettings Settings;
        /// <summary>"built-in", "defaults-file" or "defaults-file+user" (the last layer that was accepted).</summary>
        public string Source = "built-in";
        public bool DefaultsFileUsed, UserFileUsed;
        public readonly List<string> Messages = new List<string>();
    }

    public static class InputSettingsLoader
    {
        public const string DefaultsRelativePath = "Settings/input.default.json";
        public const string UserFileName = "input.json";

        /// <summary>StreamingAssets/Settings/input.default.json</summary>
        public static string DefaultsPath => Path.Combine(Application.streamingAssetsPath, DefaultsRelativePath);

        /// <summary>
        /// &lt;player folder&gt;/UserData/input.json: next to the executable (the parent of NightRacer_Data) so the game stays portable (ADR-014).
        /// In the editor the parent of Assets is used. Application.persistentDataPath is on C: and is deliberately not used.
        /// </summary>
        public static string UserPath => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "UserData", UserFileName);

        // Applies one layer on top of a copy of 'baseline'. Returns null (and the reason in 'error') when the layer is not valid JSON or fails validation.
        static InputSettings Layer(InputSettings baseline, string json, string label, out string error)
        {
            error = null;
            InputSettings candidate = baseline.Clone();
            if (string.IsNullOrWhiteSpace(json)) { error = label + ": empty"; return null; }
            try { JsonUtility.FromJsonOverwrite(json, candidate); }
            catch (Exception e) { error = label + ": not valid JSON (" + e.Message + ")"; return null; }
            List<string> errors = candidate.Validate();
            if (errors.Count > 0) { error = label + ": " + string.Join("; ", errors); return null; }
            return candidate;
        }

        /// <summary>
        /// Pure parsing (no file access, no logging). Null json = that layer is absent. A layer that is invalid is rejected as a whole and the previous
        /// layer stays in force: broken user file -> defaults file; broken defaults file -> the built-in defaults. Never throws.
        /// </summary>
        public static InputSettingsResult Parse(string defaultsJson, string userJson)
        {
            var res = new InputSettingsResult { Settings = InputSettings.BuiltIn() };
            if (defaultsJson == null) res.Messages.Add("defaults file missing: using the built-in defaults");
            else
            {
                InputSettings d = Layer(res.Settings, defaultsJson, "defaults file", out string err);
                if (d == null) res.Messages.Add(err + " -> using the built-in defaults");
                else { res.Settings = d; res.Source = "defaults-file"; res.DefaultsFileUsed = true; }
            }
            if (userJson != null)
            {
                InputSettings u = Layer(res.Settings, userJson, "user file", out string err);
                if (u == null) res.Messages.Add(err + " -> ignoring the user file, using " + res.Source);
                else { res.Settings = u; res.Source = res.Source + "+user"; res.UserFileUsed = true; }
            }
            return res;
        }

        static string ReadOrNull(string path, InputSettingsResult messages, string label)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch (Exception e) { messages.Messages.Add(label + " cannot be read (" + e.Message + ")"); return null; }
        }

        /// <summary>Reads both files, parses and logs one line per message. Missing user file is normal and silent. Never throws.</summary>
        public static InputSettingsResult Load(string defaultsPath, string userPath)
        {
            var io = new InputSettingsResult();
            string d = ReadOrNull(defaultsPath, io, "defaults file");
            string u = ReadOrNull(userPath, io, "user file");
            InputSettingsResult res = Parse(d, u);
            res.Messages.InsertRange(0, io.Messages);
            foreach (string m in res.Messages) Debug.LogWarning("[NightRacer] input settings: " + m);
            Debug.Log("[NightRacer] input settings: source " + res.Source + " (defaults " + defaultsPath + ", user " + userPath + (u == null ? " not present" : "") + ")");
            return res;
        }

        public static InputSettingsResult LoadDefaultLocations() { return Load(DefaultsPath, UserPath); }
    }
}
