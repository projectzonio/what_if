using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace NightRacer.Physics.Plugins.SimLite
{
    /// <summary>
    /// Handling data of sim-lite as a plugin-owned JSON file (same convention as arcade-u2, no shared code: plugins never reference each other).
    /// The JSON members are the <see cref="SimLiteParams"/> fields in camelCase, grouped in sections; the field initialisers are the defaults and
    /// handling.default.json next to the project carries exactly the same values (a test enforces it). A file may be partial: omitted values keep the default.
    /// An invalid file is rejected as a whole. Ranges and cross-field rules are <see cref="SimLiteParams.Validate"/>.
    /// Interim carrier (RG-024 convention, not part of SDK v1): the environment variable <see cref="EnvVar"/> holds the path. <see cref="Load"/> is THE one place
    /// that reads it; RG-022 replaces the carrier there. Called from Initialize, never from Step.
    /// </summary>
    public static class SimLiteHandling
    {
        public const int SchemaVersion = 1;
        public const string EnvVar = "NIGHTRACER_HANDLING_JSON";
        public const string DefaultsSource = "compiled defaults";
        public const string DefaultName = "sim-lite-default";

        private static readonly string[][] Sections =
        {
            new[] { "tyre", "Mu0", "LoadSensitivity", "NominalLoadN", "LatPeakDeg", "LongPeakSlip", "ShapeC", "FrontLatScale", "RearLatScale", "RelaxLengthM", "LowSpeedLatMps", "LowSpeedLongMps" },
            new[] { "wheel", "WheelInertiaKgM2", "DiffLockNmsPerRad" },
            new[] { "suspension", "FrontHz", "RearHz", "DampingRatio", "BumpStopStartM", "BumpStopFactor" },
            new[] { "steering", "SteerTimeConstantS", "SteerScaleStartMps", "SteerScaleEndMps", "SteerMinScale" },
            new[] { "engine", "IdleRpm", "RedlineRpm", "LimiterHysteresisRpm", "PeakTorqueNm", "TorqueRpm", "TorqueFactor", "EngineInertiaKgM2", "EngineBrakeNm", "LaunchRpm" },
            new[]
            {
                "transmission", "GearRatios", "ReverseRatio", "FinalDrive", "Efficiency", "ShiftTimeS", "LaunchEngageS", "ShiftEngageS", "UpshiftRpm", "UpshiftRpmLight",
                "DownshiftRpm", "DownshiftRpmLight", "MinShiftIntervalS", "ManualHoldS", "ReverseTorqueScale", "MaxReverseSpeedMps", "StandstillSpeedMps", "ReverseDwellS", "NeutralDwellS",
            },
            new[] { "brakes", "BrakeTorqueFrontNm", "BrakeTorqueRearNm", "HandbrakeTorqueRearNm", "AbsLevel", "TcLevel" },
            new[] { "aero", "DragArea", "DownforceArea", "RollingCoefficient" },
            new[] { "boost", "BoostTorqueScale", "BoostMaxSpeedScale" },
        };

        /// <summary>Public fields of <see cref="SimLiteParams"/> that no section lists (a test requires none).</summary>
        public static IList<string> UnmappedFields()
        {
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (string[] s in Sections)
                for (int i = 1; i < s.Length; i++) listed.Add(s[i]);
            var missing = new List<string>();
            foreach (FieldInfo f in typeof(SimLiteParams).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (!listed.Contains(f.Name)) missing.Add(f.Name);
            return missing;
        }

        /// <summary>Loads from the carrier. <paramref name="source"/> is the path used or <see cref="DefaultsSource"/>; <paramref name="error"/> is empty on success.</summary>
        public static SimLiteParams Load(out string source, out string error)
        {
            string path = Environment.GetEnvironmentVariable(EnvVar);
            if (string.IsNullOrEmpty(path))
            {
                source = DefaultsSource;
                error = "";
                return new SimLiteParams();
            }

            return LoadFile(path, out source, out error);
        }

        /// <summary>Loads a specific file (same fallback rule: an unreadable or invalid file gives the defaults and the reason).</summary>
        public static SimLiteParams LoadFile(string path, out string source, out string error)
        {
            try
            {
                if (TryParse(File.ReadAllText(path), out SimLiteParams p, out error))
                {
                    source = path;
                    return p;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                error = "cannot read handling file: " + ex.Message;
            }

            error = "handling file '" + path + "' rejected, using the compiled defaults: " + error;
            source = DefaultsSource;
            return new SimLiteParams();
        }

        /// <summary>Parses a (possibly partial) handling JSON on top of the defaults. On failure nothing is returned and the reason names the value.</summary>
        public static bool TryParse(string json, out SimLiteParams parameters, out string error)
        {
            parameters = null;
            if (!MiniJson.TryParse(json, out object root, out error)) { error = "invalid JSON: " + error; return false; }
            if (!(root is Dictionary<string, object> top)) { error = "top level must be a JSON object"; return false; }
            if (!top.TryGetValue("schemaVersion", out object sv) || !(sv is double sd) || sd != SchemaVersion) { error = "schemaVersion must be " + SchemaVersion; return false; }

            var p = new SimLiteParams();
            foreach (KeyValuePair<string, object> kv in top)
            {
                if (kv.Key == "schemaVersion") continue;
                if (kv.Key == "name" || kv.Key == "note")
                {
                    if (!(kv.Value is string)) { error = kv.Key + " must be a string"; return false; }
                    continue;
                }

                string[] section = Array.Find(Sections, s => s[0] == kv.Key);
                if (section == null) { error = "unknown section '" + kv.Key + "'"; return false; }
                if (!(kv.Value is Dictionary<string, object> body)) { error = "section '" + kv.Key + "' must be an object"; return false; }
                foreach (KeyValuePair<string, object> item in body)
                {
                    string path = kv.Key + "." + item.Key;
                    FieldInfo f = null;
                    for (int i = 1; i < section.Length && f == null; i++)
                        if (Camel(section[i]) == item.Key) f = typeof(SimLiteParams).GetField(section[i]);
                    if (f == null) { error = "unknown value '" + path + "'"; return false; }
                    if (f.FieldType == typeof(float[]))
                    {
                        if (!(item.Value is List<object> list) || list.Count == 0) { error = path + " must be a non-empty array of numbers"; return false; }
                        var arr = new float[list.Count];
                        for (int i = 0; i < arr.Length; i++)
                            if (!Finite(list[i], out arr[i])) { error = path + "[" + i + "] must be a finite number"; return false; }
                        f.SetValue(p, arr);
                    }
                    else
                    {
                        if (!Finite(item.Value, out float v)) { error = path + " must be a finite number"; return false; }
                        f.SetValue(p, v);
                    }
                }
            }

            if (!p.Validate(out error)) return false;
            parameters = p;
            return true;
        }

        /// <summary>Canonical JSON text (stable order, invariant culture, shortest round-trip floats). handling.default.json is this text for the defaults.</summary>
        public static string ToJson(SimLiteParams p, string name = DefaultName)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"schemaVersion\": ").Append(SchemaVersion).Append(",\n  \"name\": \"").Append(name).Append('"');
            foreach (string[] s in Sections)
            {
                sb.Append(",\n  \"").Append(s[0]).Append("\": {\n");
                for (int i = 1; i < s.Length; i++)
                {
                    if (i > 1) sb.Append(",\n");
                    sb.Append("    \"").Append(Camel(s[i])).Append("\": ");
                    object v = typeof(SimLiteParams).GetField(s[i]).GetValue(p);
                    if (v is float[] arr)
                    {
                        sb.Append('[');
                        for (int k = 0; k < arr.Length; k++) sb.Append(k > 0 ? ", " : "").Append(arr[k].ToString("R", CultureInfo.InvariantCulture));
                        sb.Append(']');
                    }
                    else sb.Append(((float)v).ToString("R", CultureInfo.InvariantCulture));
                }

                sb.Append("\n  }");
            }

            sb.Append("\n}\n");
            return sb.ToString();
        }

        private static string Camel(string field) => char.ToLowerInvariant(field[0]) + field.Substring(1);

        private static bool Finite(object o, out float v)
        {
            v = 0f;
            if (!(o is double d) || double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d) > 1e9) return false;
            v = (float)d;
            return true;
        }
    }
}
