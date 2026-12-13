using FluentAssertions;
using HotDice.WebTests.Harness;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 6, F10 — two instances of the app on one database with no SignalR backplane, as
/// while Container Apps overlaps two revisions. Alice plays on the second instance, so her broadcasts
/// leave from there and Bob, connected to the first, never hears them. A resync (what a reconnect or
/// a resume runs) heals him, and reports the recovery.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class TwoInstancesShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task HealAPlayerWhoMissedTheOtherInstancesBroadcastsOnTheNextResync()
  {
    var second = await Fixture.StartSecondInstanceAsync();
    try
    {
      var alice = await PlayerAsync("Alice", on: second);
      var bob = await PlayerAsync("Bob");
      var gameId = await StartGameAsync();
      await alice.JoinAsync(gameId);
      await bob.JoinAsync(gameId);
      await alice.BeginAsync();
      // Setting up already crosses the instances (Bob's join and Alice's begin each reach only one
      // side), so both catch up once before the experiment starts.
      await alice.RefreshAsync();
      await bob.RefreshAsync();
      await SteadyState.ConvergeAsync(() => ReadServerAsync(gameId), alice, bob);

      await alice.RollAndKeepAsync();
      await alice.PassAsync();
      await alice.WaitForBroadcastAsync("TurnChanged");

      bob.State.CurrentPlayerId.Should().Be(alice.PlayerId, "Bob's instance never sent the turn change");
      bob.View.Should().NotBe(SharedView.Of(await ReadServerAsync(gameId)));

      await bob.RefreshAsync();           // the resync a reconnect or a resume runs

      await AssertSteadyStateAsync(gameId, alice, bob);
      bob.State.IsMyTurn.Should().BeTrue();
      bob.Telemetry.Named("Realtime.Resynced").Last().Should()
        .Contain("recovered", "true").And.Contain("drift", "currentPlayer,turn");
    }
    finally
    {
      await HotDiceTestHost.StopTolerantlyAsync(second);
    }
  }
}
