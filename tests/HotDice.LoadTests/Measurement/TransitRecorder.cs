namespace HotDice.LoadTests.Measurement;

/// <summary>Broadcasts received by one message type; transit only for those measured on a synced clock.</summary>
public sealed record TransitSummary(string MessageType, int Received, int Measured, long? P50, long? P95, long? Max);

/// <summary>Collects broadcast transit times from every virtual player. Thread-safe.</summary>
public sealed class TransitRecorder
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (int Received, List<long> Transits)> _byType = new(StringComparer.Ordinal);

    public void Record(string messageType, long? transitMs)
    {
        lock (_gate)
        {
            if (!_byType.TryGetValue(messageType, out var entry))
                entry = (0, []);
            if (transitMs is { } t) entry.Transits.Add(t);
            _byType[messageType] = (entry.Received + 1, entry.Transits);
        }
    }

    public IReadOnlyList<TransitSummary> Summarize()
    {
        lock (_gate)
        {
            return _byType
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new TransitSummary(
                    kv.Key, kv.Value.Received, kv.Value.Transits.Count,
                    Percentiles.Of(kv.Value.Transits, 50), Percentiles.Of(kv.Value.Transits, 95),
                    kv.Value.Transits.Count == 0 ? null : kv.Value.Transits.Max()))
                .ToArray();
        }
    }
}
