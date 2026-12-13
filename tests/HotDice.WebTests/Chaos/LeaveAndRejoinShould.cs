using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 8, F13 — the player navigates away (LeaveGame, the hub session ends) and comes back
/// (restore, reconnect) while a broadcast from before they left is still in flight. It reaches the newly
/// mounted page's connection; it is older than the restored view and must not be applied.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class LeaveAndRejoinShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task IgnoreABroadcastFromBeforeTheyLeftWhenItArrivesAfterTheyReturn()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    var bobId = bob.PlayerId;
    await alice.RollAsync();

    using (var setAside = Broadcasts.Hold(gameId, "TableChanged"))
    {
      await alice.SetAsideAScoringDieAsync();
      await setAside.Reached;
      await bob.LeaveAsync();
      await alice.KeepAsync();            // happens while Bob is away
      await bob.ReturnAsync(gameId, bobId);
    }

    await bob.WaitForBroadcastAsync("TableChanged");

    await AssertSteadyStateAsync(gameId, alice, bob);
  }
}
