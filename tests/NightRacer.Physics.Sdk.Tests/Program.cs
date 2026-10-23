using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using NightRacer.Physics;
using NightRacer.Physics.Plugins.Dummy;

// Dependency-free contract tests for the Physics SDK v1: exit code 0 = all passed, 1 = a check failed.
var failures = 0;

void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
    if (!ok)
    {
        failures++;
    }
}

string repoRoot = FindRepoRoot();
string schemaDir = Path.Combine(repoRoot, "schemas", "physics", "v1");
string fixtureDir = Path.Combine(schemaDir, "fixtures");

var jsonOptions = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    IncludeFields = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    Converters = { new JsonStringEnumConverter() },
};

VehicleSpec MakeSpec() => Load<VehicleSpec>("vehicle-spec.valid");
PhysicsConfig MakeConfig() => Load<PhysicsConfig>("physics-config.valid");

// --- 1. dummy force: axes and units ---------------------------------------------------------------------------------------------
{
    var spec = MakeSpec();
    var plugin = new DummyPlugin();
    plugin.Initialize(MakeConfig(), spec);
    var (forces, wf, tel) = RunStep(plugin, spec, new DriverInput { Throttle = 1f, Steer = 1f }, 0.02f);
    float sumZ = 0, sumX = 0, sumY = 0;
    foreach (var w in wf) { sumX += w.ForceBody.X; sumY += w.ForceBody.Y; sumZ += w.ForceBody.Z; }
    Check("throttle: total wheel force is +Z (forward) = DriveForceN [N]", sumZ == DummyPlugin.DriveForceN && sumX == 0f && sumY == 0f);
    Check("throttle: force only on driven wheels", wf[0].ForceBody.Z == 0f && wf[1].ForceBody.Z == 0f && wf[2].ForceBody.Z == 500f && wf[3].ForceBody.Z == 500f);
    Check("steer +1 -> steered wheels get +MaxSteerAngleRad [rad], others 0", wf[0].SteerAngleRad == spec.MaxSteerAngleRad && wf[2].SteerAngleRad == 0f);
    Check("body force/torque zero", forces.ForceBody.Length == 0f && forces.TorqueBody.Length == 0f);
    Check("telemetry echoes throttle", tel.ThrottleApplied == 1f);
    var (_, wf0, _) = RunStep(plugin, spec, new DriverInput { Throttle = 0f }, 0.02f);
    float sum0 = 0; foreach (var w in wf0) sum0 += w.ForceBody.Length;
    Check("throttle 0 -> zero force", sum0 == 0f);
    var (_, wf100, _) = RunStep(plugin, spec, new DriverInput { Throttle = 1f }, 0.01f);
    Check("dt = 0.01 (100 Hz) works and force is dt-independent", wf100[2].ForceBody.Z == 500f);
    Check("fixture unit values stay in SI ranges", spec.MassKg == 1200f && spec.Wheels[0].RadiusM == 0.32f && spec.MaxSteerAngleRad < 1.0f);
}

