using System;

namespace NightRacer.Physics.Plugins.SimLite
{
    /// <summary>
    /// All numbers of the sim-lite plugin (RG-026). The field initialisers are the defaults; a test or tool can hand a modified copy to
    /// <see cref="SimLitePlugin.Initialize(PhysicsConfig, VehicleSpec, SimLiteParams)"/>. The host path reads them from a handling JSON
    /// (<see cref="SimLiteHandling"/>, handling.default.json == these defaults). SI units except rpm and degrees where named.
    /// </summary>
    public sealed class SimLiteParams
    {
        // --- tyre: mu(Fz) = Mu0 (1 - LoadSensitivity (Fz - NominalLoad) / NominalLoad); force from the normalised combined slip, one curve for both axes
        public float Mu0 = 1.15f;
        public float LoadSensitivity = 0.10f;
        public float NominalLoadN = 3000f;
        public float LatPeakDeg = 11f;            // slip angle of the peak, front axle
        public float LongPeakSlip = 0.11f;        // slip ratio of the peak
        public float ShapeC = 1.5f;               // curve shape: peak 1 at slip 1, falls to sin(C pi/2) when sliding (C 1.5 -> 0.71)
        public float FrontLatScale = 1.0f;        // multiplies the lateral stiffness (peak slip angle becomes LatPeakDeg / scale)
        public float RearLatScale = 1.1f;       // tuned from 1.2 after the first complete run (drift-recovery sideslip 7.9 deg at 100 Hz, see results/sim-lite/README.md)
        public float RelaxLengthM = 0.3f;         // lateral slip relaxation length
        public float LowSpeedLatMps = 1.0f;       // floor of the reference speed of the slip angle
        public float LowSpeedLongMps = 0.5f;      // floor of the reference speed of the slip ratio

        // --- wheel and differential
        public float WheelInertiaKgM2 = 1.1f;
        public float DiffLockNmsPerRad = 40f;     // viscous coupling between driven wheels (open differential when 0)

        // --- suspension: spring rate per axle from natural frequency and the axle's share of the sprung mass
        public float FrontHz = 1.5f;
        public float RearHz = 1.7f;
        public float DampingRatio = 0.5f;
        public float BumpStopStartM = 0.03f;
        public float BumpStopFactor = 15f;

        // --- steering: first-order actuator, lock shrinks linearly between the two speeds
        public float SteerTimeConstantS = 0.08f;
        public float SteerScaleStartMps = 25f;
        public float SteerScaleEndMps = 70f;
        public float SteerMinScale = 0.3f;

        // --- engine
        public float IdleRpm = 850f;
        public float RedlineRpm = 7200f;
        public float LimiterHysteresisRpm = 150f;
        public float PeakTorqueNm = 230f;
        public float[] TorqueRpm = { 850f, 2000f, 3000f, 4200f, 5500f, 6500f, 7200f };
        public float[] TorqueFactor = { 0.62f, 0.80f, 0.93f, 1.00f, 0.96f, 0.88f, 0.78f };
        public float EngineInertiaKgM2 = 0.18f;
        public float EngineBrakeNm = 45f;
        public float LaunchRpm = 2600f;           // clutch slip: the engine runs at idle + throttle (LaunchRpm - idle) while the wheels are slower

        // --- transmission
        public float[] GearRatios = { 3.62f, 2.19f, 1.54f, 1.18f, 0.95f };
        public float ReverseRatio = 3.2f;
        public float FinalDrive = 4.1f;
        public float Efficiency = 0.92f;
        public float ShiftTimeS = 0.22f;
        public float LaunchEngageS = 0.25f;       // clutch torque ramp after leaving neutral or reverse
        public float ShiftEngageS = 0.08f;        // and after a gear change
        public float UpshiftRpm = 6400f;
        public float UpshiftRpmLight = 3800f;
        public float DownshiftRpm = 3400f;
        public float DownshiftRpmLight = 1700f;
        public float MinShiftIntervalS = 0.35f;
        public float ManualHoldS = 3f;
        public float ReverseTorqueScale = 0.45f;
        public float MaxReverseSpeedMps = 6.5f;
        public float StandstillSpeedMps = 0.3f;
        public float ReverseDwellS = 0.2f;
        public float NeutralDwellS = 0.5f;

        // --- brakes and assists (a level of 0 switches the assist off)
        public float BrakeTorqueFrontNm = 2000f;
        public float BrakeTorqueRearNm = 1200f;
        public float HandbrakeTorqueRearNm = 1300f;
        public float AbsLevel = 0.98f;            // brake torque per wheel is capped at AbsLevel * (longitudinal force left after the lateral demand) * radius; the handbrake is not capped
        public float TcLevel = 1.0f;              // drive torque per wheel is capped at TcLevel * (longitudinal force left after the lateral demand) * radius

