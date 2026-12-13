using FluentAssertions;
using HotDice.WebTests.Harness.Chaos;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 / #422 mode 7, F12 — the app goes to the background (GameSessionLifecycle drops the socket) and
/// comes back (reconnect, then refresh). What was broadcast meanwhile is not replayed, and what is in
/// flight can reach the client before or after the refresh: the store ends on the newest either way.
/// </summary>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class BackgroundAndForegroundShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public async Task DropAStaleBroadcastThatArrivesAfterTheForegroundRefresh()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);

    using (var roll = Broadcasts.Hold(gameId, "DiceRolled"))
    {
      await alice.RollAsync();
      await roll.Reached;                 // the roll's broadcast is still on its way
      await bob.Lifecycle.OnBackgroundedAsync();
      await alice.SetAsideAScoringDieAsync(); // missed: Bob is disconnected
      await bob.Lifecycle.OnForegroundedAsync(); // reconnect, then refresh: the set-aside
      bob.Lifecycle.IsConnected.Should().BeTrue();
    }

    await bob.WaitForBroadcastAsync("DiceRolled"); // reaches the new connection, older than the view

    await AssertSteadyStateAsync(gameId, alice, bob);
  }

  [Fact]
  public async Task KeepANewerBroadcastWhenTheForegroundRefreshReturnsLate()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameWithAsync(alice, bob);

    await bob.Lifecycle.OnBackgroundedAsync();
    await alice.RollAsync();              // missed while in the background

    Task foreground;
    using (var read = bob.Http.HoldResponse(ClientHttpFaults.GameRead(gameId)))
    {
      foreground = bob.Lifecycle.OnForegroundedAsync();
      await read.Reached;                 // the refresh read the roll; its answer is slow
      await alice.SetAsideAScoringDieAsync();
      await bob.WaitForBroadcastAsync("TableChanged");
    }

    await foreground;

    await AssertSteadyStateAsync(gameId, alice, bob);
  }
}
