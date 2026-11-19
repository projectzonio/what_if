using System;

namespace NightRacer.Flight
{
    /// <summary>Unity-free double-precision 3D vector for orbital and hypersonic reentry integration (RG-190).</summary>
    public struct DVec3
    {
        public double X, Y, Z;

        public DVec3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public double SqrLength => X * X + Y * Y + Z * Z;
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

        public DVec3 Normalized()
        {
            double l = Length;
            return l > 1e-15 ? new DVec3(X / l, Y / l, Z / l) : new DVec3(0.0, 1.0, 0.0);
        }

        public static DVec3 Zero => new DVec3(0.0, 0.0, 0.0);
        public static DVec3 operator +(DVec3 a, DVec3 b) => new DVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static DVec3 operator -(DVec3 a, DVec3 b) => new DVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static DVec3 operator -(DVec3 a) => new DVec3(-a.X, -a.Y, -a.Z);
        public static DVec3 operator *(DVec3 a, double s) => new DVec3(a.X * s, a.Y * s, a.Z * s);
        public static DVec3 operator *(double s, DVec3 a) => new DVec3(a.X * s, a.Y * s, a.Z * s);
        public static DVec3 operator /(DVec3 a, double s) => new DVec3(a.X / s, a.Y / s, a.Z / s);

        public static double Dot(DVec3 a, DVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static DVec3 Cross(DVec3 a, DVec3 b) => new DVec3(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);
    }

    public enum ReentryPhase
    {
        Orbit = 0,
        DeorbitBurn = 1,
        Coast = 2,
        Entry = 3,
        Handoff = 4
    }

    /// <summary>
    /// Unity-free double-precision orbital + hypersonic reentry physics (RG-190).
    /// Integrates 3-DOF trajectory with mu/r^2 gravity (g=9.81 at PlanetRadiusM),
    /// US-1976 Atmosphere, Mach-dependent AeroModel, Sutton-Graves heat flux,
    /// radiative-equilibrium shield temperature, and bank-angle guidance.
    /// </summary>
    public sealed class ReentrySimulation
    {
        public const double PlanetRadiusM = 6378000.0; // CubeSphere.Radius
        public const double SurfaceGravityMs2 = 9.81;
        public const double Mu = SurfaceGravityMs2 * PlanetRadiusM * PlanetRadiusM;
        public const double SuttonGravesK = 1.74e-4;
        public const double StefanBoltzmann = 5.670374419e-8;
        public const double ShieldEmissivity = 0.85;
        public const double ShieldThermalCap = 16000.0;
        public const double AmbientSpaceTempK = 250.0;

        public readonly AeroModel Aero;

        public DVec3 PosM;
        public DVec3 VelMs;
        public DVec3 TargetDir;

        public ReentryPhase Phase = ReentryPhase.Orbit;
        public double TimeSinceBurnS;
        public double TotalTimeS;
        public double ShieldTempK = AmbientSpaceTempK;
        public double HeatFluxWm2;
        public double GLoad;
        public double Mach;
        public double DensityKgM3;
        public double DynamicPressurePa;
        public double LiftN;
        public double DragN;
        public double AlphaDeg = 38.0;
        public double BankDeg = 0.0;
        public double Airbrake = 0.0;
        public double HandoffAltM = 28000.0;

        // Deorbit burn configuration
        public double DeorbitDeltaVMs = 122.0;
        public double DeorbitBurnDurationS = 15.0;
        double burnElapsedS;

        // Peak telemetry
        public double PeakGLoad;
        public double PeakHeatFluxWm2;
        public double PeakHeatAltM;
        public double PeakShieldTempK;

        public double AltitudeMslM => PosM.Length - PlanetRadiusM;
        public double SpeedMs => VelMs.Length;
        public double DownrangeToTargetM
        {
            get
            {
                double dot = Math.Max(-1.0, Math.Min(1.0, DVec3.Dot(PosM.Normalized(), TargetDir.Normalized())));
                return Math.Acos(dot) * PlanetRadiusM;
            }
        }

