using NightRacer.Physics;
using NightRacer.Physics.Harness;
using NightRacer.Physics.Plugins.CarbonDrift;
using ArcadeU2 = NightRacer.Physics.Plugins.ArcadeU2;

// Dependency-free tests of the carbon-drift plugin (RG-029): exit code 0 = all passed, 1 = a check failed.
// `--write-defaults <path>` writes the canonical handling.default.json from the compiled defaults and exits.
// `--ab` prints the A/B table (carbon-drift vs arcade-u2) and exits.
string repoRoot = FindRepoRoot();
string testDir = Path.Combine(repoRoot, "tests", "NightRacer.Physics.Plugins.CarbonDrift.Tests");
string handlingDefaultPath = Path.Combine(repoRoot, "src", "NightRacer.Physics.Plugins.CarbonDrift", "handling.default.json");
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
VehicleSpec spec = Inputs.LoadVehicle(vehiclePath);
string dllPath = typeof(CarbonDriftPlugin).Assembly.Location;
string tmp = Path.Combine(AppContext.BaseDirectory, "carbon-test-out");
try { Directory.Delete(tmp, true); } catch (DirectoryNotFoundException) { }
Directory.CreateDirectory(tmp);

PhysicsConfig Config(int hz = 50) => new() { FixedDt = (float)(1.0 / hz) };

// --- harness-independent helpers ----------------------------------------------------------------------------------------------------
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

CarbonDriftPlugin NewPlugin(HandlingProfile? profile = null)
{
    var p = new CarbonDriftPlugin();
    if (profile == null)
    {
        p.Initialize(Config(), spec);
    }
    else
    {
        p.Initialize(Config(), spec, profile);
    }

    p.Reset(new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(0f, 0f, 20f) });
    return p;
}

// one step with an imposed body velocity / yaw rate (no dynamics): enough to test the force directions and the steering assist
void Drive(CarbonDriftPlugin p, DriverInput input, Vec3 v, float yawRate, out WheelForce[] wf, out VehicleForces forces, int steps = 1)
{
    var state = new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = v, AngularVelocityBody = new Vec3(0f, yawRate, 0f) };
    wf = new WheelForce[spec.Wheels.Length];
    forces = default;
    VehicleTelemetry tel = default;
    for (int i = 0; i < steps; i++)
    {
        p.Step(0.02f, in input, in state, FlatContacts(), ref forces, wf, ref tel);
    }
}

float FrontSteer(WheelForce[] wf)
{
    for (int i = 0; i < wf.Length; i++)
    {
        if (spec.Wheels[i].Steered) return wf[i].SteerAngleRad;
    }

    return float.NaN;
}

float AxleLateral(WheelForce[] wf, bool front)
{
    float sum = 0f;
    for (int i = 0; i < wf.Length; i++)
    {
        if ((spec.Wheels[i].AttachmentBody.Z > 0f) == front) sum += MathF.Abs(wf[i].ForceBody.X);
    }

    return sum;
}

