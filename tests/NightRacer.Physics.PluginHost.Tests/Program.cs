using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NightRacer.Physics;
using NightRacer.Physics.Harness;
using NightRacer.Physics.PluginHost;
using NightRacer.Physics.PluginManifest;

// Headless tests of the RG-022 plugin host on CoreCLR: exit code 0 = all passed, 1 = a check failed.
// Plugins are never referenced at compile time here; they are packaged by the CLI and loaded through the host, as in the game.
string repoRoot = FindRepoRoot();
var failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : string.Empty)}");
    if (!ok)
    {
        failures++;
    }
}

string baseDir = AppContext.BaseDirectory.TrimEnd('/', '\\');
string config = Path.GetFileName(baseDir);                       // artifacts/bin/<project>/<config>
string binRoot = Path.GetDirectoryName(Path.GetDirectoryName(baseDir)!)!;
string Built(string project) => Path.Combine(binRoot, project, config, project + ".dll");
string toolDll = Built("NightRacer.Physics.PluginTool");
string fixturesDll = Built("NightRacer.Physics.PluginHost.Fixtures");
string sdkDll = typeof(IPhysicsPlugin).Assembly.Location;

string tmp = Path.Combine(baseDir, "pluginhost-test-out");
try { Directory.Delete(tmp, true); } catch (DirectoryNotFoundException) { }
Directory.CreateDirectory(tmp);

(int Exit, string Out) Tool(params string[] a)
{
    var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    psi.ArgumentList.Add(toolDll);
    foreach (string s in a)
    {
        psi.ArgumentList.Add(s);
    }

    using var p = Process.Start(psi)!;
    Task<string> err = p.StandardError.ReadToEndAsync();
    string o = p.StandardOutput.ReadToEnd();
    p.WaitForExit();
    return (p.ExitCode, o + err.Result);
}

void CopyDir(string from, string to)
{
    Directory.CreateDirectory(to);
    foreach (string f in Directory.GetFiles(from))
    {
        File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
    }
}

object? Prop(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o);

// --- 1. selection (pure) ------------------------------------------------------------------------------------------------------------
{
    var ids = new[] { "sim-lite", "arcade-u2", "testrig" };
    PluginSelectionResult r = PluginSelection.Resolve("sim-lite", "user settings", "arcade-u2", ids);
    Check("selection: an offered request is used as is", r.Id == "sim-lite" && !r.FellBack && r.Notice.Length == 0, r.Notice);
    r = PluginSelection.Resolve("", "user settings", "arcade-u2", ids);
    Check("selection: an empty request means the default", r.Id == "arcade-u2" && !r.FellBack && r.RequestSource == "default");
    r = PluginSelection.Resolve("nope", "command line", "arcade-u2", ids);
    Check("selection: unavailable request -> default with a notice", r.Id == "arcade-u2" && r.FellBack && r.Notice.Contains("'nope'") && r.Notice.Contains("command line"), r.Notice);
    r = PluginSelection.Resolve("nope", "user settings", "gone", ids);
    Check("selection: unavailable request and default -> first offered (ordinal)", r.Id == "arcade-u2" && r.FellBack && r.Notice.Contains("'gone'"), r.Id + " " + r.Notice);
    r = PluginSelection.Resolve("arcade-u2", "default", "arcade-u2", Array.Empty<string>());
    Check("selection: nothing offered -> no id and a refusal notice", r.Id == null && r.FellBack && r.Notice.StartsWith("no valid physics plugin", StringComparison.Ordinal), r.Notice);
}

// --- 2. handling carrier (pure + environment) ---------------------------------------------------------------------------------------
{
    Check("carrier: command line wins", HandlingCarrier.Choose("a", "b", "c", out string s1) == "a" && s1 == "command line");
    Check("carrier: user settings beat the manifest", HandlingCarrier.Choose(null!, "b", "c", out string s2) == "b" && s2 == "user settings");
    Check("carrier: manifest config", HandlingCarrier.Choose("", "", "c", out string s3) == "c" && s3 == "plugin manifest config");
    Check("carrier: none -> compiled defaults", HandlingCarrier.Choose(null!, null!, null!, out string s4) == null && s4 == "compiled defaults");

    Environment.SetEnvironmentVariable(HandlingCarrier.EnvVar, "outer");
    using (HandlingCarrier.Begin("inner.json"))
    {
        Check("carrier: set during the scope", Environment.GetEnvironmentVariable(HandlingCarrier.EnvVar) == "inner.json");
    }

    Check("carrier: previous value restored", Environment.GetEnvironmentVariable(HandlingCarrier.EnvVar) == "outer");
    using (HandlingCarrier.Begin(null!))
    {
        Check("carrier: a null path unsets the variable (no leak from outside)", Environment.GetEnvironmentVariable(HandlingCarrier.EnvVar) == null);
    }

    Check("carrier: restored after an unset scope", Environment.GetEnvironmentVariable(HandlingCarrier.EnvVar) == "outer");
    Environment.SetEnvironmentVariable(HandlingCarrier.EnvVar, null);
}

