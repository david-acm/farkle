using System.Net;
using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 F6 — an optimistic-concurrency storm on one stream. The #310 middleware in Program.cs re-runs a
/// conflicting command three times (50/100/250 ms). Up to three conflicts in a row are absorbed and the
/// command lands exactly once; a fourth is not, and the command fails as a 500 with nothing appended.
/// The conflicts are injected at the commit (the exception Marten raises on a lost race), so the count
/// is exact rather than a matter of timing.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class ConcurrencyStormShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task AbsorbThreeConflictsInARowAndAppendTheCommandOnce()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    Commits.FailWithConcurrencyConflict(gameId, times: 3);

    var status = await PostStatusAsync($"/api/games/{gameId}/players/{player1}/rolls");

    status.Should().Be(HttpStatusCode.OK);
    Commits.CommitAttemptsFor(gameId).Should().BeGreaterThanOrEqualTo(4, "three conflicts, then the attempt that landed");
    (await SteadyState.StreamAsync(Store, gameId)).Count(e => e.Contains("DiceRolled")).Should().Be(1, "exactly once");
  }

  // Documented, not endorsed (#424 asks whether it 500s): it does. The stream is untouched, so the
  // player can retry, but the 500 leaks to the client like any other server error.
  [Fact]
  public async Task FailAsAServerErrorWithNothingAppendedOnTheFourthConflictInARow()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    var before = await SteadyState.StreamAsync(Store, gameId);
    Commits.FailWithConcurrencyConflict(gameId, times: 4);

    var status = await PostStatusAsync($"/api/games/{gameId}/players/{player1}/rolls");

    status.Should().Be(HttpStatusCode.InternalServerError);
    (await SteadyState.StreamAsync(Store, gameId)).Should().Equal(before, "nothing was appended");
    (await PostStatusAsync($"/api/games/{gameId}/players/{player1}/rolls"))
      .Should().Be(HttpStatusCode.OK, "once the storm passes the same command lands");
  }
}
