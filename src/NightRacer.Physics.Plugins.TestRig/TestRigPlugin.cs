using System;
using NightRacer.Physics;

namespace NightRacer.Physics.Plugins.TestRig
{
    /// <summary>
    /// TEST FIXTURE (RG-023), not a handling model. It exists so that the engine adapter can be exercised with wheels that actually carry the car.
    /// The real models are RG-025 (Arcade) and RG-026 (SimLite); do not tune this for feel.
    ///
    /// Per wheel in contact (all vectors in the SDK body frame, SI units):
    ///  - suspension: linear spring-damper along the contact normal. k = m_w * (2*pi*f)^2, c = 2*zeta*sqrt(k*m_w), with m_w = MassKg / wheelCount,
    ///    f = <see cref="NaturalFrequencyHz"/> = 1.5 Hz, zeta = <see cref="DampingRatio"/> = 0.3. Normal load Fn = max(0, k*(rest - length) - c*lengthRate)
    ///    (a tyre cannot pull on the ground). A stiff bump stop (<see cref="BumpStopStiffnessFactor"/> * k) acts below <see cref="BumpStopStartM"/> of suspension length.
    ///  - drive: throttle * <see cref="DriveFractionOfWeight"/> * MassKg * g, split over the driven wheels, along the wheel heading projected on the contact plane.
    ///  - brake: brake * <see cref="BrakeFractionOfWeight"/> * MassKg * g, split over all wheels, opposing the wheel's longitudinal speed (ramped over <see cref="StopSpeedMps"/>).
    ///  - lateral: velocity damping F = -m_w * v_lat / <see cref="LateralTimeConstantS"/>.
    ///  - traction: |longitudinal, lateral| is capped at mu * Fn with mu = <see cref="MuNominal"/> * Surface.FrictionScale.
    /// Zero force for a wheel that is not in contact. No body forces. Deterministic, allocation-free, no static mutable state.
    /// </summary>
    public sealed class TestRigPlugin : IPhysicsPlugin
    {
        public const float NaturalFrequencyHz = 1.5f;
        public const float DampingRatio = 0.3f;
        public const float BumpStopStartM = 0.04f;
        public const float BumpStopStiffnessFactor = 8f;
        public const float DriveFractionOfWeight = 0.5f;
        public const float BrakeFractionOfWeight = 1.0f;
        public const float StopSpeedMps = 0.5f;
        public const float LateralTimeConstantS = 0.1f;
        public const float MuNominal = 1.0f;

        private WheelSpec[] _wheels = Array.Empty<WheelSpec>();
        private float _maxSteer;
        private float _wheelMass;
        private float _k;
        private float _c;
        private float _driveMaxN;
        private float _brakeMaxN;
        private Vec3 _com;
        private int _driven;

        public PhysicsPluginInfo Info => new PhysicsPluginInfo
        {
            Name = "testrig",
            Version = "1.0.0",
            RequiredApi = new ApiVersion(1, 0),
            Provides = PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.SurfaceAware | PhysicsCapabilities.FixedStep100Hz,
        };

        /// <summary>Spring stiffness of one wheel, N/m (valid after Initialize).</summary>
        public float SpringStiffnessNPerM => _k;

        /// <summary>Static suspension compression of a wheel carrying its share of the weight: m_w*g / k = g / (2*pi*f)^2, independent of mass.</summary>
        public static float StaticCompressionM(float gravityMps2)
        {
            float w = 2f * MathF.PI * NaturalFrequencyHz;
            return gravityMps2 / (w * w);
        }

        public void Initialize(PhysicsConfig config, VehicleSpec spec)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (!spec.Validate(out string reason)) throw new ArgumentException(reason, nameof(spec));
            _wheels = spec.Wheels;
            _maxSteer = spec.MaxSteerAngleRad;
            _com = spec.CenterOfMassBody;
            _wheelMass = spec.MassKg / _wheels.Length;
            float w = 2f * MathF.PI * NaturalFrequencyHz;
            _k = _wheelMass * w * w;
            _c = 2f * DampingRatio * MathF.Sqrt(_k * _wheelMass);
            float g = MathF.Abs(config.Gravity.Y);
            _driveMaxN = DriveFractionOfWeight * spec.MassKg * g;
            _brakeMaxN = BrakeFractionOfWeight * spec.MassKg * g;
            _driven = 0;
            foreach (WheelSpec ws in _wheels) if (ws.Driven) _driven++;
        }

