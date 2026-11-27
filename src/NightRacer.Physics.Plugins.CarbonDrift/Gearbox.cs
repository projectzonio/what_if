using System;
using NightRacer.Physics;

namespace NightRacer.Physics.Plugins.CarbonDrift
{
    /// <summary>
    /// Engine, clutch and gearbox of the carbon-drift plugin. Allocation-free after construction; no clock, no randomness.
    ///
    /// Gear numbering (also what telemetry reports): -1 reverse, 0 neutral, 1..n forward.
    ///  - Automatic by default (RG-078). The shift points are target rpm of the selected mode (normal / sport / race), each a calm and an aggressive value
    ///    blended by the driver aggression 0..1: it jumps to 1 on brake -> throttle, on a throttle blip (lift and back on) or after flat-out throttle, is held
    ///    AggressionHoldS and then falls to 0 over AggressionDecayS. The throttle position itself does not move the shift points, and no upshift happens while
    ///    the throttle is lifted. A sudden full throttle kicks down one gear (not in race mode). HandlingProfile.Validate guarantees the thresholds can never
    ///    ping-pong at either end of the blend, and a minimum interval between automatic shifts stops hunting too.
    ///  - Manual: a rising edge of ShiftUp/ShiftDown shifts exactly one gear and suspends the automatic for ManualHoldS. A manual downshift that would
    ///    push the engine past the redline by more than 2 % is refused.
    ///  - Shift: the gear changes at once (the reported gear is the NEW gear, never a transient 0, so telemetry order stays monotonic), the clutch is open
    ///    for ShiftTimeS (no engine torque, rpm slews to the new gear's rpm).
    ///  - Reverse (convention inside the plugin, SDK v1 has no reverse request): the brake held with no throttle while the car has been below
    ///    StandstillSpeed for ReverseDwellS engages reverse. In reverse the brake pedal is the throttle (torque scaled by ReverseTorqueScale, faded out
    ///    towards MaxReverseSpeed) and the throttle pedal brakes a backwards moving car; throttle once the car is slower than 0.5 m/s backwards selects 1st.
    ///  - Neutral (0) is shown when the car stands still with both pedals released for NeutralDwellS; any throttle selects 1st again.
    ///  - Rev limiter: fuel cut at the redline until the rpm has dropped by LimiterHysteresisRpm.
    ///  - Clutch: below LaunchRpm-based slip the engine runs at idle + throttle*(LaunchRpm-idle) while the wheels turn slower.
    /// </summary>
    internal sealed class Gearbox
    {
        private const float RadPerSToRpm = 9.5492966f;
        private const float ReverseExitSpeed = 0.5f;
        private const float LiftThrottle = 0.05f;
        private const float KickdownMaxRpmFraction = 0.95f;

        private readonly HandlingProfile _p;
        private readonly float _wheelRadius;
        private float _shiftRemain;
        private float _sinceShift;
        private float _standstill;
        private float _manualHold;
        private bool _limiterCut;
        private bool _prevUp;
        private bool _prevDown;
        private readonly int _mode;
        private readonly float _upCalm, _upAggr, _downCalm, _downAggr;
        private float _aggression;
        private float _aggressionHold;
        private float _sinceBrake = 10f;
        private float _sinceBelow06 = 10f;
        private float _fullFor;
        private float _prevThrottle;
        private bool _highSeen;
        private bool _blipArmed;
        private float _blipT;
        private readonly float _boostCapSpeed;

        public Gearbox(HandlingProfile profile, float drivenWheelRadiusM)
        {
            _p = profile;
            _wheelRadius = drivenWheelRadiusM;
            _mode = _p.ModeIndex;
            _p.ShiftPoints(_mode, out _upCalm, out _upAggr, out _downCalm, out _downAggr);
            // RG-034: speed at the redline in the top gear; boost torque fades out towards BoostMaxSpeedScale x this
            _boostCapSpeed = _p.BoostMaxSpeedScale * _p.RedlineRpm / (RadPerSToRpm * _p.GearRatios[_p.GearCount - 1] * _p.FinalDrive) * _wheelRadius;
        }

        /// <summary>-1 reverse, 0 neutral, 1..n.</summary>
        public int Gear { get; private set; }

        public float Rpm { get; private set; }

        /// <summary>Signed total longitudinal force of the driven wheels (+ forward), N: engine drive plus engine braking.</summary>
        public float DriveForceN { get; private set; }

        /// <summary>Pedal that drives the engine (throttle, or the brake pedal in reverse), 0..1.</summary>
        public float DriveDemand { get; private set; }