// --- 1. plugin identity -----------------------------------------------------------------------------------------------------------
{
    var info = new CarbonDriftPlugin().Info;
    Check("plugin is named carbon-drift, API 1.1, provides gearbox telemetry, body forces and boost", info.Name == "carbon-drift" && info.RequiredApi.Major == 1 && info.RequiredApi.Minor == 1
        && info.Provides.HasFlag(PhysicsCapabilities.Boost) && info.Provides.HasFlag(PhysicsCapabilities.GearboxTelemetry) && info.Provides.HasFlag(PhysicsCapabilities.BodyForces) && info.Provides.HasFlag(PhysicsCapabilities.FixedStep100Hz));
    Check("plugin references the SDK only (no engine assembly, no other plugin)", typeof(CarbonDriftPlugin).Assembly.GetReferencedAssemblies().All(a => a.Name == "netstandard" || a.Name!.StartsWith("NightRacer.Physics.Sdk") || a.Name.StartsWith("System")));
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

    bool ok = HandlingProfile.TryParse("{ \"schemaVersion\": 1, \"assist\": { \"countersteerStrength\": 0 }, \"tyres\": { \"rearSlideRatio\": 0.5 } }", out HandlingProfile? partial, out err);
    Check("a partial file keeps all other defaults (countersteer 0 = off is valid)", ok && partial!.CountersteerStrength == 0f && partial.RearSlideRatio == 0.5f && partial.TyreMu == HandlingProfile.Default().TyreMu, err);

    (string Json, string Why)[] bad =
    {
        ("{ \"engine\": { \"peakTorqueNm\": 300 } }", "schemaVersion"),
        ("{ \"schemaVersion\": 2 }", "schemaVersion"),
        ("{ \"schemaVersion\": 1, \"engine\": { \"peakTorqueNm\": 300, } }", "invalid JSON"),
        ("{ \"schemaVersion\": 1, \"tyres\": { \"rearSlideRatio\": 0.5, \"rearSlideRatio\": 0.6 } }", "duplicate"),
        ("{ \"schemaVersion\": 1, \"tyres\": { \"rearSlideRatio\": \"loose\" } }", "tyres.rearSlideRatio"),
        ("{ \"schemaVersion\": 1, \"tyres\": { \"rearSlideRatio\": 1.5 } }", "tyres.rearSlideRatio"),
        ("{ \"schemaVersion\": 1, \"tyres\": { \"peakSlipDeg\": 9 } }", "unknown value"),
        ("{ \"schemaVersion\": 1, \"assist\": { \"countersteerStrength\": -1 } }", "assist.countersteerStrength"),
        ("{ \"schemaVersion\": 1, \"assist\": { \"countersteerStartDeg\": 20, \"countersteerMaxDeg\": 10 } }", "countersteerMaxDeg"),
        ("{ \"schemaVersion\": 1, \"drift\": { \"transitionStartMps\": 30, \"transitionEndMps\": 20 } }", "transitionEndMps"),
        ("{ \"schemaVersion\": 1, \"stability\": { \"yawDampDriftPerS\": 99 } }", "stability.yawDampDriftPerS"),
        ("{ \"schemaVersion\": 1, \"turbo\": { } }", "unknown section"),
        ("{ \"schemaVersion\": 1, \"transmission\": { \"gearRatios\": [1.0, 2.0] } }", "strictly decreasing"),
        ("[1, 2]", "object"),
        ("", "invalid JSON"),
    };
    foreach ((string json, string why) in bad)
    {
        bool rejected = !HandlingProfile.TryParse(json, out HandlingProfile? none, out string reason);
        Check("invalid handling rejected with a reason: " + why, rejected && none == null && reason.Contains(why, StringComparison.OrdinalIgnoreCase), reason);
    }

    // the environment-variable carrier and the fallback: a malformed file never crashes Initialize, the defaults are used and the reason is reported
    string good = Path.Combine(tmp, "good.json");
    string broken = Path.Combine(tmp, "broken.json");
    string garbage = Path.Combine(tmp, "garbage.json");
    File.WriteAllText(good, "{ \"schemaVersion\": 1, \"name\": \"t\", \"assist\": { \"countersteerStrength\": 1.2 } }");
    File.WriteAllText(broken, "{ \"schemaVersion\": 1, \"tyres\": { \"mu\": 99 } }");
    File.WriteAllText(garbage, "\u0000\u0001 not json {{{");
    try
    {
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, good);
        var pg = NewPlugin();
        Check("env override is loaded", pg.HandlingSource == good && pg.HandlingError == "" && pg.Handling.CountersteerStrength == 1.2f);
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, broken);
        var pb = NewPlugin();
        Check("out-of-range override: defaults are used and the reason is reported", pb.HandlingSource == HandlingLoader.DefaultsSource && pb.HandlingError.Contains("tyres.mu") && pb.Handling.SameValues(HandlingProfile.Default()), pb.HandlingError);
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, garbage);
        var pj = NewPlugin();
        Check("malformed (non-JSON) override: defaults are used, the reason is reported, no exception", pj.HandlingSource == HandlingLoader.DefaultsSource && pj.HandlingError.Contains("invalid JSON") && pj.Handling.SameValues(HandlingProfile.Default()), pj.HandlingError);
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, Path.Combine(tmp, "missing.json"));
        var pm = NewPlugin();
        Check("missing override file: defaults are used and the reason is reported", pm.HandlingSource == HandlingLoader.DefaultsSource && pm.HandlingError.Length > 0, pm.HandlingError);
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, null);
        var pd = NewPlugin();
        Check("no override: compiled defaults, no error", pd.HandlingSource == HandlingLoader.DefaultsSource && pd.HandlingError == "");
        // an arcade-u2 handling file (old key tyres.peakSlipDeg) is rejected as a whole: the two plugins have different tyre keys
        string arcadeFile = Path.Combine(repoRoot, "src", "NightRacer.Physics.Plugins.ArcadeU2", "handling.default.json");
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, arcadeFile);
        var pa = NewPlugin();
        Check("an arcade-u2 handling file is rejected with a reason (own schema), defaults in use", pa.HandlingSource == HandlingLoader.DefaultsSource && pa.HandlingError.Contains("unknown value"), pa.HandlingError);
    }
    finally
    {
        Environment.SetEnvironmentVariable(HandlingLoader.EnvVar, null);
    }
}

