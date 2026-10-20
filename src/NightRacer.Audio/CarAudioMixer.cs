using System;
using System.Diagnostics;

namespace NightRacer.Audio
{
    /// <summary>
    /// The audio-thread side of one car: engine loop (wavetable harmonics + intake noise, load from throttle), tyre skid (band-passed noise), gear-change
    /// transient and nitro whoosh, summed into ONE mono voice. <see cref="Fill"/> allocates nothing and takes no lock: parameters arrive through the
    /// <see cref="SynthMailbox"/> and are smoothed per sample so 100 Hz physics and frame-rate updates never zipper. Deterministic for a given parameter sequence.
    /// </summary>
    public sealed class CarAudioMixer : ICarVoice
    {
        const int TableSize = 2048;
        const int Harmonics = 10;
        const float MaxRpm = 12000f;   // beyond this the harmonics would alias; the synth never plays higher
        static readonly float[] LowLoad = BuildTable(0.30f, 1.9f);    // dull: few harmonics, fast roll-off
        static readonly float[] HighLoad = BuildTable(1.00f, 0.95f);  // open throttle: rich, buzzy

        readonly int _sr;
        readonly SynthMailbox _mailbox;
        SynthParams _target;
        Noise _noise = new Noise(0x1234ABCDu);
        Svf _skidFilter, _nitroFilter, _intakeFilter, _thumpNoise;

        // smoothed state
        float _rpm, _load, _skid, _skidHz, _nitro, _muteGain = 1f;
        double _phase, _wobblePhase, _thumpPhase;
        float _shiftEnv, _thumpEnv, _dipEnv;
        int _lastShift;

        // per-sample coefficients
        readonly float _aRpm, _aLoad, _aSkidUp, _aSkidDown, _aNitroUp, _aNitroDown, _aMaster, _aHz;
        readonly float _decShift, _decThump, _decDip;

        /// <summary>Master volume 0..1 and mute: written by the game thread, read once per buffer (a stale value for one buffer is harmless).</summary>
        volatile float _masterVolume = 0.8f;
        volatile bool _muted;
        public float MasterVolume { get { return _masterVolume; } set { _masterVolume = value; } }
        public bool Muted { get { return _muted; } set { _muted = value; } }

        // read-back for tests / the smoke log (written on the audio thread, read elsewhere: plain floats)
        public float SmoothedRpm => _rpm;
        public float SmoothedSkid => _skid;
        public float SmoothedLoad => _load;
        public float SkidCentreHz => _skidHz;
        public float Peak { get; private set; }

        public int SampleRate => _sr;
        public CallbackMonitor Monitor { get; }
        public LatencyMonitor Latency { get; }

