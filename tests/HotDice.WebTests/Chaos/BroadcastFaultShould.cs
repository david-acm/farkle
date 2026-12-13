using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness.Chaos;
using Wolverine.Tracking;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 F7 — the SignalR push throws inside the notification's handler chain (GameBroadcastHandler and
/// GameTelemetryHandler share one chain per notification). The push must be retried, not lost: the
/// waiting player still sees the turn change.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class BroadcastFaultShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  // FINDING (#424): fails today. With no error policy configured, Wolverine moves the notification to
  // the dead-letter queue on its first failure: TurnChanged lands in tracked.MovedToErrorQueue after
  // one injected HubException and is never retried, so Bob is never told it is his turn (nothing
  // triggers a restore). Any throw in the chain does the same, including a transient database error
  // in GameNotifier's snapshot load (F5 during the broadcast rather than the command).
  [Fact(Skip = "#424 finding: a notification whose push fails once is dead-lettered, not retried (reported, not fixed here)")]
  public async Task RetryAFailedTurnChangePushRatherThanLoseIt()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    await alice.RollAndKeepAsync();
    Broadcasts.Fail(gameId, "TurnChanged", times: 1);

    var tracked = await Host.TrackActivity().DoNotAssertOnExceptionsDetected()
      .ExecuteAndWaitAsync((Func<Wolverine.IMessageContext, Task>)(_ => alice.PassAsync()));

    Broadcasts.FailuresFor(gameId, "TurnChanged").Should().Be(1, "the fault fired");
    tracked.MovedToErrorQueue.MessagesOf<GameNotifications.TurnChanged>().Should().BeEmpty("the push is not dead-lettered");
    await bob.WaitForBroadcastAsync("TurnChanged");
    await AssertSteadyStateAsync(gameId, alice, bob);
  }
}
