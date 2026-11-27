using System.Text.Json;
using NightRacer.Physics;
using NightRacer.Physics.Harness;
using NightRacer.Physics.Plugins.Dummy;
using NightRacer.Physics.Plugins.TestRig;

// Dependency-free tests of the headless harness (RG-024): exit code 0 = all passed, 1 = a check failed.
var failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : string.Empty)}");
    if (!ok)
    {
        failures++;
    }
}

string repoRoot = FindRepoRoot();
string vehiclePath = Path.Combine(repoRoot, "tools", "physics-harness", "fixtures", "vehicles", "reference-car.json");
string limitsPath = Path.Combine(repoRoot, "tools", "physics-harness", "fixtures", "limits.json");
string testRigDll = typeof(TestRigPlugin).Assembly.Location;
string dummyDll = typeof(DummyPlugin).Assembly.Location;
string outRoot = Path.Combine(AppContext.BaseDirectory, "harness-test-out");
try
{
    Directory.Delete(outRoot, true);
}
catch (DirectoryNotFoundException)
{
}

Directory.CreateDirectory(outRoot);

VehicleSpec spec = Inputs.LoadVehicle(vehiclePath);
PhysicsConfig Config(int hz) => new() { FixedDt = (float)(1.0 / hz) };

ScenarioContext Ctx(Func<IPhysicsPlugin> factory, int hz = 50, SupportMode support = SupportMode.Suspension) =>
    new() { NewPlugin = factory, Spec = spec, Config = Config(hz), Support = support };

ScenarioOutcome RunScenario(string name, ScenarioContext c) => Scenarios.Find(name)!.Run(c);

double Metric(ScenarioOutcome o, string name) => o.Metrics.Items.First(kv => kv.Key == name).Value ?? double.NaN;

int Cli(params string[] args)
{
    try
    {
        var o = Runner.ParseArgs(args);
        return Runner.Execute(o, TextWriter.Null, TextWriter.Null);
    }
    catch (RefusedInputException)
    {
        return Runner.ExitRefused;
    }
}

string[] Standard(string plugin, string outDir, params string[] extra) =>
    new[] { "--plugin", plugin, "--vehicle", vehiclePath, "--limits", limitsPath, "--out", outDir }.Concat(extra).ToArray();

// --- 1. reference fixture: equilibrium, free fall, planar acceleration ---------------------------------------------------------------
{
    Session s = Ctx(() => new TestRigPlugin()).NewSession(1f, 0);
    List<StepRecord> r = s.Run("rest", 6.0, (_, st) => default);
    StepRecord last = r[^1];
    double expected = TestRigPlugin.StaticCompressionM(9.81f);
    Check("TestRig settles at the analytic static compression (|dy - g/(2 pi f)^2| < 3 mm)", Math.Abs(-last.S.Y - expected) < 0.003, $"y={last.S.Y} expected={-expected}");
    // COM sits 0.05 m ahead of the axle midpoint, so a small static nose-down pitch (~0.19 deg) is expected
    Check("settled car has only the static COM pitch (< 0.3 deg), no roll, no speed", Math.Abs(last.S.Pitch) < 0.005 && Math.Abs(last.S.Roll) < 1e-4 && last.S.Speed < 1e-3, $"pitch={last.S.Pitch} roll={last.S.Roll} speed={last.S.Speed}");
    Check("all four wheels in contact at rest", last.ContactCount == 4);
}

{
    Session s = Ctx(() => new DummyPlugin()).NewSession(1f, 0);
    List<StepRecord> r = s.Run("fall", 1.0, (_, st) => default);
    double drop = -r[^1].S.Y;
    Check("Dummy has no vertical force: the fixture lets the car fall like g/2 t^2 (semi-implicit tolerance 0.15 m)", Math.Abs(drop - 0.5 * 9.81 * 1.0) < 0.15, $"drop={drop}");
    Check("airborne wheels get zero force (host policy), so no lateral drift while falling", Math.Abs(r[^1].S.X) < 1e-9);
}

