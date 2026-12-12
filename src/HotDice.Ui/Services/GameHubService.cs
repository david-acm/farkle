using System.Text.Json;
using HotDice.Client.Realtime;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Ui.Services;

public sealed class GameHubService(HttpClient http, IUiTelemetry telemetry, TimeProvider clock) : IGameHubService
{
    // How many ServerTime round trips to take per (re)connect; the tightest one wins (BroadcastClock).
    private const int ClockSamples = 3;

    private HubConnection?          _connection;
    private int                     _gameId;
    private int                     _playerId;
    private readonly BroadcastClock _broadcastClock = new();
    private long                    _connectedAtMs;
    private long?                   _reconnectingSinceMs;

    // Test seam only: lets an integration test route the connection through an in-memory server.
    internal Action<HttpConnectionOptions>? ConfigureConnection { get; init; }

    private long NowMs => clock.GetUtcNow().ToUnixTimeMilliseconds();

    // #242 — real-time connection health. Emit Realtime.* events so reconnect storms / drops are
    // queryable, keyed on playerId (the SignalR connectionId is ephemeral — new on every reconnect).
    private Task TrackConnectionAsync(string @event, string? detail = null, long? durationMs = null) =>
        TrackAsync(@event, new Dictionary<string, string?>
        {
            ["detail"]     = detail,
            ["durationMs"] = durationMs?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

    private Task TrackAsync(string @event, Dictionary<string, string?> properties)
    {
        properties["GameId"]   = _gameId.ToString();
        properties["PlayerId"] = _playerId.ToString();
        return telemetry.TrackIntentAsync(@event, properties);
    }

    public event Action<PassTurnResponse, string?>? OnTurnChanged;
    public event Action<LobbyStateResponse, string?>? OnPlayerJoined;
    public event Action<LobbyStateResponse, string?>? OnGameBegan;
    public event Action<GameStateResponse, string?>? OnTableChanged;
    public event Action<GameStateResponse, string?>? OnDiceRolled;
    public event Action<PlayerAbandonedResponse, string?>? OnPlayerAbandoned;

    public event Func<Task>? Reconnected;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;

    public async Task ConnectAsync(int gameId, int playerId, CancellationToken ct = default)
    {
        _gameId = gameId;
        _playerId = playerId;
        var hubUrl = $"{http.BaseAddress!.ToString().TrimEnd('/')}/hubs/game";
        _connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options => ConfigureConnection?.Invoke(options))
            .WithAutomaticReconnect()
            .Build();

        // #221 — each broadcast carries the originating command's trace id as a second arg;
        // #242 — and the server's send time (Unix ms) as a sentAtMs property inside the payload.
        Listen<PassTurnResponse>("TurnChanged", (p, t) => OnTurnChanged?.Invoke(p, t));
        Listen<LobbyStateResponse>("PlayerJoined", (p, t) => OnPlayerJoined?.Invoke(p, t));
        Listen<LobbyStateResponse>("GameBegan", (p, t) => OnGameBegan?.Invoke(p, t));
        Listen<GameStateResponse>("TableChanged", (p, t) => OnTableChanged?.Invoke(p, t));
        Listen<GameStateResponse>("DiceRolled", (p, t) => OnDiceRolled?.Invoke(p, t));
        Listen<PlayerAbandonedResponse>("PlayerAbandoned", (p, t) => OnPlayerAbandoned?.Invoke(p, t));

        // #242 — connection dropped, auto-reconnect retrying (flaky network / server restart).
        _connection.Reconnecting += error =>
        {
            _reconnectingSinceMs = NowMs;
            return TrackConnectionAsync("Realtime.Reconnecting", error?.GetType().Name);
        };

        // After an automatic reconnect the connection has a *new* connection id, so
        // the server-side group membership (game-{gameId}) is lost. Re-join the game
        // group on every reconnect, otherwise the player stops receiving turn/lobby
        // broadcasts until they reload the page.
        _connection.Reconnected += async _ =>
        {
            // #242 — durationMs is how long the player was cut off (Reconnecting → Reconnected).
            await TrackConnectionAsync("Realtime.Reconnected", durationMs: NowMs - _reconnectingSinceMs);
            _reconnectingSinceMs = null;
            if (_connection is not null)
            {
                await _connection.InvokeAsync("JoinGame", _gameId);
                await SyncClockAsync(CancellationToken.None);
                // Only now, back in the group: listeners re-fetch what was missed while down.
                await RaiseReconnectedAsync();
            }
        };

        // #242 — connection fully closed. error == null is a clean stop (LeaveGame/navigate);
        // non-null is an unexpected drop that auto-reconnect couldn't recover (feeds abandonment).
        // durationMs is how long this connection lasted.
        _connection.Closed += error => TrackConnectionAsync(
            "Realtime.Disconnected", error is null ? "clean" : error.GetType().Name, NowMs - _connectedAtMs);

        await _connection.StartAsync(ct);
        _connectedAtMs = NowMs;
        await _connection.InvokeAsync("JoinGame", gameId, ct);
        await SyncClockAsync(ct);
        await TrackConnectionAsync("Realtime.Connected"); // #242
    }

    // #242 — every broadcast is counted on arrival as Realtime.BroadcastReceived with its skew-corrected
    // transit time, then handed to the page. Telemetry is fire-and-forget: it never delays the update.
    // The payload is bound as raw JSON so sentAtMs can be read next to it; a server that sends none
    // (older, or a test double) yields an uncounted transit rather than a failure.
    private void Listen<TPayload>(string message, Action<TPayload, string?> deliver) =>
        _connection!.On<JsonElement, string?>(message, (json, traceId) =>
        {
            var receivedAt = NowMs;
            _ = TrackAsync("Realtime.BroadcastReceived",
                _broadcastClock.Describe(message, traceId, SentAtMs(json), receivedAt));
            deliver(json.Deserialize<TPayload>(HubJson)!, traceId);
        });

    // The SignalR JSON protocol's defaults: camelCase, case-insensitive reads.
    private static readonly JsonSerializerOptions HubJson = new(JsonSerializerDefaults.Web);

    private static long? SentAtMs(JsonElement json) =>
        json.TryGetProperty("sentAtMs", out var sent) && sent.TryGetInt64(out var ms) ? ms : null;

    // NTP-style offset between this client's clock and the server's (BroadcastClock), refreshed on
    // every (re)connect. Best effort: it never fails the connect.
    private Task SyncClockAsync(CancellationToken ct) =>
        _broadcastClock.SyncAsync(() => _connection!.InvokeAsync<long>("ServerTime", ct), () => NowMs, ClockSamples);

    // Each listener awaited in turn: a multicast Func<Task> would otherwise await only the last one.
    private async Task RaiseReconnectedAsync()
    {
        if (Reconnected is null) return;
        foreach (var listener in Reconnected.GetInvocationList().Cast<Func<Task>>())
            await listener();
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        if (_connection is null) return;
        // Best effort: the teardown proceeds whether or not the goodbye lands. The catch is
        // narrowed to what InvokeAsync can actually raise on a dying connection, so a real defect
        // still surfaces rather than being swallowed.
        try
        {
            await _connection.InvokeAsync("LeaveGame", _gameId, ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HubException or IOException
                                      or ObjectDisposedException or OperationCanceledException)
        {
            // Not silent: the teardown continues regardless, but the failed goodbye is recorded on
            // the same Realtime.* channel as every other connection event (#242), so a game whose
            // players never left the server group is visible rather than guesswork.
            await TrackConnectionAsync("Realtime.LeaveFailed", ex.GetType().Name);
        }
        await _connection.StopAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
            await _connection.DisposeAsync();
    }
}
