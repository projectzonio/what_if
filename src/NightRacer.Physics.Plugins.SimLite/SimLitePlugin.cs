using System;
using NightRacer.Physics;

namespace NightRacer.Physics.Plugins.SimLite
{
    /// <summary>
    /// "sim-lite": the second, algorithmically different handling model (RG-026), a reduced simulation. Where arcade-u2 shapes forces from the
    /// body velocity, this plugin integrates state and derives the forces from it. Per wheel in contact (SDK body frame, SI units):
    ///  - normal load: spring-damper along the contact normal, spring rate per axle from the natural frequency and the axle's share of the sprung mass; bump stop.
    ///  - wheel spin is a state. It is integrated each step from drive torque, brake torque and the tyre reaction, with the tyre force linearised implicitly
    ///    (Newton step on the slip-ratio slope), so the stiff spin dynamics stay stable at 50 Hz and 100 Hz without sub-stepping. Slip ratio = (spin * radius - v) / max(|v|, floor).
    ///  - tyre: lateral slip angle with a relaxation length, slip ratio and slip angle are normalised by their peak values and combined into one slip magnitude;
    ///    force = mu(Fz) * Fz * sin(C * atan(B * slip)) split by the slip direction (load sensitive mu, combined slip, no separate friction circle).
    ///  - low speed: reference speeds are floored and the force is capped at what stops the contact point's velocity in half a step (no jitter at standstill).
    ///  - brakes and driven axle: ABS-lite and TC-lite cap the brake and drive torque of a wheel at (level x the longitudinal tyre force left after its lateral demand x radius).
    ///    The handbrake is uncapped.
    /// Driveline (Driveline.cs): engine with a torque curve, slipping/locked/open clutch, reflected engine inertia, viscous differential coupling, automatic and manual gearbox.
    /// Body level: aerodynamic drag and optional downforce at the COM. No yaw stabilisation torque: stability comes from the tyres (rear lateral stiffness 1.1x).
    /// Deterministic, allocation-free in Step, no clock, no randomness, no static mutable state, no reference to any other plugin.
    /// </summary>
    public sealed class SimLitePlugin : IPhysicsPlugin
    {
        public const string PluginName = "sim-lite";
        private const int WheelSubSteps = 2;

        private SimLiteParams _p = new SimLiteParams();
        private Driveline _dl;
        private WheelSpec[] _wheels = Array.Empty<WheelSpec>();
        private float[] _k = Array.Empty<float>();
        private float[] _c = Array.Empty<float>();
        private float[] _mass = Array.Empty<float>();
        private float[] _tanPeak = Array.Empty<float>();
        private float[] _spin = Array.Empty<float>();
        private float[] _alpha = Array.Empty<float>();
        private bool[] _front = Array.Empty<bool>();
        private bool[] _driven = Array.Empty<bool>();
        private int _nDriven;
        private Vec3 _com;
        private float _maxSteer;
        private float _airDensity;
        private float _forceCap;
        private float _bn;
        private float _steerAngle;

        public PhysicsPluginInfo Info => new PhysicsPluginInfo
        {
            Name = PluginName,
            Version = "1.1.0",
            RequiredApi = new ApiVersion(1, 1),
            Provides = PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.BodyForces | PhysicsCapabilities.Telemetry | PhysicsCapabilities.SurfaceAware
                       | PhysicsCapabilities.FixedStep100Hz | PhysicsCapabilities.GearboxTelemetry | PhysicsCapabilities.Boost,
        };

        /// <summary>The parameters in use (valid after Initialize). Treat as read-only.</summary>
        public SimLiteParams Parameters => _p;

        /// <summary>Where the active handling came from: a file path, <see cref="SimLiteHandling.DefaultsSource"/> or "explicit parameters" (valid after Initialize).</summary>
        public string HandlingSource { get; private set; } = SimLiteHandling.DefaultsSource;

