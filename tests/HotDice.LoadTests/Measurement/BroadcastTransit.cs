using System.Text.Json;
using HotDice.Client.Realtime;

namespace HotDice.LoadTests.Measurement;

/// <summary>
/// Server send → client receive for one broadcast, with the same algorithm as the production SLI
/// (#242): the payload's <c>sentAtMs</c> on the server clock, corrected by <see cref="BroadcastClock"/>.
/// </summary>
public static class BroadcastTransit
{
    public static long? SentAtMs(JsonElement payload) =>
        payload.ValueKind == JsonValueKind.Object
        && payload.TryGetProperty("sentAtMs", out var sent)
        && sent.ValueKind == JsonValueKind.Number
        && sent.TryGetInt64(out var ms)
            ? ms
            : null;

    public static long? Measure(BroadcastClock clock, JsonElement payload, long receivedMs) =>
        SentAtMs(payload) is { } sent ? clock.TransitMs(sent, receivedMs) : null;
}
