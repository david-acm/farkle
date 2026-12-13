using System.Net;
using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 F5 — Postgres is slow or failing when a command commits. A slow commit holds only its own game
/// (blast radius) and the game converges once it lands; a failed commit appends nothing, broadcasts
/// nothing, and the same command succeeds once the database is back.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class DatabaseFaultsShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task HoldOnlyTheSlowGameAndConvergeWhenItsCommitLands()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    await alice.RollAsync();
    await alice.SetAsideAScoringDieAsync();
    var (otherGame, otherPlayer, _) = await StartTwoPlayerGameAsync();

    Task keep;
    using (var commit = Commits.Hold(gameId))
    {
      keep = alice.KeepAsync();
      await commit.Reached;               // the keep is waiting on the database
      (await PostStatusAsync($"/api/games/{otherGame}/players/{otherPlayer}/rolls"))
        .Should().Be(HttpStatusCode.OK, "another game's commit is not held behind it");
      keep.IsCompleted.Should().BeFalse();
    }

    await keep;
    await bob.WaitForBroadcastAsync("TableChanged", 2);

    await AssertSteadyStateAsync(gameId, alice, bob);
    (await SteadyState.StreamAsync(Store, gameId)).Count(e => e.Contains("DiceKept")).Should().Be(1);
  }

  // A database error on commit is not retried by the #310 middleware (it handles concurrency
  // conflicts only): the command fails as a 500. The steady state here is what the failure leaves
  // behind, not the status: nothing appended, nothing broadcast, and a retry that works.
  [Fact]
  public async Task AppendAndBroadcastNothingWhenTheCommitFailsAndAcceptTheRetry()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await TrackAsync(() => RollAsync(gameId, player1));
    var before = await SteadyState.StreamAsync(Store, gameId);
    var broadcastsBefore = Broadcasts.SentFor(gameId).Count;
    var keep = $"/api/games/{gameId}/players/{player1}/keeps";
    Commits.FailWithDatabaseError(gameId, times: 1);

    var failed = await PostJsonAsync(keep, """{"diceValues":[1]}""");

    failed.Should().Be(HttpStatusCode.InternalServerError, "an unreachable database fails the command (documented, #424)");
    (await SteadyState.StreamAsync(Store, gameId)).Should().Equal(before, "the failed commit appended nothing");
    Broadcasts.SentFor(gameId).Should().HaveCount(broadcastsBefore, "a command that never committed is never broadcast");

    var retried = await TrackAsync(async () =>
      (await PostJsonAsync(keep, """{"diceValues":[1]}""")).Should().Be(HttpStatusCode.OK));
    retried.Should().NotBeNull();
    (await SteadyState.StreamAsync(Store, gameId)).Count(e => e.Contains("DiceKept")).Should().Be(1, "exactly once");
  }
}