// --- 3. the handling model: what each parameter group does -------------------------------------------------------------------------
{
    HandlingProfile def = HandlingProfile.Default();

    // countersteer assist: the front wheels turn toward the direction of travel when the car slides, and 0 switches it off
    // v = 22 m/s forward, 12 m/s to the right -> side-slip ~28 deg (travel direction right of the nose)
    var slide = new Vec3(12f, 0f, 22f);
    Drive(NewPlugin(), default, slide, 0f, out WheelForce[] wfOn, out _);
    HandlingProfile off = def.Clone();
    off.CountersteerStrength = 0f;
    Drive(NewPlugin(off), default, slide, 0f, out WheelForce[] wfOff, out _);
    Check("countersteer assist: with strength 0 and no driver input the wheels stay straight", MathF.Abs(FrontSteer(wfOff)) < 1e-6f, FrontSteer(wfOff).ToString());
    Check("countersteer assist: sliding to the right with no input steers the front wheels to the right (toward travel)", FrontSteer(wfOn) > 0.1f, FrontSteer(wfOn).ToString());
    Drive(NewPlugin(), default, new Vec3(-12f, 0f, 22f), 0f, out WheelForce[] wfL, out _);
    Check("countersteer assist: mirrored slide gives the mirrored steering angle", MathF.Abs(FrontSteer(wfL) + FrontSteer(wfOn)) < 1e-5f, $"{FrontSteer(wfL)} {FrontSteer(wfOn)}");
    Check("countersteer assist: limited to assist.countersteerMaxDeg of wheel angle", FrontSteer(wfOn) <= def.CountersteerMaxDeg * MathF.PI / 180f + 1e-4f, FrontSteer(wfOn).ToString());
    Drive(NewPlugin(), default, new Vec3(1.0f, 0f, 22f), 0f, out WheelForce[] wfSmall, out _);
    Check("countersteer assist: a side-slip below assist.countersteerStartDeg (2.6 deg) adds nothing", MathF.Abs(FrontSteer(wfSmall)) < 1e-6f, FrontSteer(wfSmall).ToString());
    Drive(NewPlugin(), default, new Vec3(1.5f, 0f, 3f), 0f, out WheelForce[] wfSlow, out _);
    Check("countersteer assist: not active below assist.countersteerMinSpeedMps", MathF.Abs(FrontSteer(wfSlow)) < 1e-6f, FrontSteer(wfSlow).ToString());

    // speed transition: the rear axle is as strong as the front in grip mode (same curve) and weaker, with the throttle on, in drift mode
    float RearToFront(float speed, float throttle)
    {
        HandlingProfile prof = def.Clone();
        prof.CountersteerStrength = 0f;
        // same sideslip angle (14 deg) at every speed so that only the curves differ
        var v = new Vec3(speed * MathF.Tan(14f * MathF.PI / 180f), 0f, speed);
        Drive(NewPlugin(prof), new DriverInput { Throttle = throttle }, v, 0f, out WheelForce[] wf, out _, 40);
        return AxleLateral(wf, false) / AxleLateral(wf, true);
    }

    float gripRatio = RearToFront(5f, 0f), driftRatio = RearToFront(30f, 0f), driftPower = RearToFront(30f, 1f);
    Check("grip -> drift transition: below the transition the rear axle gives about the same lateral force as the front", MathF.Abs(gripRatio - def.RearGrip / def.FrontGrip) < 0.1f, gripRatio.ToString());
    Check("grip -> drift transition: above it the rear gives clearly less lateral force at the same slip angle", driftRatio < gripRatio * 0.92f, $"{driftRatio} vs {gripRatio}");
    Check("power oversteer: full throttle takes rear lateral force away in drift mode", driftPower < driftRatio * 0.95f, $"{driftPower} vs {driftRatio}");
    HandlingProfile noPower = def.Clone();
    noPower.PowerOversteerLoss = 0f;
    noPower.CountersteerStrength = 0f;
    Drive(NewPlugin(noPower), new DriverInput { Throttle = 1f }, new Vec3(5f * MathF.Tan(14f * MathF.PI / 180f), 0f, 5f), 0f, out WheelForce[] wfNp, out _, 40);
    Check("power oversteer: no effect in grip mode (same rear/front ratio with the loss set to 0)", MathF.Abs(RearToFront(5f, 1f) - AxleLateral(wfNp, false) / AxleLateral(wfNp, true)) < 0.01f);

    // yaw damping: the damping torque is strong in grip mode and weak in drift mode for the same excess yaw rate
    float Torque(float speed)
    {
        Drive(NewPlugin(), default, new Vec3(0f, 0f, speed), 1.0f, out _, out VehicleForces f);
        return f.TorqueBody.Y;
    }

    float tGrip = Torque(5f), tDrift = Torque(30f);
    Check("yaw damping: opposes the yaw rate", tGrip < 0f && tDrift < 0f, $"{tGrip} {tDrift}");
    Check("yaw damping: weaker in drift mode (yawDampDriftPerS < yawDampPerS)", MathF.Abs(tDrift) < MathF.Abs(tGrip), $"{tDrift} vs {tGrip}");
}

