using NightRacer.Physics;
using NightRacer.Physics.Harness;
using NightRacer.Physics.Plugins.SimLite;

// Dependency-free tests of the sim-lite plugin (RG-026): exit code 0 = all passed, 1 = a check failed.
// The first sections mirror the arcade-u2 tests (identity, gearbox, determinism, allocation, same DLL with different data, shipped limits); the last ones are
// specific to a plugin that integrates wheel spin (assists, lock-up, agreement between 50 and 100 Hz, low sample rates).
// `--write-defaults <path>` writes the canonical handling.default.json from the compiled defaults and exits.
if (args.Length == 2 && args[0] == "--write-defaults")
{
    File.WriteAllText(args[1], SimLiteHandling.ToJson(new SimLiteParams()));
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

string repoRoot = FindRepoRoot();
string vehiclePath = Path.Combine(repoRoot, "tools", "physics-harness", "fixtures", "vehicles", "reference-car.json");
string limitsPath = Path.Combine(repoRoot, "tools", "physics-harness", "fixtures", "limits.json");
string handlingDefaultPath = Path.Combine(repoRoot, "src", "NightRacer.Physics.Plugins.SimLite", "handling.default.json");
VehicleSpec spec = Inputs.LoadVehicle(vehiclePath);
string dllPath = typeof(SimLitePlugin).Assembly.Location;
string tmp = Path.Combine(AppContext.BaseDirectory, "simlite-test-out");
try { Directory.Delete(tmp, true); } catch (DirectoryNotFoundException) { }
Directory.CreateDirectory(tmp);

PhysicsConfig Config(int hz = 50) => new() { FixedDt = (float)(1.0 / hz) };

// --- harness-independent drive helpers ----------------------------------------------------------------------------------------------
WheelContact[] FlatContacts()
{
    float length = 0.25f - 9.81f / MathF.Pow(2f * MathF.PI * 1.6f, 2f);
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

SimLitePlugin NewPlugin(SimLiteParams? parameters = null, double speed = 0)
{
    var p = new SimLitePlugin();
    if (parameters == null)
    {
        p.Initialize(Config(), spec);
    }
    else
    {
        p.Initialize(Config(), spec, parameters);
    }

    p.Reset(new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(0f, 0f, (float)speed) });
    return p;
}

// One step with an externally imposed forward speed (no body dynamics): enough to test the gearbox logic and the force directions.
void Drive(SimLitePlugin p, DriverInput input, double vz, out VehicleTelemetry tel, out WheelForce[] wf, out VehicleForces forces)
{
    var state = new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(0f, 0f, (float)vz) };
    wf = new WheelForce[spec.Wheels.Length];
    forces = default;
    tel = default;
    p.Step(0.02f, in input, in state, FlatContacts(), ref forces, wf, ref tel);
}

DriverInput In(float throttle = 0, float brake = 0, float steer = 0, float handbrake = 0, bool up = false, bool down = false) =>
    new() { Throttle = throttle, Brake = brake, Steer = steer, Handbrake = handbrake, ShiftUp = up, ShiftDown = down };

int Gear(SimLitePlugin p, DriverInput i, double vz)
{
    Drive(p, i, vz, out VehicleTelemetry t, out _, out _);
    return t.Gear;
}

float SumZ(WheelForce[] wf) => wf.Sum(f => f.ForceBody.Z);

// --- 1. plugin identity -----------------------------------------------------------------------------------------------------------
{
    var info = new SimLitePlugin().Info;
    Check("plugin is named sim-lite, API 1.1, provides gearbox telemetry, body forces and boost", info.Name == "sim-lite" && info.RequiredApi.Major == 1 && info.RequiredApi.Minor == 1
        && info.Provides.HasFlag(PhysicsCapabilities.Boost) && info.Provides.HasFlag(PhysicsCapabilities.GearboxTelemetry) && info.Provides.HasFlag(PhysicsCapabilities.BodyForces) && info.Provides.HasFlag(PhysicsCapabilities.FixedStep100Hz));
    var refs = typeof(SimLitePlugin).Assembly.GetReferencedAssemblies();
    Check("plugin references the SDK only (no engine assembly, no other plugin)", refs.All(a => a.Name == "netstandard" || a.Name!.StartsWith("NightRacer.Physics.Sdk") || a.Name.StartsWith("System")), string.Join(",", refs.Select(a => a.Name)));
    Check("compatible with the SDK host", PhysicsSdk.CheckCompatibility(PhysicsSdk.CurrentApi, PhysicsCapabilities.None, info) == CompatibilityResult.Compatible);
}

