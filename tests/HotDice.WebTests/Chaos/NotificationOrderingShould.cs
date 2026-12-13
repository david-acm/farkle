using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 — verifies, rather than assumes, how Wolverine processes the post-commit notifications:
/// a notification held before its handler runs does not hold back the ones behind it, whether they
/// are another type or the same type, for the same game. So the server gives no ordering across a
/// game's broadcasts at all, and the client's version guard is what makes arrival order harmless.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class NotificationOrderingShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task NotHoldATableChangeBehindAHeldRollOfTheSameGame()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);

    using (var roll = Notifications.Hold<GameNotifications.DiceRolled>(gameId))
    {
      await alice.RollAsync();
      await roll.Reached;
      await alice.SetAsideAScoringDieAsync();
      await bob.WaitForBroadcastAsync("TableChanged"); // overtook the held roll
    }

    await bob.WaitForBroadcastAsync("DiceRolled");
    Broadcasts.SentFor(gameId).Select(s => s.Message).Should().ContainInOrder("TableChanged", "DiceRolled");
    await AssertSteadyStateAsync(gameId, alice, bob);
  }

  [Fact]
  public async Task NotHoldATableChangeBehindAHeldTableChangeOfTheSameGame()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    await alice.RollAsync();

    using (var first = Notifications.Hold<GameNotifications.TableChanged>(gameId))
    {
      await alice.SetAsideAScoringDieAsync();
      await first.Reached;
      await alice.SetAsideAScoringDieAsync();         // a second TableChanged for the same game
      await bob.WaitForBroadcastAsync("TableChanged"); // overtook the held one
    }

    await bob.WaitForBroadcastAsync("TableChanged", 2);
    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.DiceInPlay.Count(d => d.IsSelected).Should().Be(2, "the spectator ends on the later selection");
  }
}