// --- 4. determinism and allocation --------------------------------------------------------------------------------------------------
{
    uint s = 12345;
    uint Rnd() { s = s * 1664525u + 1013904223u; return s >> 8; }
    var inputs = new List<(DriverInput In, float Vz, float Vx)>();
    for (int i = 0; i < 3000; i++)
    {
        inputs.Add((new DriverInput { Throttle = (Rnd() % 100) / 100f, Brake = (Rnd() % 50) / 100f, Steer = ((int)(Rnd() % 200) - 100) / 100f, Handbrake = (Rnd() % 10) / 10f },
            (Rnd() % 4000) / 100f - 5f, ((int)(Rnd() % 2000) - 1000) / 100f));
    }

    int[] Run()
    {
        var p = NewPlugin();
        var bits = new List<int>();
        foreach ((DriverInput di, float vz, float vx) in inputs)
        {
            Drive(p, di, new Vec3(vx, 0f, vz), 0.3f, out WheelForce[] wf, out VehicleForces bf);
            foreach (WheelForce w in wf)
            {
                bits.Add(BitConverter.SingleToInt32Bits(w.ForceBody.X) ^ BitConverter.SingleToInt32Bits(w.ForceBody.Y) ^ BitConverter.SingleToInt32Bits(w.ForceBody.Z) ^ BitConverter.SingleToInt32Bits(w.SteerAngleRad));
            }

            bits.Add(BitConverter.SingleToInt32Bits(bf.TorqueBody.Y) ^ BitConverter.SingleToInt32Bits(bf.ForceBody.Z));
        }

        return bits.ToArray();
    }

    Check("determinism: two fresh instances give bit-identical outputs for 3000 random steps", Run().SequenceEqual(Run()));

    var pa = NewPlugin();
    WheelContact[] contacts = FlatContacts();
    var state = new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(4f, 0f, 22f), AngularVelocityBody = new Vec3(0f, 0.5f, 0f) };
    var forces = default(VehicleForces);
    var tel = default(VehicleTelemetry);
    var wfa = new WheelForce[spec.Wheels.Length];
    var di2 = new DriverInput { Throttle = 0.7f, Brake = 0.1f, Steer = 0.3f, Handbrake = 0.2f };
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

// --- 5. scripted A/B against arcade-u2 (same fixture, same scenario, same inputs) -------------------------------------------------------
const double Kmh80 = 80.0 / 3.6;
const double Rad2Deg = 180.0 / Math.PI;

