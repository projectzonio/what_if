using System;
using NightRacer.Physics;

namespace NightRacer.Physics.Plugins.Dummy
{
    /// <summary>
    /// Test plugin: a constant forward drive force (SDK +Z, body frame) split over the driven wheels while throttle > 0, zero otherwise.
    /// Steered wheels report steer * MaxSteerAngle. Not a vehicle model.
    /// </summary>
    public sealed class DummyPlugin : IPhysicsPlugin
    {
        public const float DriveForceN = 1000f;

        private WheelSpec[] _wheels = Array.Empty<WheelSpec>();
        private float _maxSteer;
        private int _driven;

        public PhysicsPluginInfo Info => new PhysicsPluginInfo
        {
            Name = "dummy",
            Version = "1.0.0",
            RequiredApi = new ApiVersion(1, 0),
            Provides = PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.BodyForces | PhysicsCapabilities.Telemetry | PhysicsCapabilities.FixedStep100Hz,
        };

        public void Initialize(PhysicsConfig config, VehicleSpec spec)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (!spec.Validate(out string reason)) throw new ArgumentException(reason, nameof(spec));
            _wheels = spec.Wheels;
            _maxSteer = spec.MaxSteerAngleRad;
            _driven = 0;
            foreach (WheelSpec w in _wheels) if (w.Driven) _driven++;
        }

        public void Reset(in VehicleState initial)
        {
            // Stateless: nothing to clear.
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            bool drive = input.Throttle > 0f && _driven > 0;
            float perWheel = drive ? DriveForceN / _driven : 0f;
            for (int i = 0; i < wheelForces.Length; i++)
            {
                WheelSpec w = _wheels[i];
                wheelForces[i] = new WheelForce
                {
                    ForceBody = new Vec3(0f, 0f, w.Driven ? perWheel : 0f),
                    SteerAngleRad = w.Steered ? input.Steer * _maxSteer : 0f,
                };
            }
            forces = default;
            telemetry = new VehicleTelemetry
            {
                SpeedMps = state.LinearVelocityBody.Length,
                ThrottleApplied = input.Throttle,
                BrakeApplied = input.Brake,
            };
        }
    }
}
