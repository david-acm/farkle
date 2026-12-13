using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using Wolverine.Tracking;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// #437 — a live update whose SignalR push fails must be retried, not lost. Each test drives a real
/// command through the host, makes the waiting player's TurnChanged push throw (BroadcastFaults, a
/// decorator over the real IHubContext), and listens on a real SignalR connection.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class BroadcastRetryShould(AppFixture fixture) : IntegrationTest(fixture)
{
  private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

  [Fact]
  public async Task RetryAFailedTurnChangePushRatherThanLoseIt()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();
    await TrackAsync(() => RollAsync(gameId, player1));
    await using var waiting = await ListenAsync(gameId);
    Fixture.Broadcasts.Fail(gameId, "TurnChanged", times: 1);

    var tracked = await PassTrackedAsync(gameId, player1);

    Fixture.Broadcasts.FailuresFor(gameId, "TurnChanged").Should().Be(1, "the fault fired");
    tracked.MovedToErrorQueue.MessagesOf<GameNotifications.TurnChanged>().Should().BeEmpty("the push is retried, not dead-lettered");
    (await waiting.TurnChanged.Task.WaitAsync(Patience)).CurrentPlayerId.Should().Be(player2);
    waiting.TurnChangedCount.Should().Be(1);
  }

  [Fact]
  public async Task LogTheCommittedEventsExactlyOnceWhenTheBroadcastIsRetried()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await TrackAsync(() => RollAsync(gameId, player1));
    var before = Fixture.Telemetry.ForGame(gameId).Count;
    Fixture.Broadcasts.Fail(gameId, "TurnChanged", times: 2);

    await PassTrackedAsync(gameId, player1);

    var entries = Fixture.Telemetry.ForGame(gameId);
    entries.Skip(before).Select(e => e["EventType"]).Should().ContainSingle()
      .Which.Should().Be("TurnPassed", "the pass appended one event, logged once despite two failed pushes");
    entries.Select(e => e["Position"]).Should().OnlyHaveUniqueItems("no committed event is logged twice");
  }

  [Fact]
  public async Task DeadLetterAndLogAnErrorWithTheGameIdOnceTheRetriesAreExhausted()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await TrackAsync(() => RollAsync(gameId, player1));
    Fixture.Broadcasts.Fail(gameId, "TurnChanged", times: int.MaxValue);

    var tracked = await PassTrackedAsync(gameId, player1);

    tracked.MovedToErrorQueue.MessagesOf<GameNotifications.TurnChanged>()
      .Should().ContainSingle().Which.GameId.Should().Be(gameId);
    // The report is written by the dead-letter continuation, which can land just after the session ends.
    var deadline = DateTime.UtcNow + Patience;
    while (!Fixture.BroadcastLog.ForGame(gameId).Any(e => e.Level == LogLevel.Error) && DateTime.UtcNow < deadline)
      await Task.Delay(20);
    Fixture.BroadcastLog.ForGame(gameId).Should().ContainSingle(e => e.Level == LogLevel.Error)
      .Which.Exception.Should().BeOfType<Microsoft.AspNetCore.SignalR.HubException>();
  }

  // The injected fault throws inside the chain, so the session must not fail on "exceptions detected";
  // it still waits until the notification is delivered or dead-lettered.
  private Task<ITrackedSession> PassTrackedAsync(int gameId, int playerId) =>
    Host.TrackActivity(Patience).DoNotAssertOnExceptionsDetected()
      .ExecuteAndWaitAsync((Func<Wolverine.IMessageContext, Task>)(_ => PassAsync(gameId, playerId)));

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