// --- 2. NaN / +-Inf in every input field ----------------------------------------------------------------------------------------
{
    float[] bad = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
    var spec = MakeSpec();
    int n = spec.Wheels.Length;
    bool allOk = true;
    string firstMiss = "";

    void Expect(string what, bool cond) { if (!cond) { allOk = false; if (firstMiss.Length == 0) firstMiss = what; } }

    foreach (float b in bad)
    {
        // driver input: neutralised
        for (int f = 0; f < 4; f++)
        {
            var di = new DriverInput { Throttle = 0.5f, Brake = 0.5f, Steer = 0.5f, Handbrake = 0.5f };
            if (f == 0) di.Throttle = b; else if (f == 1) di.Brake = b; else if (f == 2) di.Steer = b; else di.Handbrake = b;
            var st = PhysicsValidation.SanitizeDriverInput(ref di);
            Expect($"driver field {f} = {b}", st == PhysicsStatus.DriverInputSanitized && !PhysicsValidation.IsRejected(st)
                && float.IsFinite(di.Throttle) && float.IsFinite(di.Brake) && float.IsFinite(di.Steer) && float.IsFinite(di.Handbrake));
        }

        // dt
        Expect($"dt = {b}", PhysicsValidation.ValidateStepInputs(b, GoodState(), GoodContacts(n), n) == PhysicsStatus.InvalidDt);

        // every VehicleState field (positions, quaternion, velocities, time)
        for (int f = 0; f < 15; f++)
        {
            var s = GoodState();
            switch (f)
            {
                case 0: s.PositionWorld.X = b; break;
                case 1: s.PositionWorld.Y = b; break;
                case 2: s.PositionWorld.Z = b; break;
                case 3: s.Orientation.X = b; break;
                case 4: s.Orientation.Y = b; break;
                case 5: s.Orientation.Z = b; break;
                case 6: s.Orientation.W = b; break;
                case 7: s.LinearVelocityBody.X = b; break;
                case 8: s.LinearVelocityBody.Y = b; break;
                case 9: s.LinearVelocityBody.Z = b; break;
                case 10: s.AngularVelocityBody.X = b; break;
                case 11: s.AngularVelocityBody.Y = b; break;
                case 12: s.AngularVelocityBody.Z = b; break;
                case 13: s.TimeS = b; break;
                default: s.PositionWorld.X = b; s.LinearVelocityBody.Z = b; break;
            }
            Expect($"state field {f} = {b}", PhysicsValidation.ValidateStepInputs(0.02f, s, GoodContacts(n), n) == PhysicsStatus.NonFiniteState);
        }

        // every WheelContact field
        for (int f = 0; f < 10; f++)
        {
            var c = GoodContacts(n);
            switch (f)
            {
                case 0: c[1].PointBody.X = b; break;
                case 1: c[1].PointBody.Y = b; break;
                case 2: c[1].PointBody.Z = b; break;
                case 3: c[1].NormalBody.X = b; break;
                case 4: c[1].NormalBody.Y = b; break;
                case 5: c[1].NormalBody.Z = b; break;
                case 6: c[1].SuspensionLengthM = b; break;
                case 7: c[1].SuspensionVelocityMps = b; break;
                case 8: c[1].Surface.FrictionScale = b; break;
                default: c[1].Surface.RollingResistance = b; break;
            }
            Expect($"contact field {f} = {b}", PhysicsValidation.ValidateStepInputs(0.02f, GoodState(), c, n) == PhysicsStatus.NonFiniteContact);
        }

        // plugin output
        for (int f = 0; f < 4; f++)
        {
            var vf = new VehicleForces(); var wfs = new WheelForce[n];
            if (f == 0) vf.ForceBody.X = b; else if (f == 1) vf.TorqueBody.Z = b; else if (f == 2) wfs[2].ForceBody.Y = b; else wfs[3].SlipRatio = b;
            Expect($"output field {f} = {b}", PhysicsValidation.ValidateOutput(vf, wfs, 1e6f, 1e6f) == PhysicsStatus.PluginOutputNonFinite);
        }
    }
    Check("NaN/+Inf/-Inf in every driver/dt/state/contact/output field is detected" + (allOk ? "" : " (first miss: " + firstMiss + ")"), allOk);

    var okCt = GoodContacts(n);
    Check("good inputs validate Ok", PhysicsValidation.ValidateStepInputs(0.02f, GoodState(), okCt, n) == PhysicsStatus.Ok);
    Check("dt <= 0 and dt > MaxDt rejected",
        PhysicsValidation.ValidateStepInputs(0f, GoodState(), okCt, n) == PhysicsStatus.InvalidDt
        && PhysicsValidation.ValidateStepInputs(0.5f, GoodState(), okCt, n) == PhysicsStatus.InvalidDt);
    Check("contact count mismatch rejected", PhysicsValidation.ValidateStepInputs(0.02f, GoodState(), okCt, n + 1) == PhysicsStatus.ContactCountMismatch);
    var clamp = new DriverInput { Throttle = 7f, Steer = -3f };
    Check("finite out-of-range driver input is clamped", PhysicsValidation.SanitizeDriverInput(ref clamp) == PhysicsStatus.DriverInputSanitized && clamp.Throttle == 1f && clamp.Steer == -1f);
    var boostBad = new DriverInput { Boost = float.NaN };
    var boostHigh = new DriverInput { Boost = 4f };
    var boostOk = new DriverInput { Boost = 0.5f };
    Check("Boost: NaN becomes 0, > 1 clamps to 1, in range untouched (RG-034)",
        PhysicsValidation.SanitizeDriverInput(ref boostBad) == PhysicsStatus.DriverInputSanitized && boostBad.Boost == 0f
        && PhysicsValidation.SanitizeDriverInput(ref boostHigh) == PhysicsStatus.DriverInputSanitized && boostHigh.Boost == 1f
        && PhysicsValidation.SanitizeDriverInput(ref boostOk) == PhysicsStatus.Ok && boostOk.Boost == 0.5f);
    Check("output over force limit is out of range",
        PhysicsValidation.ValidateOutput(new VehicleForces { ForceBody = new Vec3(2e6f, 0, 0) }, new WheelForce[n], 1e6f, 1e6f) == PhysicsStatus.PluginOutputOutOfRange);
    Check("rejected statuses are flagged, sanitized is not", PhysicsValidation.IsRejected(PhysicsStatus.NonFiniteState) && !PhysicsValidation.IsRejected(PhysicsStatus.DriverInputSanitized) && !PhysicsValidation.IsRejected(PhysicsStatus.Ok));
}

