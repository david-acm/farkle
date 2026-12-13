using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 4 — restores overlap. Page load, the hub connect's resync and a reconnect each ask
/// for the snapshot, often together. Here the first read is slow (its answer is held) while the game
/// moves on, and two more triggers arrive meanwhile: the store must end on the newest snapshot, and the
/// triggers that queued behind the slow read share one follow-up read (SerialSnapshotReads).
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class OverlappingRestoresShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task EndOnTheNewestSnapshotWhenTheFirstOfThreeRestoresCompletesLast()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    var readsBefore = bob.Http.Count(r => r == ClientHttpFaults.GameReadLine(gameId));

    Task pageLoad, connect, reconnect;
    using (var slow = bob.Http.HoldResponse(ClientHttpFaults.GameRead(gameId)))
    {
      pageLoad = bob.RestoreAsync();
      await slow.Reached;                 // answered with the begun game, before any roll
      await alice.RollAndKeepAsync();
      await alice.PassAsync();
      await bob.WaitForBroadcastAsync("TurnChanged");
      connect = bob.RestoreAsync();       // the hub connect's resync (#236)
      reconnect = bob.RefreshAsync();     // the lifecycle's refresh after an automatic reconnect
    }

    await Task.WhenAll(pageLoad, connect, reconnect);

    bob.Http.Count(r => r == ClientHttpFaults.GameReadLine(gameId)).Should().Be(readsBefore + 2,
      "the two triggers that arrived during the slow read share one follow-up read");
    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.IsMyTurn.Should().BeTrue();
  }
}