        /// <summary>Why an override file was rejected (empty when none was given or it was accepted). The host cannot see this yet (SDK proposal for RG-028).</summary>
        public string HandlingError { get; private set; } = "";

        /// <summary>The host's call: handling from the interim carrier (<see cref="SimLiteHandling.Load"/>), compiled defaults without it.</summary>
        public void Initialize(PhysicsConfig config, VehicleSpec spec)
        {
            SimLiteParams p = SimLiteHandling.Load(out string source, out string error);
            Initialize(config, spec, p);
            HandlingSource = source;
            HandlingError = error;
        }

        /// <summary>Initialize with explicit parameters (tests, tools, variants).</summary>
        public void Initialize(PhysicsConfig config, VehicleSpec spec, SimLiteParams parameters)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (!spec.Validate(out string reason)) throw new ArgumentException(reason, nameof(spec));
            if (!parameters.Validate(out reason)) throw new ArgumentException(reason, nameof(parameters));
            _p = parameters.Clone();
            HandlingSource = "explicit parameters";
            HandlingError = "";
            Setup(config, spec);
        }

        private void Setup(PhysicsConfig config, VehicleSpec spec)
        {
            _wheels = spec.Wheels;
            int n = _wheels.Length;
            _com = spec.CenterOfMassBody;
            _maxSteer = spec.MaxSteerAngleRad;
            _airDensity = config.AirDensity;
            _forceCap = 0.5f * config.MaxForceN;
            _bn = MathF.Tan(MathF.PI / (2f * _p.ShapeC));

            // front/rear by position relative to the COM; the sprung mass splits by the COM position
            float comZ = _com.Z;
            _front = new bool[n];
            _driven = new bool[n];
            float zf = 0f, zr = 0f;
            int nf = 0, nr = 0;
            _nDriven = 0;
            float rDriven = 0f;
            for (int i = 0; i < n; i++)
            {
                _front[i] = _wheels[i].AttachmentBody.Z > comZ;
                if (_front[i]) { zf += _wheels[i].AttachmentBody.Z; nf++; }
                else { zr += _wheels[i].AttachmentBody.Z; nr++; }
                _driven[i] = _wheels[i].Driven;
                if (_driven[i]) { _nDriven++; rDriven += _wheels[i].RadiusM; }
            }

            bool both = nf > 0 && nr > 0;
            float frontShare = both ? (comZ - zr / nr) / (zf / nf - zr / nr) : 0.5f;
            _mass = new float[n];
            _k = new float[n];
            _c = new float[n];
            _tanPeak = new float[n];
            _spin = new float[n];
            _alpha = new float[n];
            float tanPeak = MathF.Tan(_p.LatPeakDeg * MathF.PI / 180f);
            for (int i = 0; i < n; i++)
            {
                _mass[i] = both ? spec.MassKg * (_front[i] ? frontShare / nf : (1f - frontShare) / nr) : spec.MassKg / n;
                float w = 2f * MathF.PI * (_front[i] ? _p.FrontHz : _p.RearHz);
                _k[i] = _mass[i] * w * w;
                _c[i] = 2f * _p.DampingRatio * MathF.Sqrt(_k[i] * _mass[i]);
                _tanPeak[i] = tanPeak / (_front[i] ? _p.FrontLatScale : _p.RearLatScale);
            }

            _dl = new Driveline(_p, _nDriven > 0 ? rDriven / _nDriven : _wheels[0].RadiusM);
            _steerAngle = 0f;
        }

