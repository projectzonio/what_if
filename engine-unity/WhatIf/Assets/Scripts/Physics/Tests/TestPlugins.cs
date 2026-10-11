using System;
using NightRacer.Physics;

namespace NightRacer.Game
{
    // TEST ONLY (RG-023): wraps a real plugin, counts calls and Reset states, and can corrupt the plugin output for a window of Step calls so the
    // adapter's rejection path can be driven deterministically ("a deliberately invalid plugin output").
    public sealed class WrappedTestPlugin : IPhysicsPlugin
    {
        public enum FaultMode { None, NaNForce, HugeForce }

        readonly IPhysicsPlugin _inner;
        public FaultMode Mode;
        /// <summary>First Step call (0-based) that is corrupted.</summary>
        public int FaultFromCall;
        /// <summary>Number of corrupted calls; -1 = until switched off.</summary>
        public int FaultCalls;

        public int StepCalls { get; private set; }
        public int ResetCalls { get; private set; }
        public VehicleState LastReset { get; private set; }

        public WrappedTestPlugin(IPhysicsPlugin inner) { _inner = inner; }

        public PhysicsPluginInfo Info => _inner.Info;

        public void Initialize(PhysicsConfig config, VehicleSpec spec) { _inner.Initialize(config, spec); }

        public void Reset(in VehicleState initial)
        {
            ResetCalls++;
            LastReset = initial;
            _inner.Reset(in initial);
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            _inner.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
            int call = StepCalls++;
            if (Mode != FaultMode.None && call >= FaultFromCall && (FaultCalls < 0 || call < FaultFromCall + FaultCalls))
            {
                float bad = Mode == FaultMode.NaNForce ? float.NaN : 1e9f;
                wheelForces[0].ForceBody = new Vec3(bad, 0f, 0f);
            }
        }
    }
}
