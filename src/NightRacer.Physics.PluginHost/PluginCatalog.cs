using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NightRacer.Physics.PluginManifest;

namespace NightRacer.Physics.PluginHost
{
    /// <summary>A plugin that passed the manifest, load, identity and declaration checks. Create instances with <see cref="PluginCatalog.TryCreate"/>.</summary>
    public sealed class LoadedPlugin
    {
        public string Id => Manifest.Id;
        public PluginManifestData Manifest { get; }
        public string Folder { get; }
        public string EntryAssemblyPath { get; }
        /// <summary>Absolute path of the manifest "config" file, or null.</summary>
        public string ConfigFilePath { get; }
        public Assembly Assembly { get; }
        public Type EntryType { get; }
        /// <summary>Info read from the probe instance at load time (equal to the manifest declaration, checked).</summary>
        public PhysicsPluginInfo Info { get; }
        /// <summary>AssemblyInformationalVersion of the entry assembly, or "" (lets a log show which build of a plugin was loaded).</summary>
        public string InformationalVersion { get; }
        /// <summary>True when the entry assembly had already been loaded by this host from identical bytes for another folder.</summary>
        public bool SharedAssembly { get; }

        internal readonly ConstructorInfo Constructor;

        internal LoadedPlugin(PluginValidationResult v, Assembly asm, Type type, ConstructorInfo ctor, PhysicsPluginInfo info, bool shared)
        {
            Manifest = v.Manifest;
            Folder = v.Folder;
            EntryAssemblyPath = v.EntryAssemblyPath;
            ConfigFilePath = v.ConfigFilePath;
            Assembly = asm;
            EntryType = type;
            Constructor = ctor;
            Info = info;
            SharedAssembly = shared;
            var iv = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(asm, typeof(AssemblyInformationalVersionAttribute));
            InformationalVersion = iv != null ? iv.InformationalVersion : "";
        }

        /// <summary>One log line.</summary>
        public string Describe()
            => Id + " " + Manifest.Version + " (" + Assembly.GetName().Name + " " + Assembly.GetName().Version
             + (InformationalVersion.Length > 0 ? ", build " + InformationalVersion : "") + ", sha256 " + Manifest.Sha256.Substring(0, 12)
             + (SharedAssembly ? ", assembly shared with another folder" : "") + ", config " + (ConfigFilePath != null ? Path.GetFileName(ConfigFilePath) : "none") + ") from " + Folder;
    }

    /// <summary>
    /// Discovers, validates and loads physics plugins from one root folder (RG-022, ADR-020): &lt;root&gt;/&lt;id&gt;/plugin.json + DLL (+ config).
    ///
    /// Lifecycle: call <see cref="Discover"/> once at startup. Assemblies are loaded with <see cref="Assembly.LoadFrom(string)"/> and never unloaded
    /// (Mono cannot unload), so a plugin copied in while the game runs appears only after a restart. Switching between offered plugins means a new
    /// instance (<see cref="TryCreate"/>) followed by Initialize + Reset at a drive reset.
    ///
    /// Never throws for a broken folder: every reason is recorded in <see cref="Failures"/> with an RG-021 issue code or a <see cref="PluginLoadCode"/>.
    ///
    /// Trust: first-party trusted DLLs only. The checks catch mistakes and corruption, they are not a sandbox: a loaded assembly is executable code
    /// with the game's rights. Managed try/catch reports errors; native crashes, infinite loops and malicious code are not contained.
    /// </summary>
    public sealed class PluginCatalog
    {
        // Process-wide: an assembly loaded once stays loaded, so a second catalog (tests) must see what earlier ones loaded.
        static readonly object Gate = new object();
        static readonly Dictionary<string, KeyValuePair<string, Assembly>> LoadedByName = new Dictionary<string, KeyValuePair<string, Assembly>>(StringComparer.OrdinalIgnoreCase);

        readonly List<LoadedPlugin> _offered = new List<LoadedPlugin>();
        readonly List<PluginFailure> _failures = new List<PluginFailure>();
        readonly List<string> _rootIssues = new List<string>();

