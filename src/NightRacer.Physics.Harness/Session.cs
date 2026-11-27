using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NightRacer.Physics.Harness;

/// <summary>
/// One simulation run: a plugin instance driven by the reference fixture at a fixed dt, logging every step to an in-memory CSV.
/// The CSV is the evidence; two identical runs must produce byte-identical text (checked by hash).
/// </summary>
public sealed class Session
{
    private static readonly string[] Columns =
    {
        "phase", "step", "t_s", "x_m", "y_m", "z_m", "yaw_rad", "pitch_rad", "roll_rad",
        "vx_mps", "vy_mps", "vz_mps", "wx_radps", "wy_radps", "wz_radps",
        "throttle", "brake", "steer", "handbrake",
        "fx_n", "fy_n", "fz_n", "tx_nm", "ty_nm", "tz_nm",
        "gear", "rpm", "status", "contacts", "plugin_called",
    };

    private readonly StringBuilder _csv = new();
    private long _stepCount;

    public Session(IPhysicsPlugin plugin, VehicleSpec spec, PhysicsConfig config, SupportMode support, float frictionScale, double initialSpeedMps)
    {
        Plugin = plugin;
        Config = config;
        Fixture = new RigidBodyFixture(spec, config, support) { FrictionScale = frictionScale };
        plugin.Initialize(config, spec);
        plugin.Reset(Fixture.Reset(initialSpeedMps));
        _csv.Append(string.Join(',', Columns)).Append('\n');
    }

    public IPhysicsPlugin Plugin { get; }

    public PhysicsConfig Config { get; }

    public RigidBodyFixture Fixture { get; }

    public double Dt => Fixture.Dt;

    public int NonFiniteStateSteps { get; private set; }

    public int RejectedSteps { get; private set; }

    public int PluginExceptions { get; private set; }

    public int TelemetryNonFiniteSteps { get; private set; }

    public long Steps => _stepCount;

    public string CsvText => _csv.ToString();

    public string CsvSha256 => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CsvText))).ToLowerInvariant();

    /// <summary>
    /// Steps for <paramref name="seconds"/> (or until <paramref name="stop"/> returns true for the latest record) and returns the records.
    /// The driver gets the step index within this phase and the state sampled before the step.
    /// </summary>
    public List<StepRecord> Run(string phase, double seconds, Func<int, StateSample, DriverInput> driver, Func<StepRecord, bool>? stop = null, Func<int, StepFault>? faults = null)
    {
        int steps = (int)Math.Round(seconds / Dt);
        var records = new List<StepRecord>(steps);
        for (int i = 0; i < steps; i++)
        {
            StateSample before = Fixture.Sample();
            DriverInput input = driver(i, before);
            StepFault fault = faults?.Invoke(i) ?? default;
            StepRecord rec = Fixture.Step(Plugin, input, fault);
            Append(phase, rec);
            records.Add(rec);
            if (!rec.S.IsFinite)
            {
                NonFiniteStateSteps++;
            }

            if (HarnessStatus.IsRejected(rec.Status))
            {
                RejectedSteps++;
            }

            if (rec.Status == HarnessStatus.PluginException)
            {
                PluginExceptions++;
            }

            if (!rec.TelemetryFinite)
            {
                TelemetryNonFiniteSteps++;
            }

            if (stop != null && stop(rec))
            {
                break;
            }
        }

        return records;
    }

    private void Append(string phase, StepRecord r)
    {
        _csv.Append(phase).Append(',').Append(_stepCount++);
        Num(r.S.Time); Num(r.S.X); Num(r.S.Y); Num(r.S.Z); Num(r.S.Yaw); Num(r.S.Pitch); Num(r.S.Roll);
        Num(r.S.Vx); Num(r.S.Vy); Num(r.S.Vz); Num(r.S.Wx); Num(r.S.Wy); Num(r.S.Wz);
        Num(r.Throttle); Num(r.Brake); Num(r.Steer); Num(r.Handbrake);
        Num(r.Fx); Num(r.Fy); Num(r.Fz); Num(r.Tx); Num(r.Ty); Num(r.Tz);
        Num(r.Gear); Num(r.Rpm);
        _csv.Append(',').Append(r.Status.ToString(CultureInfo.InvariantCulture));
        _csv.Append(',').Append(r.ContactCount.ToString(CultureInfo.InvariantCulture));
        _csv.Append(',').Append(r.PluginCalled ? '1' : '0');
        _csv.Append('\n');
    }

    private void Num(double v) => _csv.Append(',').Append(v.ToString("R", CultureInfo.InvariantCulture));
}
