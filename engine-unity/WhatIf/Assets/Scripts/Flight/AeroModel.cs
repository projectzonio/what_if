using System;

namespace NightRacer.Flight
{
    /// <summary>
    /// Unity-free aerodynamic &amp; propulsion model for a light jet trainer (~4.5 t, 19 m^2 wing,
    /// clean stall ~45 m/s, flap stall ~38 m/s, sea-level max ~230 m/s, ceiling ~11 km).
    /// Body frame: +X right, +Y up, +Z forward. Left-handed Unity angular velocity convention:
    /// +omega.x = nose down, +omega.y = yaw right, +omega.z = roll left.
    /// Reusable by RG-190.
    /// </summary>
    public sealed class AeroModel
    {
        // Reference airframe parameters (light jet trainer class, non-replica; RG-197 manual default)
        public float MassKg = 4500f;
        public float WingAreaM2 = 24.0f;
        public float WingSpanM = 10.6f;
        public float MeanChordM = 1.85f;
        public float MaxThrustN = 11500f;

        // Lift & stall
        public float Cl0 = 0.04f;
        public float ClAlpha = 6.2f;
        public float ClFlaps = 0.84f;
        public float StallAngleDeg = 15.0f;
        public float StallBlendDeg = 6.0f;

        // Drag polar
        public float Cd0 = 0.032f;
        public float InducedK = 0.055f;
        public float CdFlaps = 0.011f;
        public float CdGear = 0.010f;
        public float CdAirbrake = 0.16f;

        // Side force
        public float CyBeta = -0.65f;
        public float CyRudder = -0.10f;

        // Pitch stability & control (around +X; nose-up = -tau.x)
        public float Cm0 = 0.0f;
        public bool UseMachCurves = false;
        public float NoseRadiusM = 0.42f;

        public void ApplyHighSpeedTrim()
        {
            WingAreaM2 = 19.0f;
            Cd0 = 0.0235f;
            MaxThrustN = 16500f;
        }

        /// <summary>RG-190 delta-wing spaceplane configuration with Mach-dependent hypersonic/supersonic curves.</summary>
        public void ApplySpaceplaneConfig()
        {
            UseMachCurves = true;
            MassKg = 9200f;
            WingAreaM2 = 28.0f;
            WingSpanM = 11.4f;
            MeanChordM = 3.2f;
            MaxThrustN = 42000f;
            Cl0 = 0.04f;
            ClAlpha = 4.2f;
            ClFlaps = 0.68f;
            StallAngleDeg = 22.0f;
            StallBlendDeg = 8.0f;
            Cd0 = 0.028f;
            InducedK = 0.085f;
            CdFlaps = 0.014f;
            CdGear = 0.015f;
            CdAirbrake = 0.22f;
            Cm0 = 0.0f;
            CmAlpha = -0.55f;
            CmQ = -12.0f;
            CmElevator = 0.42f;
            NoseRadiusM = 0.42f;
        }
        public float CmAlpha = -0.70f;
        public float CmQ = -14.0f;
        public float CmElevator = 0.45f;
        public float CmFlaps = -0.015f;

        // Roll stability & control (around +Z; roll-right = -tau.z)
        public float ClBeta = -0.09f;
        public float ClP = -0.52f;
        public float ClR = 0.08f;
        public float ClAileron = 0.036f;

        // Yaw stability & control (around +Y; yaw-right = +tau.y)
        public float CnBeta = 0.14f;
        public float CnR = -0.26f;
        public float CnP = -0.04f;
        public float CnRudder = 0.085f;

        /// <summary>Clean 1g stall speed at sea level (m/s), for HUD/assist reference.</summary>
        public float CleanStallSpeedMs
        {
            get
            {
                float clMax = Cl0 + ClAlpha * (StallAngleDeg * (float)Math.PI / 180f);
                return (float)Math.Sqrt(2.0 * MassKg * Atmosphere.Gravity0 / (Atmosphere.SeaLevelDensity * WingAreaM2 * clMax));
            }
        }

