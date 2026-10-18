using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NightRacer.Physics;
using NightRacer.Physics.PluginManifest;
using NightRacer.Physics.Plugins.ArcadeU2;
using NightRacer.Physics.Plugins.Dummy;

// Dependency-free tests of the plugin manifest + validator (RG-021): exit code 0 = all passed, 1 = a check failed.
string repoRoot = FindRepoRoot();
string schemaDir = Path.Combine(repoRoot, "schemas", "plugin", "v1");
var failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : string.Empty)}");
    if (!ok)
    {
        failures++;
    }
}

ApiVersion host = PhysicsSdk.CurrentApi;
string tmp = Path.Combine(AppContext.BaseDirectory, "manifest-test-out");
try { Directory.Delete(tmp, true); } catch (DirectoryNotFoundException) { }
Directory.CreateDirectory(tmp);

string dummyDll = typeof(DummyPlugin).Assembly.Location;
string arcadeDll = typeof(ArcadeU2Plugin).Assembly.Location;
string arcadeCfg = Path.Combine(repoRoot, "src", "NightRacer.Physics.Plugins.ArcadeU2", "handling.default.json");

// --- helpers ------------------------------------------------------------------------------------------------------------------------
string Manifest(string id, string asm, string type, string sha, string caps = "", string api = "1.0", string extra = "")
    => "{\"schemaVersion\":1,\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"version\":\"1.0.0\",\"apiVersion\":\"" + api + "\","
     + "\"entry\":{\"assembly\":\"" + asm + "\",\"type\":\"" + type + "\"},\"sha256\":\"" + sha + "\",\"capabilities\":[" + caps + "]" + extra + "}";

int counter = 0;
string Folder(string id, string? manifestText, string? dllSource = null, string dllName = "plugin.dll", string? sub = null)
{
    string dir = Path.Combine(tmp, "case" + (++counter), id);
    string target = sub == null ? dir : Path.Combine(dir, sub);
    Directory.CreateDirectory(target);
    if (dllSource != null) File.Copy(dllSource, Path.Combine(target, dllName));
    if (manifestText != null) File.WriteAllText(Path.Combine(dir, "plugin.json"), manifestText, new UTF8Encoding(false));
    return dir;
}

string DummyType = typeof(DummyPlugin).FullName!;
string Sha(string path) => PluginFolderValidator.Sha256Hex(path);
string dummySha = Sha(dummyDll);

PluginValidationResult Run(string dir, PhysicsCapabilities req = PhysicsCapabilities.None) => PluginFolderValidator.Validate(dir, host, req);

// Rejection must be reported, not thrown, and must not hand out loadable paths.
void Rejected(string name, PluginValidationResult r, PluginIssueCode code)
{
    Check(name, !r.Ok && r.Has(code) && r.EntryAssemblyPath == null && r.ConfigFilePath == null, r.Describe());
}

// --- 1. fixtures --------------------------------------------------------------------------------------------------------------------
foreach (string file in Directory.GetFiles(Path.Combine(schemaDir, "fixtures"), "plugin.*.json").OrderBy(f => f, StringComparer.Ordinal))
{
    string fname = Path.GetFileName(file);
    var issues = new List<PluginIssue>();
    bool ok = ManifestParser.TryParse(File.ReadAllText(file), out PluginManifestData? m, issues);
    if (fname.Contains(".valid."))
    {
        Check("fixture " + fname + " is accepted", ok && m != null && issues.Count == 0, string.Join("; ", issues));
    }
    else
    {
        Check("fixture " + fname + " is rejected with a message", !ok && m == null && issues.Count > 0 && issues.All(i => i.Message.Length > 0), "issues=" + issues.Count);
    }
}

