using System;

namespace NightRacer.Flight
{
    /// <summary>
    /// Unity-free flight assist &amp; autopilot controllers with dynamic-pressure gain scheduling.
    /// Assist (default ON, key T toggles): with no stick input, levels roll and holds flight-path angle.
    /// When Assist is OFF, returns raw pilot inputs unmodified.
    /// </summary>
    public sealed class FlightAssist
    {
        public bool Enabled = true;
        public float TargetFpaDeg;
        public bool FpaCaptured;

        float fpaIntegral;
        float altIntegral;
        float fpaCaptureDelay;
        float elevTrim;

        public void Reset()
        {
            TargetFpaDeg = 0f;
            FpaCaptured = false;
            fpaIntegral = 0f;
            altIntegral = 0f;
            fpaCaptureDelay = 0f;
            elevTrim = 0f;
        }

        // Scale angular-rate loop gain inversely with dynamic pressure so inner loops stay damped at 45..230 m/s
        static float QGainScale(float speedMs)
        {
            float s = Math.Max(speedMs, 35f);
            return Clamp((60f * 60f) / (s * s), 0.10f, 1.20f);
        }

        /// <summary>
        /// Applies wing-leveler and FPA hold when pilot stick is centered and aircraft is airborne.
        /// </summary>
        public FlightControlInput ApplyAssist(
            in FlightControlInput raw,
            float speedMs,
            float fpaDeg,
            float pitchDeg,
            float bankDeg,
            float pitchRateDegS,
            float rollRateDegS,
            float betaDeg,
            bool airborne,
            float dt)
        {
            if (!Enabled || !airborne || speedMs < 25f)
            {
                FpaCaptured = false;
                fpaIntegral = 0f;
                fpaCaptureDelay = 0f;
                elevTrim = 0f;
                return raw;
            }

            FlightControlInput outIn = raw;
            float qScale = QGainScale(speedMs);

            // Roll wing-leveler when aileron stick is centered; rate damping stays active during stick input
            if (Math.Abs(raw.Aileron) < 0.05f)
            {
                if (Math.Abs(bankDeg) < 70f)
                {
                    float desiredRollRate = Clamp(-bankDeg * 1.4f, -35f, 35f);
                    outIn.Aileron = Clamp((desiredRollRate - rollRateDegS) * 0.028f * qScale, -0.75f, 0.75f);
                }
                else
                {
                    outIn.Aileron = Clamp(-rollRateDegS * 0.025f * qScale, -0.5f, 0.5f);
                }
            }
            else
            {
                float desiredRollRate = raw.Aileron * 52f;
                outIn.Aileron = Clamp((desiredRollRate - rollRateDegS) * 0.028f * qScale, -0.85f, 0.85f);
            }

            // Flight-path angle hold when elevator stick is centered (with 0.25 s pure rate-damping settle window);
            // rate-command damping stays active while stick is deflected
            if (Math.Abs(raw.Elevator) < 0.05f)
            {
                if (fpaCaptureDelay > 0f)
                {
                    fpaCaptureDelay = Math.Max(0f, fpaCaptureDelay - dt);
                    FpaCaptured = false;
                    outIn.Elevator = Clamp(-pitchRateDegS * 0.06f * qScale, -0.75f, 0.75f);
                }
                else
                {
                    if (!FpaCaptured)
                    {
                        TargetFpaDeg = Clamp(fpaDeg, -25f, 25f);
                        FpaCaptured = true;
                        fpaIntegral = 0f;
                    }
                    float bankRad = bankDeg * (float)(Math.PI / 180.0);
                    float bankScale = Math.Max(0f, (float)Math.Cos(bankRad));
                    float fpaErr = TargetFpaDeg - fpaDeg;
                    if (Math.Abs(bankDeg) < 25f && Math.Abs(fpaErr) < 5f)
                    {
                        fpaIntegral = Clamp(fpaIntegral + fpaErr * dt, -8f, 8f);
                    }
                    else if (Math.Abs(bankDeg) >= 25f)
                    {
                        fpaIntegral *= (1f - Math.Min(1f, dt * 2f));
                    }
                    float desiredPitchRate = Clamp((fpaErr * 1.4f + fpaIntegral * 0.55f) * bankScale, -14f, 14f);
                    outIn.Elevator = Clamp((desiredPitchRate - pitchRateDegS) * 0.055f * qScale, -0.75f, 0.75f);
                }
            }
            else
            {
                FpaCaptured = false;
                fpaIntegral = 0f;
                fpaCaptureDelay = 0.25f;
                elevTrim = 0f;
                float desiredPitchRate = raw.Elevator * 22f;
                outIn.Elevator = Clamp((desiredPitchRate - pitchRateDegS) * 0.055f * qScale, -0.85f, 0.85f);
            }

            // Gentle yaw damper / turn coordination when rudder pedals are centered (+beta = nose left of velocity -> yaw right)
            if (Math.Abs(raw.Rudder) < 0.05f)
            {
                outIn.Rudder = Clamp(betaDeg * 0.05f, -0.35f, 0.35f);
            }

            return outIn;
        }

        /// <summary>
        /// Autopilot heading + altitude + speed hold for scripted cruise / low-level / flare runs.
        /// </summary>
        public FlightControlInput ComputeAutopilot(
            float targetHeadingDeg,
            float targetAltM,
            float targetSpeedMs,
            float headingDeg,
            float altM,
            float speedMs,
            float fpaDeg,
            float pitchDeg,
            float bankDeg,
            float pitchRateDegS,
            float rollRateDegS,
            float betaDeg,
            float dt,
            float maxBankDeg = 28f,
            float maxFpaDeg = 15f)
        {
            float qScale = QGainScale(speedMs);

            // Heading error wrapped to [-180, +180] (heading clockwise from North: +error = turn right)
            float hdgErr = WrapAngleDeg(targetHeadingDeg - headingDeg);
            float targetBank = Clamp(hdgErr * 1.1f, -maxBankDeg, maxBankDeg);
            float bankErr = targetBank - bankDeg;
            float desiredRollRate = Clamp(bankErr * 1.6f, -45f, 45f);
            float aileron = Clamp((desiredRollRate - rollRateDegS) * 0.028f * qScale, -0.80f, 0.80f);

            // Altitude -> FPA outer loop -> pitch-rate inner loop
            float altErr = targetAltM - altM;
            altIntegral = Clamp(altIntegral + altErr * dt * 0.02f, -3f, 3f);
            float cmdFpa = Clamp(altErr * 0.22f + altIntegral, -maxFpaDeg, maxFpaDeg);
            float fpaErr = cmdFpa - fpaDeg;
            fpaIntegral = Clamp(fpaIntegral + fpaErr * dt, -10f, 10f);
            float desiredPitchRate = Clamp(fpaErr * 1.25f + fpaIntegral * 0.45f, -18f, 18f);
            float elevator = Clamp((desiredPitchRate - pitchRateDegS) * 0.055f * qScale, -0.80f, 0.80f);

            // Rudder yaw coordination
            float rudder = Clamp(betaDeg * 0.05f + (hdgErr * 0.015f), -0.4f, 0.4f);

            // Autothrottle
            float spdErr = targetSpeedMs - speedMs;
            float throttle = Clamp01(0.42f + spdErr * 0.08f);

            return new FlightControlInput
            {
                Throttle = throttle,
                Elevator = elevator,
                Aileron = aileron,
                Rudder = rudder
            };
        }

        public static float WrapAngleDeg(float deg)
        {
            float a = deg % 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return a;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
