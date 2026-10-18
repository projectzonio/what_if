using System;
using NightRacer.Physics;

namespace NightRacer.Physics.Plugins.SimLite
{
    /// <summary>
    /// Engine, clutch and gearbox of the sim-lite plugin. Allocation-free after construction; no clock, no randomness.
    ///
    /// Gear numbering (also the telemetry): -1 reverse, 0 neutral, 1..n forward. Reverse follows the same observable convention the harness
    /// scenario `reverse` expects (SDK v1 has no reverse request): the brake held with no throttle after a standstill dwell engages reverse, where the
    /// brake pedal is the throttle and the throttle pedal brakes a backwards moving car.
    ///
    /// Torque path, two regimes instead of a rpm lag:
    ///  - slipping clutch: the engine runs at idle + throttle * (LaunchRpm - idle) while the driven wheels are slower, only positive engine torque passes
    ///    (ramped in over the engage time), no engine braking;
    ///  - locked clutch (wheel-side rpm above that): the engine is slaved to the driven wheels, its inertia is reflected into them (inertia * ratio^2) and the
    ///    engine torque including engine braking and the limiter cut acts on the wheels. The plugin integrates the wheel speeds, so the lumped inertia makes the
    ///    wheel response and stability at 50 Hz depend on the gear.
    ///  - open clutch (neutral, during a shift): no torque, the engine rpm slews to the synchronous rpm.
    /// Shifts decide on the vehicle speed (not the wheel speed), so wheelspin cannot cause an upshift. Automatic thresholds depend on the throttle;
    /// SimLiteParams.Validate guarantees an upshift is never undone at once, and a downshift may skip gears when the car is slow.
    /// </summary>
    internal sealed class Driveline
    {
        private const float RadSToRpm = 9.5492966f;
        private const float ReverseExitSpeed = 0.5f;

        private readonly SimLiteParams _p;
        private readonly float _wheelRadius;
        private float _shiftRemain;
        private float _sinceShift;
        private float _standstill;
        private float _manualHold;
        private float _engage;
        private float _engageTime;
        private bool _cut;
        private bool _prevUp;
        private bool _prevDown;
        private readonly float _boostCapSpeed;

        public Driveline(SimLiteParams profile, float drivenWheelRadiusM)
        {
            _p = profile;
            _wheelRadius = drivenWheelRadiusM;
            // RG-034: speed at the redline in the top gear; boost torque fades out towards BoostMaxSpeedScale x this
            _boostCapSpeed = _p.BoostMaxSpeedScale * _p.RedlineRpm / (RadSToRpm * _p.GearRatios[_p.GearRatios.Length - 1] * _p.FinalDrive) * _wheelRadius;
        }

        public int Gear { get; private set; }

        public float Rpm { get; private set; }

        /// <summary>Pedal that drives the engine (throttle, or the brake pedal in reverse), 0..1.</summary>
        public float DriveDemand { get; private set; }

        /// <summary>Wheel brake request, 0..1.</summary>
        public float WheelBrake { get; private set; }

        /// <summary>Signed total torque on the driven wheels, N*m (+ forward), after ratio, efficiency and clutch engagement; not yet capped by the traction assist.</summary>
        public float WheelTorqueNm { get; private set; }

        /// <summary>Engine inertia reflected to the driven wheels (total over all driven wheels), kg*m^2; 0 while the clutch slips or is open.</summary>
        public float ReflectedInertia { get; private set; }

        public void Reset(float vLong)
        {
            _shiftRemain = 0f;
            _sinceShift = 10f;
            _standstill = 0f;
            _manualHold = 0f;
            _cut = false;
            _prevUp = false;
            _prevDown = false;
            _engage = 1f;
            _engageTime = _p.ShiftEngageS;
            WheelTorqueNm = 0f;
            ReflectedInertia = 0f;
            DriveDemand = 0f;
            WheelBrake = 0f;
            float speed = MathF.Abs(vLong);
            if (speed < _p.StandstillSpeedMps) { Gear = 0; Rpm = _p.IdleRpm; return; }
            if (vLong < 0f) { Gear = -1; Rpm = _p.IdleRpm; return; }
            int g = 1;
            while (g < _p.GearRatios.Length && RpmFor(g, speed) > _p.UpshiftRpmLight) g++;
            Gear = g;
            Rpm = Clamp(RpmFor(g, speed), _p.IdleRpm, _p.RedlineRpm);
        }

