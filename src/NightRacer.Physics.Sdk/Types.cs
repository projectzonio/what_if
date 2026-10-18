using System;

namespace NightRacer.Physics
{
    public enum SurfaceKind
    {
        Asphalt = 0,
        Concrete = 1,
        Gravel = 2,
        Dirt = 3,
        Grass = 4,
        Sand = 5,
        Ice = 6,
    }

    /// <summary>Static, host-supplied physics settings. Class because it is created once, not per step.</summary>
    public sealed class PhysicsConfig
    {
        /// <summary>Fixed step in seconds. Default 0.02 (50 Hz, ADR-007); 0.01 (100 Hz) must also work.</summary>
        public float FixedDt { get; set; } = PhysicsSdk.DefaultFixedDt;
        /// <summary>Gravity in world frame, m/s^2.</summary>
        public Vec3 Gravity { get; set; } = new Vec3(0f, -9.81f, 0f);
        /// <summary>kg/m^3.</summary>
        public float AirDensity { get; set; } = 1.225f;
        /// <summary>Output sanity limit per force vector, N. Larger values are an invalid plugin output.</summary>
        public float MaxForceN { get; set; } = 1000000f;
        /// <summary>Output sanity limit per torque vector, N*m.</summary>
        public float MaxTorqueNm { get; set; } = 1000000f;
        /// <summary>Seed for any plugin randomness. Same seed + same inputs = same outputs.</summary>
        public uint Seed { get; set; }

        public bool Validate(out string reason)
        {
            if (!Finite.Is(FixedDt) || FixedDt <= 0f || FixedDt > PhysicsSdk.MaxDt) { reason = "FixedDt must be finite, > 0 and <= " + PhysicsSdk.MaxDt; return false; }
            if (!Gravity.IsFinite) { reason = "Gravity must be finite"; return false; }
            if (!Finite.Is(AirDensity) || AirDensity < 0f || AirDensity > 10f) { reason = "AirDensity must be in [0, 10] kg/m^3"; return false; }
            if (!Finite.Is(MaxForceN) || MaxForceN <= 0f) { reason = "MaxForceN must be finite and > 0"; return false; }
            if (!Finite.Is(MaxTorqueNm) || MaxTorqueNm <= 0f) { reason = "MaxTorqueNm must be finite and > 0"; return false; }
            reason = "";
            return true;
        }
    }

    public sealed class WheelSpec
    {
        /// <summary>Suspension top attachment point in body frame, m.</summary>
        public Vec3 AttachmentBody { get; set; }
        public float RadiusM { get; set; }
        public float WidthM { get; set; }
        public float SuspensionRestLengthM { get; set; }
        public float SuspensionTravelM { get; set; }
        public bool Steered { get; set; }
        public bool Driven { get; set; }
    }

    /// <summary>Static vehicle description. This is the fragment vehicle.json embeds (RG-030/RG-050).</summary>
    public sealed class VehicleSpec
    {
        public string Id { get; set; } = "";
        public float MassKg { get; set; }
        /// <summary>Centre of mass in body frame, m.</summary>
        public Vec3 CenterOfMassBody { get; set; }
        /// <summary>Principal moments of inertia about the body axes (Ixx, Iyy, Izz), kg*m^2.</summary>
        public Vec3 InertiaDiagonalKgM2 { get; set; }
        /// <summary>Steering angle at full lock for steered wheels, rad.</summary>
        public float MaxSteerAngleRad { get; set; }
        public WheelSpec[] Wheels { get; set; } = Array.Empty<WheelSpec>();

        public bool Validate(out string reason)
        {
            if (string.IsNullOrEmpty(Id)) { reason = "Id is required"; return false; }
            if (!Finite.Is(MassKg) || MassKg < 50f || MassKg > 20000f) { reason = "MassKg must be in [50, 20000]"; return false; }
            if (!CenterOfMassBody.IsFinite) { reason = "CenterOfMassBody must be finite"; return false; }
            Vec3 i = InertiaDiagonalKgM2;
            if (!i.IsFinite || i.X <= 0f || i.Y <= 0f || i.Z <= 0f) { reason = "InertiaDiagonalKgM2 must be finite and > 0"; return false; }
            if (!Finite.Is(MaxSteerAngleRad) || MaxSteerAngleRad < 0f || MaxSteerAngleRad > 1.0f) { reason = "MaxSteerAngleRad must be in [0, 1.0] rad"; return false; }
            if (Wheels == null || Wheels.Length < 1 || Wheels.Length > PhysicsSdk.MaxWheels) { reason = "Wheels count must be 1.." + PhysicsSdk.MaxWheels; return false; }
            foreach (WheelSpec w in Wheels)
            {
                if (w == null) { reason = "Wheel entry is null"; return false; }
                if (!w.AttachmentBody.IsFinite) { reason = "Wheel AttachmentBody must be finite"; return false; }
                if (!Finite.Is(w.RadiusM) || w.RadiusM < 0.05f || w.RadiusM > 1.5f) { reason = "Wheel RadiusM must be in [0.05, 1.5]"; return false; }
                if (!Finite.Is(w.WidthM) || w.WidthM <= 0f || w.WidthM > 1.0f) { reason = "Wheel WidthM must be in (0, 1.0]"; return false; }
                if (!Finite.Is(w.SuspensionRestLengthM) || w.SuspensionRestLengthM < 0f || w.SuspensionRestLengthM > 1.0f) { reason = "SuspensionRestLengthM must be in [0, 1.0]"; return false; }
                if (!Finite.Is(w.SuspensionTravelM) || w.SuspensionTravelM <= 0f || w.SuspensionTravelM > 1.0f) { reason = "SuspensionTravelM must be in (0, 1.0]"; return false; }
            }
            reason = "";
            return true;
        }
    }

