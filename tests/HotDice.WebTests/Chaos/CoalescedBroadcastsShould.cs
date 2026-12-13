using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 2 — broadcasts coalesce and duplicate. GameNotifier re-reads the latest snapshot
/// when its handler runs, so two notifications can carry the same version, or a notification can carry
/// a later state than its own command produced. Each Remote* handler mutates a different part of the
/// view; the version guard must make that harmless.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class CoalescedBroadcastsShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task ConvergeWhenEveryTableBroadcastIsDeliveredTwice()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    Broadcasts.Duplicate(gameId, "DiceRolled");
    Broadcasts.Duplicate(gameId, "TableChanged");

    await alice.RollAndKeepAsync();
    await bob.WaitForBroadcastAsync("DiceRolled", 2);
    await bob.WaitForBroadcastAsync("TableChanged", 4); // set-aside + keep, each twice

    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.DiceInPlay.Should().HaveCount(5, "the spectator shows the table once, not the keep applied twice");
  }

  [Fact]
  public async Task ConvergeWhenARollBroadcastCarriesTheLaterKeep()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);

    using (var roll = Notifications.Hold<GameNotifications.DiceRolled>(gameId))
    {
      await alice.RollAsync();
      await roll.Reached;                 // held before GameNotifier loads the snapshot
      await alice.SetAsideAScoringDieAsync();
      await alice.KeepAsync();
      await bob.WaitForBroadcastAsync("TableChanged", 2);
    } // released: the roll's handler now loads the stream as the keep left it

    await bob.WaitForBroadcastAsync("DiceRolled");
    var sent = Broadcasts.SentFor(gameId);
    sent.Single(s => s.Message == "DiceRolled").Version.Should().Be(
      sent.Last(s => s.Message == "TableChanged").Version,
      "the late roll notification broadcast the later keep's snapshot");

    await AssertSteadyStateAsync(gameId, alice, bob);
    bob.State.DiceInPlay.Should().HaveCount(5, "a coalesced roll must not re-show the dice already kept");
  }

  // The coalesced snapshot is newer than its own notification, so it raises the applied version past
  // the notification that actually carries the change. A table change carries no winner: if it lands
  // first, the PlayerAbandoned that does is dropped as "not newer".
  //
  // FINDING (#424): fails today. Alice's store reaches the server's version 9 through the coalesced
  // TableChanged, whose handler (RemoteTableChanged.ApplyShared) sets the turn and scoreboard but not
  // the winner; the PlayerAbandoned at the same version 9 is then dropped by ShouldApply, and so is
  // every later restore (also version 9, and a finished game never gets a newer one). Observed:
  //   server  { CurrentPlayerId = 1, Scoreboard = 1:Alice:0, Winner = Alice, Version = 9 }
  //   Alice   { CurrentPlayerId = 1, Scoreboard = 1:Alice:0, Winner = ,      Version = 9 }
  // The same shape applies to a winning pass whose TurnChanged is beaten by a coalesced TableChanged.
  [Fact(Skip = "#424 finding: a coalesced TableChanged at the final version hides the winner (reported, not fixed here)")]
  public async Task ShowTheWinnerWhenACoalescedTableChangeBeatsTheAbandonThatEndedTheGame()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);
    await alice.RollAsync();
    await alice.SetAsideAScoringDieAsync();
    await alice.WaitForBroadcastAsync("TableChanged");

    var keep = Notifications.Hold<GameNotifications.TableChanged>(gameId);
    var abandon = Broadcasts.Hold(gameId, "PlayerAbandoned");
    try
    {
      await alice.KeepAsync();
      await keep.Reached;
      await bob.AbandonAsync();           // Alice wins on the spot
      await abandon.Reached;              // loaded with the winner, held on the wire
      keep.Release();                     // the keep's table change loads the finished game
      await alice.WaitForBroadcastAsync("TableChanged", 2);
    }
    finally
    {
      keep.Release();
      abandon.Release();
    }
    await alice.WaitForBroadcastAsync("PlayerAbandoned");

    var server = await ReadServerAsync(gameId);
    server.Winner!.Name.Should().Be("Alice");
    await AssertSteadyStateAsync(gameId, alice);
  }
}
