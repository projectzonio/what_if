using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NightRacer.Physics.PluginManifest
{
    /// <summary>
    /// Strict plugin.json reader. Closed schema (unknown members are rejected), every violation is collected, nothing throws for bad input.
    /// Path syntax is checked here (see <see cref="PluginPaths.CheckRelative"/>); file existence, containment and hash are the folder validator's job.
    /// </summary>
    public static class ManifestParser
    {
        public const int MaxManifestBytes = 64 * 1024;

        private static readonly HashSet<string> TopLevel = new HashSet<string>(StringComparer.Ordinal)
            { "schemaVersion", "id", "name", "version", "apiVersion", "entry", "sha256", "capabilities", "config" };
        private static readonly HashSet<string> EntryMembers = new HashSet<string>(StringComparer.Ordinal) { "assembly", "type" };

        public static bool TryParse(string json, out PluginManifestData manifest, List<PluginIssue> issues)
        {
            manifest = null;
            if (json == null) { issues.Add(new PluginIssue(PluginIssueCode.JsonSyntax, "", "manifest text is null")); return false; }
            if (!MiniJson.TryParse(json, out object root, out string error))
            {
                issues.Add(new PluginIssue(PluginIssueCode.JsonSyntax, "", error));
                return false;
            }
            var obj = root as Dictionary<string, object>;
            if (obj == null)
            {
                issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, "", "the manifest must be a JSON object"));
                return false;
            }

            int before = issues.Count;
            var m = new PluginManifestData();

            foreach (string key in obj.Keys)
                if (!TopLevel.Contains(key)) issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, key, "unknown member"));

            if (RequireNumber(obj, "schemaVersion", issues, out double sv) && sv != PluginManifestData.SchemaVersion)
                issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, "schemaVersion", "unsupported schemaVersion " + sv.ToString(CultureInfo.InvariantCulture) + " (this host reads " + PluginManifestData.SchemaVersion + ")"));

            if (RequireString(obj, "id", issues, out string id))
            {
                if (!IsValidId(id)) issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, "id", "must be 2-48 chars of a-z, 0-9 and '-', not starting/ending with '-' and without '--'"));
                m.Id = id;
            }
            if (RequireString(obj, "name", issues, out string name))
            {
                if (name.Length == 0 || name.Length > 80 || HasControl(name)) issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, "name", "must be 1-80 chars without control characters"));
                m.Name = name;
            }
            if (RequireString(obj, "version", issues, out string version))
            {
                if (!TryParseDotted(version, 3, out _)) issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, "version", "must be major.minor.patch (decimal, no leading zeros, no suffix)"));
                m.Version = version;
            }
            if (RequireString(obj, "apiVersion", issues, out string api))
            {
                if (TryParseDotted(api, 2, out int[] parts)) m.ApiVersion = new ApiVersion(parts[0], parts[1]);
                else issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, "apiVersion", "must be major.minor (decimal, no leading zeros)"));
            }
            if (RequireString(obj, "sha256", issues, out string sha))
            {
                if (!IsHex64(sha)) issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, "sha256", "must be 64 lower-case hex digits"));
                m.Sha256 = sha;
            }

            if (!obj.TryGetValue("entry", out object entryRaw)) issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, "entry", "required member is missing"));
            else if (!(entryRaw is Dictionary<string, object> entry)) issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, "entry", "must be an object"));
            else
            {
                foreach (string key in entry.Keys)
                    if (!EntryMembers.Contains(key)) issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, "entry." + key, "unknown member"));
                if (RequireString(entry, "assembly", issues, out string asm, "entry."))
                {
                    AddPathIssue(issues, "entry.assembly", PluginPaths.CheckRelative(asm, ".dll"));
                    m.EntryAssembly = asm;
                }
                if (RequireString(entry, "type", issues, out string type, "entry."))
                {
                    if (!IsTypeName(type)) issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, "entry.type", "must be a dotted C# type name (namespace.Class), at most 200 chars"));
                    m.EntryType = type;
                }
            }

            if (!obj.TryGetValue("capabilities", out object capsRaw)) issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, "capabilities", "required member is missing"));
            else if (!(capsRaw is List<object> caps)) issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, "capabilities", "must be an array of capability names"));
            else
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < caps.Count; i++)
                {
                    string field = "capabilities[" + i + "]";
                    if (!(caps[i] is string cap)) { issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, field, "must be a string")); continue; }
                    if (!TryParseCapability(cap, out PhysicsCapabilities flag)) { issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, field, "unknown capability '" + cap + "' (allowed: " + CapabilityNames() + ")")); continue; }
                    if (!seen.Add(cap)) { issues.Add(new PluginIssue(PluginIssueCode.InvalidValue, field, "duplicate capability '" + cap + "'")); continue; }
                    m.Capabilities |= flag;
                }
            }

            if (obj.TryGetValue("config", out object cfgRaw))
            {
                if (!(cfgRaw is string cfg)) issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, "config", "must be a string (relative path) when present"));
                else
                {
                    AddPathIssue(issues, "config", PluginPaths.CheckRelative(cfg, ".json"));
                    m.ConfigPath = cfg;
                }
            }

            if (issues.Count != before) return false;
            manifest = m;
            return true;
        }

        private static void AddPathIssue(List<PluginIssue> issues, string field, string why)
        {
            if (why == null) return;
            issues.Add(new PluginIssue(why.StartsWith("traversal", StringComparison.Ordinal) ? PluginIssueCode.PathTraversal : PluginIssueCode.PathInvalid, field, why));
        }

        /// <summary>Capability names are exactly the <see cref="PhysicsCapabilities"/> flag names (case-sensitive); None is not declarable.</summary>
        public static bool TryParseCapability(string name, out PhysicsCapabilities flag)
        {
            flag = PhysicsCapabilities.None;
            foreach (PhysicsCapabilities c in Enum.GetValues(typeof(PhysicsCapabilities)))
            {
                if (c == PhysicsCapabilities.None) continue;
                if (string.Equals(c.ToString(), name, StringComparison.Ordinal)) { flag = c; return true; }
            }
            return false;
        }

        public static string CapabilityNames()
        {
            var sb = new StringBuilder();
            foreach (PhysicsCapabilities c in Enum.GetValues(typeof(PhysicsCapabilities)))
            {
                if (c == PhysicsCapabilities.None) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(c.ToString());
            }
            return sb.ToString();
        }

        private static bool RequireString(Dictionary<string, object> o, string key, List<PluginIssue> issues, out string value, string prefix = "")
        {
            value = null;
            if (!o.TryGetValue(key, out object raw)) { issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, prefix + key, "required member is missing")); return false; }
            if (!(raw is string s)) { issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, prefix + key, "must be a string")); return false; }
            value = s;
            return true;
        }

        private static bool RequireNumber(Dictionary<string, object> o, string key, List<PluginIssue> issues, out double value)
        {
            value = 0;
            if (!o.TryGetValue(key, out object raw)) { issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, key, "required member is missing")); return false; }
            if (!(raw is double d)) { issues.Add(new PluginIssue(PluginIssueCode.SchemaViolation, key, "must be a number")); return false; }
            value = d;
            return true;
        }

        private static bool HasControl(string s)
        {
            foreach (char c in s) if (c < ' ' || c == 0x7f) return true;
            return false;
        }

        internal static bool IsValidId(string id)
        {
            if (id.Length < 2 || id.Length > 48) return false;
            if (id[0] == '-' || id[id.Length - 1] == '-' || id.Contains("--")) return false;
            foreach (char c in id) if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) return false;
            return true;
        }

        internal static bool IsHex64(string s)
        {
            if (s.Length != 64) return false;
            foreach (char c in s) if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        internal static bool IsTypeName(string s)
        {
            if (s.Length == 0 || s.Length > 200) return false;
            bool start = true;
            foreach (char c in s)
            {
                if (c == '.') { if (start) return false; start = true; continue; }
                bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
                bool digit = c >= '0' && c <= '9';
                if (start ? !letter : !(letter || digit)) return false;
                start = false;
            }
            return !start;
        }

        /// <summary>Decimal dotted version with exactly <paramref name="count"/> parts, each up to 4 digits, no leading zeros.</summary>
        internal static bool TryParseDotted(string s, int count, out int[] parts)
        {
            parts = null;
            string[] seg = s.Split('.');
            if (seg.Length != count) return false;
            var result = new int[count];
            for (int i = 0; i < count; i++)
            {
                string p = seg[i];
                if (p.Length == 0 || p.Length > 4 || (p.Length > 1 && p[0] == '0')) return false;
                foreach (char c in p) if (c < '0' || c > '9') return false;
                result[i] = int.Parse(p, CultureInfo.InvariantCulture);
            }
            parts = result;
            return true;
        }
    }
}