        /// <summary>Wheel brake request, 0..1 (brake pedal, or the throttle pedal when braking a car that moves backwards in reverse).</summary>
        public float WheelBrake { get; private set; }

        public void Reset(float vLong)
        {
            _shiftRemain = 0f;
            _sinceShift = 10f;
            _standstill = 0f;
            _manualHold = 0f;
            _limiterCut = false;
            _prevUp = false;
            _prevDown = false;
            _aggression = 0f;
            _aggressionHold = 0f;
            _sinceBrake = 10f;
            _sinceBelow06 = 10f;
            _fullFor = 0f;
            _prevThrottle = 0f;
            _highSeen = false;
            _blipArmed = false;
            _blipT = 0f;
            DriveForceN = 0f;
            DriveDemand = 0f;
            WheelBrake = 0f;
            float speed = MathF.Abs(vLong);
            if (speed < _p.StandstillSpeed) { Gear = 0; Rpm = _p.IdleRpm; return; }
            // pick the lowest gear that keeps the rpm below the calm upshift point
            int g = 1;
            while (g < _p.GearCount && RpmFor(g, speed) > _upCalm) g++;
            Gear = g;
            Rpm = Clamp(RpmFor(g, speed), _p.IdleRpm, _p.RedlineRpm);
        }

        public void Update(float dt, in DriverInput input, float vLong)
        {
            float throttle = input.Throttle;
            float brake = input.Brake;
            float speed = MathF.Abs(vLong);
            int n = _p.GearCount;
            _standstill = speed < _p.StandstillSpeed ? _standstill + dt : 0f;
            _sinceShift += dt;
            if (_shiftRemain > 0f) _shiftRemain -= dt;
            if (_manualHold > 0f) _manualHold -= dt;
            bool upEdge = input.ShiftUp && !_prevUp;
            bool downEdge = input.ShiftDown && !_prevDown;
            _prevUp = input.ShiftUp;
            _prevDown = input.ShiftDown;

            UpdateAggression(dt, throttle, brake);

            // reverse, neutral and first
            if (Gear >= 0)
            {
                if (brake > 0.1f && throttle < 0.1f && _standstill >= _p.ReverseDwellS) Select(-1);
                else if (Gear == 0 && (throttle >= 0.05f || upEdge)) { Gear = 1; _sinceShift = 0f; }
                else if (Gear == 1 && _standstill >= _p.NeutralDwellS && throttle < 0.05f && brake < 0.05f && _shiftRemain <= 0f) Gear = 0;
            }
            else if (throttle > 0.1f && vLong > -ReverseExitSpeed) Select(1);

            // forward shifts
            if (Gear >= 1 && _shiftRemain <= 0f)
            {
                if (upEdge && Gear < n) { Select(Gear + 1); _manualHold = _p.ManualHoldS; }
                else if (downEdge && Gear > 1 && RpmFor(Gear - 1, speed) <= _p.RedlineRpm * 1.02f) { Select(Gear - 1); _manualHold = _p.ManualHoldS; }
                else if (_manualHold <= 0f && _sinceShift >= _p.MinShiftIntervalS)
                {
                    // sudden full throttle (it was below 0.6 within the last 0.4 s): the driver wants power now, so go down one gear (not in race mode)
                    bool kickdown = _mode != 2 && throttle > 0.9f && _sinceBelow06 < 0.4f;
                    float up = Lerp(_upCalm, _upAggr, _aggression);
                    float down = Lerp(_downCalm, _downAggr, _aggression);
                    float now = RpmFor(Gear, speed);
                    if (Gear < n && now > up && throttle >= LiftThrottle) Select(Gear + 1);
                    else if (Gear > 1 && now < down && RpmFor(Gear - 1, speed) < up - 300f) Select(Gear - 1);
                    else if (kickdown && Gear > 1 && _sinceShift >= 0.5f * _p.MinShiftIntervalS && RpmFor(Gear - 1, speed) < KickdownMaxRpmFraction * _p.RedlineRpm && RpmFor(Gear - 1, speed) < _upAggr - 300f) { Select(Gear - 1); _sinceBelow06 = 10f; _aggression = 1f; _aggressionHold = _p.AggressionHoldS; }
                }
            }

            // pedals
            bool reverse = Gear < 0;
            DriveDemand = reverse ? brake : throttle;
            if (reverse) WheelBrake = vLong > ReverseExitSpeed ? brake : (vLong < -ReverseExitSpeed ? throttle : 0f);
            else WheelBrake = brake;

            // engine
            float ratio = Gear < 0 ? _p.ReverseRatio : (Gear >= 1 ? _p.GearRatios[Gear - 1] : 0f);
            float rpmWheel = Gear == 0 ? 0f : RpmFor(Gear, speed);
            bool clutchOpen = Gear == 0 || _shiftRemain > 0f;
            float target;
            if (Gear == 0) target = _p.IdleRpm;
            else if (clutchOpen) target = MathF.Max(_p.IdleRpm, rpmWheel);
            else target = MathF.Max(rpmWheel, _p.IdleRpm + DriveDemand * (_p.LaunchRpm - _p.IdleRpm));
            Rpm = Clamp(Rpm + (target - Rpm) * (dt / (_p.RpmResponseS + dt)), _p.IdleRpm, _p.RedlineRpm);
            if (target >= _p.RedlineRpm) _limiterCut = true;
            else if (Rpm < _p.RedlineRpm - _p.LimiterHysteresisRpm) _limiterCut = false;

            DriveForceN = 0f;
            if (!clutchOpen)
            {
                float k = ratio * _p.FinalDrive * _p.Efficiency / _wheelRadius;
                float torque = _limiterCut ? 0f : DriveDemand * TorqueFactor(Rpm) * _p.PeakTorqueNm;
                if (reverse)
                {
                    float fade = Clamp(_p.MaxReverseSpeed + vLong, 0f, 1f);
                    DriveForceN = -torque * k * _p.ReverseTorqueScale * fade;
                }
                else
                {
                    // RG-034 boost: engine torque multiplier, forward gears only, faded out towards the speed cap
                    float boost = input.Boost > 0f ? (input.Boost > 1f ? 1f : input.Boost) : 0f;
                    if (boost > 0f)
                    {
                        float fade = Clamp((_boostCapSpeed - speed) / (0.1f * _boostCapSpeed), 0f, 1f);
                        torque *= 1f + (_p.BoostTorqueScale - 1f) * boost * fade;
                    }

                    float brakeT = (1f - DriveDemand) * _p.EngineBrakeNm * (Rpm / _p.RedlineRpm) * Clamp((rpmWheel - _p.IdleRpm) / 300f, 0f, 1f);
                    DriveForceN = torque * k - brakeT * k * Clamp(vLong / 0.5f, -1f, 1f);
                }
            }
        }

