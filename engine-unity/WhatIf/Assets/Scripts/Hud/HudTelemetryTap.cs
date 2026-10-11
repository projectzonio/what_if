using System;
using System.Diagnostics;
using NightRacer.Physics;

namespace NightRacer.Game
{
    /// <summary>
    /// Read-only decorator around the physics plugin (RG-033). The adapter keeps the plugin's VehicleTelemetry and the per-wheel slip private, and the
    /// Physics module is not this ticket's to change, so the HUD sees them here: the tap forwards every call unchanged (same Info, same arguments, same
    /// outputs) and copies the telemetry, the slip values and the time the plugin needed for the step. It never alters what the plugin writes.
    /// Allocation-free in Step. The tap is created in <c>PlaygroundGame.SpawnCar</c> only when the HUD is in use; tests and benchmarks run on the bare plugin.
    ///
    /// Gear convention assumed by the HUD (the SDK leaves it open until RG-024/025): -1 reverse, 0 neutral, 1.. forward gears.
    /// </summary>
    public sealed class HudTelemetryTap : IPhysicsPlugin
    {
        readonly IPhysicsPlugin _inner;
        readonly double _ticksToMs = 1000.0 / Stopwatch.Frequency;

        public IPhysicsPlugin Inner => _inner;
        public PhysicsPluginInfo Info => _inner.Info;

        /// <summary>Telemetry of the last step the plugin took (zeros before the first step and after a Reset).</summary>
        public VehicleTelemetry Telemetry;
        /// <summary>The plugin declared <see cref="PhysicsCapabilities.GearboxTelemetry"/>: Gear and EngineRpm are meaningful.</summary>
        public bool HasGearbox { get; private set; }
        /// <summary>The plugin declared <see cref="PhysicsCapabilities.Telemetry"/>.</summary>
        public bool HasTelemetry { get; private set; }
        public float[] SlipRatio { get; private set; } = new float[PhysicsSdk.MaxWheels];
        public float[] SlipAngleRad { get; private set; } = new float[PhysicsSdk.MaxWheels];
        public int Wheels { get; private set; }

        /// <summary>Plugin Step duration of the last step and the running totals (ms). StepMsAverage is over all steps since the last <see cref="ResetTiming"/>.</summary>
        public float StepMs { get; private set; }
        public double StepMsSum { get; private set; }
        public long Steps { get; private set; }
        public float StepMsMax { get; private set; }
        public float StepMsAverage => Steps > 0 ? (float)(StepMsSum / Steps) : 0f;

        public HudTelemetryTap(IPhysicsPlugin inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            Refresh();
        }

        /// <summary>Returns the plugin itself when it already is a tap.</summary>
        public static HudTelemetryTap Wrap(IPhysicsPlugin plugin) { return plugin as HudTelemetryTap ?? new HudTelemetryTap(plugin); }

        void Refresh()
        {
            PhysicsCapabilities p = _inner.Info.Provides;
            HasGearbox = (p & PhysicsCapabilities.GearboxTelemetry) != 0;
            HasTelemetry = (p & PhysicsCapabilities.Telemetry) != 0 || HasGearbox;
        }

        public void ResetTiming() { StepMsSum = 0.0; Steps = 0; StepMsMax = 0f; }

        public void Initialize(PhysicsConfig config, VehicleSpec spec)
        {
            _inner.Initialize(config, spec);
            Wheels = Math.Min(spec.Wheels.Length, SlipRatio.Length);
            Refresh();
        }

        public void Reset(in VehicleState initial)
        {
            _inner.Reset(in initial);
            Telemetry = default;
            Array.Clear(SlipRatio, 0, SlipRatio.Length);
            Array.Clear(SlipAngleRad, 0, SlipAngleRad.Length);
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            long t0 = Stopwatch.GetTimestamp();
            _inner.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
            long t1 = Stopwatch.GetTimestamp();
            float ms = (float)((t1 - t0) * _ticksToMs);
            StepMs = ms; StepMsSum += ms; Steps++;
            if (ms > StepMsMax) StepMsMax = ms;
            Telemetry = telemetry;
            int n = Math.Min(wheelForces.Length, SlipRatio.Length);
            for (int i = 0; i < n; i++) { SlipRatio[i] = wheelForces[i].SlipRatio; SlipAngleRad[i] = wheelForces[i].SlipAngleRad; }
        }
    }
}
