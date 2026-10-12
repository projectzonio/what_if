using System;
using System.Collections.Generic;

namespace NightRacer.Physics.PluginManifest
{
    /// <summary>Stable machine-readable reason a plugin folder or manifest was rejected.</summary>
    public enum PluginIssueCode
    {
        FolderMissing,
        ManifestMissing,
        ManifestUnreadable,
        ManifestTooLarge,
        JsonSyntax,
        /// <summary>Wrong type, missing required member or unknown member.</summary>
        SchemaViolation,
        InvalidValue,
        PathInvalid,
        PathTraversal,
        EntryMissing,
        ConfigMissing,
        HashMismatch,
        ApiMajorMismatch,
        ApiMinorTooNew,
        CapabilityMissing,
        DuplicateId,
        FolderNameMismatch,
        InternalError,
    }

    public sealed class PluginIssue
    {
        public PluginIssueCode Code { get; }
        /// <summary>Manifest member (e.g. "entry.assembly") or folder name; empty when not applicable.</summary>
        public string Field { get; }
        public string Message { get; }

        public PluginIssue(PluginIssueCode code, string field, string message)
        {
            Code = code;
            Field = field ?? "";
            Message = message ?? "";
        }

        public override string ToString() => Code + (Field.Length > 0 ? " [" + Field + "]" : "") + ": " + Message;
    }

    /// <summary>Parsed, syntactically valid plugin.json (schemas/plugin/v1/plugin.schema.json). Paths are still the declared relative strings.</summary>
    public sealed class PluginManifestData
    {
        public const int SchemaVersion = 1;
        public const string FileName = "plugin.json";

        public string Id { get; internal set; } = "";
        public string Name { get; internal set; } = "";
        /// <summary>Plugin's own version, "major.minor.patch".</summary>
        public string Version { get; internal set; } = "";
        /// <summary>SDK API the plugin was built against.</summary>
        public ApiVersion ApiVersion { get; internal set; }
        public string EntryAssembly { get; internal set; } = "";
        public string EntryType { get; internal set; } = "";
        /// <summary>Lower-case hex SHA-256 of the entry assembly file. An integrity check against corruption, not a sandbox or a signature.</summary>
        public string Sha256 { get; internal set; } = "";
        public PhysicsCapabilities Capabilities { get; internal set; }
        /// <summary>Optional plugin-owned config (e.g. handling JSON), relative to the plugin folder; null if absent.</summary>
        public string ConfigPath { get; internal set; }

        public PhysicsPluginInfo ToPluginInfo() => new PhysicsPluginInfo { Name = Id, Version = Version, RequiredApi = ApiVersion, Provides = Capabilities };
    }

    /// <summary>Outcome of validating one plugin folder. Never thrown: a rejected plugin yields Ok == false and issues.</summary>
    public sealed class PluginValidationResult
    {
        public bool Ok => Issues.Count == 0;
        public string Folder { get; internal set; } = "";
        public PluginManifestData Manifest { get; internal set; }
        /// <summary>Canonical absolute path of the entry assembly; set only when Ok.</summary>
        public string EntryAssemblyPath { get; internal set; }
        /// <summary>Canonical absolute path of the config file; set when Ok and the manifest declares one.</summary>
        public string ConfigFilePath { get; internal set; }
        public List<PluginIssue> Issues { get; } = new List<PluginIssue>();

        internal void Add(PluginIssueCode code, string field, string message) => Issues.Add(new PluginIssue(code, field, message));

        public bool Has(PluginIssueCode code)
        {
            foreach (var i in Issues) if (i.Code == code) return true;
            return false;
        }

        /// <summary>One line per issue, suitable for a log or an on-screen list.</summary>
        public string Describe()
        {
            string head = "plugin folder '" + Folder + "': " + (Ok ? "OK" : "REJECTED");
            return Ok ? head : head + Environment.NewLine + string.Join(Environment.NewLine, Issues.ConvertAll(i => "  - " + i));
        }
    }
}
