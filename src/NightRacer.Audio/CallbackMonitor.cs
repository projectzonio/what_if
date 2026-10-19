using System;

namespace NightRacer.Audio
{
    /// <summary>
    /// Allocation-free timing record of the synthesis callback (RG-035 "no dropouts" evidence). Called on the audio thread with Stopwatch timestamps; read
    /// on the game thread at the end of a run (the numbers are plain longs/doubles, a torn read can only be off by one callback).
    /// Unity pulls a streamed clip in large read-ahead chunks, so the gap between callbacks says nothing about starvation. The honest measure is the <b>lead</b>:
    /// audio produced so far minus the wall time elapsed since the first callback. The output only runs dry when the lead drops below zero before a callback is served,
    /// so a callback is <b>starved</b> when its lead at start is negative, and <b>over budget</b> when producing its buffer took longer than the buffer lasts.
    /// "Missed" = starved + over budget. The first <see cref="WarmUp"/> callbacks are not counted (device start-up) but their frames count as produced.
    /// <b>Caveat (OnAudioFilterRead):</b> the lead assumes the first callbacks pre-fill the device by a few buffers. A filter callback is pulled at the device pace
    /// without such a pre-fill, so the lead sits near 0 and jitters below it without any audio being lost. The gap figures are therefore reported next to it: a real
    /// dropout is a hole between callback starts (<see cref="MaxGapMs"/>, <see cref="LateGaps"/> = gaps above 1.5 buffers), and <see cref="EndLeadMs"/> shows whether
    /// the whole run produced as much audio as the wall clock consumed.
    /// </summary>
    public sealed class CallbackMonitor
    {
        public const int WarmUp = 8;
        const double BinUs = 20.0;
        const int Bins = 1000;   // 0 .. 20 ms; the last bin collects anything longer

        readonly long[] _hist = new long[Bins];
        readonly double _ticksToUs;
        long _calls, _counted, _starved, _over, _firstTicks, _prevTicks, _lateGaps;
        double _sumUs, _maxUs, _producedMs, _minLeadMs = double.MaxValue, _maxGapMs, _endLeadMs;
        long _frames;

        public CallbackMonitor(long stopwatchFrequency) { _ticksToUs = 1e6 / stopwatchFrequency; }

        public void Record(long startTicks, long endTicks, int frames, int sampleRate)
        {
            _calls++;
            if (_calls == 1) _firstTicks = startTicks;
            double periodUs = frames * 1e6 / sampleRate;
            double leadMs = _producedMs - (startTicks - _firstTicks) * _ticksToUs / 1000.0;
            double gapMs = _calls > 1 ? (startTicks - _prevTicks) * _ticksToUs / 1000.0 : 0.0;
            _prevTicks = startTicks;
            _endLeadMs = leadMs + periodUs / 1000.0;
            if (_calls > WarmUp)
            {
                double us = (endTicks - startTicks) * _ticksToUs;
                int bin = (int)(us / BinUs);
                if (bin >= Bins) bin = Bins - 1;
                if (bin < 0) bin = 0;
                _hist[bin]++;
                _counted++; _sumUs += us; _frames += frames;
                if (us > _maxUs) _maxUs = us;
                if (us > periodUs) _over++;
                if (leadMs < _minLeadMs) _minLeadMs = leadMs;
                if (leadMs < 0.0) _starved++;
                if (gapMs > _maxGapMs) _maxGapMs = gapMs;
                if (gapMs > 1.5 * periodUs / 1000.0) _lateGaps++;
            }
            _producedMs += periodUs / 1000.0;
        }

        public long Callbacks => _counted;
        public long Starved => _starved;
        public long OverBudget => _over;
        public long Missed => _starved + _over;
        /// <summary>Longest time between two callback starts after warm-up, ms.</summary>
        public double MaxGapMs => _maxGapMs;
        /// <summary>Callback gaps longer than 1.5 buffers after warm-up (an audible hole is at least one of these).</summary>
        public long LateGaps => _lateGaps;
        /// <summary>Audio produced minus wall time consumed, measured at the last callback (about 0 = nothing lost over the run).</summary>
        public double EndLeadMs => _counted > 0 ? _endLeadMs : 0.0;
        public double MeanUs => _counted > 0 ? _sumUs / _counted : 0.0;
        public double MaxUs => _maxUs;
        /// <summary>Smallest lead (ms of audio produced ahead of the wall clock) seen after warm-up; below 0 = the output ran dry.</summary>
        public double MinLeadMs => _counted > 0 ? _minLeadMs : 0.0;
        public double AverageBufferMs(int sampleRate) => _counted > 0 ? _frames * 1000.0 / sampleRate / _counted : 0.0;

        /// <summary>Callback duration percentile in microseconds (20 us resolution; upper edge of the bin).</summary>
        public double PercentileUs(double q)
        {
            if (_counted == 0) return 0.0;
            long target = (long)Math.Ceiling(q * _counted), run = 0;
            for (int i = 0; i < Bins; i++)
            {
                run += _hist[i];
                if (run >= target) return i == Bins - 1 ? _maxUs : (i + 1) * BinUs;
            }
            return _maxUs;
        }
    }
}