{
    Session s = Ctx(() => new DummyPlugin(), 50, SupportMode.Planar).NewSession(1f, 0);
    List<StepRecord> r = s.Run("run", 3.0, (_, st) => new DriverInput { Throttle = 1f });
    double expected = DummyPlugin.DriveForceN / spec.MassKg * 3.0;
    Check("planar fixture: Dummy accelerates at F/m (1000 N / 1200 kg) with semi-implicit step error < 0.05 m/s", Math.Abs(r[^1].S.Vz - expected) < 0.05, $"vz={r[^1].S.Vz} expected={expected}");
    Check("planar fixture keeps height/pitch/roll locked", Math.Abs(r[^1].S.Y) < 1e-9 && Math.Abs(r[^1].S.Pitch) < 1e-9 && Math.Abs(r[^1].S.Roll) < 1e-9);
}

// --- 2. scenarios exist and meet the ticket (>= 5 reference scenarios + the required kinds) ------------------------------------------
{
    string[] required = { "accel-0-100", "brake-100-0-dry", "brake-100-0-wet", "constant-radius", "step-steer", "drift-recovery", "nan-guard" };
    Check("the seven required scenarios are defined", required.All(n => Scenarios.Find(n) != null));
    Check("gearbox scenario requires the GearboxTelemetry capability", Scenarios.Find("gearbox-accel")!.Needs == PhysicsCapabilities.GearboxTelemetry);
}

// --- 3. physical plausibility against hand calculation (TestRig), both rates, and rate agreement ---------------------------------------
{
    var accel = new Dictionary<int, double>();
    var dry = new Dictionary<int, double>();
    var wet = new Dictionary<int, double>();
    foreach (int hz in new[] { 50, 100 })
    {
        ScenarioContext c = Ctx(() => new TestRigPlugin(), hz);
        accel[hz] = Metric(RunScenario("accel-0-100", c), "timeTo100KmhS");
        dry[hz] = Metric(RunScenario("brake-100-0-dry", c), "stopDistanceM");
        wet[hz] = Metric(RunScenario("brake-100-0-wet", c), "stopDistanceM");
    }

    Check("0-100 time agrees with F/m hand calculation (5.66 s) within 2%", Math.Abs(accel[50] - 5.66) / 5.66 < 0.02, $"{accel[50]}");
    Check("50 Hz and 100 Hz 0-100 times agree within 1%", Math.Abs(accel[50] - accel[100]) / accel[50] < 0.01, $"{accel[50]} vs {accel[100]}");
    Check("50 Hz and 100 Hz dry stopping distance agree within 2%", Math.Abs(dry[50] - dry[100]) / dry[50] < 0.02, $"{dry[50]} vs {dry[100]}");
    Check("wet braking distance is > 15% longer than dry and close to dry * 1/0.7 limited by load transfer", wet[50] > 1.15 * dry[50] && wet[50] < 1.6 * dry[50], $"dry={dry[50]} wet={wet[50]}");
}

// --- 4. determinism: same inputs twice give byte-identical CSV; in-process and via the CLI ------------------------------------------
{
    ScenarioContext c = Ctx(() => new TestRigPlugin());
    bool all = true;
    foreach (ScenarioDef d in Scenarios.All.Where(d => d.Needs == PhysicsCapabilities.None))
    {
        string a = d.Run(c).Session.CsvSha256;
        string b = d.Run(c).Session.CsvSha256;
        if (a != b)
        {
            all = false;
            Console.WriteLine($"  nondeterministic: {d.Name}");
        }
    }

    Check("every capability-free scenario reproduces its CSV hash in-process", all);

    string o1 = Path.Combine(outRoot, "det1"), o2 = Path.Combine(outRoot, "det2");
    int e1 = Cli(Standard(testRigDll, o1, "--hz", "50", "--scenarios", "accel-0-100,step-steer,nan-guard"));
    int e2 = Cli(Standard(testRigDll, o2, "--hz", "50", "--scenarios", "accel-0-100,step-steer,nan-guard"));
    bool identical = e1 == 0 && e2 == 0 && Directory.GetFiles(o1).Length == Directory.GetFiles(o2).Length
        && Directory.GetFiles(o1).All(f => File.ReadAllBytes(f).SequenceEqual(File.ReadAllBytes(Path.Combine(o2, Path.GetFileName(f)))));
    Check("two CLI runs write byte-identical CSVs and summary.json", identical, $"exits {e1}/{e2}");
}

