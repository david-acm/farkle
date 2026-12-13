using HotDice.ApiClient.Models;
using HotDice.Features;
using HotDice.WebTests.Harness;

namespace HotDice.WebTests.Slices;

// SetDiceAside slice (POST .../setasides, #159): moving a rolled die into the transient set-aside
// selection is a first-class command that broadcasts TableChanged so spectators see the live keep
// selection. The roll uses real randomness; a greedy MachinePlayer picks the best-scoring trick and
// the setup retries only on a true HotDice (nothing scores).
[Collection(IntegrationCollection.Name)]
public class SetDiceAsideShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Fact]
  public async Task RecordAndBroadcastTheSetAsideSelection()
  {
    var (gameId, player1, bestKeep) = await StartGameAndRollBestKeepAsync();

    SetAsideResponse? last = null;
    var tracked = await TrackAsync(async () =>
    {
      // One die per command (SetDiceAside takes a single die); the response accumulates the selection.
      foreach (var die in bestKeep)
      {
        last = await Client.Api.Games[gameId].Players[player1].Setasides.PostAsync(
          new SetDiceAsideRequest { DieValue = die });
      }
    });

    // Each set-aside cascades a TableChanged broadcast — assert they fired for this game.
    var broadcasts = tracked.Executed.MessagesOf<GameNotifications.TableChanged>().ToList();
    Assert.Equal(bestKeep.Count, broadcasts.Count);
    Assert.All(broadcasts, m => Assert.Equal(gameId, m.GameId));

    // The HTTP response carries the full selection (compare as a multiset).
    Assert.NotNull(last);
    Assert.Equal(bestKeep.OrderBy(d => d), last!.DiceSetAside!.Select(d => d!.Value).OrderBy(d => d));
  }
}
