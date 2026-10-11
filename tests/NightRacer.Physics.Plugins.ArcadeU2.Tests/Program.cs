using NightRacer.Physics;
using NightRacer.Physics.Harness;
using NightRacer.Physics.Plugins.ArcadeU2;

// Dependency-free tests of the arcade-u2 plugin (RG-025): exit code 0 = all passed, 1 = a check failed.
// `--write-defaults <path>` writes the canonical handling.default.json from the compiled defaults and exits.
string repoRoot = FindRepoRoot();
string handlingDefaultPath = Path.Combine(repoRoot, "src", "NightRacer.Physics.Plugins.ArcadeU2", "handling.default.json");
if (args.Length == 2 && args[0] == "--write-defaults")
{
    File.WriteAllText(args[1], HandlingProfile.Default().ToJson());
    return 0;
}

var failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : string.Empty)}");
    if (!ok)
    {
        failures++;
    }
}

string vehiclePath = Path.Combine(repoRoot, "benchmarks", "physics-harness", "vehicles", "reference-car.json");
string limitsPath = Path.Combine(repoRoot, "benchmarks", "physics-harness", "limits.json");
string variantsDir = Path.Combine(repoRoot, "benchmarks", "physics-harness", "handling");
VehicleSpec spec = Inputs.LoadVehicle(vehiclePath);
string dllPath = typeof(ArcadeU2Plugin).Assembly.Location;
string tmp = Path.Combine(AppContext.BaseDirectory, "arcade-test-out");
try { Directory.Delete(tmp, true); } catch (DirectoryNotFoundException) { }
Directory.CreateDirectory(tmp);

PhysicsConfig Config(int hz = 50) => new() { FixedDt = (float)(1.0 / hz) };

// --- harness-independent drive helpers ----------------------------------------------------------------------------------------------
WheelContact[] FlatContacts()
{
    float length = 0.25f - 9.81f / MathF.Pow(2f * MathF.PI * 1.8f, 2f);
    var c = new WheelContact[spec.Wheels.Length];
    for (int i = 0; i < c.Length; i++)
    {
        WheelSpec w = spec.Wheels[i];
        c[i] = new WheelContact
        {
            InContact = true,
            PointBody = new Vec3(w.AttachmentBody.X, w.AttachmentBody.Y - length - w.RadiusM, w.AttachmentBody.Z),
            NormalBody = new Vec3(0f, 1f, 0f),
            SuspensionLengthM = length,
            SuspensionVelocityMps = 0f,
            Surface = new SurfaceInfo { Kind = SurfaceKind.Asphalt, FrictionScale = 1f, RollingResistance = 0f },
        };
    }

    return c;
}

ArcadeU2Plugin NewPlugin(HandlingProfile? profile = null, double speed = 0)
{
    var p = new ArcadeU2Plugin();
    if (profile == null)
    {
        p.Initialize(Config(), spec);
    }
    else
    {
        p.Initialize(Config(), spec, profile);
    }

    p.Reset(new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(0f, 0f, (float)speed) });
    return p;
}

// One step with an externally imposed forward speed (no dynamics): enough to test the gearbox logic and the force directions.
void Drive(ArcadeU2Plugin p, DriverInput input, double vz, out VehicleTelemetry tel, out WheelForce[] wf, out VehicleForces forces)
{
    var state = new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(0f, 0f, (float)vz) };
    wf = new WheelForce[spec.Wheels.Length];
    forces = default;
    tel = default;
    p.Step(0.02f, in input, in state, FlatContacts(), ref forces, wf, ref tel);
}

DriverInput In(float throttle = 0, float brake = 0, float steer = 0, float handbrake = 0, bool up = false, bool down = false) =>
    new() { Throttle = throttle, Brake = brake, Steer = steer, Handbrake = handbrake, ShiftUp = up, ShiftDown = down };

int Gear(ArcadeU2Plugin p, DriverInput i, double vz)
{
    Drive(p, i, vz, out VehicleTelemetry t, out _, out _);
    return t.Gear;
}

float SumZ(WheelForce[] wf) => wf.Sum(f => f.ForceBody.Z);