        /// <summary>Signed along-track distance to TargetDir (m, positive when target is ahead of velocity).</summary>
        public double SignedDownrangeToTargetM
        {
            get
            {
                DVec3 pN = PosM.Normalized();
                DVec3 tN = TargetDir.Normalized();
                double dot = Math.Max(-1.0, Math.Min(1.0, DVec3.Dot(pN, tN)));
                double ang = Math.Acos(dot);
                DVec3 toT = tN - pN * dot;
                double sign = DVec3.Dot(toT, VelMs.Normalized()) >= 0.0 ? 1.0 : -1.0;
                return sign * ang * PlanetRadiusM;
            }
        }

        /// <summary>Cross-track distance from current position/velocity plane to TargetDir (m, + = target right of track).</summary>
        public double CrossTrackErrorM
        {
            get
            {
                DVec3 orbN = DVec3.Cross(PosM.Normalized(), VelMs.Normalized()).Normalized();
                double sinXtk = Clamp(DVec3.Dot(TargetDir.Normalized(), orbN), -1.0, 1.0);
                return Math.Asin(sinXtk) * PlanetRadiusM;
            }
        }

        public double TargetHandoffDownrangeM = 115000.0;
        double bankReversalSign = 1.0;

        public ReentrySimulation(AeroModel aero)
        {
            Aero = aero;
        }

        /// <summary>
        /// Places the spaceplane in a 400 km circular orbit behind targetDir along the great circle
        /// defined by targetForwardDir, ready for deorbit burn.
        /// </summary>
        public void InitCircularOrbit(DVec3 targetDir, DVec3 targetForwardDir, double orbitAltM = 400000.0, double leadAngleDeg = 220.4)
        {
            TargetDir = targetDir.Normalized();
            DVec3 fwd = (targetForwardDir - TargetDir * DVec3.Dot(targetForwardDir, TargetDir)).Normalized();
            DVec3 orbitNormal = DVec3.Cross(TargetDir, fwd).Normalized();

            // Rotate TargetDir backwards by leadAngleDeg around orbitNormal
            double rad = -leadAngleDeg * Math.PI / 180.0;
            DVec3 posDir = RotateAroundAxis(TargetDir, orbitNormal, rad).Normalized();
            DVec3 velDir = DVec3.Cross(orbitNormal, posDir).Normalized();

            double r0 = PlanetRadiusM + orbitAltM;
            double vCirc = Math.Sqrt(Mu / r0);

            PosM = posDir * r0;
            VelMs = velDir * vCirc;
            Phase = ReentryPhase.Orbit;
            TimeSinceBurnS = 0.0;
            TotalTimeS = 0.0;
            burnElapsedS = 0.0;
            bankReversalSign = 1.0;
            ShieldTempK = AmbientSpaceTempK;
            HeatFluxWm2 = 0.0;
            GLoad = 0.0;
            AlphaDeg = 38.0;
            BankDeg = 0.0;
            Airbrake = 0.0;
            PeakGLoad = 0.0;
            PeakHeatFluxWm2 = 0.0;
            PeakHeatAltM = 0.0;
            PeakShieldTempK = AmbientSpaceTempK;
            EvaluateDiagnostics(out _, out _);
        }

        public void StartDeorbitBurn()
        {
            if (Phase == ReentryPhase.Orbit)
            {
                Phase = ReentryPhase.DeorbitBurn;
                burnElapsedS = 0.0;
                TimeSinceBurnS = 0.0;
            }
        }

        /// <summary>Steps the reentry simulation by dtS (in 1x physical seconds) using RK4 substeps.</summary>
        public void Step(double dtS, bool autopilotGuidance = true, double manualAlphaDeg = 38.0, double manualBankDeg = 0.0)
        {
            if (dtS <= 0.0 || Phase == ReentryPhase.Handoff) return;

            double remaining = dtS;
            while (remaining > 1e-9 && Phase != ReentryPhase.Handoff)
            {
                double maxSub = Phase == ReentryPhase.Coast ? 0.5 : 0.1;
                double h = Math.Min(remaining, maxSub);
                if (Phase == ReentryPhase.DeorbitBurn)
                {
                    double burnLeft = DeorbitBurnDurationS - burnElapsedS;
                    if (burnLeft > 1e-9 && h > burnLeft) h = burnLeft;
                }
                StepSingle(h, autopilotGuidance, manualAlphaDeg, manualBankDeg);
                remaining -= h;
            }
        }

