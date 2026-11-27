using System;

namespace NightRacer.Physics
{
    /// <summary>API version (major.minor). Compatible when majors are equal and the plugin's required minor is not above the host's.</summary>
    public readonly struct ApiVersion : IEquatable<ApiVersion>
    {
        public readonly int Major;
        public readonly int Minor;

        public ApiVersion(int major, int minor) { Major = major; Minor = minor; }

        /// <summary>True if a host implementing this version can run a plugin that requires <paramref name="required"/>.</summary>
        public bool Satisfies(ApiVersion required) => Major == required.Major && required.Minor <= Minor;

        public bool Equals(ApiVersion other) => Major == other.Major && Minor == other.Minor;
        public override bool Equals(object obj) => obj is ApiVersion o && Equals(o);
        public override int GetHashCode() => Major * 397 ^ Minor;
        public override string ToString() => Major + "." + Minor;
    }

    /// <summary>Optional features. A plugin declares what it provides; a host declares what it needs.</summary>
    [Flags]
    public enum PhysicsCapabilities : uint
    {
        None = 0,
        /// <summary>Plugin fills <see cref="WheelForce"/> per wheel.</summary>
        PerWheelForces = 1,
        /// <summary>Plugin fills body-level <see cref="VehicleForces"/>.</summary>
        BodyForces = 2,
        /// <summary>Plugin fills <see cref="VehicleTelemetry"/>.</summary>
        Telemetry = 4,
        /// <summary>Plugin reads <see cref="SurfaceInfo"/> (friction etc.) from contacts.</summary>
        SurfaceAware = 8,
        /// <summary>Plugin is verified at dt = 0.01 s in addition to the mandatory 0.02 s.</summary>
        FixedStep100Hz = 16,
        /// <summary>Plugin reports gear and engine RPM in telemetry.</summary>
        GearboxTelemetry = 32,
        /// <summary>API 1.1: plugin honours <see cref="DriverInput.Boost"/> (extra drive force or torque inside the plugin).</summary>
        Boost = 64,
    }

    public enum CompatibilityResult
    {
        Compatible = 0,
        MajorMismatch = 1,
        PluginRequiresNewerMinor = 2,
        MissingCapabilities = 3,
    }

    /// <summary>Static facts about the SDK build the host carries.</summary>
    public static class PhysicsSdk
    {
        /// <summary>Current API version. Raise Minor for additive changes only; Major means a breaking change and a new assembly identity.</summary>
        public static readonly ApiVersion CurrentApi = new ApiVersion(1, 1);

        /// <summary>Fixed for the whole v1 line.</summary>
        public const string AssemblyVersion = "1.0.0.0";

        public const int MaxWheels = 8;

        public const float DefaultFixedDt = 0.02f;

        /// <summary>Largest dt the host may pass; 0.02 (50 Hz) and 0.01 (100 Hz) are the supported values.</summary>
        public const float MaxDt = 0.05f;

        public static CompatibilityResult CheckCompatibility(ApiVersion host, PhysicsCapabilities hostRequires, in PhysicsPluginInfo plugin)
        {
            if (host.Major != plugin.RequiredApi.Major) return CompatibilityResult.MajorMismatch;
            if (plugin.RequiredApi.Minor > host.Minor) return CompatibilityResult.PluginRequiresNewerMinor;
            if ((plugin.Provides & hostRequires) != hostRequires) return CompatibilityResult.MissingCapabilities;
            return CompatibilityResult.Compatible;
        }
    }
}
