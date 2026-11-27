namespace NightRacer.Physics.Harness;

public sealed class ScenarioContext
{
    public required Func<IPhysicsPlugin> NewPlugin { get; init; }

    public required VehicleSpec Spec { get; init; }

    /// <summary>Config with FixedDt already set for this run's rate.</summary>
    public required PhysicsConfig Config { get; init; }

    public required SupportMode Support { get; init; }

    public Session NewSession(float frictionScale, double initialSpeedMps) =>
        new(NewPlugin(), Spec, Config, Support, frictionScale, initialSpeedMps);
}

public sealed class MetricSet
{
    public List<KeyValuePair<string, double?>> Items { get; } = new();

    /// <summary>NaN and infinity are stored as null (undefined): JSON has no representation for them.</summary>
    public void Add(string name, double? value) =>
        Items.Add(new KeyValuePair<string, double?>(name, value.HasValue && double.IsFinite(value.Value) ? value : null));
}

public sealed record CodeCheck(string Name, bool Pass, string Detail);

public sealed class ScenarioOutcome
{
    public required Session Session { get; init; }

    public MetricSet Metrics { get; } = new();

    /// <summary>Pass/fail conditions that the scenario code itself asserts (independent of the limits file).</summary>
    public List<CodeCheck> Checks { get; } = new();
}

public sealed record ScenarioDef(string Name, string Description, PhysicsCapabilities Needs, bool RequireCleanRun, Func<ScenarioContext, ScenarioOutcome> Run);

/// <summary>
/// Reference scenarios. All start from a settle phase (zero compression, 3 s) so that the measured phase begins at steady ride height.
/// Driver models are deterministic functions of the sampled state (no randomness; the seed lives in PhysicsConfig for the plugin).
/// </summary>
public static class Scenarios
{
    public const double Kmh100 = 100.0 / 3.6;
    private const double Rad2Deg = 180.0 / Math.PI;

    public static readonly ScenarioDef[] All =
    {
        new("accel-0-100", "Full throttle from standstill to 100 km/h (30 s timeout).", PhysicsCapabilities.None, true, Accel),
        new("brake-100-0-dry", "Brake 100 km/h to standstill, dry asphalt (FrictionScale 1.0).", PhysicsCapabilities.None, true, c => Brake(c, 1.0f)),
        new("brake-100-0-wet", "Brake 100 km/h to standstill, FrictionScale 0.7.", PhysicsCapabilities.None, true, c => Brake(c, 0.7f)),
        new("constant-radius", "Hold 15 m/s on a 50 m radius (steer from wheelbase geometry, P speed hold), measure the steady state.", PhysicsCapabilities.None, true, ConstantRadius),
        new("step-steer", "20 m/s, small steer step held for 8 s; yaw-rate rise time, overshoot and steady state.", PhysicsCapabilities.None, true, StepSteer),
        new("drift-recovery", "20 m/s, FrictionScale 0.6: hard steer with full throttle for 1 s, then release; the car must straighten out.", PhysicsCapabilities.None, true, DriftRecovery),
        new("nan-guard", "Injects bad dt, state, contacts, driver input and plugin output at fixed steps; every fault must be caught and nothing may propagate.", PhysicsCapabilities.None, false, NanGuard),
        new("gearbox-accel", "Full throttle to 100 km/h; records gear and RPM (needs the GearboxTelemetry capability).", PhysicsCapabilities.GearboxTelemetry, true, GearboxAccel),
        new("reverse", "10 m/s, brake held to standstill and beyond (the plugin must engage reverse and back up to its speed limit), then full throttle (it must brake the reverse motion and return to first). Needs GearboxTelemetry.", PhysicsCapabilities.GearboxTelemetry, true, Reverse),
        new("gearbox-modes", "RG-078: for each automatic gearbox mode (normal, sport, race; selected through " + ModeEnvVar + "): full-throttle 0-100 with the pre-upshift rpm, a calm 0.3-throttle run, a throttle lift at 20 m/s (no upshift allowed) and a sudden full throttle at 22 m/s (kickdown). Needs GearboxTelemetry; only arcade-u2 defines the modes.", PhysicsCapabilities.GearboxTelemetry, true, GearboxModes),
        new("boost", "Full throttle from standstill for 60 s, once with Boost = 1 held and once without (same plugin): compares 0-100 and top speed; no NaN/infinity. Needs the Boost capability (SDK 1.1).", PhysicsCapabilities.Boost, true, BoostRun),
    };

