using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 3 — a restore GET races the broadcasts. The read can come back older than a
/// broadcast the store applied while it was in flight, and a broadcast can arrive after a newer
/// restore. Either way the store keeps the newer snapshot.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class RestoreRacesShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task KeepTheBroadcastWhenTheRestoreItOvertookReturnsLate()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    await alice.RollAndKeepAsync();
    await bob.WaitForBroadcastAsync("TableChanged", 2);

    Task restore;
    using (var read = bob.Http.HoldResponse(ClientHttpFaults.GameRead(gameId)))
    {
      restore = bob.RestoreAsync();
      await read.Reached;                 // the server answered with the snapshot before the pass
      await alice.PassAsync();
      await bob.WaitForBroadcastAsync("TurnChanged");
    }

    await restore;

    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.IsMyTurn.Should().BeTrue("the late restore must not hand the turn back to Alice");
  }

  [Fact]
  public async Task DropABroadcastThatArrivesAfterANewerRestore()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);

    using var roll = Broadcasts.Hold(gameId, "DiceRolled");
    using var setAside = Broadcasts.Hold(gameId, "TableChanged");
    await alice.RollAsync();
    await alice.SetAsideAScoringDieAsync();
    await Task.WhenAll(roll.Reached, setAside.Reached);
    await bob.RestoreAsync();             // reads the set-aside: newer than both held broadcasts
    var restored = bob.State.AppliedVersion;

    roll.Release();
    setAside.Release();
    await bob.WaitForBroadcastAsync("DiceRolled");
    await bob.WaitForBroadcastAsync("TableChanged");

    bob.State.AppliedVersion.Should().Be(restored, "both late broadcasts were no newer than the restore");
    await AssertSteadyStateAsync(gameId, alice, bob);
  }
}