// --- 5. NaN/Inf guard: bad plugins are caught, never propagated ------------------------------------------------------------------------
{
    var bad = new (string Name, Func<IPhysicsPlugin> Make)[]
    {
        ("always-NaN force", () => new BadPlugin(BadPlugin.Mode.NanForce)),
        ("always-Inf wheel force", () => new BadPlugin(BadPlugin.Mode.InfWheel)),
        ("oversized force", () => new BadPlugin(BadPlugin.Mode.Huge)),
        ("throws", () => new BadPlugin(BadPlugin.Mode.Throw)),
    };
    foreach ((string name, Func<IPhysicsPlugin> make) in bad)
    {
        ScenarioOutcome o = RunScenario("accel-0-100", Ctx(make));
        Check($"bad plugin '{name}': every step rejected, state stays finite", Metric(o, "rejectedSteps") > 100 && Metric(o, "nonFiniteStateSteps") == 0, $"rejected={Metric(o, "rejectedSteps")} nonFinite={Metric(o, "nonFiniteStateSteps")}");
        Check($"bad plugin '{name}': CSV contains no NaN/Infinity", !o.Session.CsvText.Contains("NaN") && !o.Session.CsvText.Contains("Infinity"));
    }

    ScenarioOutcome g = RunScenario("nan-guard", Ctx(() => new TestRigPlugin()));
    Check("nan-guard scenario: all code checks pass on TestRig", g.Checks.All(c => c.Pass), string.Join("; ", g.Checks.Where(c => !c.Pass).Select(c => c.Name)));
    ScenarioOutcome nt = RunScenario("accel-0-100", Ctx(() => new BadPlugin(BadPlugin.Mode.NanTelemetry)));
    Check("non-finite telemetry is detected and reported, not propagated into the state", Metric(nt, "telemetryNonFiniteSteps") > 0 && Metric(nt, "nonFiniteStateSteps") == 0);
}

