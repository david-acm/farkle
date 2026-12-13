using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 5 — the player's own command response races a broadcast someone else caused. Alice
/// keeps while Carol leaves a three-player game; in one order Alice's KeepDice response comes back after
/// the PlayerAbandoned broadcast, in the other the broadcast arrives after the response (and after the
/// newer table change it caused). Either way Alice ends with her own turn score and without Carol.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class OwnResponseVsForeignBroadcastShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task KeepTheDepartureWhenTheOwnKeepResponseArrivesAfterIt()
  {
    var (alice, bob, carol, gameId) = await ThreePlayersReadyToKeepAsync();

    Task keep;
    using (var response = alice.Http.HoldResponse(ClientHttpFaults.Command("keeps")))
    {
      keep = alice.KeepAsync();
      await response.Reached;             // the keep committed; its answer is slow
      await carol.AbandonAsync();
      await alice.WaitForBroadcastAsync("PlayerAbandoned");
    }

    await keep;

    await AssertSteadyStateAsync(gameId, alice, bob);
    alice.State.TurnScore.Value.Should().Be((await ReadServerAsync(gameId)).TurnScore, "her own keep still counts");
    alice.State.Scoreboard.Should().NotContain(p => p.PlayerId == carol.PlayerId);
  }

  [Fact]
  public async Task KeepTheOwnKeepWhenTheDepartureBroadcastArrivesAfterIt()
  {
    var (alice, bob, carol, gameId) = await ThreePlayersReadyToKeepAsync();
    var carolId = carol.PlayerId;

    using (var departure = Broadcasts.Hold(gameId, "PlayerAbandoned"))
    {
      await carol.AbandonAsync();
      await departure.Reached;            // loaded before the keep, held on the wire
      await alice.KeepAsync();
      await alice.WaitForBroadcastAsync("TableChanged", 2);
    }

    await alice.WaitForBroadcastAsync("PlayerAbandoned");

    await AssertSteadyStateAsync(gameId, alice, bob);
    alice.State.TurnScore.Value.Should().Be((await ReadServerAsync(gameId)).TurnScore);
    alice.State.Scoreboard.Should().NotContain(p => p.PlayerId == carolId);
  }

  private async Task<(ChaosPlayer Alice, ChaosPlayer Bob, ChaosPlayer Carol, int GameId)> ThreePlayersReadyToKeepAsync()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var carol = await PlayerAsync("Carol");
    var gameId = await StartGameWithAsync(alice, bob, carol);
    await alice.RollAsync();
    await alice.SetAsideAScoringDieAsync();
    await alice.WaitForBroadcastAsync("TableChanged");
    return (alice, bob, carol, gameId);
  }
}
