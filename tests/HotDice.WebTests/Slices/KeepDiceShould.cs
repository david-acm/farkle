using HotDice.Features;
using HotDice.WebTests.Harness;
using Microsoft.Kiota.Abstractions;

namespace HotDice.WebTests.Slices;

// KeepDice slice (POST .../keeps): the in-turn player locks scoring dice into the hand, the turn
// score updates and the endpoint broadcasts TableChanged. Happy path + one representative 400; the
// scoring and keep rules themselves are proven by the decider tests.
[Collection(IntegrationCollection.Name)]
public class KeepDiceShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Fact]
  public async Task ScoreTheKeptDiceAndBroadcastTheTableChange()
  {
    var (gameId, player1, bestKeep) = await StartGameAndRollBestKeepAsync();

    HotDice.ApiClient.Models.KeepDiceResponse? keep = null;
    var tracked = await TrackAsync(async () => keep = await KeepAsync(gameId, player1, bestKeep));

    Assert.True(keep?.TurnScore > 0);
    Assert.Equal(gameId, tracked.Executed.SingleMessage<GameNotifications.TableChanged>().GameId);
  }

  [Fact]
  public async Task RejectAKeepFromThePlayerNotInTurn()
  {
    var (gameId, _, bestKeep) = await StartGameAndRollBestKeepAsync();
    const int player2 = 2;

    var ex = await Assert.ThrowsAnyAsync<ApiException>(() => KeepAsync(gameId, player2, bestKeep));
    Assert.Equal(400, ex.ResponseStatusCode);
  }
}
