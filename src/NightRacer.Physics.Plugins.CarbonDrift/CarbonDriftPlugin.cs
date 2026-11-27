using System;
using NightRacer.Physics;

namespace NightRacer.Physics.Plugins.CarbonDrift
{
    /// <summary>
    /// "carbon-drift" (RG-029): a second arcade character for drifting, built on the arcade-u2 structure (code copied, no assembly reference). Not a simulation.
    /// Differences from arcade-u2: one grip curve per axle (loose rear, biting front), a speed transition from grip to drift (rear curve, yaw damping,
    /// throttle-induced rear grip loss) and a countersteer assist driven by the body side-slip (assist.countersteerStrength, 0 = off).
    /// All numbers come from a <see cref="HandlingProfile"/> (defaults compiled in; an override file via <see cref="HandlingLoader"/>).
    ///
    /// Per wheel in contact (SDK body frame, SI units; forces go out only through <see cref="WheelForce"/> and <see cref="VehicleForces"/>):
    ///  - normal load: spring-damper along the contact normal. Free length = SuspensionRestLengthM, so the spring only pushes when length &lt; rest
    ///    (static compression g/(2*pi*f)^2, equal on all wheels because the sprung mass is shared by the COM position); bump stop below BumpStopStartM.
    ///  - lateral: F = -mu*Fn*shape(slip angle); shape peaks at the axle's PeakSlipDeg and falls to its SlideRatio when sliding (a grip curve, not a Pacejka fit).
    ///    The reference speed of the slip angle never drops below LowSpeedMps, and the force is limited to what stops the wheel's lateral velocity in
    ///    0.4 steps, which keeps the low-speed behaviour stable at 50 and 100 Hz.
    ///  - longitudinal: engine drive on the driven wheels, brake torque per axle (+ handbrake on the rear), rolling resistance; friction circle
    ///    |F| &lt;= mu*Fn with mu = TyreMu * axle grip * Surface.FrictionScale (scales both components, so braking or driving hard reduces side grip).
    ///  - steering: the input is a target; the angle follows with a rate limit and its lock shrinks with speed (SteerSpeedStartMps..EndMps -> SteerMinScale).
    /// Body level: aerodynamic drag (and optional downforce) at the COM, plus a yaw torque that damps only the yaw rate above what the steering asks for
    /// (bicycle yaw rate of the current angle, capped at MaxYawRate): the drift stabilisation. The handbrake reduces it, so a handbrake slide is possible.
    /// Deterministic, allocation-free in Step, no clock, no randomness, no static mutable state.
    /// </summary>
    public sealed class CarbonDriftPlugin : IPhysicsPlugin
    {
        public const string PluginName = "carbon-drift";

        private HandlingProfile _p = HandlingProfile.Default();
        private Gearbox _gb;
        private WheelSpec[] _wheels = Array.Empty<WheelSpec>();
        private float[] _k = Array.Empty<float>();
        private float[] _c = Array.Empty<float>();
        private float[] _mass = Array.Empty<float>();
        private bool[] _front = Array.Empty<bool>();
        private Vec3 _com;
        private float _maxSteer;
        private float _wheelbase;
        private float _inertiaYaw;
        private float _airDensity;
        private float _forceCap;
        private int _driven;
        private float _frontB;
        private float _frontC;
        private float _steer;
        private float _steerAngle;

        public PhysicsPluginInfo Info => new PhysicsPluginInfo
        {
            Name = PluginName,
            Version = "1.0.0",
            RequiredApi = new ApiVersion(1, 1),
            Provides = PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.BodyForces | PhysicsCapabilities.Telemetry | PhysicsCapabilities.SurfaceAware
                       | PhysicsCapabilities.FixedStep100Hz | PhysicsCapabilities.GearboxTelemetry | PhysicsCapabilities.Boost,
        };

        /// <summary>Where the active handling came from: a file path or <see cref="HandlingLoader.DefaultsSource"/> (valid after Initialize).</summary>
        public string HandlingSource { get; private set; } = HandlingLoader.DefaultsSource;

        /// <summary>Empty when the handling loaded fine; otherwise why the override file was rejected (the defaults are in use then).</summary>
        public string HandlingError { get; private set; } = "";

        /// <summary>The handling in use (valid after Initialize). Treat as read-only.</summary>
        public HandlingProfile Handling => _p;