    /// <summary>Driver controls, normalised. Plain mutable struct.</summary>
    public struct DriverInput
    {
        /// <summary>0..1.</summary>
        public float Throttle;
        /// <summary>0..1.</summary>
        public float Brake;
        /// <summary>-1..1, +1 = steer right (toward +X).</summary>
        public float Steer;
        /// <summary>0..1.</summary>
        public float Handbrake;
        public bool ShiftUp;
        public bool ShiftDown;
        /// <summary>0..1. API 1.1: boost (nitro) request. The host sends > 0 only while its own energy meter allows it; a plugin that does not
        /// provide <see cref="PhysicsCapabilities.Boost"/> ignores it. Appended last so a 1.0 initialiser or reader is unaffected.</summary>
        public float Boost;
    }

    /// <summary>Rigid-body state owned by the engine adapter, sampled at the start of the step. World frame unless named *Body.</summary>
    public struct VehicleState
    {
        /// <summary>Body reference point, world frame, m.</summary>
        public Vec3 PositionWorld;
        /// <summary>Rotation body -> world.</summary>
        public Quat Orientation;
        /// <summary>Linear velocity of the centre of mass expressed in body frame, m/s.</summary>
        public Vec3 LinearVelocityBody;
        /// <summary>Angular velocity expressed in body frame, rad/s (components about +X pitch, +Y yaw, +Z roll; left-hand rule).</summary>
        public Vec3 AngularVelocityBody;
        /// <summary>Simulation time since the last Reset, s. Informational; plugins must not use a wall clock.</summary>
        public double TimeS;
    }

    public struct SurfaceInfo
    {
        public SurfaceKind Kind;
        /// <summary>Multiplier on the plugin's nominal tyre friction, 0..2 (1 = dry asphalt reference).</summary>
        public float FrictionScale;
        /// <summary>Rolling resistance coefficient, 0..1.</summary>
        public float RollingResistance;
    }

    /// <summary>Per-wheel contact query result produced by the adapter (ray/shape cast). Positions and directions in body frame.</summary>
    public struct WheelContact
    {
        public bool InContact;
        /// <summary>Contact point, body frame, m. Per-wheel forces are applied here.</summary>
        public Vec3 PointBody;
        /// <summary>Unit surface normal pointing away from the ground, body frame.</summary>
        public Vec3 NormalBody;
        /// <summary>Current suspension length, m (0..rest+travel).</summary>
        public float SuspensionLengthM;
        /// <summary>Suspension length rate, m/s; negative = compressing.</summary>
        public float SuspensionVelocityMps;
        public SurfaceInfo Surface;
    }

    /// <summary>Plugin output: body-level force/torque. Both in body frame; force is applied at the centre of mass.</summary>
    public struct VehicleForces
    {
        public Vec3 ForceBody;
        public Vec3 TorqueBody;
    }

    /// <summary>Plugin output per wheel. The force vector (body frame, N) is applied at the matching <see cref="WheelContact.PointBody"/>.</summary>
    public struct WheelForce
    {
        /// <summary>Total force on the vehicle from this wheel incl. suspension load, body frame, N.</summary>
        public Vec3 ForceBody;
        /// <summary>Visual steering angle, rad, positive toward +X.</summary>
        public float SteerAngleRad;
        /// <summary>Wheel spin, rad/s, positive when rolling forward (+Z).</summary>
        public float SpinRateRadS;
        public float SlipRatio;
        public float SlipAngleRad;
    }

    /// <summary>Optional diagnostics for HUD/harness; never fed back into the simulation by the host.</summary>
    public struct VehicleTelemetry
    {
        public float SpeedMps;
        public float EngineRpm;
        public int Gear;
        public float ThrottleApplied;
        public float BrakeApplied;
    }

    public struct PhysicsPluginInfo
    {
        public string Name;
        public string Version;
        /// <summary>API version this plugin was built against.</summary>
        public ApiVersion RequiredApi;
        public PhysicsCapabilities Provides;
    }
}