// --- 3. determinism --------------------------------------------------------------------------------------------------------------
{
    int[] RunSequence()
    {
        var spec = MakeSpec();
        var plugin = new DummyPlugin();
        plugin.Initialize(MakeConfig(), spec);
        var state = GoodState();
        plugin.Reset(state);
        var contacts = GoodContacts(spec.Wheels.Length);
        var wf = new WheelForce[spec.Wheels.Length];
        var forces = new VehicleForces();
        var tel = new VehicleTelemetry();
        var bits = new List<int>();
        for (int i = 0; i < 500; i++)
        {
            var di = new DriverInput { Throttle = (i % 7) / 6f, Steer = MathF.Sin(i * 0.1f), Brake = (i % 11) / 10f };
            state.LinearVelocityBody.Z = i * 0.03f;
            state.TimeS = i * 0.02;
            plugin.Step(0.02f, di, state, contacts, ref forces, wf, ref tel);
            foreach (var w in wf)
            {
                bits.Add(BitConverter.SingleToInt32Bits(w.ForceBody.X)); bits.Add(BitConverter.SingleToInt32Bits(w.ForceBody.Y));
                bits.Add(BitConverter.SingleToInt32Bits(w.ForceBody.Z)); bits.Add(BitConverter.SingleToInt32Bits(w.SteerAngleRad));
            }
            bits.Add(BitConverter.SingleToInt32Bits(tel.SpeedMps)); bits.Add(BitConverter.SingleToInt32Bits(tel.ThrottleApplied));
        }
        return bits.ToArray();
    }
    Check("determinism: two runs give bit-identical outputs", RunSequence().AsSpan().SequenceEqual(RunSequence()));
}

