using System;

namespace NightRacer.Audio
{
    /// <summary>Pure telemetry -> synth parameter mapping (no state), so it is unit-testable and shared by the Unity layer and the tests.</summary>
    public static class AudioMapping
    {
        public const float IdleRpm = 900f;
        public const float RedlineRpm = 7200f;
        /// <summary>4-stroke, 4 cylinders: 2 firings per crankshaft revolution.</summary>
        public const float FiringsPerRev = 2f;

        /// <summary>rpm -> fundamental (firing) frequency in Hz. Monotone; 900 rpm = 30 Hz, 7200 rpm = 240 Hz.</summary>
        public static float RpmToHz(float rpm)
        {
            return Math.Max(0f, rpm) / 60f * FiringsPerRev;
        }

        /// <summary>Speed-only fallback when the plugin has no gearbox telemetry: a fixed 5-step pseudo gearbox so the pitch still rises with speed.</summary>
        public static float SpeedToRpm(float speedMps)
        {
            float v = Math.Abs(speedMps);
            const float step = 12f;   // m/s per pseudo gear
            float g = Math.Min((float)Math.Floor(v / step), 4f);
            float within = Clamp01((v - g * step) / step);
            return IdleRpm + (RedlineRpm - IdleRpm) * (0.25f + 0.55f * within);
        }

        /// <summary>Worst-wheel slip -> 0..1 skid. Slip ratio ramps in at 0.18..0.6 (lock-up / wheelspin), slip angle at 0.12..0.45 rad (cornering), faded out below 1.5 m/s.
        /// The slip-ratio part is faded out between 6 and 14 m/s: arcade-u2 reports <c>SlipRatio</c> as friction utilisation (force / grip limit), which is ~1 in every full-throttle
        /// pull, so at speed it is not a tyre sliding (user verdict 2026-10-20: endless burnout squeal while accelerating). Cornering slides still come from the slip angle.
        /// Revisit when the SDK reports true wheel slip (RG-028 proposal).</summary>
        public static float SlipToSkid(float slipRatio, float slipAngleRad, float speedMps)
        {
            float a = Smooth(Math.Abs(slipRatio), 0.18f, 0.6f);
            float b = Smooth(Math.Abs(slipAngleRad), 0.12f, 0.45f);
            float speedGate = Smooth(Math.Abs(speedMps), 0.5f, 3f);
            // a wheelspin launch from standstill should still hiss a little, so the gate only half-applies to the slip-ratio part
            float launch = 1f - Smooth(Math.Abs(speedMps), 6f, 14f);
            return Clamp01(Math.Max(a * launch * (0.5f + 0.5f * speedGate), b * speedGate));
        }

        /// <summary>Tyre noise centre rises with speed: 900 Hz crawling, 2200 Hz fast.</summary>
        public static float SkidHz(float speedMps)
        {
            return 900f + 1300f * Clamp01(Math.Abs(speedMps) / 55f);
        }

        public static float Smooth(float x, float lo, float hi)
        {
            if (hi <= lo) return x >= hi ? 1f : 0f;
            float t = Clamp01((x - lo) / (hi - lo));
            return t * t * (3f - 2f * t);
        }

        public static float Clamp01(float x)
        {
            if (float.IsNaN(x)) return 0f;
            return x < 0f ? 0f : (x > 1f ? 1f : x);
        }

        /// <summary>Full telemetry -> parameters. <paramref name="previousGear"/>/<paramref name="shiftCounter"/> carry the shift detector state.</summary>
        public static SynthParams Derive(in AudioTelemetry t, ref int previousGear, ref int shiftCounter)
        {
            return Derive(in t, ref previousGear, ref shiftCounter, IdleRpm, RedlineRpm);
        }

        /// <summary>As above with the car's own idle and redline (RG-071 profile): the rpm handed on is clamped to 0.5 x idle .. 1.15 x redline.</summary>
        public static SynthParams Derive(in AudioTelemetry t, ref int previousGear, ref int shiftCounter, float idleRpm, float redlineRpm)
        {
            var p = new SynthParams();
            bool fallback = !t.HasGearbox;
            float rpm = fallback ? idleRpm + (redlineRpm - idleRpm) * (SpeedToRpm(t.SpeedMps) - IdleRpm) / (RedlineRpm - IdleRpm) : t.EngineRpm;
            if (float.IsNaN(rpm) || float.IsInfinity(rpm)) rpm = idleRpm;
            p.Rpm = Math.Min(Math.Max(rpm, idleRpm * 0.5f), redlineRpm * 1.15f);
            p.Gear = t.Gear;
            p.SpeedMps = t.SpeedMps;
            p.FundamentalHz = RpmToHz(p.Rpm);
            p.Load = Clamp01(t.Throttle);
            p.Skid = SlipToSkid(t.SlipRatio, t.SlipAngleRad, t.SpeedMps);
            p.SkidHz = SkidHz(t.SpeedMps);
            p.Nitro = t.Nitro;
            p.SpeedFallback = fallback;
            // a gear-change event is a change between two forward gears (N/R shuffles at a standstill are not shifts)
            if (t.HasGearbox)
            {
                if (t.Gear != previousGear && t.Gear >= 1 && previousGear >= 1) shiftCounter++;
                previousGear = t.Gear;
            }
            p.ShiftCounter = shiftCounter;
            return p;
        }
    }
}