    public static ScenarioDef? Find(string name) => Array.Find(All, s => s.Name == name);

    private static DriverInput Hold(double target, StateSample s, double steer = 0)
    {
        double e = target - s.Vz;

        // "+ 0f" turns a negative zero into +0 so the CSV never shows "-0"
        return new DriverInput { Throttle = (float)Math.Clamp(0.5 * e, 0, 1) + 0f, Brake = (float)Math.Clamp(-0.5 * e, 0, 1) + 0f, Steer = (float)steer };
    }

    private static void Common(ScenarioOutcome o)
    {
        o.Metrics.Add("rejectedSteps", o.Session.RejectedSteps);
        o.Metrics.Add("pluginExceptions", o.Session.PluginExceptions);
        o.Metrics.Add("nonFiniteStateSteps", o.Session.NonFiniteStateSteps);
        o.Metrics.Add("telemetryNonFiniteSteps", o.Session.TelemetryNonFiniteSteps);
    }

    private static double? CrossTime(List<StepRecord> r, Func<StepRecord, double> value, double threshold)
    {
        for (int i = 0; i < r.Count; i++)
        {
            double v1 = value(r[i]);
            if (v1 < threshold)
            {
                continue;
            }

            if (i == 0)
            {
                return 0;
            }

            double v0 = value(r[i - 1]);
            double t0 = r[i - 1].S.Time - r[0].S.Time, t1 = r[i].S.Time - r[0].S.Time;
            return v1 == v0 ? t1 : t0 + (threshold - v0) / (v1 - v0) * (t1 - t0);
        }

        return null;
    }