// --- 4. API-version compatibility ------------------------------------------------------------------------------------------------
{
    var info = new DummyPlugin().Info;
    var host = PhysicsSdk.CurrentApi;
    Check("SDK API version is 1.1 (RG-034: Boost)", host.Major == 1 && host.Minor == 1);
    Check("1.0 plugin loads on the 1.1 host (RequiredApi 1.0 satisfied, Boost not required)", info.RequiredApi.Equals(new ApiVersion(1, 0))
        && PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.None, info) == CompatibilityResult.Compatible);
    Check("host that requires Boost rejects a 1.0 plugin without it", PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.Boost, info) == CompatibilityResult.MissingCapabilities);
    var boostPlugin = info; boostPlugin.RequiredApi = new ApiVersion(1, 1); boostPlugin.Provides |= PhysicsCapabilities.Boost;
    Check("1.1 plugin loads on the 1.1 host", PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.Boost, boostPlugin) == CompatibilityResult.Compatible);
    Check("1.1 plugin is rejected by a 1.0 host", PhysicsSdk.CheckCompatibility(new ApiVersion(1, 0), PhysicsCapabilities.None, boostPlugin) == CompatibilityResult.PluginRequiresNewerMinor);
    Check("Boost capability value is 64 and distinct", (uint)PhysicsCapabilities.Boost == 64u);
    Check("dummy is compatible with host", PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.PerWheelForces, info) == CompatibilityResult.Compatible);
    Check("same major, host minor newer: compatible", PhysicsSdk.CheckCompatibility(new ApiVersion(1, 3), PhysicsCapabilities.None, info) == CompatibilityResult.Compatible);
    var newer = info; newer.RequiredApi = new ApiVersion(1, 2);
    Check("plugin needs newer minor than host: rejected", PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.None, newer) == CompatibilityResult.PluginRequiresNewerMinor);
    var major2 = info; major2.RequiredApi = new ApiVersion(2, 0);
    Check("major mismatch (plugin newer): rejected", PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.None, major2) == CompatibilityResult.MajorMismatch);
    Check("major mismatch (host newer): rejected", PhysicsSdk.CheckCompatibility(new ApiVersion(2, 0), PhysicsCapabilities.None, info) == CompatibilityResult.MajorMismatch);
    Check("host requires capability the plugin lacks: rejected", PhysicsSdk.CheckCompatibility(host, PhysicsCapabilities.SurfaceAware, info) == CompatibilityResult.MissingCapabilities);
    Check("ApiVersion.Satisfies matches the rule", new ApiVersion(1, 2).Satisfies(new ApiVersion(1, 2)) && new ApiVersion(1, 2).Satisfies(new ApiVersion(1, 0))
        && !new ApiVersion(1, 2).Satisfies(new ApiVersion(1, 3)) && !new ApiVersion(1, 2).Satisfies(new ApiVersion(2, 0)));
}

// --- 5. zero managed allocation per step -----------------------------------------------------------------------------------------
{
    var spec = MakeSpec();
    IPhysicsPlugin plugin = new DummyPlugin();
    plugin.Initialize(MakeConfig(), spec);
    var state = GoodState();
    plugin.Reset(state);
    var contacts = GoodContacts(spec.Wheels.Length);
    var wf = new WheelForce[spec.Wheels.Length];
    var forces = new VehicleForces();
    var tel = new VehicleTelemetry();
    var di = new DriverInput { Throttle = 1f, Steer = 0.3f };
    for (int i = 0; i < 2000; i++) plugin.Step(0.02f, di, state, contacts, ref forces, wf, ref tel);
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 100000; i++)
    {
        di.Throttle = (i & 1) == 0 ? 1f : 0f;
        plugin.Step(0.02f, di, state, contacts, ref forces, wf, ref tel);
        if (PhysicsValidation.ValidateOutput(forces, wf, 1e6f, 1e6f) != PhysicsStatus.Ok) { Check("output validates in alloc loop", false); break; }
    }
    long after = GC.GetAllocatedBytesForCurrentThread();
    Check($"zero bytes allocated over 100000 steps incl. validation (measured {after - before})", after - before == 0);
}

// --- 6. fixtures: round-trip and invalid rejection --------------------------------------------------------------------------------
{
    foreach (var name in new[] { "vehicle-spec", "physics-config", "driver-input", "vehicle-state", "wheel-contact" })
    {
        var schemaPath = Path.Combine(schemaDir, name + ".schema.json");
        using var schema = JsonDocument.Parse(File.ReadAllText(schemaPath));
        Check($"{name}.schema.json is draft 2020-12, closed object",
            schema.RootElement.GetProperty("$schema").GetString() == "https://json-schema.org/draft/2020-12/schema"
            && schema.RootElement.GetProperty("additionalProperties").GetBoolean() == false);
    }

    var valid = Directory.GetFiles(fixtureDir, "*.valid*.json").OrderBy(p => p, StringComparer.Ordinal).ToArray();
    var invalid = Directory.GetFiles(fixtureDir, "*.invalid.*.json").OrderBy(p => p, StringComparer.Ordinal).ToArray();
    Check($"fixtures present (valid {valid.Length}, invalid {invalid.Length})", valid.Length >= 7 && invalid.Length >= 8);

    foreach (var path in valid)
    {
        string label = Path.GetFileNameWithoutExtension(path);
        string err = Evaluate(path, out object? obj);
        Check($"valid fixture accepted: {label}" + (err.Length > 0 ? " -> " + err : ""), err.Length == 0);
        if (err.Length == 0 && obj != null)
        {
            string json = JsonSerializer.Serialize(obj, obj.GetType(), jsonOptions);
            object? back = JsonSerializer.Deserialize(json, obj.GetType(), jsonOptions);
            string json2 = JsonSerializer.Serialize(back, obj.GetType(), jsonOptions);
            Check($"round-trip stable: {label}", json == json2);
        }
    }
    foreach (var path in invalid)
    {
        string err = Evaluate(path, out _);
        Check($"invalid fixture rejected: {Path.GetFileNameWithoutExtension(path)} ({err})", err.Length > 0);
    }
}

