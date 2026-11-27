using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>What the bot wants this step, in the units of a perfect analog controller.</summary>
    public struct BotCommand
    {
        public float Steer;      // -1..1, + = right
        public float Throttle;   // 0..1
        public float Brake;      // 0..1
        public float SpeedError; // target - actual speed, m/s
    }

    /// <summary>
    /// Deterministic path follower (RG-031 lap test): pure pursuit on the circuit centre line plus a speed profile from the curvature. It only decides
    /// WHAT to do; a <see cref="IBotDevice"/> turns the command into key presses or stick/trigger values, which then go through the real
    /// binding + processing pipeline. It also tracks lap progress (cumulative arc length along the centre line, so a lap cannot be faked by a shortcut).
    /// </summary>
    public sealed class PathBot
    {
        public const float WheelbaseM = 2.6f;
        public const float MaxSteerRad = 0.55f;

        readonly TestCircuit _c;
        int _idx;
        public int Index => _idx;
        /// <summary>Cumulative arc length travelled along the centre line from point 0 (can go down a little when rolling back).</summary>
        public float Progress { get; private set; }
        public float MaxOffsetM { get; private set; }
        public float MinStepProgress { get; private set; }
        public float LastOffsetM { get; private set; }

        public PathBot(TestCircuit circuit, int startIndex = 0) { _c = circuit; _idx = startIndex; }

        /// <summary>Updates the progress tracking and returns the command for the state in 'info'.</summary>
        public BotCommand Decide(StepInfo info)
        {
            Vector3 pos = info.Position;
            var p2 = new Vector2(pos.x, pos.z);
            int idx = _c.Nearest(p2, _idx);
            float delta = _c.ArcDelta(_idx, idx);
            Progress += delta;
            MinStepProgress = Mathf.Min(MinStepProgress, delta);
            _idx = idx;
            Vector2 t = _c.T[idx], leftN = new Vector2(-t.y, t.x);
            LastOffsetM = Vector2.Dot(p2 - _c.P[idx], leftN) * -1f;   // + = right of the centre line
            MaxOffsetM = Mathf.Max(MaxOffsetM, Mathf.Abs(LastOffsetM));

            float speed = info.State.LinearVelocityBody.Z;
            Vector3 fwd3 = info.Rotation * Vector3.forward, right3 = info.Rotation * Vector3.right;
            var fwd = new Vector2(fwd3.x, fwd3.z).normalized;
            var right = new Vector2(right3.x, right3.z).normalized;

            float lookahead = Mathf.Clamp(4f + 0.55f * Mathf.Max(0f, speed), 5f, 14f);
            int ahead = Mathf.CeilToInt(lookahead / TestCircuit.Ds);
            Vector2 target = _c.P[(idx + ahead) % _c.Count];
            Vector2 d = target - p2;
            float alpha = Mathf.Atan2(Vector2.Dot(d, right), Vector2.Dot(d, fwd));
            float delta2 = Mathf.Atan2(2f * WheelbaseM * Mathf.Sin(alpha), Mathf.Max(0.5f, d.magnitude));
            float steer = Mathf.Clamp(delta2 / MaxSteerRad, -1f, 1f);

            float vTarget = _c.TargetSpeed[idx];
            float err = vTarget - speed;
            return new BotCommand
            {
                Steer = steer,
                Throttle = Mathf.Clamp01(err / 2f),
                Brake = Mathf.Clamp01((-err - 0.5f) / 3f),
                SpeedError = err,
            };
        }
    }

    /// <summary>Turns a bot command into device-level input.</summary>
    public interface IBotDevice
    {
        InputDeviceKind Kind { get; }
        void Apply(in BotCommand cmd, InputPipeline pipeline);
        /// <summary>Neutral: all keys up / sticks and triggers centred.</summary>
        void Release();
    }

    /// <summary>Presses the bound keys. Steering is closed loop around the processed steer value (the driver "sees" the front wheels): D/A are held until it reaches the wish.</summary>
    public sealed class KeyboardBotDevice : IBotDevice
    {
        readonly FakeKeyboardBackend _kb;
        readonly KeyCode _left, _right, _throttle, _brake;
        const float Hysteresis = 0.06f;

        public KeyboardBotDevice(FakeKeyboardBackend kb, KeyboardMap map)
        {
            _kb = kb; _left = map.Left[0]; _right = map.Right[0]; _throttle = map.Throttle[0]; _brake = map.Brake[0];
        }

        public InputDeviceKind Kind => InputDeviceKind.Keyboard;

        public void Apply(in BotCommand cmd, InputPipeline pipeline)
        {
            float current = pipeline.Last.Processed.Steer;
            bool wantRight = cmd.Steer - current > Hysteresis, wantLeft = current - cmd.Steer > Hysteresis;
            _kb.Set(_right, wantRight); _kb.Set(_left, wantLeft);
            _kb.Set(_throttle, cmd.SpeedError > 0.4f);
            _kb.Set(_brake, cmd.SpeedError < -1.2f);
        }

        public void Release() { _kb.Release(_left); _kb.Release(_right); _kb.Release(_throttle); _kb.Release(_brake); }
    }

    /// <summary>Moves the stick and the triggers of the fake XInput pad. The stick value is chosen so that the processed steer equals the wish (the bot knows the response curve).</summary>
    public sealed class XInputBotDevice : IBotDevice
    {
        readonly FakeXInputBackend _xi;
        readonly AxisSettingsDto _steer;

        public XInputBotDevice(FakeXInputBackend xi, InputSettings settings) { _xi = xi; _steer = settings.steer; }

        public InputDeviceKind Kind => InputDeviceKind.Gamepad;

        // inverse of InputProcessor.Shape for one sign
        float Stick(float wish)
        {
            float m = Mathf.Min(1f, Mathf.Abs(wish));
            if (m <= 0f) return 0f;
            float v = _steer.deadzone + (1f - _steer.deadzone) * Mathf.Pow(m / _steer.sensitivity, 1f / _steer.curve) + 1e-3f;
            return Mathf.Clamp(Mathf.Sign(wish) * v * (_steer.invert ? -1f : 1f), -1f, 1f);
        }

        public void Apply(in BotCommand cmd, InputPipeline pipeline)
        {
            _xi.Connected = true;
            _xi.SetSticks(Stick(cmd.Steer));
            _xi.SetTriggers(cmd.Brake, cmd.Throttle);   // LT = brake, RT = throttle
        }

        public void Release() { _xi.SetSticks(0f); _xi.SetTriggers(0f, 0f); }
    }
}