// --- 6. plugins by path and exit codes --------------------------------------------------------------------------------------------------
{
    Func<IPhysicsPlugin> byPath = Inputs.LoadPlugin(testRigDll);
    Check("plugin loaded from a DLL path is a TestRig instance and runs", byPath().Info.Name == "testrig");

    Check("exit 0 when every scenario passes or is documented (TestRig, 50 Hz subset)", Cli(Standard(testRigDll, Path.Combine(outRoot, "x0"), "--hz", "50", "--scenarios", "accel-0-100,nan-guard")) == 0);
    Check("exit 0 for Dummy with --support planar on the full list", Cli(Standard(dummyDll, Path.Combine(outRoot, "dummy"), "--support", "planar", "--hz", "50")) == 0);
    Check("--strict turns skipped scenarios into exit 1", Cli(Standard(dummyDll, Path.Combine(outRoot, "dummy-strict"), "--support", "planar", "--hz", "50", "--strict")) == 1);
    Check("exit 0 and a summary.json with totals", File.Exists(Path.Combine(outRoot, "dummy", "summary.json")));

    string failingLimits = Path.Combine(outRoot, "impossible-limits.json");
    File.WriteAllText(failingLimits, "{\"scenarios\":{\"accel-0-100\":{\"testrig\":{\"metrics\":{\"timeTo100KmhS\":{\"max\":1.0}}}}}}");
    Check("exit 1 when a limit is violated", Cli("--plugin", testRigDll, "--vehicle", vehiclePath, "--limits", failingLimits, "--out", Path.Combine(outRoot, "fail"), "--hz", "50", "--scenarios", "accel-0-100") == 1);

    string staleLimits = Path.Combine(outRoot, "stale-xfail.json");
    File.WriteAllText(staleLimits, "{\"scenarios\":{\"accel-0-100\":{\"testrig\":{\"expectedFailure\":\"nope\",\"metrics\":{\"timeTo100KmhS\":{\"max\":99}}}}}}");
    Check("exit 1 when an expectedFailure annotation is stale (the scenario passes)", Cli("--plugin", testRigDll, "--vehicle", vehiclePath, "--limits", staleLimits, "--out", Path.Combine(outRoot, "stale"), "--hz", "50", "--scenarios", "accel-0-100") == 1);

    string missingLimits = Path.Combine(outRoot, "missing-limits.json");
    File.WriteAllText(missingLimits, "{\"scenarios\":{}}");
    Check("exit 1 when no limits exist for a scenario (never silently passes)", Cli("--plugin", testRigDll, "--vehicle", vehiclePath, "--limits", missingLimits, "--out", Path.Combine(outRoot, "nolimit"), "--hz", "50", "--scenarios", "accel-0-100") == 1);

    Check("exit 2: plugin file missing", Cli(Standard(Path.Combine(outRoot, "nope.dll"), Path.Combine(outRoot, "r1"))) == 2);
    Check("exit 2: DLL without a plugin type (the SDK itself)", Cli(Standard(typeof(IPhysicsPlugin).Assembly.Location, Path.Combine(outRoot, "r2"))) == 2);
    Check("exit 2: unknown scenario", Cli(Standard(testRigDll, Path.Combine(outRoot, "r3"), "--scenarios", "no-such")) == 2);
    Check("exit 2: unknown argument", RefusedParse("--bogus"));
    Check("exit 2: missing required argument", Cli("--plugin", testRigDll) == 2);

    string badVehicle = Path.Combine(outRoot, "bad-vehicle.json");
    File.WriteAllText(badVehicle, File.ReadAllText(vehiclePath).Replace("\"massKg\": 1200", "\"massKg\": 1200, \"turbo\": 9"));
    Check("exit 2: vehicle JSON with an unknown member", Cli("--plugin", testRigDll, "--vehicle", badVehicle, "--limits", limitsPath, "--out", Path.Combine(outRoot, "r4")) == 2);
    string negVehicle = Path.Combine(outRoot, "neg-vehicle.json");
    File.WriteAllText(negVehicle, File.ReadAllText(vehiclePath).Replace("\"massKg\": 1200", "\"massKg\": -5"));
    Check("exit 2: vehicle that fails SDK validation", Cli("--plugin", testRigDll, "--vehicle", negVehicle, "--limits", limitsPath, "--out", Path.Combine(outRoot, "r5")) == 2);
    string brokenLimits = Path.Combine(outRoot, "broken-limits.json");
    File.WriteAllText(brokenLimits, "{ not json");
    Check("exit 2: limits file that is not JSON", Cli("--plugin", testRigDll, "--vehicle", vehiclePath, "--limits", brokenLimits, "--out", Path.Combine(outRoot, "r6")) == 2);
    Check("exit 2: unsupported rate", Cli(Standard(testRigDll, Path.Combine(outRoot, "r7"), "--hz", "5")) == 2);

    bool RefusedParse(string arg)
    {
        try
        {
            Runner.ParseArgs(new[] { arg });
            return false;
        }
        catch (RefusedInputException)
        {
            return true;
        }
    }
}

// --- 7. capability gating and a gearbox plugin (scenario level) -------------------------------------------------------------------------
{
    int hzDummy = Cli(Standard(dummyDll, Path.Combine(outRoot, "dummy-cap"), "--support", "planar", "--hz", "50", "--scenarios", "gearbox-accel"));
    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(outRoot, "dummy-cap", "summary.json")));
    string verdict = doc.RootElement.GetProperty("results")[0].GetProperty("verdict").GetString()!;
    string reason = doc.RootElement.GetProperty("results")[0].GetProperty("reason").GetString()!;
    Check("a scenario needing a missing capability is 'skipped (capability)', not passed", verdict == "skipped" && reason.StartsWith("skipped (capability)", StringComparison.Ordinal) && hzDummy == 0, $"{verdict} {reason}");

    ScenarioOutcome o = RunScenario("gearbox-accel", Ctx(() => new FakeGearboxPlugin(), 50, SupportMode.Planar));
    Check("gearbox scenario records gear and RPM from telemetry", Metric(o, "maxGear") >= 3 && Metric(o, "maxEngineRpm") > 3000 && Metric(o, "downshiftsUnderFullThrottle") == 0, string.Join(' ', o.Metrics.Items.Select(kv => kv.Key + "=" + kv.Value)));
    Check("gear and RPM columns are written to the CSV", o.Session.CsvText.Split('\n').Last(l => l.Length > 0).Split(',')[25] != "0");
}