        // --- aero and rolling resistance
        public float DragArea = 0.65f;
        public float DownforceArea = 0f;
        public float RollingCoefficient = 0.012f;

        // --- RG-034 boost (nitro): engine torque multiplier at Boost = 1 (linear in the request, through the driveline, so TC-lite still applies);
        //     the extra torque fades out between (BoostMaxSpeedScale - 0.1) x and BoostMaxSpeedScale x the top-gear redline speed
        public float BoostTorqueScale = 1.6f;
        public float BoostMaxSpeedScale = 1.1f;

        public SimLiteParams Clone()
        {
            var c = (SimLiteParams)MemberwiseClone();
            c.TorqueRpm = (float[])TorqueRpm.Clone();
            c.TorqueFactor = (float[])TorqueFactor.Clone();
            c.GearRatios = (float[])GearRatios.Clone();
            return c;
        }

        public bool Validate(out string reason)
        {
            if (!InRange(Mu0, 0.3f, 3f)) return Fail("Mu0", out reason);
            if (!InRange(LoadSensitivity, 0f, 0.5f)) return Fail("LoadSensitivity", out reason);
            if (!InRange(NominalLoadN, 500f, 20000f)) return Fail("NominalLoadN", out reason);
            if (!InRange(LatPeakDeg, 3f, 25f)) return Fail("LatPeakDeg", out reason);
            if (!InRange(LongPeakSlip, 0.03f, 0.4f)) return Fail("LongPeakSlip", out reason);
            if (!InRange(ShapeC, 1.1f, 1.9f)) return Fail("ShapeC", out reason);
            if (!InRange(FrontLatScale, 0.3f, 3f) || !InRange(RearLatScale, 0.3f, 3f)) return Fail("Front/RearLatScale", out reason);
            if (!InRange(RelaxLengthM, 0.01f, 3f)) return Fail("RelaxLengthM", out reason);
            if (!InRange(LowSpeedLatMps, 0.1f, 10f) || !InRange(LowSpeedLongMps, 0.1f, 10f)) return Fail("LowSpeed*Mps", out reason);
            if (!InRange(WheelInertiaKgM2, 0.05f, 20f)) return Fail("WheelInertiaKgM2", out reason);
            if (!InRange(DiffLockNmsPerRad, 0f, 500f)) return Fail("DiffLockNmsPerRad", out reason);
            if (!InRange(FrontHz, 0.5f, 6f) || !InRange(RearHz, 0.5f, 6f)) return Fail("Front/RearHz", out reason);
            if (!InRange(DampingRatio, 0.05f, 2f)) return Fail("DampingRatio", out reason);
            if (!InRange(BumpStopStartM, 0f, 0.3f) || !InRange(BumpStopFactor, 1f, 50f)) return Fail("BumpStop*", out reason);
            if (!InRange(SteerTimeConstantS, 0f, 1f)) return Fail("SteerTimeConstantS", out reason);
            if (!InRange(SteerScaleStartMps, 0f, 200f) || !InRange(SteerScaleEndMps, 1f, 300f) || SteerScaleEndMps <= SteerScaleStartMps) return Fail("SteerScale*Mps (end must exceed start)", out reason);
            if (!InRange(SteerMinScale, 0.05f, 1f)) return Fail("SteerMinScale", out reason);
            if (!InRange(IdleRpm, 400f, 2000f) || !InRange(RedlineRpm, 3000f, 15000f) || RedlineRpm <= IdleRpm + 1000f) return Fail("IdleRpm/RedlineRpm", out reason);
            if (!InRange(LimiterHysteresisRpm, 20f, 1000f)) return Fail("LimiterHysteresisRpm", out reason);
            if (!InRange(PeakTorqueNm, 20f, 2000f)) return Fail("PeakTorqueNm", out reason);
            if (TorqueRpm == null || TorqueFactor == null || TorqueRpm.Length < 2 || TorqueRpm.Length != TorqueFactor.Length || TorqueRpm.Length > 12) return Fail("TorqueRpm/TorqueFactor (same length 2..12)", out reason);
            for (int i = 0; i < TorqueRpm.Length; i++)
            {
                if (!InRange(TorqueFactor[i], 0f, 1.5f) || !InRange(TorqueRpm[i], 0f, 20000f)) return Fail("TorqueRpm/TorqueFactor values", out reason);
                if (i > 0 && TorqueRpm[i] <= TorqueRpm[i - 1]) return Fail("TorqueRpm (strictly increasing)", out reason);
            }

            if (!InRange(EngineInertiaKgM2, 0.01f, 5f)) return Fail("EngineInertiaKgM2", out reason);
            if (!InRange(EngineBrakeNm, 0f, 400f)) return Fail("EngineBrakeNm", out reason);
            if (!InRange(LaunchRpm, IdleRpm, RedlineRpm)) return Fail("LaunchRpm", out reason);
            if (GearRatios == null || GearRatios.Length < 1 || GearRatios.Length > 8) return Fail("GearRatios (1..8)", out reason);
            for (int i = 0; i < GearRatios.Length; i++)
            {
                if (!InRange(GearRatios[i], 0.3f, 8f)) return Fail("GearRatios values", out reason);
                if (i > 0 && GearRatios[i] >= GearRatios[i - 1]) return Fail("GearRatios (strictly decreasing)", out reason);
            }

            if (!InRange(ReverseRatio, 0.5f, 8f) || !InRange(FinalDrive, 1f, 10f) || !InRange(Efficiency, 0.5f, 1f)) return Fail("ReverseRatio/FinalDrive/Efficiency", out reason);
            if (!InRange(ShiftTimeS, 0f, 1f) || !InRange(LaunchEngageS, 0.01f, 2f) || !InRange(ShiftEngageS, 0.01f, 2f)) return Fail("ShiftTimeS/LaunchEngageS/ShiftEngageS", out reason);
            if (!InRange(MinShiftIntervalS, 0f, 5f) || !InRange(ManualHoldS, 0f, 30f)) return Fail("MinShiftIntervalS/ManualHoldS", out reason);
            if (!InRange(ReverseTorqueScale, 0.05f, 1f) || !InRange(MaxReverseSpeedMps, 1f, 30f)) return Fail("ReverseTorqueScale/MaxReverseSpeedMps", out reason);
            if (!InRange(StandstillSpeedMps, 0.05f, 2f) || !InRange(ReverseDwellS, 0f, 3f) || !InRange(NeutralDwellS, 0f, 10f)) return Fail("Standstill/Dwell values", out reason);
            if (!(UpshiftRpm > UpshiftRpmLight && DownshiftRpm > DownshiftRpmLight && UpshiftRpmLight > DownshiftRpmLight)) return Fail("shift rpm thresholds (upshift > downshift, full > light)", out reason);
            if (UpshiftRpm >= RedlineRpm) return Fail("UpshiftRpm below RedlineRpm", out reason);

            // no hunting: right after an upshift (rpm x ratio step) the rpm must stay above the downshift point at every throttle
            float worst = 1f;
            for (int i = 1; i < GearRatios.Length; i++) worst = MathF.Min(worst, GearRatios[i] / GearRatios[i - 1]);
            for (int k = 0; k <= 10; k++)
            {
                float t = k / 10f;
                float up = UpshiftRpmLight + (UpshiftRpm - UpshiftRpmLight) * t, down = DownshiftRpmLight + (DownshiftRpm - DownshiftRpmLight) * t;
                if (up * worst <= down + 200f) return Fail("shift rpm thresholds (an upshift would be undone: up x gear step must exceed downshift + 200 rpm)", out reason);
            }

            if (!InRange(BrakeTorqueFrontNm, 0f, 20000f) || !InRange(BrakeTorqueRearNm, 0f, 20000f) || !InRange(HandbrakeTorqueRearNm, 0f, 20000f)) return Fail("Brake torques", out reason);
            if (!InRange(AbsLevel, 0f, 1.2f) || !InRange(TcLevel, 0f, 1.5f)) return Fail("AbsLevel/TcLevel", out reason);
            if (!InRange(DragArea, 0f, 5f) || !InRange(DownforceArea, 0f, 5f) || !InRange(RollingCoefficient, 0f, 0.1f)) return Fail("DragArea/DownforceArea/RollingCoefficient", out reason);
            if (!InRange(BoostTorqueScale, 1f, 4f) || !InRange(BoostMaxSpeedScale, 1.05f, 2f)) return Fail("BoostTorqueScale/BoostMaxSpeedScale", out reason);
            reason = "";
            return true;
        }

        private static bool InRange(float v, float lo, float hi) => !float.IsNaN(v) && v >= lo && v <= hi;

        private static bool Fail(string what, out string reason)
        {
            reason = "invalid sim-lite parameter: " + what;
            return false;
        }
    }
}