    private static double Displacement(List<StepRecord> r)
    {
        double dx = r[^1].S.X - r[0].S.X, dz = r[^1].S.Z - r[0].S.Z;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    private static double MaxAbs(List<StepRecord> r, Func<StepRecord, double> f)
    {
        double m = 0;
        foreach (StepRecord x in r)
        {
            m = Math.Max(m, Math.Abs(f(x)));
        }

        return m;
    }

    private static double Mean(IEnumerable<StepRecord> r, Func<StepRecord, double> f)
    {
        double sum = 0;
        int n = 0;
        foreach (StepRecord x in r)
        {
            sum += f(x);
            n++;
        }

        return n == 0 ? double.NaN : sum / n;
    }

    private static double SideslipDeg(StateSample s) => s.Speed < 1.0 ? 0 : Math.Atan2(s.Vx, s.Vz) * Rad2Deg;

    private static void Straight(ScenarioOutcome o, List<StepRecord> r)
    {
        o.Metrics.Add("maxLateralDeviationM", MaxAbs(r, x => x.S.X - r[0].S.X));
        o.Metrics.Add("maxAbsYawRateRadS", MaxAbs(r, x => x.S.Wy));
        o.Metrics.Add("maxAbsRollDeg", MaxAbs(r, x => x.S.Roll) * Rad2Deg);
        o.Metrics.Add("maxAbsPitchDeg", MaxAbs(r, x => x.S.Pitch) * Rad2Deg);
    }

    private static ScenarioOutcome Accel(ScenarioContext c)
    {
        Session s = c.NewSession(1f, 0);
        s.Run("settle", 3.0, (_, st) => default);
        List<StepRecord> r = s.Run("run", 30.0, (_, st) => new DriverInput { Throttle = 1f }, rec => rec.S.Vz >= Kmh100);
        var o = new ScenarioOutcome { Session = s };
        o.Metrics.Add("timeTo100KmhS", CrossTime(r, x => x.S.Vz, Kmh100));
        o.Metrics.Add("speedAtEndMps", r[^1].S.Vz);
        o.Metrics.Add("distanceToEndM", Displacement(r));
        Straight(o, r);
        Common(o);
        return o;
    }

    private static ScenarioOutcome Brake(ScenarioContext c, float frictionScale)
    {
        Session s = c.NewSession(frictionScale, Kmh100);
        s.Run("settle", 3.0, (_, st) => Hold(Kmh100, st));
        List<StepRecord> r = s.Run("run", 20.0, (_, st) => new DriverInput { Brake = 1f }, rec => rec.S.Speed < 0.1);
        var o = new ScenarioOutcome { Session = s };
        bool stopped = r[^1].S.Speed < 0.1;
        double v0 = r[0].S.Vz;
        double t = r[^1].S.Time - r[0].S.Time;
        o.Metrics.Add("entrySpeedMps", v0);
        o.Metrics.Add("stopDistanceM", stopped ? Displacement(r) : null);
        o.Metrics.Add("stopTimeS", stopped ? t : null);
        o.Metrics.Add("meanDecelMps2", stopped ? v0 / t : null);
        o.Metrics.Add("speedAtEndMps", r[^1].S.Speed);
        Straight(o, r);
        Common(o);
        return o;
    }

    /// <summary>Wheelbase from the spec: mean Z of steered wheels minus mean Z of the others. Null when either group is empty.</summary>
    public static double? Wheelbase(VehicleSpec spec)
    {
        double front = 0, rear = 0;
        int nf = 0, nr = 0;
        foreach (WheelSpec w in spec.Wheels)
        {
            if (w.Steered)
            {
                front += w.AttachmentBody.Z;
                nf++;
            }
            else
            {
                rear += w.AttachmentBody.Z;
                nr++;
            }
        }

        return nf == 0 || nr == 0 ? null : front / nf - rear / nr;
    }

    private static ScenarioOutcome ConstantRadius(ScenarioContext c)
    {
        const double speed = 15.0, radius = 50.0;
        double wheelbase = Wheelbase(c.Spec) ?? 2.6;
        double steer = c.Spec.MaxSteerAngleRad > 0 ? Math.Clamp(Math.Atan(wheelbase / radius) / c.Spec.MaxSteerAngleRad, -1, 1) : 0;
        Session s = c.NewSession(1f, speed);
        s.Run("settle", 3.0, (_, st) => Hold(speed, st));
        List<StepRecord> r = s.Run("run", 12.0, (_, st) => Hold(speed, st, steer));
        List<StepRecord> window = r.FindAll(x => x.S.Time - r[0].S.Time >= 6.0);
        var o = new ScenarioOutcome { Session = s };
        double meanYawRate = Mean(window, x => x.S.Wy);
        double meanSpeed = Mean(window, x => x.S.Speed);
        o.Metrics.Add("steerInput", steer);
        o.Metrics.Add("meanSpeedMps", meanSpeed);
        o.Metrics.Add("speedErrorMps", Math.Abs(meanSpeed - speed));
        o.Metrics.Add("meanRadiusM", Math.Abs(meanYawRate) > 1e-6 ? meanSpeed / Math.Abs(meanYawRate) : null);
        o.Metrics.Add("meanLateralAccelMps2", Mean(window, x => x.S.Vz * x.S.Wy));
        o.Metrics.Add("meanSideslipDeg", Mean(window, x => SideslipDeg(x.S)));
        o.Metrics.Add("yawRateRangeRadS", window.Max(x => x.S.Wy) - window.Min(x => x.S.Wy));
        o.Metrics.Add("maxAbsRollDeg", MaxAbs(r, x => x.S.Roll) * Rad2Deg);
        Common(o);
        return o;
    }

    private static ScenarioOutcome StepSteer(ScenarioContext c)
    {
        const double speed = 20.0, steer = 0.06;
        Session s = c.NewSession(1f, speed);
        s.Run("settle", 3.0, (_, st) => Hold(speed, st));
        List<StepRecord> r = s.Run("run", 8.0, (_, st) => Hold(speed, st, steer));
        var o = new ScenarioOutcome { Session = s };
        List<StepRecord> tail = r.FindAll(x => x.S.Time - r[0].S.Time >= 6.0);
        double steady = Mean(tail, x => x.S.Wy);
        double t0 = r[0].S.Time;
        double? rise = Math.Abs(steady) > 1e-6 ? CrossTime(r, x => x.S.Wy * Math.Sign(steady), 0.9 * Math.Abs(steady)) : null;
        double peak = r.Max(x => x.S.Wy * Math.Sign(steady == 0 ? 1 : steady));
        double lastOutside = 0;
        foreach (StepRecord x in r)
        {
            if (Math.Abs(x.S.Wy - steady) > 0.05 * Math.Abs(steady))
            {
                lastOutside = x.S.Time - t0;
            }
        }

        o.Metrics.Add("steadyYawRateRadS", steady);
        o.Metrics.Add("riseTimeS", rise);
        o.Metrics.Add("overshootPct", Math.Abs(steady) > 1e-6 ? (peak / Math.Abs(steady) - 1.0) * 100.0 : null);
        o.Metrics.Add("settleTimeS", Math.Abs(steady) > 1e-6 ? lastOutside : null);
        o.Metrics.Add("peakLateralAccelMps2", MaxAbs(r, x => x.S.Vz * x.S.Wy));
        o.Metrics.Add("speedLossMps", speed - r.Min(x => x.S.Speed));
        o.Metrics.Add("maxAbsRollDeg", MaxAbs(r, x => x.S.Roll) * Rad2Deg);
        Common(o);
        return o;
    }

    private static ScenarioOutcome DriftRecovery(ScenarioContext c)
    {
        const double speed = 20.0;
        Session s = c.NewSession(0.6f, speed);
        s.Run("settle", 3.0, (_, st) => Hold(speed, st));
        List<StepRecord> provoke = s.Run("provoke", 1.0, (_, st) => new DriverInput { Throttle = 1f, Steer = 0.8f });
        List<StepRecord> release = s.Run("release", 8.0, (_, st) => default);
        var o = new ScenarioOutcome { Session = s };
        var all = new List<StepRecord>(provoke);
        all.AddRange(release);
        double rotation = 0, peakRotation = 0;
        foreach (StepRecord x in all)
        {
            rotation += x.S.Wy * s.Dt;
            peakRotation = Math.Max(peakRotation, Math.Abs(rotation));
        }

        double? recovery = null;
        double? windowStart = null;
        double releaseStart = release[0].S.Time;
        foreach (StepRecord x in release)
        {
            bool calm = Math.Abs(SideslipDeg(x.S)) < 3.0 && Math.Abs(x.S.Wy) < 0.1;
            if (!calm)
            {
                windowStart = null;
                continue;
            }

            windowStart ??= x.S.Time;
            if (x.S.Time - windowStart.Value >= 0.5)
            {
                recovery = windowStart.Value - releaseStart;
                break;
            }
        }

        o.Metrics.Add("peakSideslipDeg", all.Max(x => Math.Abs(SideslipDeg(x.S))));
        o.Metrics.Add("peakYawRateRadS", MaxAbs(all, x => x.S.Wy));
        o.Metrics.Add("peakYawRotationDeg", peakRotation * Rad2Deg);
        o.Metrics.Add("recoveryTimeS", recovery);
        o.Metrics.Add("finalYawRateRadS", release[^1].S.Wy);
        o.Metrics.Add("finalSpeedMps", release[^1].S.Speed);
        o.Metrics.Add("maxAbsRollDeg", MaxAbs(all, x => x.S.Roll) * Rad2Deg);
        Common(o);
        return o;
    }

    private enum OutputFault
    {
        None,
        NanForce,
        InfWheel,
        HugeForce,
        Throw,
    }

    /// <summary>Test decorator: lets a good plugin produce bad output at chosen steps. Harness-only; never used outside the nan-guard scenario.</summary>
    private sealed class FaultInjectingPlugin : IPhysicsPlugin
    {
        private readonly IPhysicsPlugin _inner;

        public FaultInjectingPlugin(IPhysicsPlugin inner) => _inner = inner;

        public OutputFault Pending { get; set; }

        public PhysicsPluginInfo Info => _inner.Info;

        public void Initialize(PhysicsConfig config, VehicleSpec spec) => _inner.Initialize(config, spec);

        public void Reset(in VehicleState initial) => _inner.Reset(in initial);

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            if (Pending == OutputFault.Throw)
            {
                throw new InvalidOperationException("injected plugin exception");
            }

            _inner.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
            switch (Pending)
            {
                case OutputFault.NanForce:
                    forces.ForceBody.X = float.NaN;
                    break;
                case OutputFault.InfWheel:
                    wheelForces[0].ForceBody.Y = float.PositiveInfinity;
                    break;
                case OutputFault.HugeForce:
                    wheelForces[0].ForceBody = new Vec3(1e9f, 0f, 0f);
                    break;
            }
        }
    }