// --- 1. plugin identity -----------------------------------------------------------------------------------------------------------
{
    var info = new ArcadeU2Plugin().Info;
    Check("plugin is named arcade-u2, API 1.0, provides gearbox telemetry and body forces", info.Name == "arcade-u2" && info.RequiredApi.Major == 1 && info.RequiredApi.Minor == 0
        && info.Provides.HasFlag(PhysicsCapabilities.GearboxTelemetry) && info.Provides.HasFlag(PhysicsCapabilities.BodyForces) && info.Provides.HasFlag(PhysicsCapabilities.FixedStep100Hz));
    Check("plugin references the SDK only (no engine assembly)", typeof(ArcadeU2Plugin).Assembly.GetReferencedAssemblies().All(a => a.Name == "netstandard" || a.Name!.StartsWith("NightRacer.Physics.Sdk") || a.Name.StartsWith("System")));
    Check("compatible with the SDK host", PhysicsSdk.CheckCompatibility(PhysicsSdk.CurrentApi, PhysicsCapabilities.None, info) == CompatibilityResult.Compatible);
}

// --- 2. handling files ------------------------------------------------------------------------------------------------------------
{
    string text = File.ReadAllText(handlingDefaultPath);
    bool parsed = HandlingProfile.TryParse(text, out HandlingProfile? fromFile, out string err);
    Check("handling.default.json parses", parsed, err);
    Check("handling.default.json equals the compiled defaults value by value", parsed && fromFile!.SameValues(HandlingProfile.Default()));
    Check("handling.default.json is the canonical text of the compiled defaults", text.Replace("\r\n", "\n") == HandlingProfile.Default().ToJson());
    Check("compiled defaults pass cross-field validation", HandlingProfile.Default().Validate(out string vr), vr);

    bool ok = HandlingProfile.TryParse("{ \"schemaVersion\": 1, \"engine\": { \"peakTorqueNm\": 300 } }", out HandlingProfile? partial, out err);
    Check("a partial file keeps all other defaults", ok && partial!.PeakTorqueNm == 300f && partial.TyreMu == HandlingProfile.Default().TyreMu && partial.GearRatios.Length == 5, err);

    (string Json, string Why)[] bad =
    {
        ("{ \"engine\": { \"peakTorqueNm\": 300 } }", "schemaVersion"),
        ("{ \"schemaVersion\": 2 }", "schemaVersion"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"peakTorqueNm\": 300, } }", "invalid JSON"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"peakTorqueNm\": 300, \"peakTorqueNm\": 301 } }", "duplicate"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"peakTorqueNm\": \"strong\" } }", "engine.peakTorqueNm"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"peakTorqueNm\": 1e9 } }", "engine.peakTorqueNm"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"horsepower\": 300 } }", "unknown value"),
        ("{ \"schemaVersion\": 1, \"turbo\": { } }", "unknown section"),
        ("{ \"schemaVersion\": 1, \"transmission\": { \"gearRatios\": [1.0, 2.0] } }", "strictly decreasing"),
        ("{ \"schemaVersion\": 1, \"transmission\": { \"gearRatios\": [] } }", "gearRatios"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"torqueRpm\": [900, 7000], \"torqueFactor\": [0.5, 0.6, 0.7] } }", "same length"),
        ("{ \"schemaVersion\": 1, \"transmission\": { \"upshiftRpmLight\": 2500, \"downshiftRpm\": 2400 } }", "hunt"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"redlineRpm\": 7000, \"idleRpm\": 6800 } }", "idleRpm"),
        ("[1, 2]", "object"),
        ("", "invalid JSON"),
    };
    foreach ((string json, string why) in bad)
    {
        bool rejected = !HandlingProfile.TryParse(json, out HandlingProfile? none, out string reason);
        Check("invalid handling rejected with a reason: " + why, rejected && none == null && reason.Contains(why, StringComparison.OrdinalIgnoreCase), reason);
    }

    // the environment-variable carrier (interim RG-024 convention) and the fallback
    string good = Path.Combine(tmp, "good.json");
    string broken = Path.Combine(tmp, "broken.json");
    File.WriteAllText(good, "{ \"schemaVersion\": 1, \"name\": \"t\", \"engine\": { \"peakTorqueNm\": 310 } }");
    File.WriteAllText(broken, "{ \"schemaVersion\": 1, \"tyres\": { \"mu\": 99 } }");
    try
    {
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, good);
        var pg = NewPlugin();
        Check("env override is loaded", pg.HandlingSource == good && pg.HandlingError == "" && pg.Handling.PeakTorqueNm == 310f);
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, broken);
        var pb = NewPlugin();
        Check("invalid override: defaults are used and the reason is reported", pb.HandlingSource == HandlingLoader.DefaultsSource && pb.HandlingError.Contains("tyres.mu") && pb.Handling.SameValues(HandlingProfile.Default()), pb.HandlingError);
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, Path.Combine(tmp, "missing.json"));
        var pm = NewPlugin();
        Check("missing override file: defaults are used and the reason is reported", pm.HandlingSource == HandlingLoader.DefaultsSource && pm.HandlingError.Length > 0, pm.HandlingError);
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, null);
        var pd = NewPlugin();
        Check("no override: compiled defaults, no error", pd.HandlingSource == HandlingLoader.DefaultsSource && pd.HandlingError == "");
    }
    finally
    {
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, null);
    }
}

