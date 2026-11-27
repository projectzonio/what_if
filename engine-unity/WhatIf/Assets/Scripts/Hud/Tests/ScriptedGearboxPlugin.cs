using System;
using NightRacer.Physics;

namespace NightRacer.Game
{
    /// <summary>
    /// TEST / DEMO ONLY (RG-033). TestRig and Dummy report no gearbox, and the real gearbox is RG-024/025, so this wrapper adds a SCRIPTED gear and rpm
    /// to the telemetry of an inner plugin and declares <see cref="PhysicsCapabilities.GearboxTelemetry"/>. The inner plugin still produces every force,
    /// so the car drives exactly as before. Gear and rpm are a pure function of the longitudinal body speed:
    ///   speed &lt; -0.5 m/s: -1 (reverse), |speed| &lt; 0.5 m/s: 0 (neutral), otherwise gear = min(6, 1 + floor(|speed| / 7 m/s)),
    ///   rpm = 1800 + 4400 * (position inside the gear's 7 m/s band), neutral / reverse idle = 900 + 2000 * throttle.
    /// It is NOT a gearbox model and is labelled as a demo in the plugin id/version the HUD shows.
    /// </summary>
    public sealed class ScriptedGearboxPlugin : IPhysicsPlugin
    {
        public const string PluginName = "scripted-gearbox";
        readonly IPhysicsPlugin _inner;
        readonly PhysicsPluginInfo _info;

        /// <summary>Values written into the telemetry by the last step (what the HUD must show).</summary>
        public int LastGear;
        public float LastRpm;
        public long Steps;

        public ScriptedGearboxPlugin(IPhysicsPlugin inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            PhysicsPluginInfo i = inner.Info;
            _info = new PhysicsPluginInfo
            {
                Name = PluginName,
                Version = "demo",
                RequiredApi = i.RequiredApi,
                Provides = i.Provides | PhysicsCapabilities.Telemetry | PhysicsCapabilities.GearboxTelemetry,
            };
        }

        public PhysicsPluginInfo Info => _info;
        public void Initialize(PhysicsConfig config, VehicleSpec spec) { _inner.Initialize(config, spec); }
        public void Reset(in VehicleState initial) { _inner.Reset(in initial); LastGear = 0; LastRpm = 900f; }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            _inner.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
            float v = state.LinearVelocityBody.Z, a = Math.Abs(v);
            int gear; float rpm;
            if (v < -0.5f) { gear = -1; rpm = 900f + 2000f * input.Throttle; }
            else if (a < 0.5f) { gear = 0; rpm = 900f + 2000f * input.Throttle; }
            else
            {
                gear = Math.Min(6, 1 + (int)(a / 7f));
                float band = Math.Min(1f, Math.Max(0f, (a - (gear - 1) * 7f) / 7f));
                rpm = 1800f + 4400f * band;
            }
            telemetry.Gear = gear;
            telemetry.EngineRpm = rpm;
            LastGear = gear; LastRpm = rpm; Steps++;
        }
    }
}
