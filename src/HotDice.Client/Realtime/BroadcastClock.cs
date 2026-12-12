using System.Globalization;

namespace HotDice.Client.Realtime;

/// <summary>
/// #242 — measures how long a SignalR broadcast took to reach this client when the server and the
/// client clocks disagree, which they always do (a phone's clock can be seconds off).
/// </summary>
/// <remarks>
/// The server stamps every broadcast with its send time (Unix ms, its own clock). Subtracting that
/// from the client's receive time would mix two clocks, so the client first estimates the offset
/// between them the way NTP does: it asks the hub for the server time and notes when it asked and
/// when the answer came back. Assuming the reply took half the round trip,
/// <c>offset = serverTime − (sent + received) / 2</c>, and the true offset is within ±RTT/2 of
/// that. The sample with the smallest round trip is kept, because it bounds the error most tightly.
/// The round trip is reported with every measurement so a query can discard loose samples.
/// </remarks>
public sealed class BroadcastClock
{
    /// <summary>Server clock minus client clock, in ms, from the tightest sample so far.</summary>
    public long OffsetMs { get; private set; }

    /// <summary>Round trip of the sample <see cref="OffsetMs"/> came from; the error is within half of it.</summary>
    public long? RoundTripMs { get; private set; }

    public bool IsSynced => RoundTripMs is not null;

    public void Record(long clientSentMs, long serverMs, long clientReceivedMs)
    {
        var roundTrip = clientReceivedMs - clientSentMs;
        if (roundTrip < 0 || roundTrip >= RoundTripMs) return;

        RoundTripMs = roundTrip;
        OffsetMs    = serverMs - (clientSentMs + clientReceivedMs) / 2;
    }

    /// <summary>Server send → client receive, on the server's clock; null until synced.</summary>
    public long? TransitMs(long serverSentMs, long clientReceivedMs) =>
        IsSynced ? Math.Max(0, clientReceivedMs + OffsetMs - serverSentMs) : null;

    /// <summary>
    /// The telemetry properties of one received broadcast. Ids are the synthetic ones already sent
    /// elsewhere; there is nothing user-typed here.
    /// </summary>
    public Dictionary<string, string?> Describe(
        string messageType, string? causedByOperationId, long? serverSentMs, long clientReceivedMs) => new()
    {
        ["messageType"]         = messageType,
        ["causedByOperationId"] = causedByOperationId,
        ["transitMs"]           = serverSentMs is { } sent ? Format(TransitMs(sent, clientReceivedMs)) : null,
        ["clockOffsetMs"]       = IsSynced ? Format(OffsetMs) : null,
        ["clockRttMs"]          = Format(RoundTripMs),
    };

    private static string? Format(long? value) => value?.ToString(CultureInfo.InvariantCulture);
}