        public string Root { get; }
        public ApiVersion HostApi { get; }
        /// <summary>The SDK identity plugins must bind to: the SDK assembly this library is compiled against and runs with.</summary>
        public AssemblyName SdkIdentity { get; }
        /// <summary>Offered plugins, ordered by id (ordinal).</summary>
        public IReadOnlyList<LoadedPlugin> Offered => _offered;
        /// <summary>Every failure in scan order (folder ordinal order), then runtime failures in the order they were reported.</summary>
        public IReadOnlyList<PluginFailure> Failures => _failures;
        public IReadOnlyList<string> RootIssues => _rootIssues;

        PluginCatalog(string root, ApiVersion hostApi)
        {
            Root = root ?? "";
            HostApi = hostApi;
            SdkIdentity = typeof(IPhysicsPlugin).Assembly.GetName();
        }

        public static PluginCatalog Discover(string root) => Discover(root, PhysicsSdk.CurrentApi, PhysicsCapabilities.None);

        public static PluginCatalog Discover(string root, ApiVersion hostApi, PhysicsCapabilities hostRequires)
        {
            var c = new PluginCatalog(root, hostApi);
            PluginScanResult scan = PluginDiscovery.Scan(root, hostApi, hostRequires);
            foreach (PluginIssue i in scan.RootIssues) c._rootIssues.Add(i.ToString());

            var all = new List<PluginValidationResult>(scan.Accepted.Count + scan.Rejected.Count);
            all.AddRange(scan.Accepted);
            all.AddRange(scan.Rejected);
            all.Sort((a, b) => string.CompareOrdinal(a.Folder, b.Folder));
            foreach (PluginValidationResult v in all) c.Add(v, hostRequires);
            c._offered.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return c;
        }

        /// <summary>Validates and loads ONE plugin folder (the validate CLI); same checks as <see cref="Discover(string)"/>.</summary>
        public static PluginCatalog Inspect(string pluginFolder, ApiVersion hostApi, PhysicsCapabilities hostRequires)
        {
            var c = new PluginCatalog(Path.GetDirectoryName(Path.GetFullPath(pluginFolder ?? ".")), hostApi);
            c.Add(PluginFolderValidator.Validate(pluginFolder, hostApi, hostRequires), hostRequires);
            return c;
        }

        void Add(PluginValidationResult v, PhysicsCapabilities hostRequires)
        {
            if (!v.Ok)
            {
                string id = v.Manifest != null ? v.Manifest.Id : Path.GetFileName(v.Folder);
                foreach (PluginIssue i in v.Issues) _failures.Add(new PluginFailure(PluginFailureStage.Manifest, i.Code.ToString(), v.Folder, id, i.Field, i.Message));
                return;
            }
            LoadedPlugin p;
            try { p = Load(v, hostRequires); }
            catch (Exception ex) { p = null; Fail(v, PluginLoadCode.AssemblyLoadFailed, "unexpected " + ex.GetType().Name + ": " + ex.Message); }
            if (p != null) _offered.Add(p);
        }

        void Fail(PluginValidationResult v, PluginLoadCode code, string message)
            => _failures.Add(new PluginFailure(PluginFailureStage.Load, code.ToString(), v.Folder, v.Manifest.Id, "", message));

        LoadedPlugin Load(PluginValidationResult v, PhysicsCapabilities hostRequires)
        {
            PluginManifestData m = v.Manifest;
            string sdkFile = SdkIdentity.Name + ".dll";
            foreach (string f in Directory.GetFiles(v.Folder, "*", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetFileName(f), sdkFile, StringComparison.OrdinalIgnoreCase))
                {
                    Fail(v, PluginLoadCode.OwnSdkCopy, "the folder carries its own " + sdkFile + " (" + f.Substring(v.Folder.Length).TrimStart('/', '\\') + "); the SDK ships with the game, a plugin must not bring a copy");
                    return null;
                }
            }

            AssemblyName name;
            try { name = AssemblyName.GetAssemblyName(v.EntryAssemblyPath); }
            catch (BadImageFormatException ex) { Fail(v, PluginLoadCode.NotManagedAssembly, "'" + m.EntryAssembly + "' is not a .NET assembly: " + ex.Message); return null; }
            catch (Exception ex) { Fail(v, PluginLoadCode.AssemblyLoadFailed, "'" + m.EntryAssembly + "': " + ex.GetType().Name + ": " + ex.Message); return null; }