// --- 3. SDK identity rule (pure) ----------------------------------------------------------------------------------------------------
{
    AssemblyName sdk = typeof(IPhysicsPlugin).Assembly.GetName();
    Check("sdk identity: the shipped SDK is NightRacer.Physics.Sdk 1.0.0.0", sdk.Name == "NightRacer.Physics.Sdk" && sdk.Version == new Version(1, 0, 0, 0), sdk.FullName);
    var same = new AssemblyName(sdk.FullName);
    Check("sdk identity: same name + version accepted", PluginCatalog.CheckSdkReference(new[] { new AssemblyName("netstandard, Version=2.1.0.0"), same }, sdk, out _) == null);
    var v2 = new AssemblyName(sdk.FullName) { Version = new Version(2, 0, 0, 0) };
    Check("sdk identity: another SDK version -> SdkIdentityMismatch", PluginCatalog.CheckSdkReference(new[] { v2 }, sdk, out PluginLoadCode c1) != null && c1 == PluginLoadCode.SdkIdentityMismatch);
    var signed = new AssemblyName(sdk.FullName);
    signed.SetPublicKeyToken(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
    Check("sdk identity: another public key token -> SdkIdentityMismatch", PluginCatalog.CheckSdkReference(new[] { signed }, sdk, out PluginLoadCode c2) != null && c2 == PluginLoadCode.SdkIdentityMismatch);
    Check("sdk identity: no SDK reference -> SdkNotReferenced", PluginCatalog.CheckSdkReference(new[] { new AssemblyName("netstandard, Version=2.1.0.0") }, sdk, out PluginLoadCode c3) != null && c3 == PluginLoadCode.SdkNotReferenced);
}

// --- 4. empty and missing roots -----------------------------------------------------------------------------------------------------
{
    string empty = Path.Combine(tmp, "empty");
    Directory.CreateDirectory(empty);
    PluginCatalog c = PluginCatalog.Discover(empty);
    Check("empty root: nothing offered, nothing failed", c.Offered.Count == 0 && c.Failures.Count == 0 && c.RootIssues.Count == 0);
    Check("empty root: selection refuses", PluginSelection.Resolve("arcade-u2", "default", "arcade-u2", c.OfferedIds()).Id == null);
    c = PluginCatalog.Discover(Path.Combine(tmp, "does-not-exist"));
    Check("missing root: reported as a root issue, no throw", c.Offered.Count == 0 && c.RootIssues.Count == 1 && c.RootIssues[0].StartsWith("FolderMissing", StringComparison.Ordinal), string.Join("; ", c.RootIssues));
}

// --- 5. packaging CLI + loader on CoreCLR -------------------------------------------------------------------------------------------
string packaged = Path.Combine(tmp, "packaged");
var packs = new (string Id, string Project, string Name, string? Config)[]
{
    ("dummy", "NightRacer.Physics.Plugins.Dummy", "Dummy (test fixture)", null),
    ("testrig", "NightRacer.Physics.Plugins.TestRig", "TestRig (test fixture)", null),
    ("arcade-u2", "NightRacer.Physics.Plugins.ArcadeU2", "Arcade U2", Path.Combine(repoRoot, "src", "NightRacer.Physics.Plugins.ArcadeU2", "handling.default.json")),
    ("sim-lite", "NightRacer.Physics.Plugins.SimLite", "Simulation Lite", Path.Combine(repoRoot, "src", "NightRacer.Physics.Plugins.SimLite", "handling.default.json")),
    ("probe", "NightRacer.Physics.PluginHost.Fixtures", "Probe (RG-022 test plugin)", null),
};
foreach ((string id, string project, string name, string? cfg) in packs)
{
    var a = new List<string> { "pack", "--dll", Built(project), "--id", id, "--name", name, "--out", packaged };
    if (cfg != null)
    {
        a.Add("--config");
        a.Add(cfg);
    }

    (int exit, string output) = Tool(a.ToArray());
    Check("cli pack " + id + " exits 0", exit == 0, output);
}

foreach ((string id, _, _, _) in packs)
{
    Check("packaged " + id + " has no SDK copy", !File.Exists(Path.Combine(packaged, id, "NightRacer.Physics.Sdk.dll")));
}

{
    (int exit, string output) = Tool("validate", packaged);
    Check("cli validate <root> of the five packaged plugins exits 0 (full loader in a fresh CoreCLR process)", exit == 0 && output.Contains("5 offered, 0 failure(s)"), output);
    (exit, output) = Tool("validate", Path.Combine(packaged, "sim-lite"));
    Check("cli validate <folder> exits 0", exit == 0 && output.TrimEnd().EndsWith("VALID", StringComparison.Ordinal), output);
    (exit, output) = Tool("hash", Path.Combine(packaged, "testrig", "NightRacer.Physics.Plugins.TestRig.dll"));
    Check("cli hash = validator hash", exit == 0 && output.Trim() == PluginFolderValidator.Sha256Hex(Path.Combine(packaged, "testrig", "NightRacer.Physics.Plugins.TestRig.dll")), output);
    (exit, _) = Tool("validate");
    Check("cli usage error exits 2", exit == 2);

    // RG-021 leftover: the committed testrig manifest fixture says what packaging produces (except the hash of the build).
    var issues = new List<PluginIssue>();
    bool fixtureOk = ManifestParser.TryParse(File.ReadAllText(Path.Combine(repoRoot, "schemas", "plugin", "v1", "fixtures", "plugin.valid.testrig.json")), out PluginManifestData? fx, issues);
    PluginValidationResult packedTestrig = PluginFolderValidator.Validate(Path.Combine(packaged, "testrig"), PhysicsSdk.CurrentApi);
    PluginManifestData? pk = packedTestrig.Manifest;
    Check("testrig fixture manifest matches the packaged testrig (id, type, assembly, api, capabilities)",
          fixtureOk && fx != null && pk != null && fx.Id == pk.Id && fx.EntryType == pk.EntryType && fx.EntryAssembly == pk.EntryAssembly
          && fx.ApiVersion.Equals(pk.ApiVersion) && fx.Capabilities == pk.Capabilities && fx.Version == pk.Version,
          string.Join("; ", issues) + " " + packedTestrig.Describe());
}

// --- 6. empty folder -> one plugin -> two plugins, with "restarts" (Discover is the startup scan; nothing is re-scanned) -------------
string game = Path.Combine(tmp, "game-plugins");
Directory.CreateDirectory(game);
PluginCatalog boot0 = PluginCatalog.Discover(game);
Check("restart proof: run 0 with an empty folder offers nothing", boot0.Offered.Count == 0 && boot0.Failures.Count == 0);
CopyDir(Path.Combine(packaged, "arcade-u2"), Path.Combine(game, "arcade-u2"));
Check("restart proof: a plugin copied in while running is not seen by the running catalog", boot0.Offered.Count == 0 && PluginCatalog.Discover(game).Offered.Count == 1);
PluginCatalog boot1 = PluginCatalog.Discover(game);
CopyDir(Path.Combine(packaged, "sim-lite"), Path.Combine(game, "sim-lite"));
PluginCatalog boot2 = PluginCatalog.Discover(game);
Check("restart proof: run 1 offers arcade-u2, run 2 offers arcade-u2 + sim-lite", string.Join(",", boot1.OfferedIds()) == "arcade-u2" && string.Join(",", boot2.OfferedIds()) == "arcade-u2,sim-lite", string.Join("\n", boot2.DescribeLines()));
Check("restart proof: a later catalog reuses the identical loaded assembly", boot2.Find("arcade-u2")!.SharedAssembly && boot2.Find("arcade-u2")!.Assembly == boot1.Find("arcade-u2")!.Assembly);
Check("loaded plugin declares the manifest identity", boot2.Find("sim-lite")!.Info.Name == "sim-lite" && boot2.Find("sim-lite")!.ConfigFilePath != null);
Check("plugin types are not in this process except through the host", AppDomain.CurrentDomain.GetAssemblies().Count(x => x.GetName().Name == "NightRacer.Physics.Plugins.SimLite") == 1);

// --- 7. two different plugins behind one contract ----------------------------------------------------------------------------------
VehicleSpec spec = Inputs.LoadVehicle(Path.Combine(repoRoot, "benchmarks", "physics-harness", "vehicles", "reference-car.json"));
float TotalLongitudinal(IPhysicsPlugin p)
{
    var cfg = new PhysicsConfig();
    p.Initialize(cfg, spec);
    var state = new VehicleState { Orientation = new Quat(0f, 0f, 0f, 1f), LinearVelocityBody = new Vec3(0f, 0f, 5f) };
    p.Reset(in state);
    var contacts = new WheelContact[spec.Wheels.Length];
    for (int i = 0; i < contacts.Length; i++)
    {
        WheelSpec w = spec.Wheels[i];
        contacts[i] = new WheelContact
        {
            InContact = true,
            PointBody = new Vec3(w.AttachmentBody.X, w.AttachmentBody.Y - w.SuspensionRestLengthM - w.RadiusM, w.AttachmentBody.Z),
            NormalBody = new Vec3(0f, 1f, 0f),
            SuspensionLengthM = w.SuspensionRestLengthM * 0.8f,
            Surface = new SurfaceInfo { Kind = SurfaceKind.Asphalt, FrictionScale = 1f },
        };
    }

    var input = new DriverInput { Throttle = 1f };
    var forces = default(VehicleForces);
    var wf = new WheelForce[contacts.Length];
    var tel = default(VehicleTelemetry);
    float sum = 0f;
    for (int s = 0; s < 25; s++)
    {
        state.TimeS = s * cfg.FixedDt;
        p.Step(cfg.FixedDt, in input, in state, contacts, ref forces, wf, ref tel);
    }

    foreach (WheelForce f in wf)
    {
        sum += f.ForceBody.Z;
    }

    return sum + forces.ForceBody.Z;
}

{
    bool okA = boot2.TryCreate("arcade-u2", out IPhysicsPlugin? a, out string ea);
    bool okS = boot2.TryCreate("sim-lite", out IPhysicsPlugin? s, out string es);
    Check("two plugins instantiate through the host", okA && okS && a != null && s != null, ea + es);
    if (okA && okS)
    {
        float fa = TotalLongitudinal(a!), fs = TotalLongitudinal(s!);
        Check("two plugins: same input, measurably different drive force", Math.Abs(fa - fs) > 1f && fa > 0f && fs > 0f, "arcade-u2 " + fa + " N, sim-lite " + fs + " N");
        Console.WriteLine(FormattableString.Invariant($"     after 25 steps at full throttle: arcade-u2 Fz {fa:F1} N, sim-lite Fz {fs:F1} N"));
    }
}

// --- 8. the handling carrier reaches the plugin ------------------------------------------------------------------------------------
{
    LoadedPlugin arcade = boot2.Find("arcade-u2")!;
    boot2.TryCreate("arcade-u2", out IPhysicsPlugin? p1, out _);
    using (HandlingCarrier.Begin(arcade.ConfigFilePath))
    {
        p1!.Initialize(new PhysicsConfig(), spec);
    }

    Check("carrier: arcade-u2 reads the manifest config file", (string?)Prop(p1, "HandlingSource") == arcade.ConfigFilePath && (string?)Prop(p1, "HandlingError") == "", Prop(p1, "HandlingSource") + " / " + Prop(p1, "HandlingError"));
    Check("carrier: nothing leaks after Initialize", Environment.GetEnvironmentVariable(HandlingCarrier.EnvVar) == null);

    string broken = Path.Combine(tmp, "broken-handling.json");
    File.WriteAllText(broken, "{ \"schemaVersion\": 1, \"nonsense\": {} }");
    boot2.TryCreate("sim-lite", out IPhysicsPlugin? p2, out _);
    using (HandlingCarrier.Begin(broken))
    {
        p2!.Initialize(new PhysicsConfig(), spec);
    }

    Check("carrier: a rejected user file reaches sim-lite, which falls back to its defaults", ((string?)Prop(p2, "HandlingError"))?.Length > 0 && (string?)Prop(p2, "HandlingSource") == "compiled defaults", Prop(p2, "HandlingSource") + " / " + Prop(p2, "HandlingError"));
    boot2.TryCreate("sim-lite", out IPhysicsPlugin? p3, out _);
    using (HandlingCarrier.Begin(null!))
    {
        p3!.Initialize(new PhysicsConfig(), spec);
    }

    Check("carrier: no config -> compiled defaults", (string?)Prop(p3, "HandlingSource") == "compiled defaults");
}

// --- 9. the RG-022 table of broken folders ------------------------------------------------------------------------------------------
string brokenRoot = Path.Combine(tmp, "broken");
{
    string table = Path.Combine(tmp, "broken-table.tsv");
    (int exit, string output) = Tool("make-broken", brokenRoot, "--fixtures-dll", fixturesDll, "--sdk-dll", sdkDll, "--table", table);
    Check("cli make-broken exits 0", exit == 0, output);
    CopyDir(Path.Combine(packaged, "probe"), Path.Combine(brokenRoot, "probe"));
    PluginCatalog c = PluginCatalog.Discover(brokenRoot);
    foreach (string line in c.DescribeLines())
    {
        Console.WriteLine("     " + line);
    }

    string[] rows = File.ReadAllLines(table).Skip(1).Where(l => l.Length > 0).ToArray();
    Check("broken table has 12 cases", rows.Length == 12, rows.Length.ToString());
    foreach (string row in rows)
    {
        string[] f = row.Split('\t');
        string folder = f[0], stage = f[2], code = f[3];
        if (stage == "Runtime")
        {
            Check("broken table: " + folder + " (" + f[1] + ") is offered (fails only at run time)", c.Find(folder) != null && !c.Failures.Any(x => x.Id == folder));
        }
        else
        {
            Check("broken table: " + folder + " (" + f[1] + ") -> " + stage + "/" + code + ", not offered",
                  c.Find(folder) == null && c.Failures.Any(x => Path.GetFileName(x.Folder) == folder && x.Stage.ToString() == stage && x.Code == code),
                  string.Join("; ", c.Failures.Where(x => Path.GetFileName(x.Folder) == folder)));
        }
    }

    Check("broken table: the good probe next to them is offered", c.Find("probe") != null && c.Find("probe")!.InformationalVersion.Length > 0);
    Check("broken table: the fixture assembly is loaded once and shared", c.Offered.Where(x => x.Assembly.GetName().Name == "NightRacer.Physics.PluginHost.Fixtures").Select(x => x.Assembly).Distinct().Count() == 1);

    // Initialize throws -> the host withdraws the plugin and the selection falls back.
    Check("fault-init: TryCreate succeeds", c.TryCreate("fault-init", out IPhysicsPlugin? fi, out _));
    try
    {
        fi!.Initialize(new PhysicsConfig(), spec);
        Check("fault-init: Initialize throws", false);
    }
    catch (InvalidOperationException ex)
    {
        c.Withdraw("fault-init", PluginLoadCode.InitializeThrew, ex.Message);
        Check("fault-init: withdrawn and recorded as Runtime/InitializeThrew", c.Find("fault-init") == null && c.Failures.Any(x => x.Id == "fault-init" && x.Stage == PluginFailureStage.Runtime && x.Code == "InitializeThrew"));
    }

    PluginSelectionResult sel = PluginSelection.Resolve("fault-init", "user settings", "probe", c.OfferedIds());
    Check("fault-init: the drive falls back to the default", sel.Id == "probe" && sel.FellBack, sel.Notice);

    c.TryCreate("fault-step", out IPhysicsPlugin? fs, out _);
    fs!.Initialize(new PhysicsConfig(), spec);
    bool threw = false;
    try
    {
        var st = new VehicleState { Orientation = new Quat(0f, 0f, 0f, 1f) };
        var inp = default(DriverInput);
        var fo = default(VehicleForces);
        var te = default(VehicleTelemetry);
        fs.Step(0.02f, in inp, in st, new WheelContact[4], ref fo, new WheelForce[4], ref te);
    }
    catch (InvalidOperationException)
    {
        threw = true;
    }

    Check("fault-step: Step throws a managed exception the adapter has to catch", threw);

    // RG-021 leftover: identical input gives the identical ordered list.
    PluginCatalog again = PluginCatalog.Discover(brokenRoot);
    string Sig(PluginCatalog k) => string.Join("\n", k.Failures.Where(x => x.Stage != PluginFailureStage.Runtime).Select(x => x.ToString()));
    Check("determinism: a second scan of the same folders gives the same ordered failure list", Sig(again) == Sig(PluginCatalog.Discover(brokenRoot)) && Sig(again).Length > 0);
}

{
    // one folder, several manifest issues: same ordered list each time (RG-021 validator)
    string multi = Path.Combine(tmp, "multi", "wrong-name");
    Directory.CreateDirectory(multi);
    File.Copy(fixturesDll, Path.Combine(multi, "x.dll"));
    File.WriteAllText(Path.Combine(multi, "plugin.json"),
        "{\"schemaVersion\":1,\"id\":\"multi\",\"name\":\"m\",\"version\":\"1.0.0\",\"apiVersion\":\"2.0\",\"entry\":{\"assembly\":\"x.dll\",\"type\":\"T\"},\"sha256\":\""
        + new string('a', 64) + "\",\"capabilities\":[],\"config\":\"missing.json\"}", new UTF8Encoding(false));
    PluginValidationResult r1 = PluginFolderValidator.Validate(multi, PhysicsSdk.CurrentApi);
    PluginValidationResult r2 = PluginFolderValidator.Validate(multi, PhysicsSdk.CurrentApi);
    string L(PluginValidationResult r) => string.Join(",", r.Issues.Select(i => i.Code + "/" + i.Field));
    Check("determinism: one folder with four issues gives the same ordered rejection list twice", r1.Issues.Count >= 4 && L(r1) == L(r2), L(r1));
}

// --- 10. identity conflicts --------------------------------------------------------------------------------------------------------
{
    string root = Path.Combine(tmp, "conflict");
    string dir = Path.Combine(root, "nr-conflict");
    Directory.CreateDirectory(dir);
    byte[] bytes = File.ReadAllBytes(fixturesDll);
    string dll = Path.Combine(dir, "NightRacer.Physics.PluginHost.Fixtures.dll");
    File.WriteAllBytes(dll, bytes.Concat(new byte[] { 0 }).ToArray());   // same identity, other bytes
    File.WriteAllText(Path.Combine(dir, "plugin.json"),
        "{\"schemaVersion\":1,\"id\":\"nr-conflict\",\"name\":\"c\",\"version\":\"1.0.0\",\"apiVersion\":\"1.0\",\"entry\":{\"assembly\":\"NightRacer.Physics.PluginHost.Fixtures.dll\",\"type\":\"NightRacer.Physics.PluginHost.Fixtures.ProbePlugin\"},\"sha256\":\""
        + PluginFolderValidator.Sha256Hex(dll) + "\",\"capabilities\":[\"PerWheelForces\",\"Telemetry\"]}", new UTF8Encoding(false));

    string dir2 = Path.Combine(root, "nr-compiled-in");
    Directory.CreateDirectory(dir2);
    string manifestDll = typeof(PluginFolderValidator).Assembly.Location;   // already loaded by this process: stands for a compiled-in copy
    File.Copy(manifestDll, Path.Combine(dir2, "NightRacer.Physics.PluginManifest.dll"));
    File.WriteAllText(Path.Combine(dir2, "plugin.json"),
        "{\"schemaVersion\":1,\"id\":\"nr-compiled-in\",\"name\":\"c\",\"version\":\"1.0.0\",\"apiVersion\":\"1.0\",\"entry\":{\"assembly\":\"NightRacer.Physics.PluginManifest.dll\",\"type\":\"X\"},\"sha256\":\""
        + PluginFolderValidator.Sha256Hex(manifestDll) + "\",\"capabilities\":[]}", new UTF8Encoding(false));

    PluginCatalog c = PluginCatalog.Discover(root);
    Check("identity: same assembly name with other bytes -> AssemblyIdentityConflict", c.Failures.Any(x => x.Id == "nr-conflict" && x.Code == "AssemblyIdentityConflict"), string.Join("; ", c.Failures));
    Check("identity: an assembly the game already loaded (compiled-in copy) -> AssemblyIdentityConflict", c.Failures.Any(x => x.Id == "nr-compiled-in" && x.Code == "AssemblyIdentityConflict"), string.Join("; ", c.Failures));
    Check("identity: nothing offered", c.Offered.Count == 0);
}

// --- 12. RG-027: the scripted drive-reset audit (engine-free part) -----------------------------------------------------------------
{
    const float dt = 0.01f;
    ResetCheck[] Run(bool forgetsGear, bool stepBetween, int teleportsAdded, bool faulted, out ResetAuditPlugin audit)
    {
        var plugin = new GearPlugin { ForgetsGearOnReset = forgetsGear };
        audit = new ResetAuditPlugin(plugin);
        var forces = new VehicleForces();
        var wf = new WheelForce[4];
        var contacts = new WheelContact[4];
        var tel = new VehicleTelemetry();
        var input = new DriverInput { Throttle = 1f };
        var st = new VehicleState();
        audit.Initialize(new PhysicsConfig(), new VehicleSpec());
        audit.Reset(in st);                                      // the Configure reset
        for (int i = 0; i < 60; i++)
        {
            st.TimeS = (i + 1) * dt;
            st.LinearVelocityBody.Z = i * 0.5f;
            audit.Step(dt, in input, in st, contacts, ref forces, wf, ref tel);
        }

        var before = new AdapterCounters { Teleports = 0 };
        audit.MarkRequested();
        if (stepBetween) audit.Step(dt, in input, in st, contacts, ref forces, wf, ref tel);   // a Step sneaking in before the reset: must be caught
        st = new VehicleState();                                 // what ApplyTeleport hands to Reset: zero velocity, zero time
        audit.Reset(in st);
        st.TimeS = 0.0;                                          // the adapter hands over the time at the START of the step
        audit.Step(dt, in input, in st, contacts, ref forces, wf, ref tel);
        var after = new AdapterCounters { Teleports = teleportsAdded, Faulted = faulted };
        return ResetInvariants.Evaluate(audit, before, after, true).ToArray();
    }

    ResetCheck[] good = Run(false, false, 1, false, out ResetAuditPlugin a1);
    Check("reset audit: a correct reset passes every invariant", good.All(c => c.Pass), string.Join("; ", good.Where(c => !c.Pass).Select(c => c.Name + " (" + c.Detail + ")")));
    Check("reset audit: the baseline was taken after the Configure reset, the first step after the scripted reset matches it", a1.HasBaseline && a1.HasAfter && a1.BaselineTelemetry.Gear == 1 && a1.AfterTelemetry.Gear == 1, a1.BaselineTelemetry.Gear + " -> " + a1.AfterTelemetry.Gear);
    Check("reset audit: counts 61 steps before and one Reset per request", a1.StepsAtRequest == 60 && a1.StepsAtResetCall == 60 && a1.Steps == 61 && a1.Resets == 2);
    Check("reset audit: the pre-reset telemetry is recorded (gear above 1 before the reset)", a1.BeforeTelemetry.Gear > 1, a1.BeforeTelemetry.Gear.ToString());
    ResetCheck[] bad = Run(true, false, 1, false, out _);
    Check("reset audit: a plugin that keeps its gear over Reset is caught", bad.Any(c => !c.Pass && c.Name.Contains("gear and RPM")), string.Join("; ", bad.Select(c => c.Name + "=" + c.Pass)));
    bad = Run(false, true, 1, false, out _);
    Check("reset audit: a Step between the request and the Reset is caught", bad.Any(c => !c.Pass && c.Name.Contains("no plugin Step")), string.Join("; ", bad.Select(c => c.Name + "=" + c.Pass)));
    bad = Run(false, false, 0, false, out _);
    Check("reset audit: a missing teleport is caught", bad.Any(c => !c.Pass && c.Name.Contains("one teleport")));
    bad = Run(false, false, 1, true, out _);
    Check("reset audit: a set fault latch is caught", bad.Any(c => !c.Pass && c.Name.Contains("fault latch")));
    Check("reset audit: the decorator is a pass-through (Info is the plugin's own)", a1.Info.Name == "gear-fixture" && a1.Inner is GearPlugin);
}

// --- 11. the game project carries no plugin at compile time ------------------------------------------------------------------------
{
    string assets = Path.Combine(repoRoot, "engine-unity", "NightRacer", "Assets");
    var typeRef = new Regex(@"NightRacer\.Physics\.Plugins\.|\b(DummyPlugin|TestRigPlugin|ArcadeU2Plugin|SimLitePlugin)\b");
    string[] hits = Directory.GetFiles(assets, "*.cs", SearchOption.AllDirectories)
        .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, i, l)))
        .Where(x => !x.l.TrimStart().StartsWith("//", StringComparison.Ordinal) && typeRef.IsMatch(x.l))
        .Select(x => Path.GetRelativePath(repoRoot, x.f) + ":" + (x.i + 1) + ": " + x.l.Trim()).ToArray();
    Check("no game code references a plugin assembly or type (code lines, comments excluded)", hits.Length == 0, string.Join("\n  ", hits));
    string[] copies = Directory.GetFiles(Path.Combine(assets, "Plugins"), "NightRacer.Physics.Plugins.*");
    Check("no plugin DLL or .meta under Assets/Plugins (two identities never coexist)", copies.Length == 0, string.Join(", ", copies.Select(Path.GetFileName)));
    string settings = Path.Combine(assets, "StreamingAssets", "Settings", "physics.default.json");
    Check("shipped physics settings default to arcade-u2", File.Exists(settings) && Regex.IsMatch(File.ReadAllText(settings), "\"plugin\"\\s*:\\s*\"arcade-u2\""));
}

