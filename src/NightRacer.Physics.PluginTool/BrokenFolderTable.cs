using System.Text;
using NightRacer.Physics;
using NightRacer.Physics.PluginManifest;

namespace NightRacer.Physics.PluginTool;

/// <summary>One generated folder of the RG-022 failure table and what the host must do with it.</summary>
public sealed record BrokenCase(string Folder, string Case, string ExpectedStage, string ExpectedCode, string Expectation);

/// <summary>
/// Generates the RG-022 table of broken plugin folders from the test fixture assembly (tests/NightRacer.Physics.PluginHost.Fixtures) and the SDK DLL.
/// The same table is used by the headless tests and by the player run (tools/game-unity/run-plugin-tests.ps1), so both see identical folders.
/// </summary>
public static class BrokenFolderTable
{
    public const string FixtureNamespace = "NightRacer.Physics.PluginHost.Fixtures.";
    const string Dll = "NightRacer.Physics.PluginHost.Fixtures.dll";

    public static List<BrokenCase> Generate(string root, string fixturesDll, string sdkDll)
    {
        Directory.CreateDirectory(root);
        var cases = new List<BrokenCase>();
        string sha = PluginFolderValidator.Sha256Hex(fixturesDll);

        string Folder(string id, bool copyDll = true)
        {
            string dir = Path.Combine(root, id);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }

            Directory.CreateDirectory(dir);
            if (copyDll)
            {
                File.Copy(fixturesDll, Path.Combine(dir, Dll));
            }

            return dir;
        }

        void Manifest(string dir, string id, string type, string hash, string api = "1.0", string caps = "PerWheelForces, Telemetry")
        {
            string text = ManifestWriter.Write(id, "RG-022 fixture " + id, "1.0.0", ParseApi(api), Dll, FixtureNamespace + type, hash,
                                               ParseCaps(caps), null);
            File.WriteAllText(Path.Combine(dir, PluginManifestData.FileName), text, new UTF8Encoding(false));
        }

        void Add(string dir, string what, string stage, string code, string expectation)
            => cases.Add(new BrokenCase(dir, what, stage, code, expectation));

        string d = Folder("nr-no-manifest");
        Add(d, "no manifest", "Manifest", nameof(PluginIssueCode.ManifestMissing), "not offered");

        d = Folder("nr-bad-json");
        File.WriteAllText(Path.Combine(d, PluginManifestData.FileName), "{ \"schemaVersion\": 1, \"id\": \"nr-bad-json\", ", new UTF8Encoding(false));
        Add(d, "bad JSON", "Manifest", nameof(PluginIssueCode.JsonSyntax), "not offered");

        d = Folder("nr-hash-mismatch");
        Manifest(d, "nr-hash-mismatch", "ProbePlugin", new string('0', 64));
        Add(d, "hash mismatch", "Manifest", nameof(PluginIssueCode.HashMismatch), "not offered");

        d = Folder("nr-api-major");
        Manifest(d, "nr-api-major", "ProbePlugin", sha, api: "2.0");
        Add(d, "wrong API major", "Manifest", nameof(PluginIssueCode.ApiMajorMismatch), "not offered");

        d = Folder("nr-not-dotnet", copyDll: false);
        byte[] junk = Encoding.ASCII.GetBytes("MZ this is not a .NET assembly, RG-022 fixture\n");
        File.WriteAllBytes(Path.Combine(d, Dll), junk);
        Manifest(d, "nr-not-dotnet", "ProbePlugin", PluginFolderValidator.Sha256Hex(Path.Combine(d, Dll)));
        Add(d, "a DLL that is not .NET", "Load", "NotManagedAssembly", "not offered");

        d = Folder("nr-own-sdk");
        File.Copy(sdkDll, Path.Combine(d, Path.GetFileName(sdkDll)));
        Manifest(d, "nr-own-sdk", "ProbePlugin", sha);
        Add(d, "folder with its own SDK copy", "Load", "OwnSdkCopy", "not offered");

        d = Folder("nr-type-missing");
        Manifest(d, "nr-type-missing", "DoesNotExist", sha);
        Add(d, "entry type missing", "Load", "TypeMissing", "not offered");

        d = Folder("nr-not-a-plugin");
        Manifest(d, "nr-not-a-plugin", "NotAPlugin", sha);
        Add(d, "entry type is not an IPhysicsPlugin", "Load", "TypeNotPlugin", "not offered");

        d = Folder("nr-info-mismatch");
        Manifest(d, "nr-info-mismatch", "InfoMismatchPlugin", sha);
        Add(d, "Info differs from the manifest", "Load", "InfoMismatch", "not offered");

        d = Folder("fault-ctor");
        Manifest(d, "fault-ctor", "CtorThrowsPlugin", sha);
        Add(d, "constructor throws", "Load", "ConstructorThrew", "not offered");

        d = Folder("fault-init");
        Manifest(d, "fault-init", "InitializeThrowsPlugin", sha);
        Add(d, "Initialize throws", "Runtime", "InitializeThrew", "offered; selecting it withdraws it and the drive falls back");

        d = Folder("fault-step");
        Manifest(d, "fault-step", "StepThrowsPlugin", sha);
        Add(d, "Step throws", "Runtime", "StepThrew", "offered; every step is a rejected step: auto-resets, then the fault latch; the game keeps running");

        return cases;
    }

    public static ApiVersion ParseApi(string s)
    {
        string[] p = s.Split('.');
        return new ApiVersion(int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    public static PhysicsCapabilities ParseCaps(string s)
    {
        PhysicsCapabilities c = PhysicsCapabilities.None;
        foreach (string n in s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            c |= Enum.Parse<PhysicsCapabilities>(n);
        }

        return c;
    }
}