ScenarioContext Ctx(Func<IPhysicsPlugin> make, int hz = 50) => new() { NewPlugin = make, Spec = spec, Config = Config(hz), Support = SupportMode.Suspension };
Func<IPhysicsPlugin> Carbon(HandlingProfile? profile = null) => () => new ProfiledCarbon(profile);
Func<IPhysicsPlugin> Arcade() => () => new ArcadeU2.ArcadeU2Plugin();
double Slip(StateSample s) => s.Speed < 1.0 ? 0 : Math.Atan2(s.Vx, s.Vz) * Rad2Deg;

// Step steer: 80 km/h, steer 0.25 held for 4 s. Metrics: peak/steady body side-slip, peak/steady yaw rate, speed lost.
Dictionary<string, double> StepSteer(Func<IPhysicsPlugin> make, int hz = 50)
{
    Session s = Ctx(make, hz).NewSession(1f, Kmh80);
    s.Run("settle", 3.0, (_, st) => Hold(Kmh80, st));
    List<StepRecord> r = s.Run("steer", 4.0, (_, st) => Hold(Kmh80, st, 0.25f));
    List<StepRecord> tail = r.Skip(r.Count * 3 / 4).ToList();
    return new Dictionary<string, double>
    {
        ["stepSteer.peakSideslipDeg"] = r.Max(x => Math.Abs(Slip(x.S))),
        ["stepSteer.steadySideslipDeg"] = tail.Average(x => Math.Abs(Slip(x.S))),
        ["stepSteer.peakYawRateRadS"] = r.Max(x => Math.Abs(x.S.Wy)),
        ["stepSteer.steadyYawRateRadS"] = tail.Average(x => Math.Abs(x.S.Wy)),
        ["stepSteer.speedLossMps"] = Kmh80 - r.Min(x => x.S.Speed),
    };
}

// Drift entry: 80 km/h, steer 0.8 + full throttle for 1 s (the harness' drift-recovery inputs on dry asphalt), then the driver lets go (steer 0, throttle 0).
// Metrics: peak side-slip, peak yaw rate, total rotation, recovery time after the release (side-slip < 3 deg and |yaw| < 0.1 rad/s for 0.5 s).
Dictionary<string, double> DriftEntry(Func<IPhysicsPlugin> make, int hz = 50)
{
    Session s = Ctx(make, hz).NewSession(1f, Kmh80);
    s.Run("settle", 3.0, (_, st) => Hold(Kmh80, st));
    List<StepRecord> provoke = s.Run("provoke", 1.0, (_, st) => new DriverInput { Throttle = 1f, Steer = 0.8f });
    List<StepRecord> release = s.Run("release", 8.0, (_, st) => default);
    var all = new List<StepRecord>(provoke);
    all.AddRange(release);
    double rotation = 0, peakRotation = 0;
    foreach (StepRecord x in all)
    {
        rotation += x.S.Wy * s.Dt;
        peakRotation = Math.Max(peakRotation, Math.Abs(rotation));
    }

    double recovery = double.NaN;
    double? windowStart = null;
    double t0 = release[0].S.Time;
    foreach (StepRecord x in release)
    {
        bool calm = Math.Abs(Slip(x.S)) < 3.0 && Math.Abs(x.S.Wy) < 0.1;
        if (!calm) { windowStart = null; continue; }
        windowStart ??= x.S.Time;
        if (x.S.Time - windowStart.Value >= 0.5) { recovery = windowStart.Value - t0; break; }
    }

    return new Dictionary<string, double>
    {
        ["driftEntry.peakSideslipDeg"] = all.Max(x => Math.Abs(Slip(x.S))),
        ["driftEntry.peakYawRateRadS"] = all.Max(x => Math.Abs(x.S.Wy)),
        ["driftEntry.peakRotationDeg"] = peakRotation * Rad2Deg,
        ["driftEntry.recoveryTimeS"] = recovery,
        ["driftEntry.speedAfterReleaseMps"] = release[0].S.Speed,
    };
}