// --- 3. gearbox -------------------------------------------------------------------------------------------------------------------
{
    // automatic: speed ramp 0..45 m/s in 10 s at full throttle
    var p = NewPlugin();
    var gears = new List<int>();
    for (int i = 0; i < 500; i++)
    {
        gears.Add(Gear(p, In(1f), i * 0.02 * 45.0 / 10.0));
    }

    int changes = 0, downs = 0;
    for (int i = 1; i < gears.Count; i++)
    {
        if (gears[i] != gears[i - 1]) changes++;
        if (gears[i] < gears[i - 1]) downs++;
    }

    Check("automatic: starts in 1st at full throttle, shifts up through the gears without a downshift", gears[0] == 1 && gears.Max() >= 4 && downs == 0 && changes == gears.Max() - 1, string.Join(",", gears.Distinct()));

    // no hunting: slow sweep up and down at three throttle levels
    foreach (float throttle in new[] { 0.1f, 0.5f, 1f })
    {
        var h = NewPlugin();
        int n = 0, last = 0;
        for (int i = 0; i < 4000; i++)
        {
            double v = 40.0 * (1.0 - Math.Abs(1.0 - i / 2000.0));   // 0 -> 40 -> 0 m/s over 80 s
            int g = Gear(h, In(throttle), v);
            if (g != last) n++;
            last = g;
        }

        Check($"automatic: slow speed sweep at throttle {throttle} shifts at most 2x(gears-1)+3 times (no hunting)", n <= 2 * 4 + 3, n.ToString());
    }

    // rpm never exceeds the limiter and the limiter cuts the drive
    var lim = NewPlugin(null, 70);
    Drive(lim, In(1f), 70, out VehicleTelemetry t0, out _, out _);
    for (int i = 0; i < 100; i++) Drive(lim, In(1f), 70, out t0, out _, out _);
    Drive(lim, In(1f), 70, out VehicleTelemetry t1, out WheelForce[] wfLim, out _);
    Check("rev limiter: rpm is held at the redline and the drive is cut", t1.EngineRpm <= HandlingProfile.Default().RedlineRpm && SumZ(wfLim) < 100f, $"rpm={t1.EngineRpm} fz={SumZ(wfLim)}");

    // manual: one gear per edge, a held button does not repeat
    var m = NewPlugin(null, 20);
    int g0 = Gear(m, In(0.3f), 20);
    for (int i = 0; i < 40; i++) Gear(m, In(0.3f), 20);
    int g1 = Gear(m, In(0.3f, up: true), 20);
    int g2 = 0;
    for (int i = 0; i < 10; i++) g2 = Gear(m, In(0.3f, up: true), 20);
    Check("manual: ShiftUp edge selects exactly one higher gear and a held button does not repeat", g1 == g0 + 1 && g2 == g1, $"{g0} {g1} {g2}");
    for (int i = 0; i < 40; i++) Gear(m, In(0.3f), 20);
    int d1 = Gear(m, In(0.3f, down: true), 20);
    int d2 = 0;
    for (int i = 0; i < 10; i++) d2 = Gear(m, In(0.3f, down: true), 20);
    Check("manual: ShiftDown edge selects exactly one lower gear", d1 == g1 - 1 && d2 == d1, $"{g1} {d1} {d2}");
    for (int i = 0; i < 40; i++) Gear(m, In(0.3f), 20);
    int hold = 0;
    for (int i = 0; i < 100; i++) hold = Gear(m, In(0.05f), 20);   // 2 s < ManualHoldS 3 s, light throttle would want a different gear
    Check("manual: the automatic is suspended for ManualHoldS after a manual shift", hold == d1, $"{d1} {hold}");

    // neutral, reverse and back to first
    var r = NewPlugin();
    int gn = 0;
    for (int i = 0; i < 40; i++) gn = Gear(r, In(), 0);
    Check("standstill with both pedals released shows neutral (0)", gn == 0, gn.ToString());
    var r2 = NewPlugin(null, 5);
    int moving = 0;
    for (int i = 0; i < 20; i++) moving = Gear(r2, In(brake: 1f), 5);
    Check("brake held while moving never engages reverse", moving >= 1, moving.ToString());
    int stopped = 0;
    for (int i = 0; i < 25; i++) stopped = Gear(r2, In(brake: 1f), 0);
    Check("brake held at standstill engages reverse (-1) after the dwell", stopped == -1, stopped.ToString());
    Drive(r2, In(brake: 1f), 0, out VehicleTelemetry tr, out WheelForce[] wfr, out _);
    for (int i = 0; i < 30; i++) Drive(r2, In(brake: 1f), 0, out tr, out wfr, out _);
    Check("reverse: the brake pedal drives the car backwards (negative longitudinal force) and the telemetry reports the pedal as drive", SumZ(wfr) < -2000f && tr.Gear == -1, $"fz={SumZ(wfr)}");
    Drive(r2, In(throttle: 1f), -3, out tr, out wfr, out _);
    Check("reverse: throttle while moving backwards brakes (gear stays -1, positive force, brake telemetry)", tr.Gear == -1 && SumZ(wfr) > 2000f && tr.BrakeApplied > 0.9f, $"gear={tr.Gear} fz={SumZ(wfr)} brake={tr.BrakeApplied}");
    Drive(r2, In(throttle: 1f), -0.3, out tr, out _, out _);
    Check("reverse: throttle at (near) standstill goes back to 1st", tr.Gear == 1, tr.Gear.ToString());
    int fadeGear = 0;
    var r3 = NewPlugin(null, 0);
    for (int i = 0; i < 40; i++) fadeGear = Gear(r3, In(brake: 1f), 0);
    Drive(r3, In(brake: 1f), -HandlingProfile.Default().MaxReverseSpeed - 0.5, out _, out WheelForce[] wfMax, out _);
    Check("reverse: the drive fades out at the reverse speed limit", fadeGear == -1 && SumZ(wfMax) > -500f, $"fz={SumZ(wfMax)}");
}

