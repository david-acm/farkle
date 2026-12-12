using HotDice.Features;
using HotDice.WebTests.Harness;
using Microsoft.Kiota.Abstractions;

namespace HotDice.WebTests.Slices;

// ReturnDice slice (POST .../putbacks, #159): the companion to SetDiceAside — a set-aside die goes
// back into the roll and the endpoint broadcasts TableChanged. Happy path + one representative 400;
// the rule itself is proven by the decider tests.
[Collection(IntegrationCollection.Name)]
public class ReturnDiceShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Fact]
  public async Task PutTheDieBackAndBroadcastTheTableChange()
  {
    var (gameId, player1, bestKeep) = await StartGameAndRollBestKeepAsync();
    var die = bestKeep[0];
    // Track the set-aside too, so its own TableChanged has drained before the putback is tracked.
    await TrackAsync(() => SetAsideAsync(gameId, player1, die));

    HotDice.ApiClient.Models.SetAsideResponse? response = null;
    var tracked = await TrackAsync(async () => response = await ReturnAsync(gameId, player1, die));

    Assert.NotNull(response);
    Assert.Empty(response!.DiceSetAside!);
    Assert.Equal(gameId, tracked.Executed.SingleMessage<GameNotifications.TableChanged>().GameId);
  }

  [Fact]
  public async Task RejectReturningADieThatIsNotSetAside()
  {
    var (gameId, player1, bestKeep) = await StartGameAndRollBestKeepAsync();

    var ex = await Assert.ThrowsAnyAsync<ApiException>(() => ReturnAsync(gameId, player1, bestKeep[0]));
    Assert.Equal(400, ex.ResponseStatusCode);
  }

  private Task<HotDice.ApiClient.Models.SetAsideResponse?> ReturnAsync(int gameId, int playerId, int die) =>
    Client.Api.Games[gameId].Players[playerId].Putbacks.PostAsync(
      new HotDice.ApiClient.Models.ReturnDiceRequest { DieValue = die });
}
