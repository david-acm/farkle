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
  // FINDING (#424, fixed by #437): with no error policy, Wolverine dead-lettered the notification on
  // its first failure, so Bob was never told it was his turn. NotificationRetryPolicy now retries the
  // notification chains (immediately, then with cooldowns) before dead-lettering.
  [Fact]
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
