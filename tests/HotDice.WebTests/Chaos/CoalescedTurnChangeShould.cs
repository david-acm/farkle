using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 phase 2 — found by the exploratory run (CHAOS_SEED=13). A TurnChanged handled late reloads
/// the latest snapshot, in which the next player may already have rolled and tapped a die. If it
/// reaches that player before the echo of their own tap (which would make it "not newer"), it is
/// applied. RemoteTurnChanged treats
/// every turn change as the start of a fresh turn: it clears the dice and resets the stage to
/// Rolling. For the player who is in turn and has rolled, that wipes their own roll.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class CoalescedTurnChangeShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  // FINDING (#424 phase 2): fails today. The shared view converges, but Bob's own turn is wiped:
  //   "Expected inTurn.State.CanRoll to be False because Bob's Roll button must match the server,
  //    which is in Keeping, but found True."
  // His dice are cleared, so Keep has nothing to keep, and the Roll the store offers is RolledTwice on
  // the server: the turn is stuck until a restore.
  [Fact(Skip = "#424 phase 2 finding: a late TurnChanged wipes the in-turn player's own roll (reported)")]
  public async Task KeepTheInTurnPlayersRollWhenTheTurnChangeThatStartedItArrivesLate()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    await alice.RollAndKeepAsync();

    var pass = Notifications.Hold<GameNotifications.TurnChanged>(gameId);
    var echo = Broadcasts.Hold(gameId, "TableChanged");
    try
    {
      await alice.PassAsync();
      await pass.Reached;                 // the pass committed; its broadcast is not loaded yet
      await bob.RefreshAsync();           // a resync shows Bob his turn
      await bob.RollAsync();              // he rolls
      await bob.WaitForBroadcastAsync("DiceRolled");
      await bob.SetAsideAScoringDieAsync(); // and taps a die; the echo of that tap is slow
      await echo.Reached;
      pass.Release();                     // the pass's TurnChanged loads the snapshot after the tap
      await bob.WaitForBroadcastAsync("TurnChanged");
    }
    finally
    {
      pass.Release();
      echo.Release();
    }
    await bob.WaitForBroadcastAsync("TableChanged");

    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.DiceInPlay.Should().HaveCount(6, "Bob's own roll must survive a late turn change");
    bob.State.KeptDice.Should().ContainSingle("and so must the die he tapped");
  }
}