{
    var issues = new List<PluginIssue>();
    ManifestParser.TryParse(File.ReadAllText(Path.Combine(schemaDir, "fixtures", "plugin.valid.full.json")), out PluginManifestData? full, issues);
    Check("full fixture fields map to the model", full != null && full.Id == "arcade-u2" && full.Version == "1.2.3" && full.ApiVersion.Equals(new ApiVersion(1, 0))
        && full.EntryAssembly == "bin/NightRacer.Physics.Plugins.ArcadeU2.dll" && full.ConfigPath == "handling.default.json"
        && full.Capabilities == (PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.BodyForces | PhysicsCapabilities.Telemetry | PhysicsCapabilities.GearboxTelemetry));
    PhysicsPluginInfo info = full!.ToPluginInfo();
    Check("ToPluginInfo feeds the SDK compatibility check", PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.None, info) == CompatibilityResult.Compatible);
}

// --- 2. schema file agrees with the parser ------------------------------------------------------------------------------------------
{
    using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(schemaDir, "plugin.schema.json")));
    JsonElement root = schema.RootElement;
    var required = root.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    var props = root.GetProperty("properties").EnumerateObject().Select(p => p.Name).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    Check("schema is closed", root.GetProperty("additionalProperties").GetBoolean() == false && root.GetProperty("properties").GetProperty("entry").GetProperty("additionalProperties").GetBoolean() == false);
    Check("schema required members", string.Join(",", required) == "apiVersion,capabilities,entry,id,name,schemaVersion,sha256,version", string.Join(",", required));
    Check("schema members", string.Join(",", props) == "apiVersion,capabilities,config,entry,id,name,schemaVersion,sha256,version", string.Join(",", props));

    var schemaCaps = root.GetProperty("properties").GetProperty("capabilities").GetProperty("items").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    var flagNames = Enum.GetNames<PhysicsCapabilities>().Where(n => n != "None").OrderBy(s => s, StringComparer.Ordinal).ToArray();
    Check("schema capability enum == PhysicsCapabilities flag names", schemaCaps.SequenceEqual(flagNames), string.Join(",", schemaCaps) + " vs " + string.Join(",", flagNames));
    Check("every flag name parses, 'None' / wrong case do not",
        flagNames.All(n => ManifestParser.TryParseCapability(n, out _)) && !ManifestParser.TryParseCapability("None", out _) && !ManifestParser.TryParseCapability("telemetry", out _));

    // The schema regexes and the hand-written parser must give the same verdict on a sample set.
    Regex Pat(JsonElement e) => new Regex(e.GetProperty("pattern").GetString()!, RegexOptions.CultureInvariant);
    JsonElement p = root.GetProperty("properties");
    Regex rxId = Pat(p.GetProperty("id")), rxVer = Pat(p.GetProperty("version")), rxApi = Pat(p.GetProperty("apiVersion")), rxSha = Pat(p.GetProperty("sha256"));
    Regex rxType = Pat(p.GetProperty("entry").GetProperty("properties").GetProperty("type"));
    Regex rxPath = Pat(root.GetProperty("$defs").GetProperty("relativePath"));
    foreach (string s in new[] { "a1", "arcade-u2", "ab", "x", "-a", "a-", "a--b", "A1", "a_b", "a b", new string('a', 48), new string('a', 49), "" })
    {
        var cap = new List<PluginIssue>();
        ManifestParser.TryParse(Manifest(s, "p.dll", "A.B", new string('0', 64)), out _, cap);
        bool parserOk = !cap.Any(i => i.Field == "id");
        Check("id verdict agrees with schema: '" + (s.Length > 10 ? s.Substring(0, 10) + "..." : s) + "'", parserOk == rxId.IsMatch(s), "parser=" + parserOk + " schema=" + rxId.IsMatch(s));
    }
    foreach (string s in new[] { "1.0.0", "0.0.0", "1.2", "1.0.0.0", "01.0.0", "1.0.x", "1.0.0-beta", "9999.9999.9999", "10000.0.0", "" })
    {
        bool parserOk = ManifestParser.TryParseDotted(s, 3, out _);
        Check("version verdict agrees with schema: '" + s + "'", parserOk == rxVer.IsMatch(s));
    }
    foreach (string s in new[] { "1.0", "0.1", "1", "1.0.0", "01.0", "1.-1", "1.a", "", "1.10000" })
    {
        bool parserOk = ManifestParser.TryParseDotted(s, 2, out _);
        Check("apiVersion verdict agrees with schema: '" + s + "'", parserOk == rxApi.IsMatch(s));
    }
    foreach (string s in new[] { new string('a', 64), new string('A', 64), new string('a', 63), new string('g', 64), "" })
    {
        Check("sha256 verdict agrees with schema: len " + s.Length + " '" + (s.Length > 0 ? s[0] : '-') + "'", ManifestParser.IsHex64(s) == rxSha.IsMatch(s));
    }
    foreach (string s in new[] { "A.B", "Ns.Class", "_a.b1", "1A", "A..B", ".A", "A.", "A+B", "A B", "" })
    {
        Check("type verdict agrees with schema: '" + s + "'", ManifestParser.IsTypeName(s) == rxType.IsMatch(s));
    }
    foreach (string s in new[] { "a.dll", "bin/a.dll", "a/b/c.dll", "/a.dll", "../a.dll", "a/../b.dll", "a/./b.dll", "a\\b.dll", "C:/a.dll", "a:b.dll", "a//b.dll", "a./b.dll", "a /b.dll", "a?.dll", "a*.dll", "CON.dll", "x/nul.dll", "" })
    {
        // The schema regex cannot express reserved device names or length caps; those cases are only asserted on the parser side below.
        bool parserOk = PluginPaths.CheckRelative(s, ".dll") == null;
        bool schemaOk = rxPath.IsMatch(s);
        bool reservedOnly = s.StartsWith("CON") || s.Contains("nul");
        Check("path verdict agrees with schema: '" + s + "'", reservedOnly ? (!parserOk && schemaOk) : parserOk == schemaOk, "parser=" + parserOk + " schema=" + schemaOk);
    }
}