    private sealed record Injection(int Step, string Name, int Expect, StepFault Fault, OutputFault Output);

    private static ScenarioOutcome NanGuard(ScenarioContext c)
    {
        var guard = new FaultInjectingPlugin(c.NewPlugin());
        var s = new Session(guard, c.Spec, c.Config, c.Support, 1f, 0);
        s.Run("settle", 2.0, (_, st) => default);
        int At(double t) => (int)Math.Round(t / s.Dt);
        Injection[] plan =
        {
            new(At(0.5), "driver-garbage", (int)PhysicsStatus.DriverInputSanitized, default, OutputFault.None),
            new(At(1.0), "dt-nan", (int)PhysicsStatus.InvalidDt, new StepFault { DtOverride = float.NaN }, OutputFault.None),
            new(At(1.2), "dt-too-large", (int)PhysicsStatus.InvalidDt, new StepFault { DtOverride = 0.2f }, OutputFault.None),
            new(At(1.4), "contact-nan", (int)PhysicsStatus.NonFiniteContact, new StepFault { CorruptContact = true }, OutputFault.None),
            new(At(1.6), "state-inf", (int)PhysicsStatus.NonFiniteState, new StepFault { CorruptState = true }, OutputFault.None),
            new(At(1.8), "contact-count", (int)PhysicsStatus.ContactCountMismatch, new StepFault { ShortContacts = true }, OutputFault.None),
            new(At(2.0), "output-nan-force", (int)PhysicsStatus.PluginOutputNonFinite, default, OutputFault.NanForce),
            new(At(2.2), "output-inf-wheel", (int)PhysicsStatus.PluginOutputNonFinite, default, OutputFault.InfWheel),
            new(At(2.4), "output-huge-force", (int)PhysicsStatus.PluginOutputOutOfRange, default, OutputFault.HugeForce),
            new(At(2.6), "plugin-throws", HarnessStatus.PluginException, default, OutputFault.Throw),
        };

        Injection? Find(int step) => Array.Find(plan, p => p.Step == step);

        List<StepRecord> r = s.Run(
            "run",
            4.0,
            (i, st) =>
            {
                guard.Pending = Find(i)?.Output ?? OutputFault.None;
                if (Find(i)?.Name == "driver-garbage")
                {
                    return new DriverInput { Throttle = float.NaN, Brake = float.PositiveInfinity, Steer = 7f, Handbrake = -3f };
                }

                return new DriverInput { Throttle = 0.6f, Steer = 0.1f };
            },
            null,
            i => Find(i)?.Fault ?? default);

        var o = new ScenarioOutcome { Session = s };
        int detected = 0, unexpected = 0, forcesNonZero = 0, pluginCalledOnInputReject = 0;
        for (int i = 0; i < r.Count; i++)
        {
            Injection? inj = Find(i);
            bool flagged = r[i].Status != (int)PhysicsStatus.Ok;
            if (inj != null && r[i].Status == inj.Expect)
            {
                detected++;
            }
            else if (flagged)
            {
                unexpected++;
            }

            if (HarnessStatus.IsRejected(r[i].Status))
            {
                if (r[i].Fx != 0 || r[i].Fy != 0 || r[i].Fz != 0 || r[i].Tx != 0 || r[i].Ty != 0 || r[i].Tz != 0)
                {
                    forcesNonZero++;
                }

                bool inputClass = inj != null && inj.Output == OutputFault.None;
                if (inputClass && r[i].PluginCalled)
                {
                    pluginCalledOnInputReject++;
                }
            }
        }

        StepRecord garbage = r[plan[0].Step];
        o.Metrics.Add("faultsInjected", plan.Length);
        o.Metrics.Add("faultsDetected", detected);
        o.Metrics.Add("unexpectedFlaggedSteps", unexpected);
        o.Metrics.Add("rejectedStepsWithForce", forcesNonZero);
        o.Metrics.Add("pluginCalledOnRejectedInput", pluginCalledOnInputReject);
        o.Metrics.Add("speedAtEndMps", r[^1].S.Speed);
        Common(o);
        o.Checks.Add(new CodeCheck("every injected fault reported with the expected status", detected == plan.Length, $"{detected}/{plan.Length}"));
        o.Checks.Add(new CodeCheck("no step flagged that was not injected", unexpected == 0, unexpected.ToString()));
        o.Checks.Add(new CodeCheck("rejected steps applied zero plugin force and torque", forcesNonZero == 0, forcesNonZero.ToString()));
        o.Checks.Add(new CodeCheck("plugin was not called for rejected inputs", pluginCalledOnInputReject == 0, pluginCalledOnInputReject.ToString()));
        o.Checks.Add(new CodeCheck(
            "garbage driver input was neutralised or clamped and the step still ran",
            garbage.PluginCalled && garbage.Throttle == 0 && garbage.Brake == 0 && garbage.Steer == 1 && garbage.Handbrake == 0,
            $"throttle={garbage.Throttle} brake={garbage.Brake} steer={garbage.Steer} handbrake={garbage.Handbrake} called={garbage.PluginCalled}"));
        o.Checks.Add(new CodeCheck("fixture state stayed finite on every step", s.NonFiniteStateSteps == 0, s.NonFiniteStateSteps.ToString()));
        o.Checks.Add(new CodeCheck("exactly the one injected plugin exception was seen", s.PluginExceptions == 1, s.PluginExceptions.ToString()));
        return o;
    }

