using System.Runtime.InteropServices;

namespace NightRacer.Audio
{
    /// <summary>
    /// What the audio needs from the simulation, in plain numbers. The engine layer fills it from the read-only telemetry tap; audio never feeds
    /// anything back. Slip values are already the worst wheel (absolute value).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AudioTelemetry
    {
        public float SpeedMps;
        /// <summary>Only meaningful when <see cref="HasGearbox"/>.</summary>
        public float EngineRpm;
        public int Gear;
        public float Throttle;
        /// <summary>Worst wheel |longitudinal slip ratio| (dimensionless).</summary>
        public float SlipRatio;
        /// <summary>Worst wheel |slip angle| in radians.</summary>
        public float SlipAngleRad;
        public bool HasGearbox;
        /// <summary>The nitro is firing (RG-034: Boost request above 0 while the meter allows it).</summary>
        public bool Nitro;
    }

    /// <summary>Control-rate parameters derived from telemetry (what the synth is told). Plain floats: the smoke run logs them.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SynthParams
    {
        /// <summary>Engine rpm used by the synth (real or speed-derived).</summary>
        public float Rpm;
        /// <summary>Firing / fundamental frequency in Hz.</summary>
        public float FundamentalHz;
        /// <summary>0..1 engine load (drives harmonic content and level).</summary>
        public float Load;
        /// <summary>0..1 tyre skid gain before the master volume.</summary>
        public float Skid;
        /// <summary>Tyre noise centre frequency in Hz.</summary>
        public float SkidHz;
        public bool Nitro;
        /// <summary>Counts gear-change events; the audio thread triggers a transient whenever it changes.</summary>
        public int ShiftCounter;
        public bool SpeedFallback;
        /// <summary>Forward gear (-1 R, 0 N, 1..); the sample mixer picks gear-up or gear-down from its change.</summary>
        public int Gear;
        public float SpeedMps;
        /// <summary><see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> when the game thread published this snapshot (telemetry -> audio thread delay measurement).</summary>
        public long PublishTicks;
    }
}
