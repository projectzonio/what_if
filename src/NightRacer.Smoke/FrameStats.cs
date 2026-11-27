namespace NightRacer.Smoke;

/// <summary>Engine-neutral frame-time statistics matching docs/benchmark-protocol.md (nearest-rank).</summary>
public static class FrameStats
{
    /// <summary>Nearest-rank percentile: sorted[ceil(p/100 * N) - 1].</summary>
    public static double Percentile(IReadOnlyList<double> frameTimesMs, double p)
    {
        ArgumentNullException.ThrowIfNull(frameTimesMs);
        if (frameTimesMs.Count == 0)
        {
            throw new ArgumentException("No samples.", nameof(frameTimesMs));
        }

        if (p <= 0 || p > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(p), "p must be in (0, 100].");
        }

        var sorted = frameTimesMs.OrderBy(x => x).ToArray();
        var rank = (int)Math.Ceiling(p / 100.0 * sorted.Length);
        return sorted[rank - 1];
    }
}