            Assembly asm;
            bool shared = false;
            lock (Gate)
            {
                if (string.Equals(name.Name, SdkIdentity.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Fail(v, PluginLoadCode.AssemblyIdentityConflict, "the entry assembly is the SDK itself");
                    return null;
                }
                if (LoadedByName.TryGetValue(name.Name, out KeyValuePair<string, Assembly> prior))
                {
                    if (!string.Equals(prior.Key, m.Sha256, StringComparison.Ordinal))
                    {
                        Fail(v, PluginLoadCode.AssemblyIdentityConflict, "assembly '" + name.Name + "' is already loaded from " + prior.Value.Location + " with different content; two identities of one assembly never coexist");
                        return null;
                    }
                    asm = prior.Value;
                    shared = true;
                }
                else
                {
                    string other = AlreadyLoadedElsewhere(name.Name);
                    if (other != null)
                    {
                        Fail(v, PluginLoadCode.AssemblyIdentityConflict, "assembly '" + name.Name + "' is already loaded by the game from " + other + " (a compiled-in copy?); two identities of one assembly never coexist");
                        return null;
                    }
                    try { asm = Assembly.LoadFrom(v.EntryAssemblyPath); }
                    catch (BadImageFormatException ex) { Fail(v, PluginLoadCode.NotManagedAssembly, "'" + m.EntryAssembly + "': " + ex.Message); return null; }
                    catch (Exception ex) { Fail(v, PluginLoadCode.AssemblyLoadFailed, "'" + m.EntryAssembly + "': " + ex.GetType().Name + ": " + ex.Message); return null; }
                    LoadedByName[name.Name] = new KeyValuePair<string, Assembly>(m.Sha256, asm);
                }
            }

            string why = CheckSdkReference(asm.GetReferencedAssemblies(), SdkIdentity, out PluginLoadCode code);
            if (why != null) { Fail(v, code, why); return null; }

            Type t;
            try { t = asm.GetType(m.EntryType, false, false); }
            catch (Exception ex) { Fail(v, PluginLoadCode.TypeLoadFailed, "'" + m.EntryType + "': " + ex.GetType().Name + ": " + ex.Message); return null; }
            if (t == null) { Fail(v, PluginLoadCode.TypeMissing, "type '" + m.EntryType + "' does not exist in " + name.Name); return null; }
            if (!t.IsClass || t.IsAbstract || !typeof(IPhysicsPlugin).IsAssignableFrom(t))
            {
                Fail(v, PluginLoadCode.TypeNotPlugin, "'" + m.EntryType + "' is not a concrete class implementing " + typeof(IPhysicsPlugin).FullName + " of " + SdkIdentity.FullName);
                return null;
            }
            ConstructorInfo ctor = t.GetConstructor(Type.EmptyTypes);
            if (ctor == null || !ctor.IsPublic) { Fail(v, PluginLoadCode.NoPublicConstructor, "'" + m.EntryType + "' has no public parameterless constructor"); return null; }

            IPhysicsPlugin probe;
            try { probe = (IPhysicsPlugin)ctor.Invoke(null); }
            catch (Exception ex) { Fail(v, PluginLoadCode.ConstructorThrew, "constructor of '" + m.EntryType + "' threw " + Describe(ex)); return null; }
            PhysicsPluginInfo info;
            try { info = probe.Info; }
            catch (Exception ex) { Fail(v, PluginLoadCode.InfoThrew, "Info of '" + m.EntryType + "' threw " + Describe(ex)); return null; }

            var diff = new List<string>();
            if (!string.Equals(info.Name, m.Id, StringComparison.Ordinal)) diff.Add("Info.Name '" + info.Name + "' != id '" + m.Id + "'");
            if (!info.RequiredApi.Equals(m.ApiVersion)) diff.Add("Info.RequiredApi " + info.RequiredApi + " != apiVersion " + m.ApiVersion);
            if (info.Provides != m.Capabilities) diff.Add("Info.Provides [" + info.Provides + "] != capabilities [" + m.Capabilities + "]");
            if (diff.Count > 0) { Fail(v, PluginLoadCode.InfoMismatch, "the loaded plugin differs from its manifest: " + string.Join("; ", diff)); return null; }
            if (PhysicsSdk.CheckCompatibility(HostApi, hostRequires, info) != CompatibilityResult.Compatible)
            {
                Fail(v, PluginLoadCode.ApiIncompatible, "Info requires API " + info.RequiredApi + " / provides [" + info.Provides + "], the game offers " + HostApi);
                return null;
            }
            return new LoadedPlugin(v, asm, t, ctor, info, shared);
        }