    private static ScenarioOutcome BoostRun(ScenarioContext c)
    {
        Session reference = c.NewSession(1f, 0);
        reference.Run("settle", 3.0, (_, st) => default);
        List<StepRecord> rr = reference.Run("run", 60.0, (_, st) => new DriverInput { Throttle = 1f });
        Session s = c.NewSession(1f, 0);
        s.Run("settle", 3.0, (_, st) => default);
        List<StepRecord> br = s.Run("run", 60.0, (_, st) => new DriverInput { Throttle = 1f, Boost = 1f });
        var o = new ScenarioOutcome { Session = s };
        double? refT = CrossTime(rr, x => x.S.Vz, Kmh100), boostT = CrossTime(br, x => x.S.Vz, Kmh100);
        double refTop = rr.Max(x => x.S.Vz), boostTop = br.Max(x => x.S.Vz);
        o.Metrics.Add("timeTo100KmhS", boostT);
        o.Metrics.Add("refTimeTo100KmhS", refT);
        o.Metrics.Add("accelGainRatio", refT.HasValue && boostT.HasValue && boostT.Value > 0 ? refT.Value / boostT.Value : null);
        o.Metrics.Add("boostTopSpeedMps", boostTop);
        o.Metrics.Add("refTopSpeedMps", refTop);
        o.Metrics.Add("topSpeedRatio", refTop > 0 ? boostTop / refTop : null);
        o.Metrics.Add("boostSpeedAtEndMps", br[^1].S.Vz);
        Straight(o, br);
        Common(o);
        o.Checks.Add(new CodeCheck("boost run stayed finite on every step (state, telemetry, no rejected step)", s.NonFiniteStateSteps == 0 && s.TelemetryNonFiniteSteps == 0 && s.RejectedSteps == 0, $"{s.NonFiniteStateSteps}/{s.TelemetryNonFiniteSteps}/{s.RejectedSteps}"));
        o.Checks.Add(new CodeCheck("the boosted car reaches 100 km/h", boostT.HasValue, boostT?.ToString() ?? "never"));
        return o;
    }

