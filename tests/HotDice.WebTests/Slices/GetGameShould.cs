using FluentAssertions;
using ContractWinner = HotDice.Contracts.HttpResponses.WinnerResponse;
using HotDice.WebTests.Harness;
using Microsoft.Kiota.Abstractions;

namespace HotDice.WebTests.Slices;

// GetGame slice (GET /api/games/{id}): reads the Inline Marten GameState snapshot directly, so it's
// read-your-own-writes — no async projection to poll (ADR 0004). A read-only slice with no broadcast,
// so a plain Kiota round-trip.
[Collection(IntegrationCollection.Name)]
public class GetGameShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Fact]
  public async Task ReturnTheSnapshotForARefresh()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await RollAsync(gameId, player1); // now mid-turn: stage Keeping, dice on the table

    var snapshot = await Client.Api.Games[gameId].GetAsync();

    Assert.NotNull(snapshot);
    Assert.Equal(gameId, snapshot!.GameId);
    Assert.Equal("Keeping", snapshot.Stage);
    Assert.Equal(player1, snapshot.CurrentPlayerId);
    Assert.Equal(1, snapshot.HostPlayerId);
    Assert.Null(snapshot.Winner);

    // The full scoreboard (names + scores) is restored, not just the lobby roster.
    Assert.NotNull(snapshot.Scoreboard);
    Assert.Equal(2, snapshot.Scoreboard!.Count);
    Assert.Contains(snapshot.Scoreboard, p => p.Name == "David");
    Assert.Contains(snapshot.Scoreboard, p => p.Name == "Allison");

    // The dice the active player just rolled are part of the snapshot.
    Assert.NotNull(snapshot.TableCenter);
    Assert.NotEmpty(snapshot.TableCenter!);
    Assert.All(snapshot.TableCenter!, v => Assert.InRange(v!.Value, 1, 6));
  }

  // A player who reloads (or rejoins) a finished game restores it from this snapshot through the UI's
  // GameService, so the winner has to come through the generated Kiota client intact — otherwise the
  // winner banner is missing after a reload.
  [Fact]
  public async Task ReturnTheWinnerOfAFinishedGameThroughTheClient()
  {
    var (gameId, player1, _) = await StartGameOnePassFromAWinAsync();
    await PassAsync(gameId, player1);

    var snapshot = await UiGameService.GetGameStateAsync(gameId);

    snapshot!.Stage.Should().Be("Finished");
    snapshot.Winner.Should().BeEquivalentTo(new ContractWinner(player1, "David", 5_000));
  }

  // A game ended by abandonment (#392) has a winner too, and a reload must restore it the same way.
  [Fact]
  public async Task ReturnTheWinnerOfAnAbandonedGameThroughTheClient()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();

    var abandoned = await AbandonAsync(gameId, player1);
    var snapshot  = await UiGameService.GetGameStateAsync(gameId);

    abandoned!.Winner!.PlayerId.Should().Be(player2, "the generated client reads the abandon response's winner");
    snapshot!.Stage.Should().Be("Finished");
    snapshot.Winner.Should().BeEquivalentTo(new ContractWinner(player2, "Allison", 0));
  }

  // The other half of the winner contract: a game still in play reads back with no winner.
  [Fact]
  public async Task ReturnNoWinnerForAGameInPlayThroughTheClient()
  {
    var (gameId, _, _) = await StartTwoPlayerGameAsync();

    var snapshot = await UiGameService.GetGameStateAsync(gameId);

    snapshot!.Stage.Should().Be("Rolling");
    snapshot.Winner.Should().BeNull();
  }

  [Fact]
  public async Task ReturnNotFoundForAnUnknownGame()
  {
    var ex = await Assert.ThrowsAsync<ApiException>(() => Client.Api.Games[999_999].GetAsync());
    Assert.Equal(404, ex.ResponseStatusCode);
  }
}