// --- 2. parameters ----------------------------------------------------------------------------------------------------------------
{
    Check("default parameters validate", new SimLiteParams().Validate(out string vr), vr);
    (string Name, Action<SimLiteParams> Mutate)[] bad =
    {
        ("Mu0", p => p.Mu0 = 99f),
        ("Mu0", p => p.Mu0 = float.NaN),
        ("ShapeC", p => p.ShapeC = 2.5f),
        ("GearRatios", p => p.GearRatios = new[] { 1.0f, 2.0f }),
        ("GearRatios", p => p.GearRatios = Array.Empty<float>()),
        ("TorqueRpm", p => p.TorqueRpm = new[] { 900f, 800f, 7000f, 7100f, 7200f, 7300f, 7400f }),
        ("TorqueRpm/TorqueFactor", p => p.TorqueFactor = new[] { 0.5f, 0.6f }),
        ("shift rpm thresholds", p => { p.UpshiftRpmLight = 2500f; p.DownshiftRpmLight = 2400f; }),
        ("UpshiftRpm below RedlineRpm", p => p.UpshiftRpm = 7200f),
        ("IdleRpm/RedlineRpm", p => { p.RedlineRpm = 7000f; p.IdleRpm = 6800f; }),
        ("SteerScale", p => p.SteerScaleEndMps = 10f),
        ("AbsLevel/TcLevel", p => p.TcLevel = 9f),
    };
    foreach ((string name, Action<SimLiteParams> mutate) in bad)
    {
        var p = new SimLiteParams();
        mutate(p);
        bool rejected = !p.Validate(out string reason);
        bool throws = false;
        try { new SimLitePlugin().Initialize(Config(), spec, p); }
        catch (ArgumentException) { throws = true; }
        Check("invalid parameters rejected with a reason naming " + name, rejected && throws && reason.Contains(name, StringComparison.OrdinalIgnoreCase), reason);
    }

    var c = new SimLiteParams();
    c.GearRatios[0] = 3.0f;
    Check("Clone is deep (arrays are copied)", new SimLiteParams().GearRatios[0] == 3.62f && c.Clone().GearRatios[0] == 3.0f);
    var held = new SimLiteParams();
    var plugin = new SimLitePlugin();
    plugin.Initialize(Config(), spec, held);
    held.PeakTorqueNm = 10f;
    Check("the plugin keeps its own copy of the parameters", plugin.Parameters.PeakTorqueNm == 230f);
}