// --- 3. valid plugins from real built DLLs ------------------------------------------------------------------------------------------
{
    string dir = Folder("dummy", Manifest("dummy", "plugin.dll", DummyType, dummySha), dummyDll);
    PluginValidationResult r = Run(dir);
    Check("valid manifest + real Dummy DLL passes", r.Ok && r.Manifest != null && r.EntryAssemblyPath == Path.Combine(dir, "plugin.dll") && r.ConfigFilePath == null, r.Describe());

    // The validated path really loads and yields the declared entry type (the in-player load itself is RG-022).
    var asm = Assembly.LoadFrom(r.EntryAssemblyPath!);
    Type? t = asm.GetType(r.Manifest!.EntryType);
    var plugin = t == null ? null : Activator.CreateInstance(t) as IPhysicsPlugin;
    Check("entry type from a validated manifest resolves to an IPhysicsPlugin", plugin != null && plugin.Info.RequiredApi.Equals(r.Manifest.ApiVersion));
}
{
    string dir = Folder("arcade-u2", null, arcadeDll, "NightRacer.Physics.Plugins.ArcadeU2.dll", "bin");
    File.Copy(arcadeCfg, Path.Combine(dir, "handling.default.json"));
    string sha = Sha(Path.Combine(dir, "bin", "NightRacer.Physics.Plugins.ArcadeU2.dll"));
    string caps = "\"PerWheelForces\",\"BodyForces\",\"Telemetry\",\"SurfaceAware\",\"FixedStep100Hz\",\"GearboxTelemetry\",\"Boost\"";
    File.WriteAllText(Path.Combine(dir, "plugin.json"), Manifest("arcade-u2", "bin/NightRacer.Physics.Plugins.ArcadeU2.dll", typeof(ArcadeU2Plugin).FullName!, sha, caps, "1.1", ",\"config\":\"handling.default.json\""));
    PluginValidationResult r = Run(dir, PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.Telemetry);
    Check("valid arcade-u2 folder (sub-folder DLL, config, capabilities) passes", r.Ok && r.ConfigFilePath == Path.Combine(dir, "handling.default.json") && r.EntryAssemblyPath!.EndsWith(Path.Combine("bin", "NightRacer.Physics.Plugins.ArcadeU2.dll")), r.Describe());
    Check("declared capabilities match the plugin's own Info.Provides",
        r.Manifest!.Capabilities == new ArcadeU2Plugin().Info.Provides, r.Manifest.Capabilities + " vs " + new ArcadeU2Plugin().Info.Provides);
}
{
    string withBom = "\uFEFF" + Manifest("bom", "plugin.dll", DummyType, dummySha);
    string dir = Folder("bom", null, dummyDll);
    File.WriteAllBytes(Path.Combine(dir, "plugin.json"), new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(withBom.Substring(1))).ToArray());
    Check("UTF-8 BOM manifest is accepted", Run(dir).Ok);
}
{
    // Exactly the highest version the host supports, and a lower minor.
    string dir = Folder("minor", Manifest("minor", "plugin.dll", DummyType, dummySha, "", host.Major + "." + host.Minor), dummyDll);
    Check("plugin requiring the host's own version passes", Run(dir).Ok);
    Check("host with a higher minor accepts an older plugin", PluginFolderValidator.Validate(dir, new ApiVersion(host.Major, host.Minor + 3)).Ok);
}