        public CarAudioMixer(int sampleRate, SynthMailbox mailbox)
        {
            if (sampleRate < 8000 || sampleRate > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            _sr = sampleRate;
            _mailbox = mailbox ?? throw new ArgumentNullException(nameof(mailbox));
            Monitor = new CallbackMonitor(Stopwatch.Frequency);
            Latency = new LatencyMonitor(Stopwatch.Frequency);
            _aRpm = Dsp.Alpha(0.045f, sampleRate);      // engine inertia: ~45 ms
            _aLoad = Dsp.Alpha(0.06f, sampleRate);
            _aSkidUp = Dsp.Alpha(0.02f, sampleRate);
            _aSkidDown = Dsp.Alpha(0.09f, sampleRate);
            _aNitroUp = Dsp.Alpha(0.06f, sampleRate);
            _aNitroDown = Dsp.Alpha(0.25f, sampleRate);
            _aMaster = Dsp.Alpha(0.02f, sampleRate);
            _aHz = Dsp.Alpha(0.08f, sampleRate);
            _decShift = (float)Math.Exp(-1.0 / (0.035 * sampleRate));
            _decThump = (float)Math.Exp(-1.0 / (0.06 * sampleRate));
            _decDip = (float)Math.Exp(-1.0 / (0.12 * sampleRate));
            _target.Rpm = AudioMapping.IdleRpm;
            _rpm = _target.Rpm;
            _skidHz = 1000f;
        }

        static float[] BuildTable(float brightness, float rolloff)
        {
            var t = new float[TableSize + 1];
            double norm = 0.0;
            var amp = new double[Harmonics + 1];
            for (int k = 1; k <= Harmonics; k++)
            {
                // even harmonics a touch stronger: a 4-cylinder firing-order flavour
                amp[k] = Math.Pow(k, -rolloff) * (k == 1 ? 1.0 : brightness) * (k % 2 == 0 ? 1.15 : 1.0);
                norm += amp[k] * amp[k] * 0.5;   // sine power: normalise by RMS so more harmonics means brighter, not quieter
            }
            for (int i = 0; i < TableSize; i++)
            {
                double s = 0.0, ph = 2.0 * Math.PI * i / TableSize;
                for (int k = 1; k <= Harmonics; k++) s += amp[k] * Math.Sin(k * ph + 0.035 * k * k);
                t[i] = (float)(0.7 * s / Math.Sqrt(norm));
            }
            t[TableSize] = t[0];
            return t;
        }

        /// <summary>Fills <paramref name="frames"/> frames starting at <paramref name="offset"/> (interleaved, <paramref name="channels"/> channels, same mono signal in each).</summary>
        public void Fill(float[] buffer, int offset, int frames, int channels)
        {
            if (frames <= 0) return;
            _mailbox.TryRead(ref _target);   // keeps the previous snapshot when the read lost a race
            Latency.Record(_target.PublishTicks, Stopwatch.GetTimestamp());

            if (_target.ShiftCounter != _lastShift)
            {
                _lastShift = _target.ShiftCounter;
                _shiftEnv = 1f; _thumpEnv = 1f; _dipEnv = 1f;
            }

            float master = Muted ? 0f : MasterVolume;
            if (master < 0f) master = 0f; else if (master > 1f) master = 1f;
            float skidTarget = AudioMapping.Clamp01(_target.Skid);
            float rpmTarget = _target.Rpm;
            if (float.IsNaN(rpmTarget) || rpmTarget < 0f) rpmTarget = AudioMapping.IdleRpm;
            else if (rpmTarget > MaxRpm) rpmTarget = MaxRpm;
            float loadTarget = AudioMapping.Clamp01(_target.Load);
            float nitroTarget = _target.Nitro ? 1f : 0f;
            float skidHzTarget = _target.SkidHz < 200f ? 200f : (_target.SkidHz > 6000f ? 6000f : _target.SkidHz);
            float peak = 0f;
            double maxFilterHz = _sr / 6.0;   // keeps the state-variable filters stable

            for (int i = 0; i < frames; i++)
            {
                _rpm += (rpmTarget - _rpm) * _aRpm;
                _load += (loadTarget - _load) * _aLoad;
                _skid += (skidTarget - _skid) * (skidTarget > _skid ? _aSkidUp : _aSkidDown);
                _skidHz += (skidHzTarget - _skidHz) * _aHz;
                _nitro += (nitroTarget - _nitro) * (nitroTarget > _nitro ? _aNitroUp : _aNitroDown);
                _muteGain += (master - _muteGain) * _aMaster;

                // ---- engine
                double hz = AudioMapping.RpmToHz(_rpm);
                _phase += hz / _sr;
                if (_phase >= 1.0) _phase -= Math.Floor(_phase);
                double pos = _phase * TableSize;
                int i0 = (int)pos;
                float frac = (float)(pos - i0);
                float a = LowLoad[i0] + (LowLoad[i0 + 1] - LowLoad[i0]) * frac;
                float b = HighLoad[i0] + (HighLoad[i0 + 1] - HighLoad[i0]) * frac;
                float tone = a + (b - a) * _load;
                // intake / mechanical noise: the band tracks the engine (6th harmonic), louder under load
                float fi = 2f * (float)Math.Sin(Math.PI * Math.Min(hz * 6.0, maxFilterHz) / _sr);
                float intake = _intakeFilter.Bandpass(_noise.Next(), fi, 0.6f);
                float engine = tone * (0.12f + 0.14f * _load) + intake * (0.04f + 0.12f * _load);
                engine *= 1f - 0.55f * _dipEnv;   // throttle lift during a shift

                // ---- tyres
                float fs = 2f * (float)Math.Sin(Math.PI * Math.Min(_skidHz, maxFilterHz) / _sr);
                float hiss = _skidFilter.Bandpass(_noise.Next(), fs, 0.45f);
                _wobblePhase += 55.0 / _sr; if (_wobblePhase >= 1.0) _wobblePhase -= 1.0;   // stick-slip shudder
                float wob = 0.85f + 0.15f * (float)Math.Sin(_wobblePhase * 2.0 * Math.PI);
                float skid = hiss * _skid * wob * 0.8f;

                // ---- events
                float ev = 0f;
                if (_shiftEnv > 1e-4f)
                {
                    ev += _thumpNoise.Bandpass(_noise.Next(), 0.35f, 0.9f) * _shiftEnv * 0.9f;   // short click-like burst
                    _shiftEnv *= _decShift;
                }
                if (_thumpEnv > 1e-4f)
                {
                    _thumpPhase += 95.0 / _sr; if (_thumpPhase >= 1.0) _thumpPhase -= 1.0;
                    ev += (float)Math.Sin(_thumpPhase * 2.0 * Math.PI) * _thumpEnv * 0.32f;       // dull clunk
                    _thumpEnv *= _decThump;
                }
                if (_dipEnv > 1e-4f) _dipEnv *= _decDip;
                float nitro = 0f;
                if (_nitro > 1e-4f)
                {
                    float fn = 2f * (float)Math.Sin(Math.PI * (1500.0 + 2500.0 * _nitro) / _sr);
                    nitro = _nitroFilter.Bandpass(_noise.Next(), fn, 0.35f) * _nitro * 0.45f;
                }

                float s = Dsp.SoftClip((engine + skid + ev + nitro) * _muteGain);
                if (float.IsNaN(s)) { s = 0f; _intakeFilter.Clear(); _skidFilter.Clear(); _nitroFilter.Clear(); _thumpNoise.Clear(); }
                float abs = s < 0f ? -s : s;
                if (abs > peak) peak = abs;
                int o = offset + i * channels;
                for (int c = 0; c < channels; c++) buffer[o + c] = s;
            }
            Peak = peak;
        }

        /// <summary>Timed wrapper for the engine callback: records the duration and the gap to the previous callback in <see cref="Monitor"/>.</summary>
        public void FillTimed(float[] buffer, int offset, int frames, int channels)
        {
            long t0 = Stopwatch.GetTimestamp();
            Fill(buffer, offset, frames, channels);
            Monitor.Record(t0, Stopwatch.GetTimestamp(), frames, _sr);
        }
    }
}