        void StepSingle(double h, bool autopilotGuidance, double manualAlphaDeg, double manualBankDeg)
        {
            TotalTimeS += h;
            if (Phase >= ReentryPhase.DeorbitBurn) TimeSinceBurnS += h;

            if (Phase == ReentryPhase.Coast && AltitudeMslM <= 120000.0)
            {
                Phase = ReentryPhase.Entry;
            }

            if (autopilotGuidance)
            {
                UpdateGuidance(h);
            }
            else
            {
                AlphaDeg = Clamp(manualAlphaDeg, -10.0, 45.0);
                BankDeg = Clamp(manualBankDeg, -85.0, 85.0);
            }

            // RK4 integration of (PosM, VelMs)
            DVec3 p0 = PosM;
            DVec3 v0 = VelMs;

            DVec3 k1p = v0;
            DVec3 k1v = ComputeAccel(p0, v0);

            DVec3 p2 = p0 + k1p * (0.5 * h);
            DVec3 v2 = v0 + k1v * (0.5 * h);
            DVec3 k2p = v2;
            DVec3 k2v = ComputeAccel(p2, v2);

            DVec3 p3 = p0 + k2p * (0.5 * h);
            DVec3 v3 = v0 + k2v * (0.5 * h);
            DVec3 k3p = v3;
            DVec3 k3v = ComputeAccel(p3, v3);

            DVec3 p4 = p0 + k3p * h;
            DVec3 v4 = v0 + k3v * h;
            DVec3 k4p = v4;
            DVec3 k4v = ComputeAccel(p4, v4);

            PosM = p0 + (k1p + 2.0 * k2p + 2.0 * k3p + k4p) * (h / 6.0);
            VelMs = v0 + (k1v + 2.0 * k2v + 2.0 * k3v + k4v) * (h / 6.0);

            // Update thermal & telemetry state at end of substep
            EvaluateDiagnostics(out double qFlux, out double g);
            HeatFluxWm2 = qFlux;
            GLoad = g;

            // Integrate shield temperature (radiative cooling + thermal inertia)
            double radOut = ShieldEmissivity * StefanBoltzmann * (Math.Pow(ShieldTempK, 4.0) - Math.Pow(AmbientSpaceTempK, 4.0));
            double dTdt = (qFlux - radOut) / ShieldThermalCap;
            ShieldTempK = Math.Max(AmbientSpaceTempK, ShieldTempK + dTdt * h);

            if (g > PeakGLoad) PeakGLoad = g;
            if (qFlux > PeakHeatFluxWm2)
            {
                PeakHeatFluxWm2 = qFlux;
                PeakHeatAltM = AltitudeMslM;
            }
            if (ShieldTempK > PeakShieldTempK) PeakShieldTempK = ShieldTempK;

            if (Phase == ReentryPhase.DeorbitBurn)
            {
                burnElapsedS += h;
                if (burnElapsedS >= DeorbitBurnDurationS - 1e-9)
                {
                    Phase = ReentryPhase.Coast;
                }
            }

            if (Phase == ReentryPhase.Entry && AltitudeMslM <= HandoffAltM)
            {
                Phase = ReentryPhase.Handoff;
            }
        }

        static readonly double[] RefSpeedsMs = { 505.0, 600.0, 750.0, 900.0, 1200.0, 1600.0, 2200.0, 3000.0, 4000.0, 5000.0, 6000.0, 6800.0 };
        static readonly double[] RefRangeKm  = {   0.0,  46.0, 124.0, 180.0,  290.0,  378.0,  535.0,  785.0, 1220.0, 1950.0, 3150.0, 4750.0 };

        static double ReferenceRangeToHandoffM(double speedMs)
        {
            if (speedMs <= RefSpeedsMs[0]) return 0.0;
            int last = RefSpeedsMs.Length - 1;
            if (speedMs >= RefSpeedsMs[last]) return RefRangeKm[last] * 1000.0;
            for (int i = 0; i < last; i++)
            {
                if (speedMs <= RefSpeedsMs[i + 1])
                {
                    double t = (speedMs - RefSpeedsMs[i]) / (RefSpeedsMs[i + 1] - RefSpeedsMs[i]);
                    return (RefRangeKm[i] + t * (RefRangeKm[i + 1] - RefRangeKm[i])) * 1000.0;
                }
            }
            return 0.0;
        }