        public void Reset(in VehicleState initial)
        {
            _steerAngle = 0f;
            float vz = initial.LinearVelocityBody.Z;
            for (int i = 0; i < _spin.Length; i++)
            {
                _spin[i] = vz / _wheels[i].RadiusM;
                _alpha[i] = 0f;
            }

            _dl.Reset(vz);
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            Vec3 v = state.LinearVelocityBody;
            Vec3 om = state.AngularVelocityBody;
            float vLong = v.Z;

            // steering: first-order actuator towards the target; the lock shrinks with speed
            float scale = 1f - Clamp((MathF.Abs(vLong) - _p.SteerScaleStartMps) / (_p.SteerScaleEndMps - _p.SteerScaleStartMps), 0f, 1f) * (1f - _p.SteerMinScale);
            float target = Clamp(input.Steer, -1f, 1f) * _maxSteer * scale;
            _steerAngle += (target - _steerAngle) * (dt / (_p.SteerTimeConstantS + dt));

            // driveline from the driven wheel speed at the start of the step
            float wDriven = 0f;
            for (int i = 0; i < _spin.Length; i++) if (_driven[i]) wDriven += _spin[i];
            wDriven = _nDriven > 0 ? wDriven / _nDriven : vLong / _wheels[0].RadiusM;
            _dl.Update(dt, in input, vLong, wDriven);
            float driveShare = _nDriven > 0 ? _dl.WheelTorqueNm / _nDriven : 0f;
            float reflectedShare = _nDriven > 0 ? _dl.ReflectedInertia / _nDriven : 0f;
            float pedal = _dl.WheelBrake;
            float handbrake = input.Handbrake;
            float halfOverDt = 0.5f / dt;

            for (int i = 0; i < wheelForces.Length; i++)
            {
                WheelSpec ws = _wheels[i];
                float rad = ws.RadiusM;
                bool front = _front[i];
                float steer = ws.Steered ? _steerAngle : 0f;
                float inertia = _p.WheelInertiaKgM2 + (_driven[i] ? reflectedShare : 0f);
                float td = 0f;
                if (_driven[i])
                {
                    td = driveShare;
                    if (_nDriven > 1) td += _p.DiffLockNmsPerRad * (wDriven - _spin[i]);
                }

                float tbPedal = pedal * (front ? _p.BrakeTorqueFrontNm : _p.BrakeTorqueRearNm);
                float tbHand = front ? 0f : handbrake * _p.HandbrakeTorqueRearNm;
                var outF = new WheelForce { SteerAngleRad = steer };
                ref readonly WheelContact c = ref contacts[i];
                if (!c.InContact)
                {
                    // free wheel: only the drive and the brakes act, no force (spec section 3)
                    _spin[i] = Shrink(_spin[i] + dt * td / inertia, dt * (tbPedal + tbHand) / inertia);
                    _alpha[i] = 0f;
                    outF.SpinRateRadS = _spin[i];
                    wheelForces[i] = outF;
                    continue;
                }

                // normal load: spring-damper (+ bump stop) along the contact normal
                float x = ws.SuspensionRestLengthM - c.SuspensionLengthM;
                float fn = _k[i] * x - _c[i] * c.SuspensionVelocityMps;
                if (c.SuspensionLengthM < _p.BumpStopStartM) fn += _p.BumpStopFactor * _k[i] * (_p.BumpStopStartM - c.SuspensionLengthM);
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

                // peak tyre force D with load sensitivity
                float mu = _p.Mu0 * (1f - _p.LoadSensitivity * (fn - _p.NominalLoadN) / _p.NominalLoadN);
                if (mu < 0.25f * _p.Mu0) mu = 0.25f * _p.Mu0;
                float d = mu * fn * c.Surface.FrictionScale;

                // slip angle with a relaxation length (the car's velocity is fixed within the step)
                float vrefL = MathF.Max(MathF.Abs(vl), _p.LowSpeedLongMps);
                float vrefA = MathF.Max(MathF.Abs(vl), _p.LowSpeedLatMps);
                _alpha[i] += (vt / vrefA - _alpha[i]) * (vrefA * dt / (_p.RelaxLengthM + vrefA * dt));
                float sy = _alpha[i] / _tanPeak[i];

                // assists cap the torques at the longitudinal force the tyre has left after its lateral demand (friction-ellipse budget, at least 15 %)
                float lateralUse = MathF.Sin(_p.ShapeC * MathF.Atan(_bn * MathF.Abs(sy)));
                float cap = d * MathF.Sqrt(MathF.Max(0.0225f, 1f - lateralUse * lateralUse)) * rad;
                // a wheel already beyond its peak slip gets the cap cut to 60 % (the assists release it back onto the rising part of the curve;
                // without this a spinning or locked wheel would stay on the sliding branch, where the capped torque still exceeds the tyre force)
                float slipPast = MathF.Abs((_spin[i] * rad - vl) / vrefL) / _p.LongPeakSlip - 1f;
                float release = 1f - 0.4f * Clamp(slipPast, 0f, 1f);
                if (_p.TcLevel > 0f) td = Clamp(td, -_p.TcLevel * cap * release, _p.TcLevel * cap * release);
                float tb = tbPedal;
                if (_p.AbsLevel > 0f && tb > _p.AbsLevel * cap * release) tb = _p.AbsLevel * cap * release;
                tb += tbHand;

                // wheel spin: WheelSubSteps backward-Euler steps, each solved by a few Newton iterations on the full tyre curve (the car velocity is held)
                float h = dt / WheelSubSteps;
                float w0 = _spin[i];
                float w = w0;
                float brakeUsed = 0f;
                bool held = false;
                for (int s = 0; s < WheelSubSteps; s++)
                {
                    w = SolveWheel(w, h, inertia, rad, vl, vrefL, sy, d, td, tb, out float bu, out bool hs);
                    brakeUsed += bu / WheelSubSteps;
                    held |= hs;
                }

                _spin[i] = w;
                float kappaNew = (w * rad - vl) / vrefL;

                // longitudinal force on the car: what the wheel's torque balance says it transmits (drive - brake - inertia * acceleration) / radius, capped at the peak.
                // Only a wheel the brake holds at zero spin takes the sliding force from the tyre curve. This keeps a rolling wheel from producing the kilonewton
                // spikes a slightly unconverged slip would give at low speed. The lateral force comes from the tyre curve with the updated slip.
                Tyre(kappaNew / _p.LongPeakSlip, sy, d, out float fxLaw, out float fy, out _);
                float fx = held ? fxLaw : Clamp((td - brakeUsed - inertia * (w - w0) / dt) / rad, -d, d);
                float cm = _mass[i] * halfOverDt;
                float capLat = cm * MathF.Abs(vt);
                if (MathF.Abs(fy) > capLat) fy = fy < 0f ? -capLat : capLat;
                // a force against the contact velocity may not reverse it within a step (brake, engine brake, rolling), but the pedal-driven torque may:
                // a car rolling back on a slope must be able to turn round, where the cap (proportional to the creep speed) would hold it in a creeping balance with gravity (RG-077)
                bool drivingAgainstRoll = _dl.DriveDemand > 0.05f && td * vl < 0f;
                if (fx * vl < 0f && !drivingAgainstRoll)
                {
                    float capLong = cm * MathF.Abs(vl);
                    if (MathF.Abs(fx) > capLong) fx = fx < 0f ? -capLong : capLong;
                }

                fx -= (_p.RollingCoefficient + c.Surface.RollingResistance) * fn * Clamp(vl / 0.5f, -1f, 1f);

                var f = new Vec3(nrm.X * fn + fwd.X * fx + lat.X * fy,
                                 nrm.Y * fn + fwd.Y * fx + lat.Y * fy,
                                 nrm.Z * fn + fwd.Z * fx + lat.Z * fy);
                float len = f.Length;
                if (len > _forceCap) f = f * (_forceCap / len);
                outF.ForceBody = f;
                outF.SpinRateRadS = _spin[i];
                outF.SlipRatio = kappaNew;
                outF.SlipAngleRad = MathF.Atan(_alpha[i]);
                wheelForces[i] = outF;
            }

            // body forces: drag and optional downforce at the COM
            float speed = v.Length;
            float drag = 0.5f * _airDensity * _p.DragArea * speed;
            var body = new Vec3(-drag * v.X, -0.5f * _airDensity * _p.DownforceArea * vLong * vLong, -drag * v.Z);
            forces = new VehicleForces { ForceBody = body, TorqueBody = new Vec3(0f, 0f, 0f) };

            telemetry = new VehicleTelemetry
            {
                SpeedMps = speed,
                EngineRpm = _dl.Rpm,
                Gear = _dl.Gear,
                ThrottleApplied = _dl.DriveDemand,
                BrakeApplied = pedal,
            };
        }

