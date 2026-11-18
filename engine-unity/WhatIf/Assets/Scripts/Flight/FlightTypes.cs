using System;

namespace NightRacer.Flight
{
    /// <summary>
    /// Unity-free 3D vector for flight dynamics (body frame: +X right, +Y up, +Z forward).
    /// Reusable by RG-190 outside UnityEngine.
    /// </summary>
    public struct FlightVec3
    {
        public float X, Y, Z;

        public FlightVec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public float SqrMagnitude => X * X + Y * Y + Z * Z;
        public float Magnitude => (float)Math.Sqrt(X * X + Y * Y + Z * Z);

        public static FlightVec3 Zero => new FlightVec3(0f, 0f, 0f);

        public static FlightVec3 operator +(FlightVec3 a, FlightVec3 b) => new FlightVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static FlightVec3 operator -(FlightVec3 a, FlightVec3 b) => new FlightVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static FlightVec3 operator -(FlightVec3 a) => new FlightVec3(-a.X, -a.Y, -a.Z);
        public static FlightVec3 operator *(FlightVec3 a, float s) => new FlightVec3(a.X * s, a.Y * s, a.Z * s);
        public static FlightVec3 operator *(float s, FlightVec3 a) => new FlightVec3(a.X * s, a.Y * s, a.Z * s);

        public static float Dot(FlightVec3 a, FlightVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }

    /// <summary>Pilot/autopilot control surface &amp; system inputs.</summary>
    public struct FlightControlInput
    {
        /// <summary>0..1 engine throttle.</summary>
        public float Throttle;
        /// <summary>-1 (nose down) .. +1 (nose up).</summary>
        public float Elevator;
        /// <summary>-1 (roll left) .. +1 (roll right).</summary>
        public float Aileron;
        /// <summary>-1 (yaw left) .. +1 (yaw right).</summary>
        public float Rudder;
        /// <summary>0 (up) .. 1 (landing flaps).</summary>
        public float Flaps;
        /// <summary>True when landing gear is commanded down.</summary>
        public bool GearDown;
        /// <summary>0..1 wheel brake application.</summary>
        public float Brakes;
        /// <summary>0..1 aerodynamic airbrake / speedbrake extension.</summary>
        public float Airbrake;
    }

    /// <summary>Atmospheric properties at a given altitude.</summary>
    public struct AtmosphereSample
    {
        public double AltitudeM;
        public double TemperatureK;
        public double PressurePa;
        public double DensityKgM3;
        public double SpeedOfSoundMs;
        public double DensityRatio;
    }

    /// <summary>Outputs of one aerodynamic evaluation step (body frame: +X right, +Y up, +Z forward).</summary>
    public struct AeroOutput
    {
        public FlightVec3 ForceBodyN;
        public FlightVec3 TorqueBodyNm;
        public float AirspeedMs;
        public float DynamicPressurePa;
        public float AlphaDeg;
        public float BetaDeg;
        public float LiftN;
        public float DragN;
        public float ThrustN;
        public float Cl;
        public float Cd;
        public float Mach;
        public bool Stalled;
    }
}
