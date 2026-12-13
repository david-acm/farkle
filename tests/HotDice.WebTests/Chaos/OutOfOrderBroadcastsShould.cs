using FluentAssertions;
using HotDice.WebTests.Harness;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 1 — broadcasts sent out of order. A quick Keep → Pass by the in-turn player cascades
/// TableChanged and TurnChanged through separate handler chains; nothing orders their sends. Here the
/// keep's TableChanged is held on the wire (its snapshot already loaded) until the pass's TurnChanged
/// has reached every client, then released: the stale table must not overwrite the newer turn.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class OutOfOrderBroadcastsShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task KeepTheNewerTurnWhenTheKeepsTableChangeArrivesAfterThePass()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    await alice.RollAsync();
    await alice.SetAsideAScoringDieAsync();
    await bob.WaitForBroadcastAsync("TableChanged"); // the set-aside, so the held one is the keep's

    using var keepsTable = Broadcasts.Hold(gameId, "TableChanged");
    try
    {
      await alice.KeepAsync();
      await keepsTable.Reached;      // loaded at the keep's version, waiting on the wire
      await alice.PassAsync();
      await bob.WaitForBroadcastAsync("TurnChanged");
      await alice.WaitForBroadcastAsync("TurnChanged");
    }
    finally
    {
      keepsTable.Release();
    }

    await bob.WaitForBroadcastAsync("TableChanged", 2);
    await alice.WaitForBroadcastAsync("TableChanged", 2);
    var sent = Broadcasts.SentFor(gameId);
    sent.Select(s => s.Message).TakeLast(2).Should().Equal(["TurnChanged", "TableChanged"],
      "the experiment delivered the keep's table change after the pass's turn change");
    sent[^1].Version.Should().BeLessThan(sent[^2].Version, "the late table change carries the older snapshot");

    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.CurrentPlayerId.Should().Be(bob.PlayerId, "the turn passed to Bob");
  }
}