        // One backward-Euler step of the wheel spin: inertia (w' - w) / h = td - brake - R Fx(w'), solved with damped Newton iterations. The brake is dry friction:
        // it opposes the direction the wheel would turn and holds it at zero while the net torque is below it. The tyre derivative can be negative past the
        // peak (the wheel then locks or spins up, as it should); the Jacobian uses a never-negative stiffness (see Tyre), so the iteration keeps a descent direction.
        private float SolveWheel(float w, float h, float inertia, float rad, float vl, float vref, float sy, float d, float td, float tb, out float brakeUsed, out bool held)
        {
            brakeUsed = 0f;
            held = false;
            float sign = w > 1e-4f ? 1f : (w < -1e-4f ? -1f : 0f);
            if (tb > 0f && sign == 0f)
            {
                float free = NewtonWheel(w, h, inertia, rad, vl, vref, sy, d, td, 0f);
                sign = free > 0f ? 1f : (free < 0f ? -1f : 0f);
            }

            float result = NewtonWheel(w, h, inertia, rad, vl, vref, sy, d, td, sign * tb);
            if (tb > 0f && sign != 0f && result * sign < 0f)
            {
                held = true;
                return 0f;
            }

            brakeUsed = sign * tb;
            return result;
        }

        private float NewtonWheel(float w0, float h, float inertia, float rad, float vl, float vref, float sy, float d, float td, float brakeSigned)
        {
            float i0 = inertia / h;
            float w = w0;
            for (int it = 0; it < 4; it++)
            {
                Tyre((w * rad - vl) / vref / _p.LongPeakSlip, sy, d, out float fx, out _, out float dFxDsx);
                float residual = i0 * (w - w0) + rad * fx - td + brakeSigned;
                float jac = i0 + rad * rad * (dFxDsx / _p.LongPeakSlip) / vref;   // >= i0: a step is never larger than an explicit one
                w -= residual / jac;
            }

            return w;
        }