// --- 7. metadata: only netstandard references, frozen identity -------------------------------------------------------------------
{
    foreach (var asmName in new[] { "NightRacer.Physics.Sdk", "NightRacer.Physics.Plugins.Dummy" })
    {
        string path = Path.Combine(AppContext.BaseDirectory, asmName + ".dll");
        using var fs = File.OpenRead(path);
        using var pe = new PEReader(fs);
        var md = pe.GetMetadataReader();
        var refs = md.AssemblyReferences.Select(h => md.GetString(md.GetAssemblyReference(h).Name)).ToList();
        var def = md.GetAssemblyDefinition();
        Check($"{asmName}: references only netstandard (found: {string.Join(",", refs)})", refs.Count > 0 && refs.All(r => r == "netstandard") || (asmName.EndsWith("Dummy") && refs.All(r => r == "netstandard" || r == "NightRacer.Physics.Sdk")));
        Check($"{asmName}: AssemblyVersion 1.0.0.0", def.Version == new Version(1, 0, 0, 0));
        var asm = Assembly.LoadFrom(path);
        var tfm = asm.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
        Check($"{asmName}: target framework .NETStandard,Version=v2.1 (found {tfm})", tfm == ".NETStandard,Version=v2.1");
    }
    string sdkPath = Path.Combine(AppContext.BaseDirectory, "NightRacer.Physics.Sdk.dll");
    using var sfs = File.OpenRead(sdkPath);
    using var spe = new PEReader(sfs);
    var smd = spe.GetMetadataReader();
    var sref = smd.AssemblyReferences.Select(h => smd.GetString(smd.GetAssemblyReference(h).Name)).ToList();
    Check("SDK references exactly {netstandard}", sref.Count == 1 && sref[0] == "netstandard");
    string dummyPath = Path.Combine(AppContext.BaseDirectory, "NightRacer.Physics.Plugins.Dummy.dll");
    using var dfs = File.OpenRead(dummyPath);
    using var dpe = new PEReader(dfs);
    var dmd = dpe.GetMetadataReader();
    var dref = dmd.AssemblyReferences.Select(h => dmd.GetString(dmd.GetAssemblyReference(h).Name)).OrderBy(s => s, StringComparer.Ordinal).ToList();
    Check("Dummy references exactly {NightRacer.Physics.Sdk, netstandard}", dref.SequenceEqual(new[] { "NightRacer.Physics.Sdk", "netstandard" }));
    Check("no SDK copy beside the dummy in a plugin-only folder (Private=false)", !File.Exists(Path.Combine(repoRoot, "artifacts", "bin", "NightRacer.Physics.Plugins.Dummy", "release", "NightRacer.Physics.Sdk.dll")));
}

