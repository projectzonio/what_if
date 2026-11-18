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

        public void Reset()
        {
            TargetFpaDeg = 0f;
            FpaCaptured = false;
            fpaIntegral = 0f;
            altIntegral = 0f;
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
                return raw;
            }

            FlightControlInput outIn = raw;
            float qScale = QGainScale(speedMs);

            // Roll wing-leveler when aileron stick is centered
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

            // Flight-path angle hold when elevator stick is centered
            if (Math.Abs(raw.Elevator) < 0.05f)
            {
                if (!FpaCaptured)
                {
                    TargetFpaDeg = Clamp(fpaDeg, -25f, 25f);
                    FpaCaptured = true;
                    fpaIntegral = 0f;
                }
                float fpaErr = TargetFpaDeg - fpaDeg;
                fpaIntegral = Clamp(fpaIntegral + fpaErr * dt, -10f, 10f);
                float desiredPitchRate = Clamp(fpaErr * 1.2f + fpaIntegral * 0.45f, -15f, 15f);
                outIn.Elevator = Clamp((desiredPitchRate - pitchRateDegS) * 0.055f * qScale, -0.75f, 0.75f);
            }
            else
            {
                FpaCaptured = false;
                fpaIntegral = 0f;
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