// --- 4. determinism and allocation --------------------------------------------------------------------------------------------------
{
    uint s = 12345;
    uint Rnd() { s = s * 1664525u + 1013904223u; return s >> 8; }
    var inputs = new List<(DriverInput In, double Vz)>();
    for (int i = 0; i < 3000; i++)
    {
        inputs.Add((In((Rnd() % 100) / 100f, (Rnd() % 50) / 100f, ((int)(Rnd() % 200) - 100) / 100f, (Rnd() % 10) / 10f, Rnd() % 97 == 0, Rnd() % 89 == 0), (Rnd() % 4000) / 100.0 - 5.0));
    }

    int[] Run()
    {
        var p = NewPlugin();
        var bits = new List<int>();
        foreach ((DriverInput di, double vz) in inputs)
        {
            Drive(p, di, vz, out VehicleTelemetry t, out WheelForce[] wf, out VehicleForces bf);
            bits.Add(BitConverter.SingleToInt32Bits(t.EngineRpm) ^ t.Gear);
            foreach (WheelForce w in wf)
            {
                bits.Add(BitConverter.SingleToInt32Bits(w.ForceBody.X) ^ BitConverter.SingleToInt32Bits(w.ForceBody.Y) ^ BitConverter.SingleToInt32Bits(w.ForceBody.Z));
            }

            bits.Add(BitConverter.SingleToInt32Bits(bf.TorqueBody.Y) ^ BitConverter.SingleToInt32Bits(bf.ForceBody.Z));
        }

        return bits.ToArray();
    }

    Check("determinism: two fresh instances give bit-identical outputs for 3000 random steps", Run().SequenceEqual(Run()));

    var pa = NewPlugin();
    WheelContact[] contacts = FlatContacts();
    var state = new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(0.5f, 0f, 15f), AngularVelocityBody = new Vec3(0f, 0.2f, 0f) };
    var forces = default(VehicleForces);
    var tel = default(VehicleTelemetry);
    var wfa = new WheelForce[spec.Wheels.Length];
    var di2 = In(0.7f, 0.1f, 0.3f, 0.2f);
    for (int i = 0; i < 2000; i++) pa.Step(0.02f, in di2, in state, contacts, ref forces, wfa, ref tel);
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 20000; i++)
    {
        di2.ShiftUp = i % 500 == 0;
        pa.Step(0.02f, in di2, in state, contacts, ref forces, wfa, ref tel);
    }

    long delta = GC.GetAllocatedBytesForCurrentThread() - before;
    Check("Step allocates 0 bytes over 20000 steps", delta == 0, delta + " B");
}