// --- 8. host-side load of the built dummy DLL from a separate folder via AssemblyLoadContext -------------------------------------
{
    string pluginRoot = Path.Combine(AppContext.BaseDirectory, "plugin-load-test");
    try { Directory.Delete(pluginRoot, true); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DirectoryNotFoundException) { }
    string pluginDir = Path.Combine(pluginRoot, Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(pluginDir);
    string src = Path.Combine(AppContext.BaseDirectory, "NightRacer.Physics.Plugins.Dummy.dll");
    string dst = Path.Combine(pluginDir, "NightRacer.Physics.Plugins.Dummy.dll");
    File.Copy(src, dst);
    Check("plugin folder holds only the plugin DLL (no SDK copy)", Directory.GetFiles(pluginDir).Length == 1);

    var alc = new AssemblyLoadContext("plugin-test", isCollectible: true);
    try
    {
        var asm = alc.LoadFromAssemblyPath(dst);
        var type = asm.GetTypes().FirstOrDefault(t => typeof(IPhysicsPlugin).IsAssignableFrom(t) && !t.IsAbstract);
        Check("plugin type found and assignable to the host's IPhysicsPlugin (same SDK identity)", type != null);
        Check("plugin assembly is a different load from the host's copy", !ReferenceEquals(asm, typeof(DummyPlugin).Assembly));
        if (type != null)
        {
            var plugin = (IPhysicsPlugin)Activator.CreateInstance(type)!;
            var spec = MakeSpec();
            plugin.Initialize(MakeConfig(), spec);
            plugin.Reset(GoodState());
            var wf = new WheelForce[spec.Wheels.Length];
            var forces = new VehicleForces(); var tel = new VehicleTelemetry();
            plugin.Step(0.02f, new DriverInput { Throttle = 1f }, GoodState(), GoodContacts(wf.Length), ref forces, wf, ref tel);
            Check("loaded plugin returns the expected force through the SDK interface", wf[2].ForceBody.Z == 500f && plugin.Info.Name == "dummy");
        }
    }
    catch (Exception ex)
    {
        Check("load via AssemblyLoadContext: " + ex.GetType().Name + " " + ex.Message, false);
    }
    finally
    {
        alc.Unload();
        // Best effort: Windows keeps the DLL locked until the collectible context is collected; stale folders are cleared on the next run.
        GC.Collect(); GC.WaitForPendingFinalizers();
        try { Directory.Delete(pluginDir, true); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
    }
}

// --- 9. RG-028 SDK v1 freeze: the public surface is a committed snapshot; any change fails here until the orchestrator re-freezes it -----
{
    string snapshotPath = Path.Combine(repoRoot, "src", "NightRacer.Physics.Sdk", "api-surface.v1.txt");
    string current = ApiSurface.Describe(typeof(IPhysicsPlugin).Assembly);
    if (args.Contains("--update-api-surface"))
    {
        File.WriteAllText(snapshotPath, current);
        Console.WriteLine("     api-surface.v1.txt rewritten (" + current.Split('\n').Length + " lines)");
    }

    string frozen = File.Exists(snapshotPath) ? File.ReadAllText(snapshotPath).Replace("\r\n", "\n") : "";
    string firstDiff = "";
    if (frozen != current)
    {
        string[] a = frozen.Split('\n'), b = current.Split('\n');
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            if (i >= a.Length || i >= b.Length || a[i] != b[i]) { firstDiff = "line " + (i + 1) + ": frozen '" + (i < a.Length ? a[i] : "<end>") + "' vs current '" + (i < b.Length ? b[i] : "<end>") + "'"; break; }
        }
    }

    Check("freeze: the public API of NightRacer.Physics.Sdk equals src/NightRacer.Physics.Sdk/api-surface.v1.txt (" + current.Split('\n').Length + " lines)", frozen == current && frozen.Length > 0);
    if (firstDiff.Length > 0) Console.WriteLine("     " + firstDiff);
    Check("freeze: API 1.1 and assembly identity 1.0.0.0 are the frozen v1 line", PhysicsSdk.CurrentApi.Major == 1 && PhysicsSdk.CurrentApi.Minor == 1 && typeof(IPhysicsPlugin).Assembly.GetName().Version == new Version(1, 0, 0, 0));
    Check("freeze: the snapshot lists the plugin interface and the validation entry points", current.Contains("interface NightRacer.Physics.IPhysicsPlugin") && current.Contains("PhysicsValidation") && current.Contains("DriverInput"));
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

// ---------------------------------------------------------------------------------------------------------------------------------

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NightRacer.sln"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("NightRacer.sln not found above " + AppContext.BaseDirectory);
}

static VehicleState GoodState() => new VehicleState
{
    PositionWorld = new Vec3(0, 0.5f, 0),
    Orientation = Quat.Identity,
    LinearVelocityBody = new Vec3(0, 0, 10),
};

static WheelContact[] GoodContacts(int n)
{
    var c = new WheelContact[n];
    for (int i = 0; i < n; i++)
    {
        c[i] = new WheelContact
        {
            InContact = true,
            PointBody = new Vec3(i % 2 == 0 ? -0.8f : 0.8f, -0.07f, i < 2 ? 1.3f : -1.3f),
            NormalBody = new Vec3(0, 1, 0),
            SuspensionLengthM = 0.2f,
            Surface = new SurfaceInfo { Kind = SurfaceKind.Asphalt, FrictionScale = 1f, RollingResistance = 0.015f },
        };
    }
    return c;
}

(VehicleForces, WheelForce[], VehicleTelemetry) RunStep(IPhysicsPlugin plugin, VehicleSpec spec, DriverInput di, float dt)
{
    var wf = new WheelForce[spec.Wheels.Length];
    var forces = new VehicleForces();
    var tel = new VehicleTelemetry();
    plugin.Reset(GoodState());
    plugin.Step(dt, di, GoodState(), GoodContacts(wf.Length), ref forces, wf, ref tel);
    return (forces, wf, tel);
}

T Load<T>(string name)
{
    string path = Path.Combine(fixtureDir, name + ".json");
    return JsonSerializer.Deserialize<T>(File.ReadAllText(path), jsonOptions)!;
}

// Returns "" if the fixture is valid, otherwise the reason it was rejected.
string Evaluate(string path, out object? parsed)
{
    parsed = null;
    string file = Path.GetFileName(path);
    string kind = file.Substring(0, file.IndexOf('.'));
    string text = File.ReadAllText(path);

    // Required members come from the schema (System.Text.Json does not enforce them on these plain types).
    using (var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(schemaDir, kind + ".schema.json"))))
    using (var doc = JsonDocument.Parse(text))
    {
        var present = doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
        foreach (var req in schema.RootElement.GetProperty("required").EnumerateArray())
        {
            if (!present.Contains(req.GetString()!)) return "missing required member " + req.GetString();
        }
    }

    try
    {
        switch (kind)
        {
            case "vehicle-spec":
                {
                    var v = JsonSerializer.Deserialize<VehicleSpec>(text, jsonOptions)!;
                    parsed = v;
                    return v.Validate(out string r) ? "" : r;
                }
            case "physics-config":
                {
                    var v = JsonSerializer.Deserialize<PhysicsConfig>(text, jsonOptions)!;
                    parsed = v;
                    return v.Validate(out string r) ? "" : r;
                }
            case "driver-input":
                {
                    var v = JsonSerializer.Deserialize<DriverInput>(text, jsonOptions);
                    parsed = v;
                    return PhysicsValidation.SanitizeDriverInput(ref v) == PhysicsStatus.Ok ? "" : "driver input out of range";
                }
            case "vehicle-state":
                {
                    var v = JsonSerializer.Deserialize<VehicleState>(text, jsonOptions);
                    parsed = v;
                    var st = PhysicsValidation.ValidateStepInputs(0.02f, v, ReadOnlySpan<WheelContact>.Empty, 0);
                    if (st != PhysicsStatus.Ok) return st.ToString();
                    float q = v.Orientation.X * v.Orientation.X + v.Orientation.Y * v.Orientation.Y + v.Orientation.Z * v.Orientation.Z + v.Orientation.W * v.Orientation.W;
                    return MathF.Abs(q - 1f) < 1e-3f && v.TimeS >= 0 ? "" : "quaternion not unit / negative time";
                }
            case "wheel-contact":
                {
                    var v = JsonSerializer.Deserialize<WheelContact>(text, jsonOptions);
                    parsed = v;
                    var one = new[] { v };
                    var st = PhysicsValidation.ValidateStepInputs(0.02f, GoodState(), one, 1);
                    if (st != PhysicsStatus.Ok) return st.ToString();
                    if (v.Surface.FrictionScale < 0f || v.Surface.FrictionScale > 2f) return "frictionScale out of [0,2]";
                    if (v.Surface.RollingResistance < 0f || v.Surface.RollingResistance > 1f) return "rollingResistance out of [0,1]";
                    return MathF.Abs(v.NormalBody.Length - 1f) < 1e-3f ? "" : "normal not unit length";
                }
            default:
                return "unknown fixture kind " + kind;
        }
    }
    catch (JsonException ex)
    {
        return "json: " + ex.Message;
    }
}

