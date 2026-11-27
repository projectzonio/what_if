using System;
using System.Diagnostics;

namespace NightRacer.Audio
{
    /// <summary>
    /// RG-035 rebuild: the audio-thread side of one car when real recordings are available (<see cref="CarSamples"/>). ONE engine voice (the two nearest rpm
    /// recordings of the throttle-on and the throttle-off layer, each resampled by rpm / recording rpm, cross-faded linearly in rpm and in throttle), ONE tyre voice
    /// (a looped skid recording, level = slip, pitch = speed) and a few one-shots (gear change, rev limiter, exhaust pop) plus a procedural nitro whoosh (the bank
    /// has no nitro). Our own mixer: the FMOD event curves of the bank are not read.
    /// Rules that answer the round-1 verdict: the pitch is rpm / recording rpm, i.e. strictly proportional to the telemetry rpm; the rpm is only smoothed over ~12 ms
    /// (zipper protection, no inertia of its own); throttle selects the on/off recording, so a lift at a shift is heard as the off sound; a shift also ducks the
    /// engine briefly and plays the gear-change recording. Parameters arrive through the <see cref="SynthMailbox"/>; <see cref="Fill"/> allocates nothing and takes
    /// no lock. Deterministic for a given parameter sequence.
    /// </summary>
    public sealed class SampleCarMixer : ICarVoice
    {
        const int Shots = 6;
        const float DuckDepth = 0.55f;

        struct Shot { public PcmClip Clip; public double Pos; public float Gain; public double Rate; }

        readonly int _sr;
        readonly SynthMailbox _mailbox;
        readonly CarSamples _s;
        readonly EngineLayer _on, _off;
        readonly double[] _headOn, _headOff;
        readonly float _idle, _redline;
        SynthParams _target;
        Noise _noise = new Noise(0xC0FFEE11u);
        Svf _nitroFilter, _hissFilter;

        float _rpm, _load, _skid, _speed, _nitro, _duck, _gain = 1f;
        double _skidHead;
        int _lastShift, _lastGear, _loOn, _loOff;
        float _prevLoad;
        float _limiterCooldown, _popCooldown;
        uint _rng = 0x2545F491u;
        readonly Shot[] _shots = new Shot[Shots];

        readonly float _aRpm, _aLoad, _aSkidUp, _aSkidDown, _aNitroUp, _aNitroDown, _aMaster, _aSpeed, _decDuck;

        volatile float _masterVolume = 0.8f;
        volatile bool _muted;
        public float MasterVolume { get { return _masterVolume; } set { _masterVolume = value; } }
        public bool Muted { get { return _muted; } set { _muted = value; } }

        public int SampleRate => _sr;
        public CallbackMonitor Monitor { get; }
        public LatencyMonitor Latency { get; }
        public float SmoothedRpm => _rpm;
        public float Peak { get; private set; }

        // diagnostics (written on the audio thread, read racily by the smoke report: a torn read can only be off by one buffer)
        public float DuckLevel => _duck;
        public int LowClipIndex => _loOn;
        public long ShiftSounds { get; private set; }
        public long LimiterHits { get; private set; }
        public long PopsFired { get; private set; }
        public string EngineId => _s.EngineId;

