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
  // FINDING (#424 phase 2, filed as #443): fails today. The departure is applied (checked mid-test), then the failed
  // keep's rollback undoes it. Observed:
  //   server { Scoreboard = 1:Alice:0, 2:Bob:0,          Version = 8 }
  //   Alice  { Scoreboard = 1:Alice:0, 2:Bob:0, 3:Carol:0, Version = 7 }
  // No later broadcast or restore is due, so the view stays wrong.
  [Fact(Skip = "#443: a failed command's rollback undoes broadcasts applied during it")]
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

  // FINDING (#443, seen first with CHAOS_SEED=26): a restore whose read fails is rolled back the same
  // way. The roll's broadcast is applied while Bob's read is in flight; when the read fails, the store
  // returns to the copy taken before the restore started, and the roll is gone from his view. Observed:
  //   server { Version = 5 }   Bob { Version = 4 } (the roll's v5 had been applied, asserted mid-test)
  [Fact(Skip = "#443: a failed restore's rollback undoes broadcasts applied during it")]
  public async Task KeepABroadcastThatArrivedWhileAFailingRestoreWasInFlight()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    var before = bob.State.AppliedVersion;

    Task restore;
    using (var read = bob.Http.HoldResponse(ClientHttpFaults.GameRead(gameId)))
    {
      restore = bob.RestoreAsync();       // the resync after a reconnect, say
      await read.Reached;
      await alice.RollAsync();
      await bob.WaitForBroadcastAsync("DiceRolled");
      bob.State.AppliedVersion.Should().BeGreaterThan(before, "the roll was applied");
      read.Fail();                        // the connection drops before the answer arrives
    }

    await restore;                        // fails: BlazorState rolls the store back

    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.DiceInPlay.Should().HaveCount(6, "a failed restore must not hide Alice's roll from Bob");
  }
}