// --- 2b. handling JSON (plugin-owned data, interim env carrier, same convention as arcade-u2) ---------------------------------------------
{
    Check("every SimLiteParams field has a place in the handling JSON", SimLiteHandling.UnmappedFields().Count == 0, string.Join(",", SimLiteHandling.UnmappedFields()));
    string defaultsText = SimLiteHandling.ToJson(new SimLiteParams());
    string text = File.ReadAllText(handlingDefaultPath);
    bool parsed = SimLiteHandling.TryParse(text, out SimLiteParams? fromFile, out string err);
    Check("handling.default.json parses", parsed, err);
    Check("handling.default.json equals the compiled defaults value by value", parsed && SimLiteHandling.ToJson(fromFile!) == defaultsText);
    Check("handling.default.json is the canonical text of the compiled defaults (regenerate with --write-defaults)", text.Replace("\r\n", "\n") == defaultsText);
    bool ok = SimLiteHandling.TryParse("{ \"schemaVersion\": 1, \"engine\": { \"peakTorqueNm\": 300 } }", out SimLiteParams? partial, out err);
    Check("a partial file keeps all other defaults", ok && partial!.PeakTorqueNm == 300f && partial.Mu0 == new SimLiteParams().Mu0 && partial.GearRatios.Length == 5, err);
    (string Json, string Expect)[] badFiles =
    {
        ("{ \"schemaVersion\": 2 }", "schemaVersion"),
        ("{ \"schemaVersion\": 1, \"tyres\": {} }", "unknown section"),
        ("{ \"schemaVersion\": 1, \"tyre\": { \"grip\": 1 } }", "tyre.grip"),
        ("{ \"schemaVersion\": 1, \"tyre\": { \"mu0\": \"high\" } }", "tyre.mu0"),
        ("{ \"schemaVersion\": 1, \"tyre\": { \"mu0\": 99 } }", "Mu0"),
        ("{ \"schemaVersion\": 1, \"transmission\": { \"gearRatios\": 3 } }", "transmission.gearRatios"),
        ("{ \"schemaVersion\": 1, \"transmission\": { \"gearRatios\": [1, 2] } }", "GearRatios"),
        ("{ \"schemaVersion\": 1, \"tyre\": { \"mu0\": 1, \"mu0\": 1.2 } }", "invalid JSON"),
        ("{ \"schemaVersion\": 1, ", "invalid JSON"),
        ("[1]", "object"),
    };
    foreach ((string json, string expect) in badFiles)
    {
        bool rejected = !SimLiteHandling.TryParse(json, out SimLiteParams? none, out string reason);
        Check("invalid handling file rejected as a whole, reason names " + expect, rejected && none == null && reason.Contains(expect, StringComparison.Ordinal), reason);
    }

    string good = Path.Combine(tmp, "handling-low-torque.json");
    File.WriteAllText(good, "{ \"schemaVersion\": 1, \"name\": \"low torque\", \"engine\": { \"peakTorqueNm\": 150 } }");
    string broken = Path.Combine(tmp, "handling-broken.json");
    File.WriteAllText(broken, "{ \"schemaVersion\": 1, \"tyre\": { \"mu0\": 99 } }");
    string? saved = Environment.GetEnvironmentVariable(SimLiteHandling.EnvVar);
    try
    {
        SimLitePlugin Init()
        {
            var p = new SimLitePlugin();
            p.Initialize(Config(), spec);
            return p;
        }

        Environment.SetEnvironmentVariable(SimLiteHandling.EnvVar, good);
        SimLitePlugin pg = Init();
        Check("env override is loaded", pg.HandlingSource == good && pg.HandlingError == "" && pg.Parameters.PeakTorqueNm == 150f, pg.HandlingSource + " " + pg.HandlingError);
        Environment.SetEnvironmentVariable(SimLiteHandling.EnvVar, broken);
        SimLitePlugin pb = Init();
        Check("invalid override: defaults are used and the reason is reported", pb.HandlingSource == SimLiteHandling.DefaultsSource && pb.HandlingError.Contains("Mu0") && SimLiteHandling.ToJson(pb.Parameters) == defaultsText, pb.HandlingError);
        Environment.SetEnvironmentVariable(SimLiteHandling.EnvVar, Path.Combine(tmp, "missing.json"));
        SimLitePlugin pm = Init();
        Check("missing override file: defaults are used and the reason is reported", pm.HandlingSource == SimLiteHandling.DefaultsSource && pm.HandlingError.Length > 0, pm.HandlingError);
        Environment.SetEnvironmentVariable(SimLiteHandling.EnvVar, null);
        SimLitePlugin pd = Init();
        Check("no override: compiled defaults, no error", pd.HandlingSource == SimLiteHandling.DefaultsSource && pd.HandlingError == "" && SimLiteHandling.ToJson(pd.Parameters) == defaultsText);

        // the same DLL through the host path (two-argument Initialize, harness scenario) with two handling files
        var hostCtx = new ScenarioContext { NewPlugin = () => new SimLitePlugin(), Spec = spec, Config = Config(), Support = SupportMode.Suspension };
        Environment.SetEnvironmentVariable(SimLiteHandling.EnvVar, handlingDefaultPath);
        double tDefault = Scenarios.Find("accel-0-100")!.Run(hostCtx).Metrics.Items.First(kv => kv.Key == "timeTo100KmhS").Value ?? double.NaN;
        Environment.SetEnvironmentVariable(SimLiteHandling.EnvVar, good);
        double tLow = Scenarios.Find("accel-0-100")!.Run(hostCtx).Metrics.Items.First(kv => kv.Key == "timeTo100KmhS").Value ?? double.NaN;
        Check("same DLL, two handling files through the carrier: 0-100 km/h with the low-torque file is more than 25 % slower", tLow > 1.25 * tDefault, $"{tDefault} -> {tLow}");
    }
    finally
    {
        Environment.SetEnvironmentVariable(SimLiteHandling.EnvVar, saved);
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
    Check("rev limiter: rpm is held at the redline and the drive is cut", t1.EngineRpm <= new SimLiteParams().RedlineRpm && SumZ(wfLim) < 100f, $"rpm={t1.EngineRpm} fz={SumZ(wfLim)}");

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
    for (int i = 0; i < 40; i++) Drive(r2, In(brake: 1f), 0, out tr, out wfr, out _);
    Check("reverse: the brake pedal drives the car backwards (negative longitudinal force) and the telemetry reports the pedal as drive", SumZ(wfr) < -1500f && tr.Gear == -1, $"fz={SumZ(wfr)}");
    Drive(r2, In(throttle: 1f), -3, out tr, out wfr, out _);
    Check("reverse: throttle while moving backwards brakes (gear stays -1, positive force, brake telemetry)", tr.Gear == -1 && SumZ(wfr) > 1500f && tr.BrakeApplied > 0.9f, $"gear={tr.Gear} fz={SumZ(wfr)} brake={tr.BrakeApplied}");
    Drive(r2, In(throttle: 1f), -0.3, out tr, out _, out _);
    Check("reverse: throttle at (near) standstill goes back to 1st", tr.Gear == 1, tr.Gear.ToString());
    int fadeGear = 0;
    var r3 = NewPlugin(null, 0);
    for (int i = 0; i < 40; i++) fadeGear = Gear(r3, In(brake: 1f), 0);
    Drive(r3, In(brake: 1f), -new SimLiteParams().MaxReverseSpeedMps - 0.5, out _, out WheelForce[] wfMax, out _);
    Check("reverse: the drive fades out at the reverse speed limit", fadeGear == -1 && SumZ(wfMax) > -500f, $"fz={SumZ(wfMax)}");
}

// --- 3b. RG-034: boost, older handling files ----------------------------------------------------------------------------------------
{
    var def = new SimLiteParams();
    float Drv(double vz, float boost, float throttle = 1f)
    {
        var p = NewPlugin(null, vz);
        var inp = new DriverInput { Throttle = throttle, Boost = boost };
        for (int i = 0; i < 30; i++) Drive(p, inp, vz, out _, out _, out _);
        Drive(p, inp, vz, out _, out WheelForce[] wf, out _);
        return SumZ(wf);
    }

    float f0 = Drv(20.0, 0f), f1 = Drv(20.0, 1f), fHalf = Drv(20.0, 0.5f);
    Check("boost (RG-034): Boost = 1 adds drive force (> 1.2x), Boost = 0.5 lies in between", f1 > f0 * 1.2f && fHalf > f0 && fHalf < f1, $"{f0} {fHalf} {f1}");
    Check("boost (RG-034): NaN and negative requests are no boost, > 1 equals 1", Drv(20.0, float.NaN) == f0 && Drv(20.0, -3f) == f0 && Drv(20.0, 9f) == f1);
    double rDriven = spec.Wheels.First(w => w.Driven).RadiusM;
    double vCap = def.BoostMaxSpeedScale * def.RedlineRpm / (9.5492966 * def.GearRatios[^1] * def.FinalDrive) * rDriven;
    Check("boost (RG-034): no extra force at or beyond the speed cap", Drv(vCap * 1.01, 1f) == Drv(vCap * 1.01, 0f));
    Check("boost (RG-034): no extra force without throttle", MathF.Abs(Drv(20.0, 1f, 0f) - Drv(20.0, 0f, 0f)) < 1e-3f);

    var files = new List<string> { handlingDefaultPath };
    // (the benchmarks/physics-harness/handling presets are arcade-u2 files; the arcade-u2 tests load them)
    string modFixtures = Path.Combine(repoRoot, "schemas", "mod", "v1", "fixtures");
    if (Directory.Exists(modFixtures)) files.AddRange(Directory.GetFiles(modFixtures, "handling.valid.sim-lite*.json"));
    string rg071 = Path.Combine(repoRoot, "artifacts", "rg071", "from-logs");
    if (Directory.Exists(rg071)) files.AddRange(Directory.GetFiles(rg071, "handling.sim-lite.json", SearchOption.AllDirectories));
    foreach (string f in files)
    {
        SimLiteParams loaded = SimLiteHandling.LoadFile(f, out string src, out string err);
        Check("older handling file loads unchanged (RG-034 keys default): " + Path.GetFileName(f), err.Length == 0 && src == f && loaded.BoostTorqueScale == def.BoostTorqueScale && loaded.BoostMaxSpeedScale == def.BoostMaxSpeedScale, err);
    }

    string bf = Path.Combine(tmp, "boost.json");
    File.WriteAllText(bf, "{ \"schemaVersion\": 1, \"boost\": { \"boostTorqueScale\": 2.0 } }");
    SimLiteParams b = SimLiteHandling.LoadFile(bf, out _, out string be);
    Check("boost key parses from JSON (section 'boost')", be.Length == 0 && b.BoostTorqueScale == 2f, be);
    File.WriteAllText(bf, "{ \"schemaVersion\": 1, \"boost\": { \"boostTorqueScale\": 9 } }");
    SimLiteHandling.LoadFile(bf, out _, out string bad);
    Check("an out-of-range boost value rejects the file as a whole", bad.Length > 0, bad);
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

    int[] Run(out bool finite)
    {
        var p = NewPlugin();
        var bits = new List<int>();
        finite = true;
        foreach ((DriverInput di, double vz) in inputs)
        {
            Drive(p, di, vz, out VehicleTelemetry t, out WheelForce[] wf, out VehicleForces bf);
            bits.Add(BitConverter.SingleToInt32Bits(t.EngineRpm) ^ t.Gear);
            foreach (WheelForce w in wf)
            {
                bits.Add(BitConverter.SingleToInt32Bits(w.ForceBody.X) ^ BitConverter.SingleToInt32Bits(w.ForceBody.Y) ^ BitConverter.SingleToInt32Bits(w.ForceBody.Z));
                bits.Add(BitConverter.SingleToInt32Bits(w.SpinRateRadS) ^ BitConverter.SingleToInt32Bits(w.SlipRatio));
                finite &= w.ForceBody.IsFinite && float.IsFinite(w.SpinRateRadS) && float.IsFinite(w.SlipRatio) && float.IsFinite(w.SlipAngleRad);
            }

            bits.Add(BitConverter.SingleToInt32Bits(bf.TorqueBody.Y) ^ BitConverter.SingleToInt32Bits(bf.ForceBody.Z));
        }

        return bits.ToArray();
    }

    int[] a = Run(out bool finiteA);
    Check("determinism: two fresh instances give bit-identical outputs for 3000 random steps", a.SequenceEqual(Run(out _)));
    Check("random abuse (inputs and imposed speeds that do not match the wheel state) never produces a non-finite output", finiteA);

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

// --- 5. the same DLL with different parameters behaves measurably differently (no recompilation) -------------------------------------
ScenarioContext Ctx(SimLiteParams? p = null, int hz = 50) => new()
{
    NewPlugin = () => p == null ? new SimLitePlugin() : new WithParams(p),
    Spec = spec,
    Config = Config(hz),
    Support = SupportMode.Suspension,
};

double Metric(ScenarioOutcome o, string name) => o.Metrics.Items.First(kv => kv.Key == name).Value ?? double.NaN;

{
    double t100 = Metric(Scenarios.Find("accel-0-100")!.Run(Ctx()), "timeTo100KmhS");
    var lowPower = new SimLiteParams { PeakTorqueNm = 150f };
    double t100Low = Metric(Scenarios.Find("accel-0-100")!.Run(Ctx(lowPower)), "timeTo100KmhS");
    Check("same DLL, PeakTorqueNm lowered: 0-100 km/h is more than 25 % slower", t100Low > 1.25 * t100, $"{t100} -> {t100Low}");
    double d = Metric(Scenarios.Find("brake-100-0-dry")!.Run(Ctx()), "stopDistanceM");
    var lowGrip = new SimLiteParams { Mu0 = 0.8f };
    double dLow = Metric(Scenarios.Find("brake-100-0-dry")!.Run(Ctx(lowGrip)), "stopDistanceM");
    Check("same DLL, Mu0 lowered: the dry stopping distance is more than 20 % longer", dLow > 1.2 * d, $"{d} -> {dLow}");
    double r = Metric(Scenarios.Find("constant-radius")!.Run(Ctx()), "meanRadiusM");
    double rOver = Metric(Scenarios.Find("constant-radius")!.Run(Ctx(new SimLiteParams { RearLatScale = 1.4f })), "meanRadiusM");
    Check("same DLL, a stiffer rear axle makes the car understeer more (larger radius at the same steer)", rOver > r + 1.0, $"{r} -> {rOver}");
}

// --- 6. wheel spin, assists, lock-up -----------------------------------------------------------------------------------------------
{
    // wheelspin on a slippery road: with traction control the driven wheels stay near the peak slip, without it they spin freely
    (double MaxRearSlip, double Dist) Launch(SimLiteParams p)
    {
        var tap = new TapPlugin(p);
        var s = new Session(tap, spec, Config(), SupportMode.Suspension, 0.6f, 0);
        s.Run("settle", 2.0, (_, st) => default);
        int start = tap.Snaps.Count;
        List<StepRecord> run = s.Run("run", 4.0, (_, st) => new DriverInput { Throttle = 1f });
        double maxSlip = 0;
        for (int i = start + 25; i < tap.Snaps.Count; i++)
        {
            maxSlip = Math.Max(maxSlip, Math.Max(tap.Snaps[i][2].SlipRatio, tap.Snaps[i][3].SlipRatio));
        }

        return (maxSlip, run[^1].S.Z - run[0].S.Z);
    }

    (double maxTc, double distTc) = Launch(new SimLiteParams());
    (double maxFree, double distFree) = Launch(new SimLiteParams { TcLevel = 0f });
    Check("traction assist: on a mu 0.6 road the driven wheels stay near the peak slip ratio with TC and spin freely without it", maxTc < 0.3 && maxFree > 1.0, $"with {maxTc:F2}, without {maxFree:F2}");
    Check("traction assist: the launch with TC covers more ground than the spinning one in 4 s", distTc > distFree, $"{distTc:F1} m vs {distFree:F1} m");

    // brake lock-up: the wheel spin is a state, so without ABS the front wheels lock and the stop is longer
    (double MinFrontSlip, double Distance) Brake(SimLiteParams p)
    {
        var tap = new TapPlugin(p);
        var s = new Session(tap, spec, Config(), SupportMode.Suspension, 1f, 100.0 / 3.6);
        s.Run("settle", 3.0, (_, st) => new DriverInput { Throttle = (float)Math.Clamp(0.5 * (100.0 / 3.6 - st.Vz), 0, 1), Brake = (float)Math.Clamp(-0.5 * (100.0 / 3.6 - st.Vz), 0, 1) });
        int start = tap.Snaps.Count;
        List<StepRecord> run = s.Run("run", 20.0, (_, st) => new DriverInput { Brake = 1f }, rec => rec.S.Speed < 0.1);
        double minSlip = 0;
        for (int i = start; i < tap.Snaps.Count - 15; i++)
        {
            minSlip = Math.Min(minSlip, tap.Snaps[i][0].SlipRatio);
        }

        return (minSlip, Math.Sqrt(Math.Pow(run[^1].S.X - run[0].S.X, 2) + Math.Pow(run[^1].S.Z - run[0].S.Z, 2)));
    }

    (double minAbs, double distAbs) = Brake(new SimLiteParams());
    (double minLock, double distLock) = Brake(new SimLiteParams { AbsLevel = 0f });
    Check("ABS-lite: the front wheels stay near the peak slip ratio under full braking, without it they lock (slip ratio -1)", minAbs > -0.3 && minLock < -0.95, $"with {minAbs:F2}, without {minLock:F2}");
    Check("ABS-lite: the locked stop is longer than the assisted one", distLock > distAbs + 2.0, $"{distAbs:F1} m vs {distLock:F1} m");

    // handbrake: the rear wheels lock, the fronts keep rolling
    {
        var tap = new TapPlugin(new SimLiteParams());
        var s = new Session(tap, spec, Config(), SupportMode.Suspension, 1f, 20);
        s.Run("settle", 3.0, (_, st) => new DriverInput { Throttle = (float)Math.Clamp(0.5 * (20 - st.Vz), 0, 1) });
        int start = tap.Snaps.Count;
        s.Run("hand", 0.5, (_, st) => new DriverInput { Handbrake = 1f });
        WheelForce[] last = tap.Snaps[^1];
        Check("handbrake locks the rear wheels (slip ratio -1) and not the fronts", last[2].SlipRatio < -0.95f && last[3].SlipRatio < -0.95f && last[0].SlipRatio > -0.2f, $"rear {last[2].SlipRatio:F2}, front {last[0].SlipRatio:F2}");
        Check("the reported wheel spin is the integrated state (rear locked at zero, front near rolling speed)", MathF.Abs(last[2].SpinRateRadS) < 0.1f && last[0].SpinRateRadS > 30f, $"rear {last[2].SpinRateRadS:F1}, front {last[0].SpinRateRadS:F1}");
        Check("handbrake test produced steps", tap.Snaps.Count > start);
    }

    // 50 and 100 Hz give the same car; low sample rates are still finite and plausible
    ScenarioOutcome At(string scenario, int hz) => Scenarios.Find(scenario)!.Run(Ctx(null, hz));
    double Near(string scenario, string metric, int hz) => Metric(At(scenario, hz), metric);
    double a50 = Near("accel-0-100", "timeTo100KmhS", 50), a100 = Near("accel-0-100", "timeTo100KmhS", 100);
    double b50 = Near("brake-100-0-dry", "stopDistanceM", 50), b100 = Near("brake-100-0-dry", "stopDistanceM", 100);
    double c50 = Near("constant-radius", "meanRadiusM", 50), c100 = Near("constant-radius", "meanRadiusM", 100);
    Check("50 and 100 Hz agree: 0-100 within 3 %, stop distance within 3 %, radius within 1 %", Math.Abs(a50 / a100 - 1) < 0.03 && Math.Abs(b50 / b100 - 1) < 0.03 && Math.Abs(c50 / c100 - 1) < 0.01, $"{a50:F2}/{a100:F2} {b50:F1}/{b100:F1} {c50:F1}/{c100:F1}");
    foreach (int hz in new[] { 25, 20 })
    {
        double ta = Near("accel-0-100", "timeTo100KmhS", hz), sb = Near("brake-100-0-dry", "stopDistanceM", hz), rr = Near("constant-radius", "meanRadiusM", hz);
        Check($"low sample rate {hz} Hz: acceleration, braking and cornering stay finite and within 15 % of the 50 Hz result", double.IsFinite(ta) && double.IsFinite(sb) && double.IsFinite(rr)
            && Math.Abs(ta / a50 - 1) < 0.15 && Math.Abs(sb / b50 - 1) < 0.15 && Math.Abs(rr / c50 - 1) < 0.15, $"{ta:F2} {sb:F1} {rr:F1}");
    }
}

// --- 7. the shipped limits (written before this plugin existed) hold at 50 and 100 Hz, with the determinism check --------------------------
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

    Check("harness on the sim-lite DLL: every scenario passes at 50 and 100 Hz (strict: no skips, no expected failures), exit 0", exit == 0, "exit=" + exit);
}

// --- 8. RG-077: throttle that comes in after a throttle-free reset on a slope must move the car ---------------------------------------
{
    // A slope is the flat fixture ground in a rotated world: gravity tilted by the side (roll) and longitudinal (pitch, positive = nose uphill) slope.
    // Zero speed, no pedals for `delay` seconds (the car settles and rolls back downhill), then full throttle; the report is how far the car got in 3 s.
    // Before the fix an uphill car stayed in a creeping balance with gravity (rear force ~0.3 kN instead of ~3.4 kN) and moved ~0.15 m.
    (double Dist, double Unused) Launch(double sideSlope, double longSlope, double delay)
    {
        PhysicsConfig cfg = Config();
        float g = 9.81f;
        float gx = -g * (float)Math.Sin(Math.Atan(sideSlope));
        float gz = -g * (float)Math.Sin(Math.Atan(longSlope));
        cfg.Gravity = new Vec3(gx, -MathF.Sqrt(g * g - gx * gx - gz * gz), gz);
        var s = new Session(new WithParams(new SimLiteParams()), spec, cfg, SupportMode.Suspension, 1f, 0);
        s.Run("settle", delay, (_, st) => default);
        List<StepRecord> run = s.Run("run", 3.0, (_, st) => new DriverInput { Throttle = 1f });
        return (Math.Sqrt(Math.Pow(run[^1].S.X - run[0].S.X, 2) + Math.Pow(run[^1].S.Z - run[0].S.Z, 2)), 0);
    }

    foreach (double side in new[] { 0.0, 0.03, 0.05 })
    {
        foreach (double lng in new[] { -0.05, 0.0, 0.02, 0.03, 0.05 })
        {
            foreach (double delay in new[] { 0.0, 0.25, 0.5, 1.0 })
            {
                (double dist, _) = Launch(side, lng, delay);
                Check($"RG-077 repro: side slope {side:F2}, nose-uphill slope {lng:F2}, throttle after {delay:F2} s: the car moves more than 8 m in 3 s", dist > 8.0, $"{dist:F2} m");
            }
        }
    }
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

// Initializes the plugin with fixed parameters (the harness calls the two-argument Initialize).
internal class WithParams : IPhysicsPlugin
{
    private readonly SimLitePlugin _inner = new();
    private readonly SimLiteParams _parameters;

    public WithParams(SimLiteParams parameters) => _parameters = parameters;

    public PhysicsPluginInfo Info => _inner.Info;

    public void Initialize(PhysicsConfig config, VehicleSpec spec) => _inner.Initialize(config, spec, _parameters);

    public void Reset(in VehicleState initial) => _inner.Reset(in initial);

    public virtual void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts, ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry) =>
        _inner.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
}

// Same, and records the per-wheel output of every step.
internal sealed class TapPlugin : WithParams
{
    public TapPlugin(SimLiteParams parameters)
        : base(parameters)
    {
    }

    public List<WheelForce[]> Snaps { get; } = new();

    public override void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts, ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
    {
        base.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
        Snaps.Add(wheelForces.ToArray());
    }
}
