using HotDice.ApiClient.Models;
using HotDice.Domain.GameAggregate;
using HotDice.Features;
using HotDice.WebTests.Harness;

namespace HotDice.WebTests.Slices;

// KeepDice slice (POST .../keeps), #409: a player may keep more scoring dice from the same roll
// until they roll again, and may only keep dice of their own current roll. The roll uses real
// randomness, so the setup retries until the roll has the scoring dice the scenario needs. A keep
// also cascades TableChanged so spectators see the table update (#295).
[Collection(IntegrationCollection.Name)]
public class KeepDiceShould(AppFixture fixture) : IntegrationTest(fixture)
{
  private static readonly int[] SingleScorers = [1, 5];

  [Fact]
  public async Task ScoreTheKeptDiceAndBroadcastTheTableChange()
  {
    var (gameId, player1, bestKeep) = await StartGameAndRollBestKeepAsync();

    KeepDiceResponse? keep = null;
    var tracked = await TrackAsync(async () => keep = await KeepAsync(gameId, player1, bestKeep));

    Assert.True(keep?.TurnScore > 0);
    Assert.Equal(gameId, tracked.Executed.SingleMessage<GameNotifications.TableChanged>().GameId);
  }

  [Fact]
  public async Task AcceptASecondKeepFromTheSameRoll()
  {
    var (gameId, player1, scorers) = await StartGameAndRollAsync(minimumSingleScorers: 2);

    var first  = await KeepAsync(gameId, player1, [scorers[0]]);
    var second = await KeepAsync(gameId, player1, [scorers[1]]);

    Assert.NotNull(first);
    Assert.NotNull(second);
    Assert.Equal(first!.TurnScore + DieScore(scorers[1]), second!.TurnScore);
  }

  [Fact]
  public async Task RejectKeepingThePreviousPlayersDiceAtTurnStart()
  {
    var (gameId, player1, scorers) = await StartGameAndRollAsync(minimumSingleScorers: 1);
    await KeepAsync(gameId, player1, [scorers[0]]);
    var pass = await PassAsync(gameId, player1);

    // Player 1's dice — including the scoring die they kept — are still on the table.
    var problem = await Assert.ThrowsAsync<HttpValidationProblemDetails>(
      () => KeepAsync(gameId, pass!.CurrentPlayerId!.Value, [scorers[0]]));
    Assert.Equal(400, problem.ResponseStatusCode);
    Assert.Equal(nameof(DiceNotAllowedToBeKept), problem.Title);
  }

  private static int DieScore(int die) => die == 1 ? 100 : 50;

  // Starts a two-player game and rolls for player 1, retrying until the roll holds at least
  // `minimumSingleScorers` ones or fives (each keepable on its own).
  private async Task<(int gameId, int player1, IReadOnlyList<int> scorers)> StartGameAndRollAsync(
    int minimumSingleScorers)
  {
    for (var attempt = 0; attempt < 20; attempt++)
    {
      var (gameId, player1, _) = await StartTwoPlayerGameAsync();

      var roll    = await RollAsync(gameId, player1);
      var scorers = (roll!.DiceValues ?? []).Select(v => v ?? 0).Where(SingleScorers.Contains).ToList();
      if (scorers.Count >= minimumSingleScorers) return (gameId, player1, scorers);

      await Fixture.ResetAsync(); // clear this attempt's streams before retrying
    }

    throw new InvalidOperationException("No roll had enough ones or fives after 20 attempts.");
  }
}