// Hold a drift: after the entry a simple driver model (the same for both plugins) tries to keep the side-slip at 20 deg with a fixed
// throttle and a proportional steer on the side-slip error (gain 0 = hands off, 0.012 = gentle, 0.03 = active). Metric: seconds in 12..45 deg side-slip out of 6 s, and the mean absolute side-slip.
Dictionary<string, double> HoldDrift(Func<IPhysicsPlugin> make, string tag, double gain, double throttle, int hz = 50)
{
    Session s = Ctx(make, hz).NewSession(1f, Kmh80);
    s.Run("settle", 3.0, (_, st) => Hold(Kmh80, st));
    s.Run("entry", 0.8, (_, st) => new DriverInput { Throttle = 1f, Steer = 0.8f });
    List<StepRecord> hold = s.Run("hold", 6.0, (_, st) =>
    {
        double beta = Slip(st);                  // + = travelling to the right of the nose
        double target = 20.0;
        double steer = Math.Clamp((beta - target) * gain, -1.0, 1.0);   // steer toward travel when the slide is too big, away when too small
        return new DriverInput { Throttle = (float)throttle, Steer = (float)steer };
    });
    double inBand = hold.Count(x => Math.Abs(Slip(x.S)) is >= 12.0 and <= 45.0) * s.Dt;
    return new Dictionary<string, double>
    {
        ["hold" + tag + ".secondsInBand"] = inBand,
        ["hold" + tag + ".meanSideslipDeg"] = hold.Average(x => Math.Abs(Slip(x.S))),
        ["hold" + tag + ".endSpeedMps"] = hold[^1].S.Speed,
    };
}

DriverInput Hold(double speed, StateSample st, float steer = 0f)
{
    double err = speed - st.Vz;
    return new DriverInput { Throttle = (float)Math.Clamp(err * 0.5 + 0.1, 0, 1), Brake = (float)Math.Clamp(-err * 0.5, 0, 1), Steer = steer };
}

Dictionary<string, double> All(Func<IPhysicsPlugin> make, int hz = 50)
{
    var d = StepSteer(make, hz);
    foreach (var kv in DriftEntry(make, hz)) d[kv.Key] = kv.Value;
    foreach (var kv in HoldDrift(make, "Lazy", 0.0, 0.7, hz)) d[kv.Key] = kv.Value;
    foreach (var kv in HoldDrift(make, "Gentle", 0.012, 0.85, hz)) d[kv.Key] = kv.Value;
    foreach (var kv in HoldDrift(make, "Active", 0.03, 0.85, hz)) d[kv.Key] = kv.Value;
    return d;
}