        /// <summary>RG-078 driver aggression 0..1 from the pedal pattern only (never from the throttle position as such).</summary>
        private void UpdateAggression(float dt, float throttle, float brake)
        {
            bool trigger = false;
            _sinceBrake = brake > 0.1f ? 0f : _sinceBrake + dt;
            _sinceBelow06 = throttle < 0.6f ? 0f : _sinceBelow06 + dt;
            // brake -> throttle: throttle goes above 0.5 within 1 s of the brake being released
            if (throttle > 0.5f && _prevThrottle <= 0.5f && _sinceBrake > 0f && _sinceBrake < 1f) trigger = true;
            // throttle blip: full-ish throttle, a lift below 0.2 and back above 0.7 within 0.6 s
            if (throttle >= 0.7f)
            {
                if (_blipArmed) trigger = true;
                _blipArmed = false;
                _highSeen = true;
            }
            else if (throttle < 0.2f && _highSeen)
            {
                _blipArmed = true;
                _blipT = 0f;
                _highSeen = false;
            }
            else if (_blipArmed)
            {
                _blipT += dt;
                if (_blipT > 0.6f) _blipArmed = false;
            }

            // flat out: throttle above 0.9 for 0.7 s
            _fullFor = throttle > 0.9f ? _fullFor + dt : 0f;
            if (_fullFor >= 0.7f) trigger = true;
            _prevThrottle = throttle;
            if (trigger) { _aggression = 1f; _aggressionHold = _p.AggressionHoldS; }
            else if (_aggressionHold > 0f) _aggressionHold -= dt;
            else _aggression = MathF.Max(0f, _aggression - dt / _p.AggressionDecayS);
        }

        private void Select(int gear)
        {
            Gear = gear;
            _shiftRemain = _p.ShiftTimeS;
            _sinceShift = 0f;
        }

        private float RpmFor(int gear, float speed)
        {
            float ratio = gear < 0 ? _p.ReverseRatio : _p.GearRatios[gear - 1];
            return speed / _wheelRadius * RadPerSToRpm * ratio * _p.FinalDrive;
        }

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
