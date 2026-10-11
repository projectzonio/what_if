using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// Raw device values -> DriverInput ranges (RG-031). Holds the smoothing/ramp state of the four continuous axes.
    ///
    /// Analog axis (stick, trigger):  clamp -> deadzone (the rest is rescaled to 0..1) -> response curve (pow) -> sensitivity -> invert -> clamp -> exponential smoothing.
    /// Digital axis (keys, buttons):  the key state is a target (-1, 0, 1 / 0, 1) and the value ramps toward it at a rate in units per second
    ///                                (steer: away from the centre at steerRiseRate, back toward it at steerReturnRate; pedals: pedalRiseRate / pedalFallRate).
    /// Frame-rate independence: every rate and time constant is multiplied by the real dt of the frame. The ramp is exact for a constant target
    /// (splitting a frame in two gives the same value) and the smoothing uses 1 - exp(-dt/tau), which composes exactly.
    /// Non-finite raw values become 0 and are counted; out-of-range values are clamped before shaping, and the final outputs are clamped again.
    /// </summary>
    public sealed class InputProcessor
    {
        public const float MaxDt = 1f;   // a longer pause is treated as one second

        InputSettings _s;
        float _steer, _throttle, _brake, _handbrake;

        public InputProcessor(InputSettings settings) { _s = settings; }

        public InputSettings Settings { get => _s; set => _s = value; }

        public void Reset() { _steer = 0f; _throttle = 0f; _brake = 0f; _handbrake = 0f; }

        static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        static float Clean(float v, float lo, float hi, InputStats stats)
        {
            if (!Finite(v)) { if (stats != null) stats.NonFiniteRaw++; return 0f; }
            return v < lo ? lo : (v > hi ? hi : v);
        }

        /// <summary>Deadzone, curve, sensitivity and invert of one analog value. Pure function; v is in -1..1 (or 0..1).</summary>
        public static float Shape(float v, AxisSettingsDto a)
        {
            float m = Mathf.Abs(v);
            if (m <= a.deadzone) return 0f;
            m = (m - a.deadzone) / (1f - a.deadzone);                         // 0..1 above the deadzone
            if (a.curve != 1f) m = Mathf.Pow(m, a.curve);
            m *= a.sensitivity;
            if (m > 1f) m = 1f;
            float sign = (v < 0f) != a.invert ? -1f : 1f;
            return sign * m;
        }

        static float Smooth(float current, float target, float dt, float tau)
        {
            if (tau <= 0f) return target;
            return current + (target - current) * (1f - Mathf.Exp(-dt / tau));
        }

        /// <summary>
        /// Moves 'current' toward 'target' with a linear ramp: away from 0 at 'rise' units/s, toward 0 at 'fall' units/s; passing through 0 uses both
        /// phases inside the same dt, so the result does not depend on how the time is split into frames.
        /// </summary>
        public static float Ramp(float current, float target, float dt, float rise, float fall)
        {
            float remaining = dt;
            for (int phase = 0; phase < 2 && remaining > 0f && current != target; phase++)
            {
                bool towardZero = (current > 0f && target < current) || (current < 0f && target > current);
                if (towardZero)
                {
                    float end = (current > 0f ? target >= 0f : target <= 0f) ? target : 0f;   // stop at the target, or at 0 when the target is on the other side
                    float t = Mathf.Abs(current - end) / fall;
                    if (remaining < t) { current += (end > current ? 1f : -1f) * fall * remaining; remaining = 0f; }
                    else { current = end; remaining -= t; }
                }
                else
                {
                    float t = Mathf.Abs(target - current) / rise;
                    if (remaining < t) { current += (target > current ? 1f : -1f) * rise * remaining; remaining = 0f; }
                    else { current = target; remaining = 0f; }
                }
            }
            return current;
        }

        /// <summary>RG-032: shapes the free-look sticks (clean, deadzone, curve, sensitivity, invert). No smoothing: the camera integrates the axis.</summary>
        public void ProcessLook(in RawInput raw, out float lookX, out float lookY, InputStats stats)
        {
            lookX = Shape(Clean(raw.LookX, -1f, 1f, stats), _s.look);
            lookY = Shape(Clean(raw.LookY, -1f, 1f, stats), _s.look);
        }

        /// <summary>Processes one frame. 'output' gets the four continuous values; ShiftUp/ShiftDown are left untouched.</summary>
        public void Process(float dt, in RawInput raw, ref DriverInput output, InputStats stats)
        {
            if (!Finite(dt) || dt < 0f) dt = 0f;
            if (dt > MaxDt) dt = MaxDt;
            float rs = Clean(raw.Steer, -1f, 1f, stats), rt = Clean(raw.Throttle, 0f, 1f, stats), rb = Clean(raw.Brake, 0f, 1f, stats), rh = Clean(raw.Handbrake, 0f, 1f, stats);
            DigitalSettingsDto d = _s.digital;

            if (raw.SteerDigital)
            {
                float target = _s.steer.invert ? -rs : rs;
                _steer = Ramp(_steer, target, dt, d.steerRiseRate, d.steerReturnRate);
            }
            else _steer = Smooth(_steer, Shape(rs, _s.steer), dt, _s.steer.smoothingS);

            if (raw.PedalsDigital)
            {
                _throttle = Ramp(_throttle, rt, dt, d.pedalRiseRate, d.pedalFallRate);
                _brake = Ramp(_brake, rb, dt, d.pedalRiseRate, d.pedalFallRate);
                _handbrake = Ramp(_handbrake, rh, dt, d.pedalRiseRate, d.pedalFallRate);
            }
            else
            {
                _throttle = Smooth(_throttle, Shape(rt, _s.throttle), dt, _s.throttle.smoothingS);
                _brake = Smooth(_brake, Shape(rb, _s.brake), dt, _s.brake.smoothingS);
                _handbrake = Smooth(_handbrake, Shape(rh, _s.handbrake), dt, _s.handbrake.smoothingS);
            }

            output.Steer = Mathf.Clamp(_steer, -1f, 1f);
            output.Throttle = Mathf.Clamp01(_throttle);
            output.Brake = Mathf.Clamp01(_brake);
            output.Handbrake = Mathf.Clamp01(_handbrake);
        }
    }
}