        public void Initialize(PhysicsConfig config, VehicleSpec spec)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (!spec.Validate(out string reason)) throw new ArgumentException(reason, nameof(spec));
            _p = HandlingLoader.Load(out string source, out string error);
            HandlingSource = source;
            HandlingError = error;
            Setup(config, spec);
        }

        /// <summary>Initialize with an explicit profile instead of the loader (tests, tools).</summary>
        public void Initialize(PhysicsConfig config, VehicleSpec spec, HandlingProfile profile)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!spec.Validate(out string reason)) throw new ArgumentException(reason, nameof(spec));
            if (!profile.Validate(out reason)) throw new ArgumentException(reason, nameof(profile));
            _p = profile;
            HandlingSource = "explicit profile";
            HandlingError = "";
            Setup(config, spec);
        }

        private void Setup(PhysicsConfig config, VehicleSpec spec)
        {
            _wheels = spec.Wheels;
            int n = _wheels.Length;
            _com = spec.CenterOfMassBody;
            _maxSteer = spec.MaxSteerAngleRad;
            _inertiaYaw = spec.InertiaDiagonalKgM2.Y;
            _airDensity = config.AirDensity;
            _forceCap = 0.5f * config.MaxForceN;

            // front/rear group by position relative to the COM; sprung mass shares from the COM position so that the static compression is equal everywhere
            float comZ = spec.CenterOfMassBody.Z;
            _front = new bool[n];
            float zf = 0f, zr = 0f;
            int nf = 0, nr = 0;
            for (int i = 0; i < n; i++)
            {
                _front[i] = _wheels[i].AttachmentBody.Z > comZ;
                if (_front[i]) { zf += _wheels[i].AttachmentBody.Z; nf++; }
                else { zr += _wheels[i].AttachmentBody.Z; nr++; }
            }

            bool both = nf > 0 && nr > 0;
            float a = both ? zf / nf - comZ : 1f;
            float b = both ? comZ - zr / nr : 1f;
            _wheelbase = both ? a + b : 1f;
            float frontShare = both ? b / (a + b) : 0.5f;
            _mass = new float[n];
            _k = new float[n];
            _c = new float[n];
            float w = 2f * MathF.PI * _p.SuspensionHz;
            _driven = 0;
            float rDriven = 0f;
            for (int i = 0; i < n; i++)
            {
                _mass[i] = both ? spec.MassKg * (_front[i] ? frontShare / nf : (1f - frontShare) / nr) : spec.MassKg / n;
                _k[i] = _mass[i] * w * w;
                _c[i] = 2f * _p.SuspensionZeta * MathF.Sqrt(_k[i] * _mass[i]);
                if (_wheels[i].Driven) { _driven++; rDriven += _wheels[i].RadiusM; }
            }

            rDriven = _driven > 0 ? rDriven / _driven : _wheels[0].RadiusM;

            // grip curve F = sin(C*atan(B*slip)): value SlideRatio far beyond the peak, peak at PeakSlipDeg. The front curve is fixed; the rear curve
            // blends with the speed (see RearCurve), so only the front constants are precomputed.
            CurveConstants(_p.FrontSlideRatio, _p.FrontPeakSlipDeg, out _frontB, out _frontC);

            _gb = new Gearbox(_p, rDriven);
            _steer = 0f;
            _steerAngle = 0f;
        }

        // C and B of F = sin(C*atan(B*slip)) for a slide ratio and a peak slip angle (degrees)
        private static void CurveConstants(float slideRatio, float peakDeg, out float b, out float c)
        {
            c = (MathF.PI - MathF.Asin(slideRatio)) / (0.5f * MathF.PI);
            b = MathF.Tan(MathF.PI / (2f * c)) / (peakDeg * MathF.PI / 180f);
        }

        public void Reset(in VehicleState initial)
        {
            _steer = 0f;
            _steerAngle = 0f;
            _gb.Reset(initial.LinearVelocityBody.Z);
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            Vec3 v = state.LinearVelocityBody;
            Vec3 om = state.AngularVelocityBody;
            float vLong = v.Z;

            _gb.Update(dt, in input, vLong);

            // steering: rate-limited target, lock shrinks with speed
            float target = Clamp(input.Steer, -1f, 1f);
            float rate = (target * _steer >= 0f && MathF.Abs(target) > MathF.Abs(_steer)) ? _p.SteerRate : _p.SteerReturnRate;
            float stepMax = rate * dt;
            float diff = target - _steer;
            _steer += diff > stepMax ? stepMax : (diff < -stepMax ? -stepMax : diff);
            float t = Clamp((MathF.Abs(vLong) - _p.SteerSpeedStartMps) / (_p.SteerSpeedEndMps - _p.SteerSpeedStartMps), 0f, 1f);
            _steerAngle = _steer * _maxSteer * (1f - t * (1f - _p.SteerMinScale));

            // grip -> drift transition (0 = grip, 1 = drift) from the speed; the rear curve and the damping follow it
            float drift = Smooth01((MathF.Abs(vLong) - _p.TransitionStartMps) / (_p.TransitionEndMps - _p.TransitionStartMps));
            float rearSlide = _p.FrontSlideRatio + (_p.RearSlideRatio - _p.FrontSlideRatio) * drift;
            float rearPeak = _p.FrontPeakSlipDeg + (_p.RearPeakSlipDeg - _p.FrontPeakSlipDeg) * drift;
            CurveConstants(rearSlide, rearPeak, out float rearB, out float rearC);
            float rearGripScale = 1f - _p.PowerOversteerLoss * drift * Clamp(_gb.DriveDemand, 0f, 1f);

            // countersteer assist: steer toward the direction of travel once the side-slip is beyond the start angle
            float sideslip = vLong > _p.CountersteerMinSpeed * 0.5f ? MathF.Atan2(v.X, vLong) : 0f;
            _steerAngle = Clamp(_steerAngle + CountersteerAngle(sideslip, vLong), -_maxSteer, _maxSteer);

            float drivePerWheel = _driven > 0 ? _gb.DriveForceN / _driven : 0f;
            float handbrake = input.Handbrake;
            float wheelBrake = _gb.WheelBrake;

            // RG-034 rpm assist: low engine rpm costs the front axle some lateral grip (mild understeer), full grip from FullGripRpmFraction x redline
            float rpmFull = _p.FullGripRpmFraction * _p.RedlineRpm;
            float rpmT = Clamp((_gb.Rpm - _p.IdleRpm) / MathF.Max(rpmFull - _p.IdleRpm, 1f), 0f, 1f);
            float frontLatScale = 1f - _p.LowRpmFrontGripLoss * (1f - rpmT);

            for (int i = 0; i < wheelForces.Length; i++)
            {
                WheelSpec ws = _wheels[i];
                float steer = ws.Steered ? _steerAngle : 0f;
                var outF = new WheelForce { SteerAngleRad = steer, SpinRateRadS = vLong / ws.RadiusM };
                ref readonly WheelContact c = ref contacts[i];
                if (!c.InContact)
                {
                    wheelForces[i] = outF;   // zero force without contact (spec section 3)
                    continue;
                }

                // normal load: spring-damper (+ bump stop) along the contact normal
                float x = ws.SuspensionRestLengthM - c.SuspensionLengthM;
                float fn = _k[i] * x - _c[i] * c.SuspensionVelocityMps;
                if (c.SuspensionLengthM < _p.BumpStopStartM) fn += _p.BumpStopStiffnessFactor * _k[i] * (_p.BumpStopStartM - c.SuspensionLengthM);
                if (fn < 0f) fn = 0f;

                // wheel heading and lateral axis, projected on the contact plane
                Vec3 nrm = c.NormalBody;
                float sn = MathF.Sin(steer), cs = MathF.Cos(steer);
                Vec3 fwd = Project(new Vec3(sn, 0f, cs), nrm);
                Vec3 lat = Project(new Vec3(cs, 0f, -sn), nrm);

                // velocity of the contact point: v_com + omega x (p - com)
                Vec3 r = new Vec3(c.PointBody.X - _com.X, c.PointBody.Y - _com.Y, c.PointBody.Z - _com.Z);
                Vec3 vp = new Vec3(v.X + om.Y * r.Z - om.Z * r.Y, v.Y + om.Z * r.X - om.X * r.Z, v.Z + om.X * r.Y - om.Y * r.X);
                float vl = Dot(vp, fwd);
                float vt = Dot(vp, lat);

                float mu = _p.TyreMu * (_front[i] ? _p.FrontGrip : _p.RearGrip * rearGripScale) * c.Surface.FrictionScale;
                float cap = mu * fn;
                float ramp = Clamp(vl / 0.5f, -1f, 1f);

                // longitudinal demand: drive, brakes, rolling resistance
                float fLong = ws.Driven ? drivePerWheel : 0f;
                float brakeTorque = wheelBrake * (_front[i] ? _p.BrakeTorqueFront : _p.BrakeTorqueRear);
                if (!_front[i]) brakeTorque += handbrake * _p.HandbrakeTorqueRear;
                fLong -= brakeTorque / ws.RadiusM * ramp;
                fLong -= (_p.RollingCoefficient + c.Surface.RollingResistance) * fn * ramp;

                // lateral from the grip curve
                float vref = MathF.Max(MathF.Abs(vl), _p.LowSpeedMps);
                float alpha = MathF.Atan2(vt, vref);
                float a = MathF.Abs(alpha);
                float shape = _front[i] ? MathF.Sin(_frontC * MathF.Atan(_frontB * a)) : MathF.Sin(rearC * MathF.Atan(rearB * a));
                float fLat = -(_front[i] ? cap * frontLatScale : cap) * (alpha < 0f ? -shape : shape);
                float stable = 0.4f * _mass[i] * MathF.Abs(vt) / dt;
                if (MathF.Abs(fLat) > stable) fLat = fLat < 0f ? -stable : stable;

                // friction circle
                float mag = MathF.Sqrt(fLong * fLong + fLat * fLat);
                if (mag > cap && mag > 0f)
                {
                    float s = cap / mag;
                    fLong *= s;
                    fLat *= s;
                }

                var f = new Vec3(nrm.X * fn + fwd.X * fLong + lat.X * fLat,
                                 nrm.Y * fn + fwd.Y * fLong + lat.Y * fLat,
                                 nrm.Z * fn + fwd.Z * fLong + lat.Z * fLat);
                float len = f.Length;
                if (len > _forceCap) f = f * (_forceCap / len);
                outF.ForceBody = f;
                outF.SlipRatio = cap > 0f ? fLong / cap : 0f;   // friction utilisation (-1..1), not a wheel-speed slip: this model has no wheel spin state
                outF.SlipAngleRad = alpha;
                wheelForces[i] = outF;
            }

            // body forces: drag and downforce at the COM, drift stabilisation yaw torque
            float speed = v.Length;
            float drag = 0.5f * _airDensity * _p.DragArea * speed;
            var body = new Vec3(-drag * v.X, -0.5f * _airDensity * _p.DownforceArea * vLong * vLong, -drag * v.Z);
            float yawTorque = StabilityTorque(om.Y, vLong, handbrake, _p.YawDamp + (_p.YawDampDrift - _p.YawDamp) * drift);
            forces = new VehicleForces { ForceBody = body, TorqueBody = new Vec3(0f, yawTorque, 0f) };

            telemetry = new VehicleTelemetry
            {
                SpeedMps = speed,
                EngineRpm = _gb.Rpm,
                Gear = _gb.Gear,
                ThrottleApplied = _gb.DriveDemand,
                BrakeApplied = wheelBrake,
            };
        }

        private float CountersteerAngle(float sideslip, float vLong)
        {
            if (_p.CountersteerStrength <= 0f) return 0f;
            float start = _p.CountersteerStartDeg * MathF.PI / 180f;
            float excess = MathF.Abs(sideslip) - start;
            if (excess <= 0f) return 0f;
            float fade = Clamp((MathF.Abs(vLong) - _p.CountersteerMinSpeed) / _p.CountersteerMinSpeed, 0f, 1f);
            float angle = MathF.Min(_p.CountersteerStrength * excess, _p.CountersteerMaxDeg * MathF.PI / 180f) * fade;
            return sideslip < 0f ? -angle : angle;
        }

        private static float Smooth01(float x)
        {
            x = Clamp(x, 0f, 1f);
            return x * x * (3f - 2f * x);
        }

        private float StabilityTorque(float yawRate, float vLong, float handbrake, float damp)
        {
            if (damp <= 0f) return 0f;
            float desired = vLong * MathF.Tan(_steerAngle) / _wheelbase;
            desired = Clamp(desired, -_p.MaxYawRate, _p.MaxYawRate);
            float excess;
            if (yawRate * desired > 0f) excess = MathF.Abs(yawRate) > MathF.Abs(desired) ? yawRate - desired : 0f;
            else excess = yawRate;
            float speedFade = Clamp(MathF.Abs(vLong) / _p.StabilityMinSpeed, 0f, 1f);
            float scale = (1f - _p.HandbrakeRelief * handbrake) * speedFade;
            return -_inertiaYaw * damp * excess * scale;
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
