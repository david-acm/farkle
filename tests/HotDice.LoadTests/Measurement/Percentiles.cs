namespace HotDice.LoadTests.Measurement;

public static class Percentiles
{
    /// <summary>Nearest-rank percentile (0 &lt; p ≤ 100); null for no values.</summary>
    public static long? Of(IReadOnlyCollection<long> values, double percentile)
    {
        if (percentile is <= 0 or > 100 || double.IsNaN(percentile))
            throw new ArgumentOutOfRangeException(nameof(percentile), percentile, "A percentile is above 0 and at most 100.");
        if (values.Count == 0) return null;

        var sorted = values.Order().ToArray();
        var rank   = (int)Math.Ceiling(percentile / 100 * sorted.Length);
        return sorted[Math.Clamp(rank, 1, sorted.Length) - 1];
    }
}
