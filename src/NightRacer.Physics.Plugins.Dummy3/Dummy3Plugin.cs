using System;
using NightRacer.Physics;

namespace NightRacer.Physics.Plugins.Dummy3
{
    /// <summary>
    /// RG-028 gate fixture: the THIRD physics DLL, added without touching the core. Unlike Dummy it keeps state (a step counter cleared by Reset)
    /// and reacts to the speed: drive force fades out linearly up to <see cref="TopSpeedMps"/>, the brake opposes the longitudinal velocity,
    /// and a toy two-speed "gear" shows in the telemetry. It only uses the SDK contract (no handling file, no other reference). Not a vehicle model.
    /// </summary>
    public sealed class Dummy3Plugin : IPhysicsPlugin
    {
        public const float DriveForceN = 3000f;
        public const float BrakeForceN = 6000f;
        public const float TopSpeedMps = 40f;

        private WheelSpec[] _wheels = Array.Empty<WheelSpec>();
        private float _maxSteer;
        private int _driven;
        private int _steps;

        /// <summary>Steps since the last Reset (state the host must be able to clear).</summary>
        public int StepsSinceReset => _steps;

        public PhysicsPluginInfo Info => new PhysicsPluginInfo
        {
            Name = "dummy-3",
            Version = "1.0.0",
            RequiredApi = new ApiVersion(1, 0),
            Provides = PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.BodyForces | PhysicsCapabilities.Telemetry | PhysicsCapabilities.FixedStep100Hz | PhysicsCapabilities.GearboxTelemetry,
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
            _steps = 0;
        }

        public void Reset(in VehicleState initial)
        {
            _steps = 0;
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            _steps++;
            float vz = state.LinearVelocityBody.Z;
            float fade = 1f - Math.Min(Math.Abs(vz) / TopSpeedMps, 1f);
            float drive = _driven > 0 ? input.Throttle * DriveForceN * fade / _driven : 0f;
            float brake = input.Brake * BrakeForceN * (vz > 0.05f ? -1f : vz < -0.05f ? 1f : 0f) / Math.Max(_wheels.Length, 1);
            for (int i = 0; i < wheelForces.Length; i++)
            {
                WheelSpec w = _wheels[i];
                bool contact = contacts[i].InContact;
                wheelForces[i] = new WheelForce
                {
                    ForceBody = contact ? new Vec3(0f, 0f, (w.Driven ? drive : 0f) + brake) : default,
                    SteerAngleRad = w.Steered ? input.Steer * _maxSteer : 0f,
                };
            }
            forces = default;
            float speed = state.LinearVelocityBody.Length;
            telemetry = new VehicleTelemetry
            {
                SpeedMps = speed,
                EngineRpm = 900f + 80f * speed,
                Gear = speed < 15f ? 1 : 2,
                ThrottleApplied = input.Throttle,
                BrakeApplied = input.Brake,
            };
        }
    }
}