        /// <param name="wDriven">Mean spin of the driven wheels, rad/s, positive when rolling forward.</param>
        public void Update(float dt, in DriverInput input, float vLong, float wDriven)
        {
            float throttle = input.Throttle;
            float brake = input.Brake;
            float speed = MathF.Abs(vLong);
            int n = _p.GearRatios.Length;
            _standstill = speed < _p.StandstillSpeedMps ? _standstill + dt : 0f;
            _sinceShift += dt;
            if (_shiftRemain > 0f) _shiftRemain -= dt;
            if (_manualHold > 0f) _manualHold -= dt;
            bool upEdge = input.ShiftUp && !_prevUp;
            bool downEdge = input.ShiftDown && !_prevDown;
            _prevUp = input.ShiftUp;
            _prevDown = input.ShiftDown;

            // neutral, reverse and first
            if (Gear >= 0)
            {
                if (brake > 0.1f && throttle < 0.1f && _standstill >= _p.ReverseDwellS) Shift(-1, _p.LaunchEngageS);
                else if (Gear == 0 && (throttle >= 0.05f || upEdge)) { Gear = 1; _sinceShift = 0f; _engage = 0f; _engageTime = _p.LaunchEngageS; }
                else if (Gear == 1 && _standstill >= _p.NeutralDwellS && throttle < 0.05f && brake < 0.05f && _shiftRemain <= 0f) Gear = 0;
            }
            else if (throttle > 0.1f && vLong > -ReverseExitSpeed) Shift(1, _p.LaunchEngageS);

            // forward shifts
            if (Gear >= 1 && _shiftRemain <= 0f)
            {
                if (upEdge && Gear < n) { Shift(Gear + 1, _p.ShiftEngageS); _manualHold = _p.ManualHoldS; }
                else if (downEdge && Gear > 1 && RpmFor(Gear - 1, speed) <= _p.RedlineRpm * 1.02f) { Shift(Gear - 1, _p.ShiftEngageS); _manualHold = _p.ManualHoldS; }
                else if (_manualHold <= 0f && _sinceShift >= _p.MinShiftIntervalS)
                {
                    float up = Lerp(_p.UpshiftRpmLight, _p.UpshiftRpm, throttle);
                    float down = Lerp(_p.DownshiftRpmLight, _p.DownshiftRpm, throttle);
                    float now = RpmFor(Gear, speed);
                    if (Gear < n && now > up) Shift(Gear + 1, _p.ShiftEngageS);
                    else if (Gear > 1 && now < down) Shift(DownshiftTarget(speed, up), _p.ShiftEngageS);
                }
            }

            // pedals
            bool reverse = Gear < 0;
            DriveDemand = reverse ? brake : throttle;
            if (reverse) WheelBrake = vLong > ReverseExitSpeed ? brake : (vLong < -ReverseExitSpeed ? throttle : 0f);
            else WheelBrake = brake;

            // engine and clutch
            float ratio = Gear < 0 ? -_p.ReverseRatio * _p.FinalDrive : (Gear >= 1 ? _p.GearRatios[Gear - 1] * _p.FinalDrive : 0f);
            float absRatio = MathF.Abs(ratio);
            float rpmSync = Gear == 0 ? 0f : (Gear < 0 ? -wDriven : wDriven) * absRatio * RadSToRpm;
            WheelTorqueNm = 0f;
            ReflectedInertia = 0f;
            if (Gear == 0 || _shiftRemain > 0f)
            {
                float target = Gear == 0 ? _p.IdleRpm : MathF.Max(_p.IdleRpm, rpmSync);
                Rpm = Clamp(Rpm + (target - Rpm) * (dt / (0.08f + dt)), _p.IdleRpm, _p.RedlineRpm);
                _engage = 0f;
                return;
            }

            float launch = _p.IdleRpm + DriveDemand * (_p.LaunchRpm - _p.IdleRpm);
            bool locked = rpmSync >= launch;
            float eng = locked ? rpmSync : launch;
            if (eng >= _p.RedlineRpm) _cut = true;
            else if (eng < _p.RedlineRpm - _p.LimiterHysteresisRpm) _cut = false;
            Rpm = Clamp(eng, _p.IdleRpm, _p.RedlineRpm);

            _engage = MathF.Min(1f, _engage + dt / _engageTime);
            float torque = _cut ? 0f : DriveDemand * _p.PeakTorqueNm * TorqueFactor(Rpm);
            float wheelTorque;
            if (reverse)
            {
                float fade = Clamp(_p.MaxReverseSpeedMps + vLong, 0f, 1f);
                wheelTorque = torque * ratio * _p.Efficiency * _engage * _p.ReverseTorqueScale * fade;
            }
            else
            {
                // RG-034 boost: engine torque multiplier in forward gears, faded out towards the speed cap
                float boost = input.Boost > 0f ? (input.Boost > 1f ? 1f : input.Boost) : 0f;
                if (boost > 0f) torque *= 1f + (_p.BoostTorqueScale - 1f) * boost * Clamp((_boostCapSpeed - speed) / (0.1f * _boostCapSpeed), 0f, 1f);
                wheelTorque = torque * ratio * _p.Efficiency * _engage;
            }

            if (locked)
            {
                float brakeNm = (1f - DriveDemand) * _p.EngineBrakeNm * (0.4f + 0.6f * Rpm / _p.RedlineRpm);
                wheelTorque -= brakeNm * ratio * _p.Efficiency;   // the engine turns the same way in every gear; the signed ratio gives the wheel-side direction
                ReflectedInertia = _p.EngineInertiaKgM2 * ratio * ratio;
            }

            WheelTorqueNm = wheelTorque;
        }

        private void Shift(int gear, float engageTime)
        {
            Gear = gear;
            _shiftRemain = _p.ShiftTimeS;
            _sinceShift = 0f;
            _engage = 0f;
            _engageTime = engageTime;
        }

        // the lowest gear below the current one whose rpm stays 300 rpm under the upshift point (a slow car drops several gears at once)
        private int DownshiftTarget(float speed, float upRpm)
        {
            for (int g = 1; g < Gear; g++)
            {
                if (RpmFor(g, speed) <= upRpm - 300f) return g;
            }

            return Gear - 1;
        }

        private float RpmFor(int gear, float speed) => speed / _wheelRadius * RadSToRpm * _p.GearRatios[gear - 1] * _p.FinalDrive;

        private float TorqueFactor(float rpm)
        {
            float[] x = _p.TorqueRpm;
            float[] y = _p.TorqueFactor;
            if (rpm <= x[0]) return y[0];
            for (int i = 1; i < x.Length; i++)
            {
                if (rpm <= x[i]) return y[i - 1] + (rpm - x[i - 1]) / (x[i] - x[i - 1]) * (y[i] - y[i - 1]);
            }

            return y[y.Length - 1];
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * (t < 0f ? 0f : (t > 1f ? 1f : t));

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