// --- 8. limits parser ---------------------------------------------------------------------------------------------------------------------
{
    LimitsFile real = LimitsFile.Parse(File.ReadAllText(limitsPath));
    Check("shipped limits cover every scenario for testrig, dummy or default", Scenarios.All.All(s => real.Find(s.Name, "testrig") != null && real.Find(s.Name, "dummy") != null));
    Check("shipped limits keep the drift expected failure annotation for testrig", real.Find("drift-recovery", "testrig")?.ExpectedFailure != null);
    bool refused = false;
    try
    {
        LimitsFile.Parse("{\"scenarios\":{\"a\":{\"p\":{\"metrics\":{\"m\":{\"lo\":1}}}}}}");
    }
    catch (RefusedInputException)
    {
        refused = true;
    }

    Check("limits parser refuses unknown bound members", refused);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;

static string FindRepoRoot()
{
    string? dir = AppContext.BaseDirectory;
    while (dir != null && !File.Exists(Path.Combine(dir, "WhatIf.sln")))
    {
        dir = Path.GetDirectoryName(dir);
    }

    return dir ?? throw new InvalidOperationException("WhatIf.sln not found above " + AppContext.BaseDirectory);
}

/// <summary>Test-only plugin that produces bad output in every step.</summary>
sealed class BadPlugin : IPhysicsPlugin
{
    public enum Mode
    {
        NanForce,
        InfWheel,
        Huge,
        Throw,
        NanTelemetry,
    }

    private readonly Mode _mode;

    public BadPlugin(Mode mode) => _mode = mode;

    public PhysicsPluginInfo Info => new()
    {
        Name = "bad",
        Version = "0",
        RequiredApi = new ApiVersion(1, 0),
        Provides = PhysicsCapabilities.PerWheelForces,
    };

    public void Initialize(PhysicsConfig config, VehicleSpec spec)
    {
    }

    public void Reset(in VehicleState initial)
    {
    }

    public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                     ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
    {
        switch (_mode)
        {
            case Mode.NanForce:
                forces.ForceBody = new Vec3(float.NaN, 0f, 0f);
                break;
            case Mode.InfWheel:
                wheelForces[0].ForceBody = new Vec3(0f, float.PositiveInfinity, 0f);
                break;
            case Mode.Huge:
                forces.TorqueBody = new Vec3(0f, 5e9f, 0f);
                break;
            case Mode.Throw:
                throw new InvalidOperationException("bad plugin");
            case Mode.NanTelemetry:
                telemetry.EngineRpm = float.NaN;
                break;
        }
    }
}

/// <summary>Test-only plugin with a speed-driven gear and RPM, to exercise the gearbox scenario before RG-025 exists.</summary>
sealed class FakeGearboxPlugin : IPhysicsPlugin
{
    private WheelSpec[] _wheels = Array.Empty<WheelSpec>();

    public PhysicsPluginInfo Info => new()
    {
        Name = "fake-gearbox",
        Version = "0",
        RequiredApi = new ApiVersion(1, 0),
        Provides = PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.Telemetry | PhysicsCapabilities.GearboxTelemetry,
    };

    public void Initialize(PhysicsConfig config, VehicleSpec spec) => _wheels = spec.Wheels;

    public void Reset(in VehicleState initial)
    {
    }

    public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                     ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
    {
        float v = MathF.Max(0f, state.LinearVelocityBody.Z);
        for (int i = 0; i < wheelForces.Length; i++)
        {
            wheelForces[i] = new WheelForce { ForceBody = new Vec3(0f, 0f, _wheels[i].Driven ? input.Throttle * 2500f : 0f) };
        }

        int gear = Math.Min(5, 1 + (int)(v / 6f));
        telemetry = new VehicleTelemetry
        {
            SpeedMps = v,
            Gear = gear,
            EngineRpm = 1200f + 5200f * ((v - (gear - 1) * 6f) / 6f),
            ThrottleApplied = input.Throttle,
        };
    }
}