        /// <param name="interior">true = the interior recordings when the engine has them (otherwise the exterior set).</param>
        public SampleCarMixer(int sampleRate, SynthMailbox mailbox, CarSamples samples, float idleRpm, float redlineRpm, bool interior = false)
        {
            if (sampleRate < 8000 || sampleRate > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            _sr = sampleRate;
            _mailbox = mailbox ?? throw new ArgumentNullException(nameof(mailbox));
            _s = samples ?? throw new ArgumentNullException(nameof(samples));
            if (samples.OnExt.Empty || samples.OffExt.Empty) throw new ArgumentException("sample set needs exterior on and off layers", nameof(samples));
            _idle = idleRpm; _redline = redlineRpm;
            _on = interior && !samples.OnInt.Empty && !samples.OffInt.Empty ? samples.OnInt : samples.OnExt;
            _off = _on == samples.OnInt ? samples.OffInt : samples.OffExt;
            _headOn = new double[_on.Clips.Length];
            _headOff = new double[_off.Clips.Length];
            Monitor = new CallbackMonitor(Stopwatch.Frequency);
            Latency = new LatencyMonitor(Stopwatch.Frequency);
            _aRpm = Dsp.Alpha(0.012f, sampleRate);
            _aLoad = Dsp.Alpha(0.03f, sampleRate);
            _aSkidUp = Dsp.Alpha(0.02f, sampleRate);
            _aSkidDown = Dsp.Alpha(0.09f, sampleRate);
            _aNitroUp = Dsp.Alpha(0.06f, sampleRate);
            _aNitroDown = Dsp.Alpha(0.25f, sampleRate);
            _aMaster = Dsp.Alpha(0.02f, sampleRate);
            _aSpeed = Dsp.Alpha(0.15f, sampleRate);
            _decDuck = (float)Math.Exp(-1.0 / (0.12 * sampleRate));
            _target.Rpm = idleRpm;
            _rpm = idleRpm;
        }

        // ---------------------------------------------------------------------------------------------------------------- pure helpers (public for the tests)

        /// <summary>Index of the lower recording and the weight of the upper one for <paramref name="rpm"/>; below the first or above the last recording only that one plays (weight 0).</summary>
        public static int Bracket(float[] rpms, float rpm, int hint, out float w)
        {
            int n = rpms.Length;
            w = 0f;
            if (n == 1 || rpm <= rpms[0]) return 0;
            if (rpm >= rpms[n - 1]) return n - 1;
            int i = hint < 0 ? 0 : (hint > n - 2 ? n - 2 : hint);
            while (i > 0 && rpms[i] > rpm) i--;
            while (i < n - 2 && rpms[i + 1] <= rpm) i++;
            w = (rpm - rpms[i]) / (rpms[i + 1] - rpms[i]);
            return i;
        }

        /// <summary>Playback rate in source frames per output frame for a recording made at <paramref name="clipRpm"/> played at <paramref name="rpm"/> (clamped so a bad value cannot run away).</summary>
        public static double Rate(float rpm, float clipRpm, int clipRate, int outRate)
        {
            double r = (double)rpm / clipRpm;
            if (r < 0.4) r = 0.4; else if (r > 3.0) r = 3.0;
            return r * clipRate / outRate;
        }

        static float Read(PcmClip clip, ref double head, double rate)
        {
            float[] d = clip.Data;
            int n = d.Length;
            if (n < 4) return 0f;
            int i1 = (int)head;
            if (i1 >= n) { head -= n; i1 = (int)head; if (i1 >= n) { head = 0; i1 = 0; } }
            float f = (float)(head - i1);
            int i0 = i1 == 0 ? n - 1 : i1 - 1;
            int i2 = i1 + 1 >= n ? 0 : i1 + 1;
            int i3 = i2 + 1 >= n ? 0 : i2 + 1;
            float a = d[i0], b = d[i1], c = d[i2], e = d[i3];
            head += rate;
            if (head >= n) head -= n;
            return b + 0.5f * f * (c - a + f * (2f * a - 5f * b + 4f * c - e + f * (3f * (b - c) + e - a)));
        }

        float EngineLayerSample(EngineLayer l, double[] heads, ref int hint, float rpm)
        {
            int lo = Bracket(l.Rpm, rpm, hint, out float w);
            hint = lo;
            PcmClip a = l.Clips[lo];
            float v;
            if (w <= 0f) return Read(a, ref heads[lo], Rate(rpm, a.Rpm, a.SampleRate, _sr));
            PcmClip b = l.Clips[lo + 1];
            float ra = Read(a, ref heads[lo], Rate(rpm, a.Rpm, a.SampleRate, _sr));
            float rb = Read(b, ref heads[lo + 1], Rate(rpm, b.Rpm, b.SampleRate, _sr));
            v = ra * (float)Math.Sqrt(1f - w) + rb * (float)Math.Sqrt(w);
            return v;
        }

        void StartShot(PcmClip clip, float gain)
        {
            if (clip == null || clip.Data.Length < 4) return;
            int slot = -1; double oldest = -1;
            for (int i = 0; i < Shots; i++)
            {
                if (_shots[i].Clip == null) { slot = i; break; }
                if (_shots[i].Pos > oldest) { oldest = _shots[i].Pos; slot = i; }
            }
            _shots[slot] = new Shot { Clip = clip, Pos = 0, Gain = gain * _s.EventGain, Rate = (double)clip.SampleRate / _sr };
        }

        float NextRand()
        {
            _rng ^= _rng << 13; _rng ^= _rng >> 17; _rng ^= _rng << 5;
            return (_rng >> 8) * (1f / 16777216f);
        }

        /// <summary>Fills <paramref name="frames"/> frames from <paramref name="offset"/> (interleaved, the same mono signal in every channel).</summary>
        public void Fill(float[] buffer, int offset, int frames, int channels)
        {
            if (frames <= 0) return;
            _mailbox.TryRead(ref _target);
            Latency.Record(_target.PublishTicks, Stopwatch.GetTimestamp());
            float bufferS = frames / (float)_sr;

            // ---- events (control rate: once per buffer)
            if (_target.ShiftCounter != _lastShift)
            {
                bool up = _target.Gear >= _lastGear;
                _lastShift = _target.ShiftCounter;
                StartShot(up ? (_s.GearUp ?? _s.GearDown) : (_s.GearDown ?? _s.GearUp), 0.8f);
                _duck = 1f;
                ShiftSounds++;
            }
            _lastGear = _target.Gear;
            float loadT = AudioMapping.Clamp01(_target.Load);
            float rpmT = _target.Rpm;
            if (float.IsNaN(rpmT) || rpmT < 0f) rpmT = _idle;
            else if (rpmT > _redline * 1.5f) rpmT = _redline * 1.5f;
            _limiterCooldown -= bufferS; _popCooldown -= bufferS;
            if (_s.RevLimit != null && rpmT >= _redline * 0.97f && loadT > 0.6f && _limiterCooldown <= 0f)
            {
                StartShot(_s.RevLimit, 0.9f);
                _limiterCooldown = _s.RevLimit.Data.Length / (float)_s.RevLimit.SampleRate;
                LimiterHits++;
            }
            if (_s.Pops.Length > 0 && _prevLoad > 0.6f && loadT < 0.25f && rpmT > _redline * 0.45f && _popCooldown <= 0f)
            {
                if (NextRand() < 0.6f) { StartShot(_s.Pops[(int)(NextRand() * _s.Pops.Length) % _s.Pops.Length], 0.7f); PopsFired++; }
                _popCooldown = 0.4f;
            }
            _prevLoad = loadT;

            float master = Muted ? 0f : MasterVolume;
            if (master < 0f) master = 0f; else if (master > 1f) master = 1f;
            float skidT = AudioMapping.Clamp01(_target.Skid);
            float speedT = float.IsNaN(_target.SpeedMps) ? 0f : Math.Min(Math.Abs(_target.SpeedMps), 80f);
            float nitroT = _target.Nitro ? 1f : 0f;
            float peak = 0f;
            double maxFilterHz = _sr / 6.0;
            double skidRateBase = _s.Skid != null ? (double)_s.Skid.SampleRate / _sr : 1.0;
            float engineGain = _s.EngineGain, skidGain = _s.SkidGain;

            for (int i = 0; i < frames; i++)
            {
                _rpm += (rpmT - _rpm) * _aRpm;
                _load += (loadT - _load) * _aLoad;
                _skid += (skidT - _skid) * (skidT > _skid ? _aSkidUp : _aSkidDown);
                _speed += (speedT - _speed) * _aSpeed;
                _nitro += (nitroT - _nitro) * (nitroT > _nitro ? _aNitroUp : _aNitroDown);
                _gain += (master - _gain) * _aMaster;

                // ---- engine: throttle selects on / off recordings
                float gOn = (float)Math.Sqrt(_load), gOff = (float)Math.Sqrt(1f - _load);
                float eng = 0f;
                if (gOn > 1e-3f) eng += EngineLayerSample(_on, _headOn, ref _loOn, _rpm) * gOn;
                if (gOff > 1e-3f) eng += EngineLayerSample(_off, _headOff, ref _loOff, _rpm) * gOff;
                eng *= engineGain * (1f - DuckDepth * _duck);
                _duck *= _decDuck;

                // ---- tyres
                float tyre = 0f;
                if (_skid > 1e-3f)
                {
                    if (_s.Skid != null)
                        tyre = Read(_s.Skid, ref _skidHead, skidRateBase * (0.85 + 0.3 * Math.Min(_speed / 55f, 1f))) * _skid * skidGain;
                    else
                    {
                        float fs = 2f * (float)Math.Sin(Math.PI * Math.Min(900.0 + 1300.0 * Math.Min(_speed / 55f, 1f), maxFilterHz) / _sr);
                        tyre = _hissFilter.Bandpass(_noise.Next(), fs, 0.45f) * _skid * 0.8f;
                    }
                }

                // ---- one-shots
                float ev = 0f;
                for (int k = 0; k < Shots; k++)
                {
                    PcmClip c = _shots[k].Clip;
                    if (c == null) continue;
                    int n = c.Data.Length;
                    int p = (int)_shots[k].Pos;
                    if (p >= n - 1) { _shots[k].Clip = null; continue; }
                    float f = (float)(_shots[k].Pos - p);
                    ev += (c.Data[p] + (c.Data[p + 1] - c.Data[p]) * f) * _shots[k].Gain;
                    _shots[k].Pos += _shots[k].Rate;
                }

                float nitro = 0f;
                if (_nitro > 1e-4f)
                {
                    float fn = 2f * (float)Math.Sin(Math.PI * (1500.0 + 2500.0 * _nitro) / _sr);
                    nitro = _nitroFilter.Bandpass(_noise.Next(), fn, 0.35f) * _nitro * 0.45f;
                }

                float s = Dsp.SoftClip((eng + tyre + ev + nitro) * _gain);
                if (float.IsNaN(s)) { s = 0f; _nitroFilter.Clear(); _hissFilter.Clear(); }
                float abs = s < 0f ? -s : s;
                if (abs > peak) peak = abs;
                int o = offset + i * channels;
                for (int c2 = 0; c2 < channels; c2++) buffer[o + c2] = s;
            }
            Peak = peak;
        }

        public void FillTimed(float[] buffer, int offset, int frames, int channels)
        {
            long t0 = Stopwatch.GetTimestamp();
            Fill(buffer, offset, frames, channels);
            Monitor.Record(t0, Stopwatch.GetTimestamp(), frames, _sr);
        }
    }
}