{
    HandlingProfile noAssist = HandlingProfile.Default();
    noAssist.CountersteerStrength = 0f;
    var a = All(Arcade());
    var c = All(Carbon());
    var cn = All(Carbon(noAssist));
    var c100 = All(Carbon(), 100);
    var a100 = All(Arcade(), 100);
    Console.WriteLine();
    Console.WriteLine("A/B table (80 km/h, reference car, dry asphalt, 50 Hz)");
    Console.WriteLine($"{"metric",-34}{"arcade-u2",12}{"carbon-drift",14}{"carbon assist 0",17}{"carbon 100Hz",14}{"arcade 100Hz",14}");
    foreach (string k in a.Keys)
    {
        Console.WriteLine($"{k,-34}{a[k],12:0.###}{c[k],14:0.###}{cn[k],17:0.###}{c100[k],14:0.###}{a100[k],14:0.###}");
    }

    Console.WriteLine();
    if (args.Length == 1 && args[0] == "--ab") return 0;

    Check("A/B finite: every metric is finite for both plugins at 50 and 100 Hz", a.Values.Concat(c.Values).Concat(c100.Values).Concat(a100.Values).All(double.IsFinite));

    // the drive character is clearly different: side-slip in a corner, in a drift entry, rotation, recovery time and how long a drift can be held
    Check("A/B: step steer at 80 km/h: carbon-drift settles at a clearly larger body side-slip than arcade-u2 (>= 3x)", c["stepSteer.steadySideslipDeg"] >= 3.0 * a["stepSteer.steadySideslipDeg"], $"{c["stepSteer.steadySideslipDeg"]:0.##} vs {a["stepSteer.steadySideslipDeg"]:0.##} deg");
    Check("A/B: drift entry: carbon-drift reaches a clearly larger peak side-slip (>= 1.5x and >= 15 deg)", c["driftEntry.peakSideslipDeg"] >= 1.5 * a["driftEntry.peakSideslipDeg"] && c["driftEntry.peakSideslipDeg"] >= 15.0, $"{c["driftEntry.peakSideslipDeg"]:0.##} vs {a["driftEntry.peakSideslipDeg"]:0.##} deg");
    Check("A/B: drift entry: the car rotates clearly further (peak yaw rotation >= 2x)", c["driftEntry.peakRotationDeg"] >= 2.0 * a["driftEntry.peakRotationDeg"], $"{c["driftEntry.peakRotationDeg"]:0.##} vs {a["driftEntry.peakRotationDeg"]:0.##} deg");
    Check("A/B: drift entry: the recovery after the release takes clearly longer (>= 1.3x) but it still happens (finite, <= 6 s)", double.IsFinite(c["driftEntry.recoveryTimeS"]) && c["driftEntry.recoveryTimeS"] <= 6.0 && c["driftEntry.recoveryTimeS"] >= 1.3 * a["driftEntry.recoveryTimeS"], $"{c["driftEntry.recoveryTimeS"]:0.##} vs {a["driftEntry.recoveryTimeS"]:0.##} s");
    Check("A/B: hold a drift: with the same driver model carbon-drift stays in the drift band (12..45 deg) at least 2.5 s of 6 s, arcade-u2 never gets there", c["holdActive.secondsInBand"] >= 2.5 && c["holdActive.secondsInBand"] >= a["holdActive.secondsInBand"] + 2.0, $"{c["holdActive.secondsInBand"]:0.##} vs {a["holdActive.secondsInBand"]:0.##} s");
    Check("A/B: the countersteer assist works: it cuts the step-steer side-slip by at least 20 % against strength 0", c["stepSteer.steadySideslipDeg"] <= 0.8 * cn["stepSteer.steadySideslipDeg"], $"{c["stepSteer.steadySideslipDeg"]:0.##} vs {cn["stepSteer.steadySideslipDeg"]:0.##} deg");
    Check("A/B: carbon-drift drift entry changes at most 25 % between 50 and 100 Hz (peak side-slip)", Math.Abs(c100["driftEntry.peakSideslipDeg"] - c["driftEntry.peakSideslipDeg"]) <= 0.25 * c["driftEntry.peakSideslipDeg"], $"{c100["driftEntry.peakSideslipDeg"]:0.##} vs {c["driftEntry.peakSideslipDeg"]:0.##}");
}

// --- 6. harness: every scenario of the reference set at 50 and 100 Hz with the determinism check ---------------------------------------
{
    string limits = Path.Combine(testDir, "limits.carbon-drift.json");
    string outDir = Path.Combine(tmp, "limits-run");
    int exit;
    try
    {
        var o = Runner.ParseArgs(new[] { "--plugin", dllPath, "--vehicle", vehiclePath, "--limits", limits, "--out", outDir, "--hz", "50,100", "--determinism", "--strict" });
        exit = Runner.Execute(o, TextWriter.Null, TextWriter.Null);
    }
    catch (RefusedInputException ex)
    {
        Console.WriteLine("refused: " + ex.Message);
        exit = Runner.ExitRefused;
    }

    string? keep = Environment.GetEnvironmentVariable("CARBON_TEST_KEEP");
    if (!string.IsNullOrEmpty(keep) && Directory.Exists(outDir))
    {
        Directory.CreateDirectory(keep);
        foreach (string f in Directory.GetFiles(outDir, "summary.json", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(keep, "summary.json"), true);
    }

    Check("harness on the carbon-drift DLL: every scenario passes at 50 and 100 Hz (strict: no skips, no expected failures, deterministic), exit 0", exit == 0, "exit=" + exit);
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

/// <summary>The plugin with an explicit handling profile (the scenarios construct plugins through Session, which calls Initialize(config, spec)).</summary>
internal sealed class ProfiledCarbon : IPhysicsPlugin
{
    private readonly CarbonDriftPlugin _inner = new();
    private readonly HandlingProfile? _profile;

    public ProfiledCarbon(HandlingProfile? profile) => _profile = profile;

    public PhysicsPluginInfo Info => _inner.Info;

    public void Initialize(PhysicsConfig config, VehicleSpec spec)
    {
        if (_profile == null) _inner.Initialize(config, spec);
        else _inner.Initialize(config, spec, _profile);
    }

    public void Reset(in VehicleState initial) => _inner.Reset(in initial);

    public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts, ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry) =>
        _inner.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
}