// --- 5. the same DLL with two handling files behaves measurably differently (no recompilation) ----------------------------------------
{
    ScenarioContext Ctx(int hz = 50) => new() { NewPlugin = () => new ArcadeU2Plugin(), Spec = spec, Config = Config(hz), Support = SupportMode.Suspension };
    double Metric(ScenarioOutcome o, string name) => o.Metrics.Items.First(kv => kv.Key == name).Value ?? double.NaN;
    ScenarioOutcome Run(string scenario, string? handling)
    {
        try
        {
            Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, handling);
            return Scenarios.Find(scenario)!.Run(Ctx());
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, null);
        }
    }

    string lowPower = Path.Combine(variantsDir, "low-power.json");
    string lowGrip = Path.Combine(variantsDir, "low-grip.json");
    Check("handling variants exist", File.Exists(lowPower) && File.Exists(lowGrip));
    double t100 = Metric(Run("accel-0-100", null), "timeTo100KmhS");
    double t100Low = Metric(Run("accel-0-100", lowPower), "timeTo100KmhS");
    Check("same DLL, engine.peakTorqueNm lowered in the JSON: 0-100 km/h is more than 25 % slower", t100Low > 1.25 * t100, $"{t100} -> {t100Low}");
    double d = Metric(Run("brake-100-0-dry", null), "stopDistanceM");
    double dLow = Metric(Run("brake-100-0-dry", lowGrip), "stopDistanceM");
    Check("same DLL, tyres.mu lowered in the JSON: the dry stopping distance is more than 20 % longer", dLow > 1.2 * d, $"{d} -> {dLow}");
    ScenarioOutcome ro = Run("accel-0-100", lowPower);
    Check("the variant run reports the file it used", ro.Session.Plugin is ArcadeU2Plugin ap && ap.HandlingSource == lowPower, ro.Session.Plugin is ArcadeU2Plugin a2 ? a2.HandlingSource : "?");
}

// --- 6. the shipped limits (written before this plugin existed) hold at 50 and 100 Hz, with the determinism check --------------------------
{
    string outDir = Path.Combine(tmp, "limits-run");
    int exit;
    try
    {
        var o = Runner.ParseArgs(new[] { "--plugin", dllPath, "--vehicle", vehiclePath, "--limits", limitsPath, "--out", outDir, "--hz", "50,100", "--determinism", "--strict" });
        exit = Runner.Execute(o, TextWriter.Null, TextWriter.Null);
    }
    catch (RefusedInputException)
    {
        exit = Runner.ExitRefused;
    }

    Check("harness on the arcade-u2 DLL: every scenario passes at 50 and 100 Hz (strict: no skips, no expected failures), exit 0", exit == 0, "exit=" + exit);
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
