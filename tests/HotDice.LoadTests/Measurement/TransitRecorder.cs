namespace HotDice.LoadTests.Measurement;

/// <summary>Broadcasts received by one message type; transit only for those measured on a synced clock.</summary>
public sealed record TransitSummary(string MessageType, int Received, int Measured, long? P50, long? P95, long? Max);

/// <summary>Collects broadcast transit times from every virtual player. Thread-safe.</summary>
public sealed class TransitRecorder
{
    public void Record(string messageType, long? transitMs) => throw new NotImplementedException();

    public IReadOnlyList<TransitSummary> Summarize() => throw new NotImplementedException();
}