    private static ScenarioOutcome Reverse(ScenarioContext c)
    {
        const double speed = 10.0;
        Session s = c.NewSession(1f, speed);
        s.Run("settle", 3.0, (_, st) => Hold(speed, st));
        List<StepRecord> hold = s.Run("brake-hold", 7.0, (_, st) => new DriverInput { Brake = 1f });
        List<StepRecord> go = s.Run("throttle", 8.0, (_, st) => new DriverInput { Throttle = 1f }, rec => rec.S.Vz >= 3.0);
        var o = new ScenarioOutcome { Session = s };
        double t0 = hold[0].S.Time;
        int stop = hold.FindIndex(x => x.S.Speed < 0.1);
        int engage = stop < 0 ? -1 : hold.FindIndex(stop, x => x.Gear < 0);
        double? stopTime = stop < 0 ? null : hold[stop].S.Time - t0;
        double? engageDelay = engage < 0 ? null : hold[engage].S.Time - hold[stop].S.Time;
        double? toReverse5 = stop < 0 ? null : CrossTime(hold, x => -x.S.Vz, 5.0) - stopTime;
        int changes = 0;
        for (int i = Math.Max(stop, 0) + 1; stop >= 0 && i < hold.Count; i++)
        {
            if (hold[i].Gear != hold[i - 1].Gear)
            {
                changes++;
            }
        }

        int first = go.FindIndex(x => x.Gear == 1);
        o.Metrics.Add("stopTimeS", stopTime);
        o.Metrics.Add("reverseEngageDelayS", engageDelay);
        o.Metrics.Add("maxReverseSpeedMps", hold.Max(x => -x.S.Vz));
        o.Metrics.Add("timeToReverse5S", toReverse5);
        o.Metrics.Add("gearChangesAfterStop", stop < 0 ? null : changes);
        o.Metrics.Add("returnToFirstTimeS", first < 0 ? null : go[first].S.Time - go[0].S.Time);
        o.Metrics.Add("firstGearWhileReversingFast", go.Count(x => x.Gear == 1 && x.S.Vz < -1.0));
        o.Metrics.Add("timeToForward3S", CrossTime(go, x => x.S.Vz, 3.0));
        var all = new List<StepRecord>(hold);
        all.AddRange(go);
        o.Metrics.Add("maxAbsYawRateRadS", MaxAbs(all, x => x.S.Wy));
        o.Metrics.Add("maxLateralDeviationM", MaxAbs(all, x => x.S.X - all[0].S.X));
        Common(o);
        return o;
    }

