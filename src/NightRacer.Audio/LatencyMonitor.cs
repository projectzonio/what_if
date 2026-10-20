using System;

namespace NightRacer.Audio
{
    /// <summary>
    /// Allocation-free record of the delay between the game thread publishing a snapshot (<see cref="SynthParams.PublishTicks"/>) and the audio thread
    /// picking it up at the start of a buffer. It is the part of the telemetry-to-sound delay this code controls; the sound of that buffer then plays up to one
    /// buffer later (see <see cref="VoiceBufferMs"/>) plus whatever the output device adds. Only new snapshots are counted (a re-read of the same one is not a delay).
    /// </summary>
    public sealed class LatencyMonitor
    {
        const double BinMs = 0.5;
        const int Bins = 400;   // 0 .. 200 ms; the last bin collects anything longer
        readonly long[] _hist = new long[Bins];
        readonly double _ticksToMs;
        long _count; double _sumMs, _maxMs; long _lastSeen = long.MinValue;

        public LatencyMonitor(long stopwatchFrequency) { _ticksToMs = 1000.0 / stopwatchFrequency; }

        /// <summary>Called on the audio thread at the start of a buffer with the snapshot just read.</summary>
        public void Record(long publishTicks, long nowTicks)
        {
            if (publishTicks == 0 || publishTicks == _lastSeen) return;
            _lastSeen = publishTicks;
            double ms = (nowTicks - publishTicks) * _ticksToMs;
            if (ms < 0) ms = 0;
            int bin = (int)(ms / BinMs);
            if (bin >= Bins) bin = Bins - 1;
            _hist[bin]++; _count++; _sumMs += ms;
            if (ms > _maxMs) _maxMs = ms;
        }

        public long Count => _count;
        public double MeanMs => _count > 0 ? _sumMs / _count : 0.0;
        public double MaxMs => _maxMs;
        /// <summary>Average buffer length of the voice in ms, set by the owner after the run (the output delay that comes on top).</summary>
        public double VoiceBufferMs { get; set; }

        public double PercentileMs(double q)
        {
            if (_count == 0) return 0.0;
            long target = (long)Math.Ceiling(q * _count), run = 0;
            for (int i = 0; i < Bins; i++)
            {
                run += _hist[i];
                if (run >= target) return i == Bins - 1 ? _maxMs : (i + 1) * BinMs;
            }
            return _maxMs;
        }
    }

    /// <summary>What the Unity layer needs from a car voice, so the sample mixer and the procedural fallback are interchangeable.</summary>
    public interface ICarVoice
    {
        /// <summary>0..1, written by the game thread, read once per buffer.</summary>
        float MasterVolume { get; set; }
        bool Muted { get; set; }
        int SampleRate { get; }
        CallbackMonitor Monitor { get; }
        LatencyMonitor Latency { get; }
        float SmoothedRpm { get; }
        float Peak { get; }
        void FillTimed(float[] buffer, int offset, int frames, int channels);
    }
}