/// <summary>Deterministic text description of an assembly's public surface (types, members, signatures, enum values), sorted ordinally.</summary>
static class ApiSurface
{
    public static string Describe(Assembly asm)
    {
        var lines = new List<string>();
        foreach (Type t in asm.GetExportedTypes().OrderBy(x => x.FullName, StringComparer.Ordinal))
        {
            string kind = t.IsEnum ? "enum" : t.IsInterface ? "interface" : t.IsValueType ? "struct" : t.IsAbstract && t.IsSealed ? "static class" : t.IsSealed ? "sealed class" : t.IsAbstract ? "abstract class" : "class";
            var bases = new List<string>();
            if (t.BaseType != null && t.BaseType != typeof(object) && t.BaseType != typeof(ValueType) && t.BaseType != typeof(Enum)) bases.Add(t.BaseType.FullName!);
            bases.AddRange(t.GetInterfaces().Where(i => i.Namespace == "NightRacer.Physics").Select(i => i.FullName!).OrderBy(x => x, StringComparer.Ordinal));   // runtime interfaces (IConvertible, ISpanFormattable...) differ per runtime
            string flags = t.IsEnum && t.GetCustomAttribute<FlagsAttribute>() != null ? " [Flags]" : "";
            lines.Add(kind + " " + t.FullName + (bases.Count > 0 ? " : " + string.Join(", ", bases) : "") + flags);
            BindingFlags bf = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            if (t.IsEnum)
            {
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Static).OrderBy(x => Convert.ToInt64(x.GetRawConstantValue()))) lines.Add("  " + f.Name + " = " + f.GetRawConstantValue());
                continue;
            }

