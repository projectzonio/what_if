using System;
using System.Collections.Generic;

namespace NightRacer.GraphicsLab
{
    // RG-076 frame-time statistics, protocol 1.2 method: nearest-rank percentiles over the ascending frame times after the warmup (rank = ceil(p/100 * N)).
    // No UnityEngine dependency (also compiled by tools/graphics-lab/tests).
    [Serializable]
    public sealed class FrameStats
    {
        public int frames;
        public double seconds, meanMs, p50Ms, p95Ms, p99Ms, maxMs, fpsMean;
        public int over16_67, over33_33, over50, over200;
        public double over16_67Pct, over33_33Pct, over50Pct;

        public static FrameStats Of(List<double> frameMs)
        {
            var s = new FrameStats { frames = frameMs.Count };
            if (frameMs.Count == 0) return s;
            var sorted = new List<double>(frameMs);
            sorted.Sort();
            double sum = 0;
            foreach (double v in frameMs)
            {
                sum += v;
                if (v > 1000.0 / 60.0) s.over16_67++;
                if (v > 1000.0 / 30.0) s.over33_33++;
                if (v > 50.0) s.over50++;
                if (v > 200.0) s.over200++;
            }
            s.seconds = sum / 1000.0;
            s.meanMs = sum / frameMs.Count;
            s.fpsMean = s.seconds > 0 ? frameMs.Count / s.seconds : 0;
            s.p50Ms = NearestRank(sorted, 50); s.p95Ms = NearestRank(sorted, 95); s.p99Ms = NearestRank(sorted, 99); s.maxMs = sorted[sorted.Count - 1];
            s.over16_67Pct = 100.0 * s.over16_67 / frameMs.Count; s.over33_33Pct = 100.0 * s.over33_33 / frameMs.Count; s.over50Pct = 100.0 * s.over50 / frameMs.Count;
            return s;
        }

        public static double NearestRank(List<double> ascending, double p)
        {
            if (ascending.Count == 0) return 0;
            int rank = (int)Math.Ceiling(p / 100.0 * ascending.Count);
            return ascending[Math.Max(1, Math.Min(ascending.Count, rank)) - 1];
        }
    }
}