    /// <summary>Plugin-owned carrier of the gearbox mode (arcade-u2, RG-078); the harness only sets it around session creation.</summary>
    public const string ModeEnvVar = "NIGHTRACER_GEARBOX_MODE";

    private static ScenarioOutcome GearboxModes(ScenarioContext c)
    {
        string? saved = Environment.GetEnvironmentVariable(ModeEnvVar);
        var all = new MetricSet();
        var checks = new List<CodeCheck>();
        Session? last = null;
        try
        {
            foreach (string mode in new[] { "normal", "sport", "race" })
            {
                Environment.SetEnvironmentVariable(ModeEnvVar, mode);
                string n = mode;
                Session full = c.NewSession(1f, 0);
                full.Run("settle", 2.0, (_, st) => default);
                List<StepRecord> rf = full.Run("full", 30.0, (_, st) => new DriverInput { Throttle = 1f }, rec => rec.S.Vz >= Kmh100);
                List<double> fullUp = PreUpshiftRpm(rf, 0, rf.Count);
                MetricSet m = all;
                last = full;
                m.Add(n + "TimeTo100KmhS", CrossTime(rf, x => x.S.Vz, Kmh100));
                m.Add(n + "FullUpshiftMinRpm", fullUp.Count > 0 ? fullUp.Min() : null);
                m.Add(n + "FullUpshiftMaxRpm", fullUp.Count > 0 ? fullUp.Max() : null);
                m.Add(n + "FullDownshifts", Downshifts(rf, 0, rf.Count));

                Session calm = c.NewSession(1f, 0);
                calm.Run("settle", 2.0, (_, st) => default);
                List<StepRecord> rc = calm.Run("calm", 40.0, (_, st) => new DriverInput { Throttle = 0.3f });
                List<double> calmUp = PreUpshiftRpm(rc, 0, rc.Count);
                m.Add(n + "CalmUpshiftMinRpm", calmUp.Count > 0 ? calmUp.Min() : null);
                m.Add(n + "CalmUpshiftMaxRpm", calmUp.Count > 0 ? calmUp.Max() : null);

                Session lift = c.NewSession(1f, 0);
                lift.Run("settle", 2.0, (_, st) => default);
                lift.Run("accel", 30.0, (_, st) => new DriverInput { Throttle = 1f }, rec => rec.S.Vz >= 20.0);
                List<StepRecord> rl = lift.Run("lift", 3.0, (_, st) => default);
                m.Add(n + "LiftUpshifts", PreUpshiftRpm(rl, 0, rl.Count).Count);

                Session kick = c.NewSession(1f, 22.0);   // 22 m/s: sport and race sit in 3rd/2nd, so a kickdown has a gear to go to below 95 % of the redline
                kick.Run("settle", 2.0, (_, st) => default);
                List<StepRecord> rcruise = kick.Run("cruise", 3.0, (_, st) => new DriverInput { Throttle = 0.25f });
                List<StepRecord> rk = kick.Run("kickdown", 0.5, (_, st) => new DriverInput { Throttle = 1f });
                rk.Insert(0, rcruise[^1]);   // a shift in the very first step of the phase must count
                m.Add(n + "KickdownDownshifts", Downshifts(rk, 0, rk.Count));
                checks.Add(new CodeCheck(n + ": all runs stayed finite", full.NonFiniteStateSteps + calm.NonFiniteStateSteps + lift.NonFiniteStateSteps + kick.NonFiniteStateSteps == 0, "state"));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(ModeEnvVar, saved);
        }

        var o = new ScenarioOutcome { Session = last! };
        foreach (KeyValuePair<string, double?> kv in all.Items)
        {
            o.Metrics.Add(kv.Key, kv.Value);
        }

        o.Checks.AddRange(checks);
        Common(o);
        return o;
    }

    /// <summary>Reported rpm in the step before each forward upshift (gear >= 1 before and after).</summary>
    private static List<double> PreUpshiftRpm(List<StepRecord> r, int from, int to)
    {
        var l = new List<double>();
        for (int i = Math.Max(1, from); i < to; i++)
        {
            if (r[i - 1].Gear >= 1 && r[i].Gear > r[i - 1].Gear)
            {
                l.Add(r[i - 1].Rpm);
            }
        }

        return l;
    }

    private static int Downshifts(List<StepRecord> r, int from, int to)
    {
        int d = 0;
        for (int i = Math.Max(1, from); i < to; i++)
        {
            if (r[i].Gear >= 1 && r[i].Gear < r[i - 1].Gear)
            {
                d++;
            }
        }

        return d;
    }

    private static ScenarioOutcome GearboxAccel(ScenarioContext c)
    {
        Session s = c.NewSession(1f, 0);
        s.Run("settle", 2.0, (_, st) => default);
        List<StepRecord> r = s.Run("run", 30.0, (_, st) => new DriverInput { Throttle = 1f }, rec => rec.S.Vz >= Kmh100);
        var o = new ScenarioOutcome { Session = s };
        int downshifts = 0;
        for (int i = 1; i < r.Count; i++)
        {
            if (r[i].Gear < r[i - 1].Gear)
            {
                downshifts++;
            }
        }

        o.Metrics.Add("timeTo100KmhS", CrossTime(r, x => x.S.Vz, Kmh100));
        o.Metrics.Add("speedAtEndMps", r[^1].S.Vz);
        o.Metrics.Add("minGear", r.Min(x => x.Gear));
        o.Metrics.Add("maxGear", r.Max(x => x.Gear));
        o.Metrics.Add("downshiftsUnderFullThrottle", downshifts);
        o.Metrics.Add("minEngineRpm", r.Min(x => x.Rpm));
        o.Metrics.Add("maxEngineRpm", r.Max(x => x.Rpm));
        Common(o);
        return o;
    }
}
