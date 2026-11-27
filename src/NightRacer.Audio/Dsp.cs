using System;

namespace NightRacer.Audio
{
    /// <summary>Deterministic xorshift white noise in [-1, 1) (no System.Random: same sequence on every platform, no allocation).</summary>
    internal struct Noise
    {
        uint _s;
        public Noise(uint seed) { _s = seed == 0 ? 0x9E3779B9u : seed; }
        public float Next()
        {
            _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
            return (_s >> 8) * (2f / 16777216f) - 1f;
        }
    }

    /// <summary>Chamberlin state-variable filter, band-pass output. f = 2 sin(pi fc / sr); stable for fc below sr/6.</summary>
    internal struct Svf
    {
        float _low, _band;
        public float Bandpass(float x, float f, float damp)
        {
            _low += f * _band;
            float high = x - _low - damp * _band;
            _band += f * high;
            return _band;
        }
        public float Low => _low;
        public void Clear() { _low = 0f; _band = 0f; }
    }

    internal static class Dsp
    {
        /// <summary>One-pole smoothing coefficient per sample for a time constant in seconds.</summary>
        public static float Alpha(float tauS, int sampleRate) { return 1f - (float)Math.Exp(-1.0 / (tauS * sampleRate)); }

        /// <summary>Soft clip: linear-ish near zero, cubic knee, hard stop at +-1 (never exceeds full scale).</summary>
        public static float SoftClip(float x)
        {
            if (x >= 1f) return 1f;
            if (x <= -1f) return -1f;
            return 1.5f * x - 0.5f * x * x * x;
        }
    }
}