        void UpdateGuidance(double dt)
        {
            if (Phase == ReentryPhase.Orbit || Phase == ReentryPhase.DeorbitBurn || Phase == ReentryPhase.Coast)
            {
                AlphaDeg = 38.0;
                BankDeg = 0.0;
                Airbrake = 0.0;
                return;
            }

            // Smooth AoA schedule: 38 deg hypersonic -> 16 deg low supersonic
            double machT = Clamp((Mach - 2.0) / 6.0, 0.0, 1.0);
            AlphaDeg = 16.0 + (38.0 - 16.0) * machT;

            // True local azimuth error to TargetDir in the horizontal tangent plane (+ = target right of vHat)
            DVec3 rHat = PosM.Normalized();
            DVec3 vHat = VelMs.Normalized();
            DVec3 right = DVec3.Cross(rHat, vHat);
            if (right.SqrLength < 1e-12) right = new DVec3(1.0, 0.0, 0.0);
            else right = right.Normalized();

            DVec3 tDir = TargetDir.Normalized();
            DVec3 toTarget = tDir - rHat * DVec3.Dot(tDir, rHat);
            double bearingErrDeg = 0.0;
            if (toTarget.SqrLength > 1e-12)
            {
                bearingErrDeg = Math.Atan2(DVec3.Dot(toTarget, right), DVec3.Dot(toTarget, vHat)) * 180.0 / Math.PI;
            }

            // Downrange energy modulation once below 5000 m/s (after upper-atmosphere capture)
            double desiredBankMag = 25.0;
            double v = VelMs.Length;
            if (v <= 5000.0 && Math.Abs(bearingErrDeg) < 45.0)
            {
                double expectedToTargetM = ReferenceRangeToHandoffM(v) + TargetHandoffDownrangeM;
                double actualToTargetM = SignedDownrangeToTargetM;
                double rangeErrKm = (actualToTargetM - expectedToTargetM) * 0.001; // + = falling short -> reduce bank
                desiredBankMag = Clamp(25.0 - rangeErrKm * 0.16, 0.0, 50.0);
            }

            if (GLoad > 2.4)
            {
                // Reduce bank toward 0 to increase vertical lift and cap G-load
                desiredBankMag = Math.Min(desiredBankMag, Clamp(54.0 - (GLoad - 2.4) * 35.0, 5.0, 54.0));
            }

            // S-turn bank reversal keeps heading aligned with TargetDir (+bearingErr -> bank right +)
            if (bearingErrDeg > 0.55) bankReversalSign = 1.0;
            else if (bearingErrDeg < -0.55) bankReversalSign = -1.0;

            double desiredBank;
            if (Math.Abs(bearingErrDeg) > 1.5)
            {
                desiredBankMag = Math.Max(desiredBankMag, Clamp(Math.Abs(bearingErrDeg) * 8.0, 20.0, 58.0));
                desiredBank = (bearingErrDeg >= 0.0 ? 1.0 : -1.0) * desiredBankMag;
            }
            else if (desiredBankMag < 8.0)
            {
                desiredBank = Clamp(bearingErrDeg * 14.0, -50.0, 50.0);
            }
            else
            {
                desiredBank = bankReversalSign * desiredBankMag;
            }

            double maxRate = 12.0; // deg/s roll rate limit
            double delta = Clamp(desiredBank - BankDeg, -maxRate * dt, maxRate * dt);
            BankDeg += delta;
            Airbrake = Mach < 4.5 && AltitudeMslM < 42000.0 ? 0.45 : 0.0;
        }

        DVec3 ComputeAccel(DVec3 pos, DVec3 vel)
        {
            double r = pos.Length;
            DVec3 aGrav = (-Mu / (r * r * r)) * pos;

            DVec3 aThrust = DVec3.Zero;
            if (Phase == ReentryPhase.DeorbitBurn)
            {
                double burnAccel = DeorbitDeltaVMs / Math.Max(0.1, DeorbitBurnDurationS);
                aThrust = -vel.Normalized() * burnAccel;
            }

            double alt = r - PlanetRadiusM;
            var atmo = Atmosphere.Sample(alt);
            if (atmo.DensityKgM3 <= 1e-11 || vel.Length < 1.0)
            {
                return aGrav + aThrust;
            }

            EvalAeroForce(pos, vel, atmo, out DVec3 fAeroWorld);
            return aGrav + aThrust + fAeroWorld / Aero.MassKg;
        }

