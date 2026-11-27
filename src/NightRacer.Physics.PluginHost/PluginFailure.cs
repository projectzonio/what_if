namespace NightRacer.Physics.PluginHost
{
    /// <summary>Where a plugin folder failed: manifest/discovery (RG-021 validator), loading/identity (this library) or later at run time (host app).</summary>
    public enum PluginFailureStage
    {
        Manifest,
        Load,
        Runtime,
    }

    /// <summary>Stable machine-readable loader reasons (the manifest stage uses <see cref="NightRacer.Physics.PluginManifest.PluginIssueCode"/>).</summary>
    public enum PluginLoadCode
    {
        /// <summary>The plugin folder carries its own NightRacer.Physics.Sdk.dll; the SDK ships with the game only.</summary>
        OwnSdkCopy,
        /// <summary>The entry file is not a .NET assembly (BadImageFormatException).</summary>
        NotManagedAssembly,
        AssemblyLoadFailed,
        /// <summary>An assembly with the same simple name is already loaded from other bytes (a compiled-in copy, another folder, or the SDK itself).</summary>
        AssemblyIdentityConflict,
        SdkNotReferenced,
        /// <summary>The plugin was built against another SDK assembly identity (name/version/public key token) than the one the game carries.</summary>
        SdkIdentityMismatch,
        TypeMissing,
        TypeLoadFailed,
        /// <summary>The entry type is not a concrete class implementing IPhysicsPlugin of the game's SDK.</summary>
        TypeNotPlugin,
        NoPublicConstructor,
        ConstructorThrew,
        InfoThrew,
        /// <summary>The loaded Info (Name / RequiredApi / Provides) differs from the manifest declaration.</summary>
        InfoMismatch,
        ApiIncompatible,
        /// <summary>Runtime: creating a new instance threw after the plugin had been offered.</summary>
        CreateThrew,
        /// <summary>Runtime: Initialize threw (reported by the host app, which then falls back).</summary>
        InitializeThrew,
    }

    /// <summary>One reason a plugin folder is not offered. One instance per RG-021 issue, or one per loader/runtime failure.</summary>
    public sealed class PluginFailure
    {
        public PluginFailureStage Stage { get; }
        /// <summary>Enum name: a PluginIssueCode for <see cref="PluginFailureStage.Manifest"/>, a <see cref="PluginLoadCode"/> otherwise.</summary>
        public string Code { get; }
        /// <summary>Plugin folder (absolute as scanned).</summary>
        public string Folder { get; }
        /// <summary>Manifest id when the manifest could be parsed, otherwise the folder name.</summary>
        public string Id { get; }
        /// <summary>Manifest member for a manifest issue; empty otherwise.</summary>
        public string Field { get; }
        public string Message { get; }

        public PluginFailure(PluginFailureStage stage, string code, string folder, string id, string field, string message)
        {
            Stage = stage;
            Code = code ?? "";
            Folder = folder ?? "";
            Id = id ?? "";
            Field = field ?? "";
            Message = message ?? "";
        }

        /// <summary>One log line: "&lt;id&gt;: Load/OwnSdkCopy: message (folder)".</summary>
        public override string ToString()
            => Id + ": " + Stage + "/" + Code + (Field.Length > 0 ? " [" + Field + "]" : "") + ": " + Message + " (" + Folder + ")";
    }
}