            foreach (FieldInfo f in t.GetFields(bf).OrderBy(x => x.MetadataToken))   // declaration order: it is the layout / positional order
                lines.Add("  field " + (f.IsStatic ? "static " : "") + (f.IsLiteral ? "const " : f.IsInitOnly ? "readonly " : "") + TypeName(f.FieldType) + " " + f.Name + (f.IsLiteral ? " = " + Convert.ToString(f.GetRawConstantValue(), System.Globalization.CultureInfo.InvariantCulture) : ""));
            foreach (PropertyInfo p in t.GetProperties(bf).OrderBy(x => x.Name, StringComparer.Ordinal))
                lines.Add("  property " + TypeName(p.PropertyType) + " " + p.Name + " { " + (p.GetMethod?.IsPublic == true ? "get; " : "") + (p.SetMethod?.IsPublic == true ? "set; " : "") + "}");
            foreach (ConstructorInfo c in t.GetConstructors(BindingFlags.Public | BindingFlags.Instance).OrderBy(x => x.GetParameters().Length))
                lines.Add("  ctor(" + Params(c.GetParameters()) + ")");
            foreach (MethodInfo m in t.GetMethods(bf).Where(x => !x.IsSpecialName).OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => Params(x.GetParameters()), StringComparer.Ordinal))
                lines.Add("  method " + (m.IsStatic ? "static " : "") + TypeName(m.ReturnType) + " " + m.Name + "(" + Params(m.GetParameters()) + ")");
        }

        return string.Join("\n", lines) + "\n";
    }

    static string Params(ParameterInfo[] ps) => string.Join(", ", ps.Select(p => (p.IsIn ? "in " : p.IsOut ? "out " : p.ParameterType.IsByRef ? "ref " : "") + TypeName(p.ParameterType) + " " + p.Name));

    static string TypeName(Type t)
    {
        if (t.IsByRef) t = t.GetElementType()!;
        if (t.IsArray) return TypeName(t.GetElementType()!) + "[]";
        if (t.IsGenericType) return t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(TypeName)) + ">";
        return t.Namespace == "System" || t.Namespace == "NightRacer.Physics" ? t.Name : t.FullName ?? t.Name;
    }
}
