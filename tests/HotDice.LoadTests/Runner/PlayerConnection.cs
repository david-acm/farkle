using System.Text.Json;
using HotDice.Client.Realtime;
using HotDice.LoadTests.Measurement;
using Microsoft.AspNetCore.SignalR.Client;

namespace HotDice.LoadTests.Runner;

/// <summary>
/// One virtual player's /hubs/game connection: joins the game's group like the real client and
/// measures every broadcast's transit with <see cref="BroadcastClock"/>, synced through ServerTime.
/// </summary>
internal sealed class PlayerConnection : IAsyncDisposable
{
    // The server's broadcast names (GameNotifier); each carries sentAtMs (#242).
    private static readonly string[] Messages =
        ["PlayerJoined", "GameBegan", "DiceRolled", "TableChanged", "TurnChanged", "PlayerAbandoned"];

    private const int ClockSamples = 3;

    private readonly HubConnection _hub;

    private PlayerConnection(HubConnection hub) => _hub = hub;

    public static async Task<PlayerConnection> ConnectAsync(
        Uri target, int gameId, TransitRecorder transit, TimeProvider time, CancellationToken ct)
    {
        long Now() => time.GetUtcNow().ToUnixTimeMilliseconds();

        var hub   = new HubConnectionBuilder().WithUrl(new Uri(target, "hubs/game")).Build();
        var clock = new BroadcastClock();
        foreach (var message in Messages)
        {
            hub.On<JsonElement, string?>(message, (payload, _) =>
                transit.Record(message, BroadcastTransit.Measure(clock, payload, Now())));
        }

        var connection = new PlayerConnection(hub);
        try
        {
            await hub.StartAsync(ct);
            await clock.SyncAsync(() => hub.InvokeAsync<long>("ServerTime", ct), Now, ClockSamples);
            await hub.InvokeAsync("JoinGame", gameId, ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync() => await _hub.DisposeAsync();
}