// --- 4. damaged / incompatible folders are rejected, never thrown ---------------------------------------------------------------------
Rejected("missing folder", PluginFolderValidator.Validate(Path.Combine(tmp, "does-not-exist"), host), PluginIssueCode.FolderMissing);
Rejected("null folder", PluginFolderValidator.Validate(null!, host), PluginIssueCode.FolderMissing);
Rejected("folder without plugin.json (loose DLL is never loaded)", Run(Folder("nomanifest", null, dummyDll)), PluginIssueCode.ManifestMissing);
Rejected("empty plugin.json", Run(Folder("empty", "", dummyDll)), PluginIssueCode.JsonSyntax);
Rejected("truncated JSON", Run(Folder("trunc", Manifest("trunc", "plugin.dll", DummyType, dummySha).Substring(0, 60), dummyDll)), PluginIssueCode.JsonSyntax);
Rejected("not JSON at all", Run(Folder("garbage", "MZ\u0090\u0000 not json", dummyDll)), PluginIssueCode.JsonSyntax);
Rejected("JSON array instead of object", Run(Folder("array", "[1,2,3]", dummyDll)), PluginIssueCode.SchemaViolation);
Rejected("duplicate key", Run(Folder("dupkey", Manifest("dupkey", "plugin.dll", DummyType, dummySha).Replace("\"name\"", "\"id\":\"x\",\"name\""), dummyDll)), PluginIssueCode.JsonSyntax);
{
    string dir = Folder("badutf8", null, dummyDll);
    File.WriteAllBytes(Path.Combine(dir, "plugin.json"), new byte[] { 0x7b, 0xff, 0xfe, 0x7d });
    Rejected("invalid UTF-8", Run(dir), PluginIssueCode.ManifestUnreadable);
}
{
    string dir = Folder("huge", null, dummyDll);
    File.WriteAllText(Path.Combine(dir, "plugin.json"), "{\"x\":\"" + new string('a', ManifestParser.MaxManifestBytes) + "\"}");
    Rejected("oversized manifest", Run(dir), PluginIssueCode.ManifestTooLarge);
}
{
    string dir = Folder("manifestdir", null, dummyDll);
    Directory.CreateDirectory(Path.Combine(dir, "plugin.json"));
    Rejected("plugin.json is a directory", Run(dir), PluginIssueCode.ManifestMissing);
}
Rejected("missing required member (sha256)", Run(Folder("nosha", Manifest("nosha", "plugin.dll", DummyType, "x").Replace(",\"sha256\":\"x\"", ""), dummyDll)), PluginIssueCode.SchemaViolation);
Rejected("unknown member", Run(Folder("extra", Manifest("extra", "plugin.dll", DummyType, dummySha, "", "1.0", ",\"autorun\":true"), dummyDll)), PluginIssueCode.SchemaViolation);
Rejected("wrong schemaVersion", Run(Folder("schemav", Manifest("schemav", "plugin.dll", DummyType, dummySha).Replace("\"schemaVersion\":1", "\"schemaVersion\":2"), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("wrong type for id", Run(Folder("idnum", Manifest("idnum", "plugin.dll", DummyType, dummySha).Replace("\"id\":\"idnum\"", "\"id\":7"), dummyDll)), PluginIssueCode.SchemaViolation);
Rejected("invalid id characters", Run(Folder("Bad_Id", Manifest("Bad_Id", "plugin.dll", DummyType, dummySha), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("invalid plugin version", Run(Folder("verbad", Manifest("verbad", "plugin.dll", DummyType, dummySha).Replace("\"1.0.0\"", "\"1.0\""), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("invalid apiVersion", Run(Folder("apibad", Manifest("apibad", "plugin.dll", DummyType, dummySha, "", "one"), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("invalid sha256 format", Run(Folder("shabad", Manifest("shabad", "plugin.dll", DummyType, "ABC"), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("invalid entry type name", Run(Folder("typebad", Manifest("typebad", "plugin.dll", "Not A Type", dummySha), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("unknown capability", Run(Folder("capunk", Manifest("capunk", "plugin.dll", DummyType, dummySha, "\"Telemetry\",\"TurboMode\""), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("capability name in wrong case", Run(Folder("capcase", Manifest("capcase", "plugin.dll", DummyType, dummySha, "\"telemetry\""), dummyDll)), PluginIssueCode.InvalidValue);
Rejected("duplicate capability", Run(Folder("capdup", Manifest("capdup", "plugin.dll", DummyType, dummySha, "\"Telemetry\",\"Telemetry\""), dummyDll)), PluginIssueCode.InvalidValue);

// compatibility
Rejected("API major mismatch", Run(Folder("major", Manifest("major", "plugin.dll", DummyType, dummySha, "", "2.0"), dummyDll)), PluginIssueCode.ApiMajorMismatch);
Rejected("plugin requires a newer API minor", Run(Folder("newer", Manifest("newer", "plugin.dll", DummyType, dummySha, "", host.Major + "." + (host.Minor + 1)), dummyDll)), PluginIssueCode.ApiMinorTooNew);

// RG-034 (SDK 1.1, Boost): a 1.0 plugin keeps loading on the 1.1 host, a 1.1 plugin needs a 1.1 host, Boost is a declarable capability
{
    Check("RG-034: the host is API 1.1", host.Equals(new ApiVersion(1, 1)));
    PluginValidationResult old10 = Run(Folder("old10", Manifest("old10", "plugin.dll", DummyType, dummySha, "", "1.0"), dummyDll));
    Check("RG-034: a manifest with apiVersion 1.0 (Dummy) is accepted by the 1.1 host", old10.Ok, old10.Describe());
    PluginValidationResult old10Req = Run(Folder("old10b", Manifest("old10b", "plugin.dll", DummyType, dummySha, "\"Telemetry\"", "1.0"), dummyDll), PhysicsCapabilities.None);
    Check("RG-034: a 1.0 plugin is still accepted when the host requires nothing new", old10Req.Ok, old10Req.Describe());
    string boostDir = Folder("boost11", Manifest("boost11", "plugin.dll", DummyType, dummySha, "\"Boost\"", "1.1"), dummyDll);
    PluginValidationResult boost11 = Run(boostDir, PhysicsCapabilities.Boost);
    Check("RG-034: apiVersion 1.1 declaring Boost is accepted by the 1.1 host, also when the host requires Boost", boost11.Ok, boost11.Describe());
    PluginValidationResult onOldHost = PluginFolderValidator.Validate(boostDir, new ApiVersion(1, 0));
    Check("RG-034: the same 1.1 plugin is refused by a 1.0 host (ApiMinorTooNew)", !onOldHost.Ok && onOldHost.Has(PluginIssueCode.ApiMinorTooNew), onOldHost.Describe());
    PluginValidationResult needBoost = Run(Folder("old10c", Manifest("old10c", "plugin.dll", DummyType, dummySha, "", "1.0"), dummyDll), PhysicsCapabilities.Boost);
    Check("RG-034: a host that requires Boost refuses a plugin that does not declare it (CapabilityMissing)", !needBoost.Ok && needBoost.Has(PluginIssueCode.CapabilityMissing), needBoost.Describe());
}
Rejected("host requires a capability the plugin does not declare", Run(Folder("nocap", Manifest("nocap", "plugin.dll", DummyType, dummySha, "\"Telemetry\""), dummyDll), PhysicsCapabilities.Telemetry | PhysicsCapabilities.SurfaceAware), PluginIssueCode.CapabilityMissing);
Rejected("folder name differs from id", Run(Folder("other-name", Manifest("dummy", "plugin.dll", DummyType, dummySha), dummyDll)), PluginIssueCode.FolderNameMismatch);
{
    PluginValidationResult r = Run(Folder("incompat", Manifest("incompat", "plugin.dll", DummyType, dummySha, "", "7.3"), dummyDll));
    Check("incompatibility message names both versions", r.Issues.Any(i => i.Message.Contains("7.3") && i.Message.Contains(host.ToString())), r.Describe());
}

// entry / hash / config
Rejected("declared entry DLL missing", Run(Folder("noentry", Manifest("noentry", "plugin.dll", DummyType, dummySha))), PluginIssueCode.EntryMissing);
{
    string dir = Folder("entrydir", Manifest("entrydir", "plugin.dll", DummyType, dummySha));
    Directory.CreateDirectory(Path.Combine(dir, "plugin.dll"));
    Rejected("entry DLL path is a directory", Run(dir), PluginIssueCode.EntryMissing);
}
{
    string dir = Folder("tampered", Manifest("tampered", "plugin.dll", DummyType, dummySha), dummyDll);
    using (var fs = new FileStream(Path.Combine(dir, "plugin.dll"), FileMode.Append)) fs.WriteByte(0);
    Rejected("DLL changed after hashing (hash mismatch)", Run(dir), PluginIssueCode.HashMismatch);
}
Rejected("wrong hash value", Run(Folder("wronghash", Manifest("wronghash", "plugin.dll", DummyType, new string('0', 64)), dummyDll)), PluginIssueCode.HashMismatch);
Rejected("uppercase hash is not accepted", Run(Folder("uphash", Manifest("uphash", "plugin.dll", DummyType, dummySha.ToUpperInvariant()), dummyDll)), PluginIssueCode.InvalidValue);
{
    // A second DLL in the folder is ignored: only the declared one is considered.
    string dir = Folder("twodll", Manifest("twodll", "plugin.dll", DummyType, dummySha), dummyDll);
    File.Copy(arcadeDll, Path.Combine(dir, "evil.dll"));
    PluginValidationResult r = Run(dir);
    Check("extra DLLs in the folder are never selected", r.Ok && Path.GetFileName(r.EntryAssemblyPath) == "plugin.dll");
}
Rejected("declared config missing", Run(Folder("nocfg", Manifest("nocfg", "plugin.dll", DummyType, dummySha, "", "1.0", ",\"config\":\"handling.json\""), dummyDll)), PluginIssueCode.ConfigMissing);
Rejected("config with wrong extension", Run(Folder("cfgext", Manifest("cfgext", "plugin.dll", DummyType, dummySha, "", "1.0", ",\"config\":\"handling.txt\""), dummyDll)), PluginIssueCode.PathInvalid);
Rejected("entry with wrong extension", Run(Folder("asmext", Manifest("asmext", "plugin.exe", DummyType, dummySha), dummyDll)), PluginIssueCode.PathInvalid);

// --- 5. path traversal ----------------------------------------------------------------------------------------------------------------
{
    string outside = Path.Combine(tmp, "outside.dll");
    File.Copy(dummyDll, outside);
    string[] bad =
    {
        "../outside.dll", "..\\\\outside.dll", "a/../../outside.dll", "/outside.dll", "\\\\\\\\host\\\\share\\\\x.dll",
        "C:/Windows/x.dll", "C:\\\\Windows\\\\x.dll", "plugin.dll::$DATA", "plugin.dll:stream.dll", "sub//plugin.dll", "./plugin.dll", "sub/./plugin.dll",
        "CON.dll", "sub/nul.dll", "aux", "plugin.dll.", "plugin.dll ", "pl|ug.dll", "file:///x.dll", "",
    };
    foreach (string path in bad)
    {
        PluginValidationResult r = Run(Folder("trav", Manifest("trav", path, DummyType, dummySha), dummyDll));
        Check("entry '" + path + "' is rejected", !r.Ok && r.EntryAssemblyPath == null && (r.Has(PluginIssueCode.PathTraversal) || r.Has(PluginIssueCode.PathInvalid)), r.Describe());
    }
    PluginValidationResult up = Run(Folder("up", Manifest("up", "../../outside.dll", DummyType, dummySha), dummyDll));
    Check("'..' is classified as path traversal", up.Has(PluginIssueCode.PathTraversal));
    PluginValidationResult cfg = Run(Folder("cfgtrav", Manifest("cfgtrav", "plugin.dll", DummyType, dummySha, "", "1.0", ",\"config\":\"../x.json\""), dummyDll));
    Check("config path traversal is rejected", cfg.Has(PluginIssueCode.PathTraversal) && !cfg.Ok);

    // Symbolic link inside the folder pointing outside (needs the privilege; reported as SKIP if the OS refuses).
    string linkDir = Folder("symlink", Manifest("symlink", "lib/plugin.dll", DummyType, dummySha));
    string outsideDir = Path.Combine(tmp, "outside-dir");
    Directory.CreateDirectory(outsideDir);
    File.Copy(dummyDll, Path.Combine(outsideDir, "plugin.dll"));
    try
    {
        Directory.CreateSymbolicLink(Path.Combine(linkDir, "lib"), outsideDir);
        PluginValidationResult r = Run(linkDir);
        Check("entry reached through a symbolic-link folder is rejected", !r.Ok && r.Has(PluginIssueCode.PathTraversal) && r.EntryAssemblyPath == null, r.Describe());
    }
    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
    {
        Console.WriteLine("SKIP symbolic link test (cannot create a link here): " + ex.Message);
    }
    // A junction needs no privilege on Windows: same rule, different link kind.
    if (OperatingSystem.IsWindows())
    {
        string junDir = Folder("junction", Manifest("junction", "lib/plugin.dll", DummyType, dummySha));
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(junDir, "lib") + "\" \"" + outsideDir + "\"") { RedirectStandardOutput = true, UseShellExecute = false };
        using (var proc = System.Diagnostics.Process.Start(psi)!) { proc.StandardOutput.ReadToEnd(); proc.WaitForExit(); }
        if (Directory.Exists(Path.Combine(junDir, "lib")))
        {
            PluginValidationResult r = Run(junDir);
            Check("entry reached through a junction is rejected", !r.Ok && r.Has(PluginIssueCode.PathTraversal) && r.EntryAssemblyPath == null, r.Describe());
            Directory.Delete(Path.Combine(junDir, "lib"));   // remove the link only, never the target
        }
        else Console.WriteLine("SKIP junction test (mklink /J failed)");
    }
    try
    {
        string fileLinkDir = Folder("filelink", Manifest("filelink", "plugin.dll", DummyType, dummySha));
        File.CreateSymbolicLink(Path.Combine(fileLinkDir, "plugin.dll"), outside);
        PluginValidationResult r = Run(fileLinkDir);
        Check("entry that is a symbolic-link file is rejected", !r.Ok && r.Has(PluginIssueCode.PathTraversal), r.Describe());
    }
    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
    {
        Console.WriteLine("SKIP file symbolic link test: " + ex.Message);
    }
}

// --- 6. discovery ---------------------------------------------------------------------------------------------------------------------
{
    string root = Path.Combine(tmp, "plugins-root");
    Directory.CreateDirectory(root);
    void Make(string folder, string id, string? cfg = null)
    {
        string d = Path.Combine(root, folder);
        Directory.CreateDirectory(d);
        File.Copy(dummyDll, Path.Combine(d, "plugin.dll"));
        File.WriteAllText(Path.Combine(d, "plugin.json"), Manifest(id, "plugin.dll", DummyType, dummySha));
    }
    Make("alpha", "alpha");
    Make("beta", "beta");
    Make("broken", "broken");
    File.WriteAllText(Path.Combine(root, "broken", "plugin.json"), "{ not json");
    Directory.CreateDirectory(Path.Combine(root, "no-manifest"));
    File.Copy(dummyDll, Path.Combine(root, "no-manifest", "plugin.dll"));
    File.Copy(arcadeDll, Path.Combine(root, "loose.dll"));                       // loose DLL in the root: ignored
    Directory.CreateDirectory(Path.Combine(root, "nested", "deep"));             // plugin hidden one level deeper: ignored
    File.Copy(dummyDll, Path.Combine(root, "nested", "deep", "plugin.dll"));
    File.WriteAllText(Path.Combine(root, "nested", "deep", "plugin.json"), Manifest("deep", "plugin.dll", DummyType, dummySha));

    PluginScanResult scan = PluginDiscovery.Scan(root, host);
    var acc = scan.Accepted.Select(a => a.Manifest!.Id).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    Check("scan accepts exactly the good plugins", string.Join(",", acc) == "alpha,beta", string.Join(",", acc));
    var rej = scan.Rejected.Select(a => Path.GetFileName(a.Folder)).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    Check("scan reports broken and manifest-less folders, ignores loose/nested DLLs", string.Join(",", rej) == "broken,nested,no-manifest" || string.Join(",", rej) == "broken,no-manifest,nested", string.Join(",", rej));
    Check("a broken plugin does not stop the scan", scan.Accepted.Count == 2 && scan.RootIssues.Count == 0);

    // DuplicateId is unreachable on a case-insensitive file system (the id must equal the folder name), so only an unrelated sibling is tested here.
    string root2 = Path.Combine(tmp, "plugins-dups");
    Directory.CreateDirectory(Path.Combine(root2, "twin"));
    Directory.CreateDirectory(Path.Combine(root2, "TWIN-"));
    File.Copy(dummyDll, Path.Combine(root2, "twin", "plugin.dll"));
    File.WriteAllText(Path.Combine(root2, "twin", "plugin.json"), Manifest("twin", "plugin.dll", DummyType, dummySha));
    PluginScanResult dup = PluginDiscovery.Scan(root2, host);
    Check("scan with an unrelated second folder keeps the valid one", dup.Accepted.Count == 1 && dup.Rejected.Count == 1 && dup.Rejected[0].Has(PluginIssueCode.ManifestMissing));

    Check("missing plugins root is reported, not thrown", PluginDiscovery.Scan(Path.Combine(tmp, "nope"), host).RootIssues.Any(i => i.Code == PluginIssueCode.FolderMissing));
    Check("describe lists every issue", scan.Rejected.All(r => r.Describe().Contains(r.Issues[0].Code.ToString())));
}

// --- 7. parser robustness: random garbage never throws --------------------------------------------------------------------------------
{
    var rnd = new Random(12345);
    string seed = Manifest("fuzz", "plugin.dll", DummyType, dummySha, "\"Telemetry\"", "1.0", ",\"config\":\"a.json\"");
    const string Alphabet = "{}[]\":,/ -0123456789tfnu";
    int thrown = 0;
    for (int i = 0; i < 3000; i++)
    {
        var sb = new StringBuilder(seed);
        int edits = 1 + rnd.Next(4);
        for (int e = 0; e < edits && sb.Length > 0; e++)
        {
            int pos = rnd.Next(sb.Length);
            switch (rnd.Next(3))
            {
                case 0: sb.Remove(pos, 1); break;
                case 1: sb.Insert(pos, Alphabet[rnd.Next(Alphabet.Length)]); break;
                default: sb.Length = pos; break;
            }
        }
        try { ManifestParser.TryParse(sb.ToString(), out _, new List<PluginIssue>()); }
        catch (Exception) { thrown++; }
    }
    Check("3000 mutated manifests: parser never throws", thrown == 0, "thrown=" + thrown);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;

static string FindRepoRoot()
{
    string? dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "NightRacer.sln")))
    {
        dir = Path.GetDirectoryName(dir);
    }

    return dir ?? throw new InvalidOperationException("NightRacer.sln not found above " + AppContext.BaseDirectory);
}
