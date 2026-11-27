using System;

namespace NightRacer.Physics
{
    /// <summary>
    /// The one interface a physics plugin implements. Lifecycle: Initialize once, Reset before each run, Step every fixed tick.
    /// Contract: Step is deterministic (same inputs -> bit-identical outputs), allocation-free, never reads a clock or unseeded randomness,
    /// keeps no static mutable state, and never integrates the pose (the adapter does).
    /// </summary>
    public interface IPhysicsPlugin
    {
        PhysicsPluginInfo Info { get; }

        /// <summary>Called once after construction. May allocate. Throw ArgumentException for specs the plugin cannot handle.</summary>
        void Initialize(PhysicsConfig config, VehicleSpec spec);

        /// <summary>Clears all internal state (gear, wheel spin, filters) to the given initial state.</summary>
        void Reset(in VehicleState initial);

        /// <summary>
        /// One fixed step. <paramref name="contacts"/> and <paramref name="wheelForces"/> both have exactly VehicleSpec.Wheels.Length entries,
        /// in spec order. The plugin overwrites every output entry. Inputs have already passed <see cref="PhysicsValidation"/>.
        /// </summary>
        void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                  ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry);
    }
}
