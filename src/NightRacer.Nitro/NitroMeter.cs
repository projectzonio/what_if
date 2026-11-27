using System;

namespace NightRacer.Nitro
{
    /// <summary>Data-driven nitro parameters. Plain class, created once; units are meter units and seconds.</summary>
    public sealed class NitroParams
    {
        /// <summary>Meter capacity (full level).</summary>
        public float Capacity = 100f;
        /// <summary>Drain per second while boosting.</summary>
        public float DrainPerS = 25f;
        /// <summary>Regeneration per second once the regen delay has elapsed.</summary>
        public float RegenPerS = 8f;
        /// <summary>Seconds after the end of a boost before regeneration starts.</summary>
        public float RegenDelayS = 1.5f;
        /// <summary>The level a new boost needs to start; a boost already running continues down to 0.</summary>
        public float MinLevelToStart = 15f;

        public bool Validate(out string reason)
        {
            if (!InRange(Capacity, 1f, 10000f)) { reason = "Capacity must be in [1, 10000]"; return false; }
            if (!InRange(DrainPerS, 0.01f, 10000f)) { reason = "DrainPerS must be in [0.01, 10000]"; return false; }
            if (!InRange(RegenPerS, 0f, 10000f)) { reason = "RegenPerS must be in [0, 10000]"; return false; }
            if (!InRange(RegenDelayS, 0f, 60f)) { reason = "RegenDelayS must be in [0, 60]"; return false; }
            if (!InRange(MinLevelToStart, 0f, Capacity)) { reason = "MinLevelToStart must be in [0, Capacity]"; return false; }
            reason = "";
            return true;
        }

        public NitroParams Clone() => (NitroParams)MemberwiseClone();

        private static bool InRange(float v, float lo, float hi) => !float.IsNaN(v) && v >= lo && v <= hi;
    }

    public enum NitroState
    {
        /// <summary>Level at or above the start minimum and no delay running: a press starts a boost.</summary>
        Ready = 0,
        /// <summary>Boosting; <see cref="NitroMeter.Request"/> is 1.</summary>
        Active = 1,
        /// <summary>A boost just ended; waiting out the regen delay.</summary>
        Cooldown = 2,
        /// <summary>Regenerating below the start minimum; a press does nothing yet.</summary>
        Recharging = 3,
    }

    /// <summary>
    /// Nitro energy meter. Input per tick: whether the key is held and dt. Output: <see cref="Request"/> (the value for DriverInput.Boost, 0 unless the
    /// meter allows boosting), <see cref="Level"/> and <see cref="State"/>.
    ///  - A boost starts on a press (rising edge of the held key) when the level is at least MinLevelToStart; it runs while the key is held and the level is above 0.
    ///  - Releasing the key or emptying the meter ends the boost and starts the regen delay; holding the key after the meter ran empty does not start again until it is
    ///    released and pressed anew (no auto-restart at the minimum).
    ///  - Regeneration runs when no boost is active and the delay is over, up to Capacity.
    /// Deterministic (no clock, no randomness), allocation-free after construction. The game decides whether the plugin supports boost; this class knows nothing about physics.
    /// </summary>
    public sealed class NitroMeter
    {
        private readonly NitroParams _p;
        private float _delay;
        private bool _prevHeld;

        public NitroMeter(NitroParams parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (!parameters.Validate(out string reason)) throw new ArgumentException(reason, nameof(parameters));
            _p = parameters.Clone();
            Reset();
        }

        /// <summary>Current level, 0..Capacity.</summary>
        public float Level { get; private set; }

        /// <summary>Level / Capacity, 0..1.</summary>
        public float Fraction => Level / _p.Capacity;

        /// <summary>Boost request for this tick, 0 or 1 (a float for the 0..1 SDK field).</summary>
        public float Request { get; private set; }

        public NitroState State { get; private set; }

        public float Capacity => _p.Capacity;

        public float MinLevelToStart => _p.MinLevelToStart;

        /// <summary>Remaining regen delay, s (0 when not waiting).</summary>
        public float DelayRemainingS => _delay;

        public void Reset()
        {
            Level = _p.Capacity;
            Request = 0f;
            _delay = 0f;
            _prevHeld = false;
            State = NitroState.Ready;
        }

        public void Tick(bool held, float dt)
        {
            if (!(dt > 0f) || float.IsInfinity(dt)) { Request = State == NitroState.Active ? 1f : 0f; return; }
            bool press = held && !_prevHeld;
            _prevHeld = held;
            bool active = State == NitroState.Active;
            if (!active && press && _delay <= 0f && Level >= _p.MinLevelToStart && Level > 0f) active = true;

            if (active)
            {
                if (!held) active = false;
                else
                {
                    Level -= _p.DrainPerS * dt;
                    if (Level <= 0f) { Level = 0f; active = false; }
                }

                if (!active) _delay = _p.RegenDelayS;
            }

            if (!active)
            {
                if (_delay > 0f) { _delay -= dt; if (_delay < 0f) _delay = 0f; }
                else if (Level < _p.Capacity)
                {
                    Level += _p.RegenPerS * dt;
                    if (Level > _p.Capacity) Level = _p.Capacity;
                }
            }

            Request = active ? 1f : 0f;
            State = active ? NitroState.Active : (_delay > 0f ? NitroState.Cooldown : (Level >= _p.MinLevelToStart ? NitroState.Ready : NitroState.Recharging));
        }
    }
}
