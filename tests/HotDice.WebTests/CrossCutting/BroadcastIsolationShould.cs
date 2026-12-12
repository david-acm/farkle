using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// #417 — the real-time broadcast must never depend on the domain-event telemetry. Wolverine combines
/// <c>GameBroadcastHandler</c> and <c>GameTelemetryHandler</c> into one chain per notification, so a
/// telemetry re-read that hangs or throws shares the broadcast's message execution. These tests drive
/// a real command through the host, fault the telemetry for that game only, and listen on a real
/// SignalR connection for the waiting player's update.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class BroadcastIsolationShould(AppFixture fixture) : IntegrationTest(fixture)
{
  private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

  [Fact]
  public async Task PushTheTurnChangeWhileTheTelemetryIsStillRunning()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();
    await TrackAsync(() => RollAsync(gameId, player1)); // a turn can only be passed once rolled
    await using var waiting = await ListenAsync(gameId);
    var gate = new TaskCompletionSource();
    Fixture.Telemetry.BlockFor(gameId, gate.Task);
    try
    {
      await PassAsync(gameId, player1);

      var pushed = await waiting.TurnChanged.Task.WaitAsync(Patience);
      pushed.CurrentPlayerId.Should().Be(player2);
    }
    finally
    {
      gate.SetResult(); // let the held telemetry finish so the host shuts down cleanly
    }
  }

  [Fact]
  public async Task PushTheTurnChangeAndCompleteTheMessageWhenTheTelemetryFails()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();
    await TrackAsync(() => RollAsync(gameId, player1)); // a turn can only be passed once rolled
    await using var waiting = await ListenAsync(gameId);
    Fixture.Telemetry.FailFor(gameId);

    // TrackedSession fails the test if any handler in the cascade threw — a telemetry fault must be
    // contained (and reported), never fail, retry or dead-letter the notification that carries the push.
    var tracked = await TrackAsync(() => PassAsync(gameId, player1));

    tracked.Executed.SingleMessage<GameNotifications.TurnChanged>().GameId.Should().Be(gameId);
    (await waiting.TurnChanged.Task.WaitAsync(Patience)).CurrentPlayerId.Should().Be(player2);
    waiting.TurnChangedCount.Should().Be(1, "the push goes out exactly once, not again on a retry");
    Fixture.Telemetry.WarningsForGame(gameId).Should().ContainSingle()
      .Which.Should().BeOfType<InvalidOperationException>("the contained failure is still reported");
  }

  private async Task<WaitingPlayer> ListenAsync(int gameId)
  {
    var connection = new HubConnectionBuilder()
      .WithUrl(new Uri(Host.Server.BaseAddress, "/hubs/game"), o =>
      {
        o.HttpMessageHandlerFactory = _ => Host.Server.CreateHandler();
        o.Transports = HttpTransportType.LongPolling; // the in-memory TestServer has no WebSockets
      })
      .Build();
    var waiting = new WaitingPlayer(connection);
    connection.On<PassTurnResponse, string?>("TurnChanged", (payload, _) => waiting.Received(payload));
    await connection.StartAsync();
    await connection.InvokeAsync("JoinGame", gameId);
    return waiting;
  }

  private sealed class WaitingPlayer(HubConnection connection) : IAsyncDisposable
  {
    private int _count;

    public TaskCompletionSource<PassTurnResponse> TurnChanged { get; } =
      new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int TurnChangedCount => Volatile.Read(ref _count);

    public void Received(PassTurnResponse payload)
    {
      Interlocked.Increment(ref _count);
      TurnChanged.TrySetResult(payload);
    }

    public ValueTask DisposeAsync() => connection.DisposeAsync();
  }
}