// --- 12. RG-028 interoperability gate: a THIRD DLL joins without touching the core; every plugin meets the contract at 50 and 100 Hz ---
{
    // The core = the assemblies the game and the host run on. Their bytes must be identical before and after a new plugin is packaged and loaded.
    string[] coreDlls = { sdkDll, typeof(PluginCatalog).Assembly.Location, typeof(ManifestParser).Assembly.Location, typeof(PluginFolderValidator).Assembly.Location, toolDll };
    string[] before = coreDlls.Select(PluginFolderValidator.Sha256Hex).ToArray();
    var p3 = new List<string> { "pack", "--dll", Built("NightRacer.Physics.Plugins.Dummy3"), "--id", "dummy-3", "--name", "Dummy 3 (RG-028 gate)", "--out", packaged };
    (int exit3, string out3) = Tool(p3.ToArray());
    Check("gate: the third DLL (dummy-3) packs with the unchanged CLI", exit3 == 0, out3);
    (exit3, out3) = Tool("validate", Path.Combine(packaged, "dummy-3"));
    Check("gate: dummy-3 validates with the unchanged loader", exit3 == 0 && out3.TrimEnd().EndsWith("VALID", StringComparison.Ordinal), out3);
    CopyDir(Path.Combine(packaged, "dummy-3"), Path.Combine(game, "dummy-3"));
    PluginCatalog boot3 = PluginCatalog.Discover(game);
    Check("gate: the next start offers arcade-u2, dummy-3, sim-lite (ordinal), no failure", string.Join(",", boot3.OfferedIds()) == "arcade-u2,dummy-3,sim-lite" && boot3.Failures.Count == 0, string.Join("\n", boot3.DescribeLines()));
    Check("gate: dummy-3 carries no SDK copy and declares its own identity", !File.Exists(Path.Combine(game, "dummy-3", "NightRacer.Physics.Sdk.dll")) && boot3.Find("dummy-3")!.Info.Name == "dummy-3");
    Check("gate: selecting dummy-3 works without code (the settings string is the only input)", PluginSelection.Resolve("dummy-3", "settings", "arcade-u2", boot3.OfferedIds()).Id == "dummy-3");
    string[] after = coreDlls.Select(PluginFolderValidator.Sha256Hex).ToArray();
    Check("gate: core assemblies (SDK, host, manifest, validator, CLI) are byte-identical before and after adding the third DLL", before.SequenceEqual(after), string.Join(" ", before.Zip(after, (b, a) => b == a ? "=" : "CHANGED")));
    Console.WriteLine("     core sha256: " + string.Join(" ", coreDlls.Select((d, i) => Path.GetFileName(d) + "=" + before[i][..12])));

    // Contract conformance for three independent implementations.
    string[] ids = { "arcade-u2", "sim-lite", "dummy-3" };
    float[] dts = { 0.02f, 0.01f };
    var rng = new Random(28);
    foreach (string id in ids)
    {
        foreach (float dt in dts)
        {
            string tag = "gate " + id + " @" + (int)Math.Round(1f / dt) + " Hz";
            bool created = boot3.TryCreate(id, out IPhysicsPlugin? pl, out string perr);
            Check(tag + ": instantiates and is API-compatible", created && PhysicsSdk.CheckCompatibility(PhysicsSdk.CurrentApi, default, pl!.Info) != CompatibilityResult.MajorMismatch, perr);
            if (pl == null) continue;
            IPhysicsPlugin plug = pl;
            int n = spec.Wheels.Length;

            WheelContact[] Contacts(bool inContact)
            {
                var c = new WheelContact[n];
                for (int i = 0; i < n; i++)
                {
                    WheelSpec w = spec.Wheels[i];
                    c[i] = new WheelContact
                    {
                        InContact = inContact,
                        PointBody = new Vec3(w.AttachmentBody.X, w.AttachmentBody.Y - w.SuspensionRestLengthM - w.RadiusM, w.AttachmentBody.Z),
                        NormalBody = new Vec3(0f, 1f, 0f),
                        SuspensionLengthM = w.SuspensionRestLengthM * 0.8f,
                        Surface = new SurfaceInfo { Kind = SurfaceKind.Asphalt, FrictionScale = 1f, RollingResistance = 0.015f },
                    };
                }

                return c;
            }

            // One closed-loop run: crude longitudinal/yaw integration of the state, scripted inputs incl. brake, handbrake, shifts and out-of-range values.
            (string Log, int Bad, int Sanitized, int Gears, float MaxSpeed) Run()
            {
                var cfg = new PhysicsConfig { FixedDt = dt };
                plug.Initialize(cfg, spec);
                var st = new VehicleState { Orientation = new Quat(0f, 0f, 0f, 1f), PositionWorld = new Vec3(0f, 0.5f, 0f) };
                plug.Reset(in st);
                WheelContact[] air = Contacts(false), ground = Contacts(true);
                var wf = new WheelForce[n];
                var sb = new StringBuilder();
                int bad = 0, sanitized = 0, gears = 0;
                float maxSpeed = 0f;
                int steps = (int)(30f / dt);
                for (int s = 0; s < steps; s++)
                {
                    float t = s * dt;
                    var di = new DriverInput
                    {
                        Throttle = t < 10f ? 1f : t < 14f ? 0f : t < 20f ? 0.6f : 0f,
                        Brake = t >= 10f && t < 14f ? 1f : t >= 24f ? 1f : 0f,
                        Steer = MathF.Sin(t * 0.8f),
                        Handbrake = t >= 18f && t < 19f ? 1f : 0f,
                        ShiftUp = s % 97 == 0,
                        ShiftDown = s % 131 == 0,
                    };
                    if (s % 53 == 0) di.Throttle = float.NaN;                   // non-finite -> 0
                    if (s % 59 == 0) di.Steer = float.PositiveInfinity;          // -> 0
                    if (s % 61 == 0) di.Brake = 7f;                              // finite out of range -> clamped
                    if (s % 67 == 0) di.Handbrake = -3f;
                    if (PhysicsValidation.SanitizeDriverInput(ref di) == PhysicsStatus.DriverInputSanitized) sanitized++;
                    bool airborne = t >= 21f && t < 22f;                         // all wheels in the air for one second
                    WheelContact[] cs = airborne ? air : ground;
                    PhysicsStatus vs = PhysicsValidation.ValidateStepInputs(dt, in st, cs, n);
                    if (PhysicsValidation.IsRejected(vs)) { bad++; continue; }
                    var forces = default(VehicleForces);
                    var tel = default(VehicleTelemetry);
                    plug.Step(dt, in di, in st, cs, ref forces, wf, ref tel);
                    PhysicsStatus os = PhysicsValidation.ValidateOutput(in forces, wf, cfg.MaxForceN, cfg.MaxTorqueNm);
                    bool finiteTel = float.IsFinite(tel.SpeedMps) && float.IsFinite(tel.EngineRpm) && float.IsFinite(tel.ThrottleApplied) && float.IsFinite(tel.BrakeApplied);
                    if (PhysicsValidation.IsRejected(os) || !finiteTel) bad++;
                    if (airborne) foreach (WheelForce f in wf) if (f.ForceBody.Length > 1e-3f) bad++;   // contract: no contact -> no force
                    if (tel.Gear > 0) gears = Math.Max(gears, tel.Gear);
                    float fz = forces.ForceBody.Z;
                    foreach (WheelForce f in wf) fz += f.ForceBody.Z;
                    float vz = Math.Clamp(st.LinearVelocityBody.Z + fz / spec.MassKg * dt, -120f, 120f);
                    st.LinearVelocityBody = new Vec3(0f, 0f, vz);
                    st.AngularVelocityBody = new Vec3(0f, di.Steer * vz * 0.05f, 0f);
                    st.TimeS = t;
                    maxSpeed = Math.Max(maxSpeed, MathF.Abs(vz));
                    sb.Append(fz.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(tel.Gear).Append(';');
                }

                return (sb.ToString(), bad, sanitized, gears, maxSpeed);
            }

            var r1 = Run();
            var r2 = Run();                                                      // same instance, Initialize + Reset again: state must be cleared
            Check(tag + ": 30 s closed loop - every output finite and within limits, telemetry finite, no force without contact", r1.Bad == 0, r1.Bad + " bad steps");
            Check(tag + ": driver edge cases (NaN/Inf/out of range) were sanitised and the steps still ran", r1.Sanitized > 0 && r1.Log.Length > 0, r1.Sanitized + " sanitised");
            Check(tag + ": Initialize + Reset clear internal state (second run bit-identical to the first)", r1.Log == r2.Log);
            Check(tag + ": the car moves (max speed " + r1.MaxSpeed.ToString("F1") + " m/s)", r1.MaxSpeed > 5f);
            bool providesGear = (plug.Info.Provides & PhysicsCapabilities.GearboxTelemetry) != 0;
            Check(tag + ": a plugin that declares GearboxTelemetry reports a gear > 0 (declares: " + providesGear + ")", !providesGear || r1.Gears > 0, "max gear " + r1.Gears);

            // rejections happen in the host, before the plugin: wrong contact count, dt 0, dt > MaxDt, NaN state, NaN contact
            var good = new VehicleState { Orientation = new Quat(0f, 0f, 0f, 1f) };
            WheelContact[] gc = Contacts(true);
            WheelContact[] nanContact = Contacts(true);
            nanContact[0].PointBody = new Vec3(float.PositiveInfinity, 0f, 0f);
            var nanState = new VehicleState { Orientation = new Quat(0f, 0f, 0f, 1f), LinearVelocityBody = new Vec3(float.NaN, 0f, 0f) };
            Check(tag + ": host rejects wrong contact count, dt 0, dt > MaxDt, non-finite state / contact",
                  PhysicsValidation.ValidateStepInputs(dt, in good, gc.AsSpan(1), n) == PhysicsStatus.ContactCountMismatch
                  && PhysicsValidation.ValidateStepInputs(0f, in good, gc, n) == PhysicsStatus.InvalidDt
                  && PhysicsValidation.ValidateStepInputs(PhysicsSdk.MaxDt * 1.01f, in good, gc, n) == PhysicsStatus.InvalidDt
                  && PhysicsValidation.ValidateStepInputs(dt, in nanState, gc, n) == PhysicsStatus.NonFiniteState
                  && PhysicsValidation.ValidateStepInputs(dt, in good, nanContact, n) == PhysicsStatus.NonFiniteContact);

            // extreme but finite inputs and the dt range the host may pass (including MaxDt and 1e-4): output stays finite
            int extremeBad = 0;
            foreach (float xdt in new[] { 1e-4f, dt, PhysicsSdk.MaxDt })
            {
                plug.Initialize(new PhysicsConfig { FixedDt = xdt }, spec);
                foreach (float v in new[] { 0f, 1e-6f, -8f, 90f, 400f, -400f })
                {
                    var st = new VehicleState { Orientation = new Quat(0f, 0f, 0f, 1f), LinearVelocityBody = new Vec3(v * 0.1f, 0f, v), AngularVelocityBody = new Vec3(0f, 25f, 0f) };
                    plug.Reset(in st);
                    var wf = new WheelForce[n];
                    for (int k = 0; k < 20; k++)
                    {
                        var di = new DriverInput { Throttle = rng.NextSingle(), Brake = rng.NextSingle() < 0.3f ? 1f : 0f, Steer = rng.NextSingle() * 2f - 1f, Handbrake = rng.NextSingle() < 0.2f ? 1f : 0f, Boost = rng.NextSingle() };
                        var forces = default(VehicleForces);
                        var tel = default(VehicleTelemetry);
                        plug.Step(xdt, in di, in st, gc, ref forces, wf, ref tel);
                        PhysicsStatus os = PhysicsValidation.ValidateOutput(in forces, wf, 1000000f, 1000000f);
                        if (PhysicsValidation.IsRejected(os) || !float.IsFinite(tel.SpeedMps) || !float.IsFinite(tel.EngineRpm)) extremeBad++;
                    }
                }
            }

            Check(tag + ": extreme speeds (0, 1e-6, -8, 90, +-400 m/s), dt 1e-4 / " + dt + " / MaxDt: output finite and in range", extremeBad == 0, extremeBad + " bad outputs");
        }
    }
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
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

/// <summary>Stateful stand-in with a gearbox for the reset audit: gear and RPM follow the steps since the last Reset (optionally buggy: keeps the gear).</summary>
sealed class GearPlugin : IPhysicsPlugin
{
    public bool ForgetsGearOnReset;
    int _sinceReset, _gear = 1;
    public PhysicsPluginInfo Info => new PhysicsPluginInfo { Name = "gear-fixture", Version = "1.0.0", RequiredApi = PhysicsSdk.CurrentApi, Provides = PhysicsCapabilities.GearboxTelemetry };
    public void Initialize(PhysicsConfig config, VehicleSpec spec) { }
    public void Reset(in VehicleState initial) { _sinceReset = 0; if (!ForgetsGearOnReset) _gear = 1; }
    public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts, ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
    {
        _sinceReset++;
        _gear = Math.Min(5, 1 + _sinceReset / 10 + (ForgetsGearOnReset ? _gear - 1 : 0));
        telemetry.Gear = _gear;
        telemetry.EngineRpm = 900f + 100f * _gear;
    }
}