        /// <summary>Evaluates aerodynamic forces and torques in the body frame.</summary>
        /// <param name="velBody">Airspeed vector of aircraft relative to air in body frame (m/s).</param>
        /// <param name="angVelBody">Body angular velocity (rad/s, Unity left-handed: +x nose down, +y yaw right, +z roll left).</param>
        /// <param name="atmo">Atmosphere sample at current altitude.</param>
        /// <param name="input">Pilot/autopilot controls.</param>
        public AeroOutput Evaluate(FlightVec3 velBody, FlightVec3 angVelBody, in AtmosphereSample atmo, in FlightControlInput input)
        {
            float v2 = velBody.SqrMagnitude;
            float v = (float)Math.Sqrt(v2);
            float rho = (float)atmo.DensityKgM3;
            float qBar = 0.5f * rho * v2;

            float throttle = Clamp01(input.Throttle);
            float thrust = throttle * MaxThrustN * (float)atmo.DensityRatio;
            float mach = atmo.SpeedOfSoundMs > 1.0 ? (float)(v / atmo.SpeedOfSoundMs) : 0f;
            float minRho = UseMachCurves ? 1e-10f : 1e-7f;

            if (v < 0.25f || rho <= minRho)
            {
                return new AeroOutput
                {
                    ForceBodyN = new FlightVec3(0f, 0f, thrust),
                    TorqueBodyNm = FlightVec3.Zero,
                    AirspeedMs = v,
                    DynamicPressurePa = qBar,
                    ThrustN = thrust,
                    Mach = mach
                };
            }

            float flaps = Clamp01(input.Flaps);
            float gear = input.GearDown ? 1f : 0f;
            float airbrake = Clamp01(input.Airbrake);
            float elev = Clamp11(input.Elevator);
            float ail = Clamp11(input.Aileron);
            float rud = Clamp11(input.Rudder);

            // Airflow angles in body frame (+Z forward, +Y up, +X right)
            float fwd = Math.Max(0.5f, Math.Abs(velBody.Z)) * (velBody.Z >= 0f ? 1f : -1f);
            float alpha = (float)Math.Atan2(-velBody.Y, Math.Max(0.5f, velBody.Z));
            float beta = (float)Math.Atan2(velBody.X, Math.Max(0.5f, Math.Sqrt(velBody.Y * velBody.Y + velBody.Z * velBody.Z)));

            float rad2Deg = 180f / (float)Math.PI;
            float alphaDeg = alpha * rad2Deg;
            float betaDeg = beta * rad2Deg;

            // Lift curve: linear up to StallAngleDeg, then smooth drop into post-stall
            float clLin = Cl0 + flaps * ClFlaps + ClAlpha * alpha;
            float absAlphaDeg = Math.Abs(alphaDeg);
            float stallFactor = SmoothStep(StallAngleDeg, StallAngleDeg + StallBlendDeg, absAlphaDeg);
            float clPost = (float)(Math.Sign(alpha) * 1.15 * Math.Sin(2.0 * alpha));
            float cl = clLin * (1f - stallFactor) + clPost * stallFactor;

            // Drag polar + flap/gear/airbrake/post-stall pressure drag
            float sinA = (float)Math.Sin(alpha);
            float cosA = (float)Math.Cos(alpha);
            float cd = Cd0 + flaps * CdFlaps + gear * CdGear + airbrake * CdAirbrake + InducedK * cl * cl + stallFactor * 0.90f * sinA * sinA;

            // Mach-dependent transonic wave drag + supersonic/hypersonic Newtonian blend (RG-190)
            if (UseMachCurves && mach > 0.75f)
            {
                float transonicBump = 0.045f * (float)Math.Exp(-Math.Pow((mach - 1.05f) / 0.22f, 2.0));
                float supBlend = SmoothStep(1.2f, 5.0f, mach);
                float absSin = Math.Abs(sinA);
                float clHyp = Math.Sign(alpha) * (1.65f * absSin * absSin * Math.Abs(cosA)) + 0.14f * (float)Math.Sin(2.0 * alpha);
                float cdHyp = 0.055f + airbrake * (CdAirbrake * 0.6f) + 1.85f * absSin * absSin * absSin + 0.22f * absSin * absSin;
                cl = cl * (1f - supBlend) + clHyp * supBlend;
                cd = (cd + transonicBump) * (1f - supBlend) + cdHyp * supBlend;
            }

            float qS = qBar * WingAreaM2;
            float lift = qS * cl;
            float drag = qS * cd;

            // Resolve lift (perpendicular to relative wind) and drag (opposing wind) into body Y/Z:
            // velBody is (0, -v sinA, +v cosA), so -velBody unit = (0, +sinA, -cosA) and +lift normal = (0, +cosA, +sinA).
            float fy = lift * cosA + drag * sinA;
            float fz = lift * sinA - drag * cosA + thrust;

            // Side force (positive beta = wind from right -> pushes left = -X)
            float cy = CyBeta * beta + CyRudder * rud;
            float fx = qS * cy;

            // Stability rates in standard aero sign convention:
            // p = roll right (+), q = pitch nose up (+), r = yaw right (+)
            float p = -angVelBody.Z;
            float q = -angVelBody.X;
            float r = angVelBody.Y;

            float vRate = Math.Max(v, 18f);
            float pHat = p * WingSpanM / (2f * vRate);
            float qHat = q * MeanChordM / (2f * vRate);
            float rHat = r * WingSpanM / (2f * vRate);

            // Pitching moment (positive Cm = nose up = -tau.x)
            float cm = Cm0 + CmAlpha * alpha + CmQ * qHat + CmElevator * elev + CmFlaps * flaps;
            // Reduce control effectiveness slightly post-stall while keeping damping
            float ctrlEff = 1f - 0.45f * stallFactor;
            if (stallFactor > 0.01f) cm = (Cm0 + CmAlpha * alpha + CmFlaps * flaps) * (1f - 0.5f * stallFactor) + CmQ * qHat + CmElevator * elev * ctrlEff;

            // Rolling moment (positive Cl_mom = roll right = -tau.z)
            float clMom = ClBeta * beta + ClP * pHat + ClR * rHat + ClAileron * ail * ctrlEff;

            // Yawing moment (positive Cn = yaw right = +tau.y)
            float cnMom = CnBeta * beta + CnR * rHat + CnP * pHat + CnRudder * rud * ctrlEff;

            float qSb = qS * WingSpanM;
            float qSc = qS * MeanChordM;

            // Map stability torques back to Unity left-handed body axes
            float tauX = -(qSc * cm);
            float tauY = qSb * cnMom;
            float tauZ = -(qSb * clMom);

            // Subtle standstill aerodynamic fade below 5 m/s so parked forces don't jitter
            float lowFade = SmoothStep(0.5f, 5.0f, v);
            tauX *= lowFade;
            tauY *= lowFade;
            tauZ *= lowFade;

            return new AeroOutput
            {
                ForceBodyN = new FlightVec3(fx, fy, fz),
                TorqueBodyNm = new FlightVec3(tauX, tauY, tauZ),
                AirspeedMs = v,
                DynamicPressurePa = qBar,
                AlphaDeg = alphaDeg,
                BetaDeg = betaDeg,
                LiftN = lift,
                DragN = drag,
                ThrustN = thrust,
                Cl = cl,
                Cd = cd,
                Mach = atmo.SpeedOfSoundMs > 1.0 ? (float)(v / atmo.SpeedOfSoundMs) : 0f,
                Stalled = absAlphaDeg > StallAngleDeg && v > 10f
            };
        }

        static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        static float Clamp11(float v) => v < -1f ? -1f : (v > 1f ? 1f : v);
        static float SmoothStep(float a, float b, float x)
        {
            if (b <= a) return x >= b ? 1f : 0f;
            float t = Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }
    }
}
