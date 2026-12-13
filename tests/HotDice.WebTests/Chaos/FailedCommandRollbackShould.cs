using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 phase 2 — found by the exploratory run (CHAOS_SEED=2). When a command fails, BlazorState
/// restores the store to the copy it took before the handler ran. Any broadcast the store applied
/// while that request was in flight goes with it, so the view moves back to an older version and
/// stays there until the next broadcast. Here Alice's keep fails with a transient server error while
/// Carol leaves the game; the departure must survive the failed keep.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class FailedCommandRollbackShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  // FINDING (#424 phase 2): fails today. The departure is applied (checked mid-test), then the failed
  // keep's rollback undoes it. Observed:
  //   server { Scoreboard = 1:Alice:0, 2:Bob:0,          Version = 8 }
  //   Alice  { Scoreboard = 1:Alice:0, 2:Bob:0, 3:Carol:0, Version = 7 }
  // No later broadcast or restore is due, so the view stays wrong.
  [Fact(Skip = "#424 phase 2 finding: a failed command's rollback undoes broadcasts applied during it (reported)")]
  public async Task KeepABroadcastThatArrivedWhileAFailingCommandWasInFlight()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var carol = await PlayerAsync("Carol");
    var gameId = await StartGameWithAsync(alice, bob, carol);
    var carolId = carol.PlayerId;
    await alice.RollAsync();
    await alice.SetAsideAScoringDieAsync();
    await alice.WaitForBroadcastAsync("TableChanged");

    Commits.FailWithDatabaseError(gameId, times: 1);
    Task keep;
    using (var failure = alice.Http.HoldResponse(ClientHttpFaults.Command("keeps")))
    {
      keep = alice.KeepAsync();
      await failure.Reached;              // the server answered 500; the answer is slow
      await carol.AbandonAsync();
      await alice.WaitForBroadcastAsync("PlayerAbandoned");
      alice.State.Scoreboard.Should().NotContain(p => p.PlayerId == carolId, "the departure was applied");
    }
    await keep;                           // fails: BlazorState rolls the store back

    await AssertSteadyStateAsync(gameId, alice, bob);
    alice.State.Scoreboard.Should().NotContain(p => p.PlayerId == carolId, "a failed keep must not bring Carol back");
  }
}