        public void Reset(in VehicleState initial)
        {
            // Stateless: nothing to clear.
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            Vec3 v = state.LinearVelocityBody;
            Vec3 om = state.AngularVelocityBody;
            float drivePerWheel = _driven > 0 ? input.Throttle * _driveMaxN / _driven : 0f;
            float brakePerWheel = input.Brake * _brakeMaxN / _wheels.Length;

            for (int i = 0; i < wheelForces.Length; i++)
            {
                WheelSpec ws = _wheels[i];
                float steer = ws.Steered ? input.Steer * _maxSteer : 0f;
                var outF = new WheelForce { SteerAngleRad = steer };
                ref readonly WheelContact c = ref contacts[i];
                if (!c.InContact)
                {
                    wheelForces[i] = outF;   // zero force without contact (spec section 3)
                    continue;
                }

                // normal load: spring-damper (+ bump stop) along the contact normal
                float x = ws.SuspensionRestLengthM - c.SuspensionLengthM;
                float fn = _k * x - _c * c.SuspensionVelocityMps;
                if (c.SuspensionLengthM < BumpStopStartM) fn += BumpStopStiffnessFactor * _k * (BumpStopStartM - c.SuspensionLengthM);
                if (fn < 0f) fn = 0f;

                // wheel heading and lateral axis, projected on the contact plane
                Vec3 n = c.NormalBody;
                float sn = MathF.Sin(steer), cs = MathF.Cos(steer);
                Vec3 fwd = Project(new Vec3(sn, 0f, cs), n);
                Vec3 lat = Project(new Vec3(cs, 0f, -sn), n);

                // velocity of the contact point: v_com + omega x (p - com)
                Vec3 r = new Vec3(c.PointBody.X - _com.X, c.PointBody.Y - _com.Y, c.PointBody.Z - _com.Z);
                Vec3 vp = new Vec3(v.X + om.Y * r.Z - om.Z * r.Y, v.Y + om.Z * r.X - om.X * r.Z, v.Z + om.X * r.Y - om.Y * r.X);
                float vLong = Dot(vp, fwd);
                float vLat = Dot(vp, lat);

                float fLong = (ws.Driven ? drivePerWheel : 0f) - brakePerWheel * Clamp(vLong / StopSpeedMps, -1f, 1f);
                float fLat = -_wheelMass * vLat / LateralTimeConstantS;

                float cap = MuNominal * c.Surface.FrictionScale * fn;
                float mag = MathF.Sqrt(fLong * fLong + fLat * fLat);
                if (mag > cap && mag > 0f)
                {
                    float s = cap / mag;
                    fLong *= s;
                    fLat *= s;
                }

                outF.ForceBody = new Vec3(n.X * fn + fwd.X * fLong + lat.X * fLat,
                                          n.Y * fn + fwd.Y * fLong + lat.Y * fLat,
                                          n.Z * fn + fwd.Z * fLong + lat.Z * fLat);
                outF.SpinRateRadS = vLong / ws.RadiusM;   // visual only: rolling without slip
                wheelForces[i] = outF;
            }

            forces = default;
            telemetry = new VehicleTelemetry
            {
                SpeedMps = v.Length,
                ThrottleApplied = input.Throttle,
                BrakeApplied = input.Brake,
            };
        }

        private static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        // component of a in the plane with unit normal n, normalised (falls back to a when degenerate)
        private static Vec3 Project(Vec3 a, Vec3 n)
        {
            float d = Dot(a, n);
            Vec3 p = new Vec3(a.X - n.X * d, a.Y - n.Y * d, a.Z - n.Z * d);
            float len = p.Length;
            return len > 1e-6f ? new Vec3(p.X / len, p.Y / len, p.Z / len) : a;
        }
    }
}