        static string AlreadyLoadedElsewhere(string simpleName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(a.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase)) continue;
                string where;
                try { where = a.IsDynamic ? "(dynamic)" : a.Location; }
                catch (NotSupportedException) { where = "(no location)"; }
                return string.IsNullOrEmpty(where) ? "(no location)" : where;
            }
            return null;
        }

        /// <summary>
        /// Pure identity rule: the plugin must reference the SDK by the game's simple name with the same version and public key token.
        /// Returns null when it does, otherwise the reason (and the code).
        /// </summary>
        public static string CheckSdkReference(AssemblyName[] references, AssemblyName sdk, out PluginLoadCode code)
        {
            code = PluginLoadCode.SdkNotReferenced;
            AssemblyName found = null;
            foreach (AssemblyName r in references ?? Array.Empty<AssemblyName>())
                if (string.Equals(r.Name, sdk.Name, StringComparison.OrdinalIgnoreCase)) found = r;
            if (found == null) return "the assembly does not reference " + sdk.Name + " (not a physics plugin of this SDK)";
            code = PluginLoadCode.SdkIdentityMismatch;
            if (!Equals(found.Version, sdk.Version)) return "built against " + found.FullName + ", the game carries " + sdk.FullName;
            if (!TokenEquals(found.GetPublicKeyToken(), sdk.GetPublicKeyToken())) return "public key token differs: built against " + found.FullName + ", the game carries " + sdk.FullName;
            return null;
        }

        static bool TokenEquals(byte[] a, byte[] b)
        {
            int la = a == null ? 0 : a.Length, lb = b == null ? 0 : b.Length;
            if (la != lb) return false;
            for (int i = 0; i < la; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static string Describe(Exception ex)
        {
            if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
            return ex.GetType().Name + ": " + ex.Message;
        }

        public LoadedPlugin Find(string id)
        {
            foreach (LoadedPlugin p in _offered) if (string.Equals(p.Id, id, StringComparison.Ordinal)) return p;
            return null;
        }

        /// <summary>Offered ids in order.</summary>
        public List<string> OfferedIds()
        {
            var ids = new List<string>(_offered.Count);
            foreach (LoadedPlugin p in _offered) ids.Add(p.Id);
            return ids;
        }

        /// <summary>
        /// New instance of an offered plugin. A throwing constructor withdraws the plugin (<see cref="PluginLoadCode.CreateThrew"/>) and returns false.
        /// </summary>
        public bool TryCreate(string id, out IPhysicsPlugin plugin, out string error)
        {
            plugin = null;
            LoadedPlugin p = Find(id);
            if (p == null) { error = "plugin '" + id + "' is not offered"; return false; }
            try
            {
                plugin = (IPhysicsPlugin)p.Constructor.Invoke(null);
                error = "";
                return true;
            }
            catch (Exception ex)
            {
                error = "constructor of '" + id + "' threw " + Describe(ex);
                Withdraw(id, PluginLoadCode.CreateThrew, error);
                return false;
            }
        }

        /// <summary>Removes an offered plugin after a runtime failure (e.g. Initialize threw) and records why. No-op for an id that is not offered.</summary>
        public void Withdraw(string id, PluginLoadCode code, string message)
        {
            LoadedPlugin p = Find(id);
            if (p == null) return;
            _offered.Remove(p);
            _failures.Add(new PluginFailure(PluginFailureStage.Runtime, code.ToString(), p.Folder, id, "", message));
        }

        /// <summary>Log lines: a summary, one per offered plugin and one per failure.</summary>
        public List<string> DescribeLines()
        {
            var lines = new List<string>();
            lines.Add("physics plugins root " + Root + ": " + _offered.Count + " offered, " + _failures.Count + " failure(s); SDK " + SdkIdentity.FullName + ", API " + HostApi);
            foreach (string r in _rootIssues) lines.Add("root: " + r);
            foreach (LoadedPlugin p in _offered) lines.Add("offered " + p.Describe());
            foreach (PluginFailure f in _failures) lines.Add("not offered " + f);
            return lines;
        }
    }
}