        // Combined-slip tyre force. sx, sy: slip ratio and tangent of the slip angle, each divided by its peak value. d: peak force.
        // dFxDsx: stiffness of fx against sx (N per unit normalised slip) for the implicit wheel step: the larger of tangent and secant, so it is never negative.
        private void Tyre(float sx, float sy, float d, out float fx, out float fy, out float dFxDsx)
        {
            float s = MathF.Sqrt(sx * sx + sy * sy);
            if (s < 1e-6f)
            {
                fx = 0f;
                fy = 0f;
                dFxDsx = d * _p.ShapeC * _bn;
                return;
            }

            float bs = _bn * s;
            float arg = _p.ShapeC * MathF.Atan(bs);
            float shape = MathF.Sin(arg);
            float k = d * shape / s;
            fx = k * sx;
            fy = -k * sy;
            float dShape = MathF.Cos(arg) * _p.ShapeC * _bn / (1f + bs * bs);
            float cx = sx / s;
            // tangent, but never below the secant through the origin: a Newton step from the saturated range then cannot jump over zero slip
            float tangent = d * (dShape * cx * cx + shape / s * (1f - cx * cx));
            dFxDsx = tangent > k ? tangent : k;
        }

        // moves v towards zero by at most b, never past it (Coulomb-type brake on a spinning wheel)
        private static float Shrink(float v, float b)
        {
            if (v > b) return v - b;
            if (v < -b) return v + b;
            return 0f;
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
