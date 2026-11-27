using System;
using NightRacer.Physics;

namespace NightRacer.Physics.PluginHost.Fixtures
{
    /// <summary>
    /// Well-behaved test plugin "probe" (RG-022): a constant forward drive force split over the driven wheels while throttle &gt; 0, steering
    /// angle = steer * MaxSteerAngle, no suspension force (the car rests on its hull). It exists only to show that a plugin which did not exist
    /// when the player was built is discovered and used. Not a vehicle model.
    /// </summary>
    public class ProbePlugin : IPhysicsPlugin
    {
        public const float DriveForceN = 600f;

        WheelSpec[] _wheels = Array.Empty<WheelSpec>();
        float _maxSteer;
        int _driven;

        public virtual PhysicsPluginInfo Info => Make("probe");

        protected static PhysicsPluginInfo Make(string name) => new PhysicsPluginInfo
        {
            Name = name,
            Version = "1.0.0",
            RequiredApi = new ApiVersion(1, 0),
            Provides = PhysicsCapabilities.PerWheelForces | PhysicsCapabilities.Telemetry,
        };

        public virtual void Initialize(PhysicsConfig config, VehicleSpec spec)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (!spec.Validate(out string reason)) throw new ArgumentException(reason, nameof(spec));
            _wheels = spec.Wheels;
            _maxSteer = spec.MaxSteerAngleRad;
            _driven = 0;
            foreach (WheelSpec w in _wheels) if (w.Driven) _driven++;
        }

        public virtual void Reset(in VehicleState initial) { }

        public virtual void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                                 ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            float perWheel = input.Throttle > 0f && _driven > 0 ? input.Throttle * DriveForceN / _driven : 0f;
            for (int i = 0; i < wheelForces.Length; i++)
            {
                WheelSpec w = _wheels[i];
                wheelForces[i] = new WheelForce
                {
                    ForceBody = new Vec3(0f, 0f, w.Driven && contacts[i].InContact ? perWheel : 0f),
                    SteerAngleRad = w.Steered ? input.Steer * _maxSteer : 0f,
                };
            }
            forces = default;
            telemetry = new VehicleTelemetry { SpeedMps = state.LinearVelocityBody.Length, ThrottleApplied = input.Throttle, BrakeApplied = input.Brake };
        }
    }

    /// <summary>"fault-ctor": the constructor throws (rejected at load: ConstructorThrew).</summary>
    public sealed class CtorThrowsPlugin : ProbePlugin
    {
        public CtorThrowsPlugin() { throw new InvalidOperationException("fixture: constructor fails on purpose"); }
        public override PhysicsPluginInfo Info => Make("fault-ctor");
    }

    /// <summary>"fault-init": Initialize throws (offered; the host must withdraw it and fall back when a drive starts).</summary>
    public sealed class InitializeThrowsPlugin : ProbePlugin
    {
        public override PhysicsPluginInfo Info => Make("fault-init");
        public override void Initialize(PhysicsConfig config, VehicleSpec spec) { throw new InvalidOperationException("fixture: Initialize fails on purpose"); }
    }

    /// <summary>"fault-step": every Step throws (offered; the adapter counts each as a rejected step: auto-reset, then the fault latch).</summary>
    public sealed class StepThrowsPlugin : ProbePlugin
    {
        public override PhysicsPluginInfo Info => Make("fault-step");
        public override void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                                  ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            throw new InvalidOperationException("fixture: Step fails on purpose");
        }
    }

    /// <summary>"fault-reset": Reset throws (offered; Configure fails like Initialize, an auto-reset is counted as a plugin exception).</summary>
    public sealed class ResetThrowsPlugin : ProbePlugin
    {
        public override PhysicsPluginInfo Info => Make("fault-reset");
        public override void Reset(in VehicleState initial) { throw new InvalidOperationException("fixture: Reset fails on purpose"); }
    }

    /// <summary>Its Info.Name is "someone-else": whatever id a manifest gives it, the loader rejects it (InfoMismatch).</summary>
    public sealed class InfoMismatchPlugin : ProbePlugin
    {
        public override PhysicsPluginInfo Info => Make("someone-else");
    }

    /// <summary>"fault-info-throws": the Info getter throws (InfoThrew).</summary>
    public sealed class InfoThrowsPlugin : ProbePlugin
    {
        public override PhysicsPluginInfo Info => throw new InvalidOperationException("fixture: Info fails on purpose");
    }

    /// <summary>Not a plugin at all (TypeNotPlugin).</summary>
    public sealed class NotAPlugin
    {
    }

    /// <summary>A plugin without a public parameterless constructor (NoPublicConstructor).</summary>
    public sealed class NoDefaultConstructorPlugin : ProbePlugin
    {
        public NoDefaultConstructorPlugin(int unused) { _ = unused; }
        public override PhysicsPluginInfo Info => Make("fault-noctor");
    }
}