        void EvaluateDiagnostics(out double qFlux, out double gLoad)
        {
            double alt = AltitudeMslM;
            var atmo = Atmosphere.Sample(alt);
            DensityKgM3 = atmo.DensityKgM3;
            double v = VelMs.Length;
            Mach = atmo.SpeedOfSoundMs > 1.0 ? v / atmo.SpeedOfSoundMs : 0.0;
            DynamicPressurePa = 0.5 * atmo.DensityKgM3 * v * v;

            // Sutton-Graves convective heat flux: q = 1.74e-4 * sqrt(rho / rn) * v^3
            double rn = Math.Max(0.05, Aero.NoseRadiusM);
            qFlux = SuttonGravesK * Math.Sqrt(atmo.DensityKgM3 / rn) * v * v * v;

            if (atmo.DensityKgM3 > 1e-11 && v > 1.0)
            {
                EvalAeroForce(PosM, VelMs, atmo, out DVec3 fAero);
                gLoad = fAero.Length / (Aero.MassKg * SurfaceGravityMs2);
            }
            else
            {
                LiftN = 0.0;
                DragN = 0.0;
                gLoad = Phase == ReentryPhase.DeorbitBurn ? (DeorbitDeltaVMs / Math.Max(0.1, DeorbitBurnDurationS)) / SurfaceGravityMs2 : 0.0;
            }
        }

        void EvalAeroForce(DVec3 pos, DVec3 vel, in AtmosphereSample atmo, out DVec3 fWorld)
        {
            double v = vel.Length;
            DVec3 vHat = vel / v;
            DVec3 rHat = pos.Normalized();
            DVec3 right = DVec3.Cross(rHat, vHat);
            if (right.SqrLength < 1e-12) right = new DVec3(1.0, 0.0, 0.0);
            else right = right.Normalized();
            DVec3 liftUp = DVec3.Cross(vHat, right).Normalized();

            double bankRad = BankDeg * Math.PI / 180.0;
            DVec3 liftDir = liftUp * Math.Cos(bankRad) + right * Math.Sin(bankRad);

            double alphaRad = AlphaDeg * Math.PI / 180.0;
            var vBody = new FlightVec3(0f, (float)(-v * Math.Sin(alphaRad)), (float)(v * Math.Cos(alphaRad)));
            var ctrl = new FlightControlInput { Airbrake = (float)Airbrake };
            var aeroOut = Aero.Evaluate(vBody, FlightVec3.Zero, atmo, ctrl);

            LiftN = aeroOut.LiftN;
            DragN = aeroOut.DragN;
            fWorld = liftDir * aeroOut.LiftN - vHat * aeroOut.DragN;
        }

        /// <summary>Computes body forward and up unit vectors in planet frame for rendering and handoff.</summary>
        public void GetBodyAxes(out DVec3 fwd, out DVec3 up)
        {
            DVec3 vHat = VelMs.Normalized();
            DVec3 rHat = PosM.Normalized();
            DVec3 right = DVec3.Cross(rHat, vHat);
            if (right.SqrLength < 1e-12) right = new DVec3(1.0, 0.0, 0.0);
            else right = right.Normalized();
            DVec3 liftUp = DVec3.Cross(vHat, right).Normalized();

            double bankRad = BankDeg * Math.PI / 180.0;
            DVec3 liftDir = liftUp * Math.Cos(bankRad) + right * Math.Sin(bankRad);
            double alphaRad = AlphaDeg * Math.PI / 180.0;

            fwd = (vHat * Math.Cos(alphaRad) + liftDir * Math.Sin(alphaRad)).Normalized();
            up = (liftDir * Math.Cos(alphaRad) - vHat * Math.Sin(alphaRad)).Normalized();
        }

        static DVec3 RotateAroundAxis(DVec3 v, DVec3 axis, double angleRad)
        {
            double c = Math.Cos(angleRad);
            double s = Math.Sin(angleRad);
            return v * c + DVec3.Cross(axis, v) * s + axis * (DVec3.Dot(axis, v) * (1.0 - c));
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
