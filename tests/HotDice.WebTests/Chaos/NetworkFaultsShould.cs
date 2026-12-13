using System.Net;
using FluentAssertions;
using HotDice.WebTests.Harness;
using HotDice.WebTests.Harness.Chaos;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 phase 2, F5 at the socket: Toxiproxy sits between the app and Postgres. Where phase 1 faulted
/// the commit inside Marten, these cut, slow and reset the real connections, so they also prove the
/// connection pool recovers. Each experiment starts from a clean proxy and restores it in finally.
/// </summary>
[Collection(NetworkChaosCollection.Name)]
[Trait("Category", "ChaosNetwork")]
public class NetworkFaultsShould(NetworkChaosAppFixture fixture) : IntegrationTest(fixture), IAsyncLifetime
{
  private ToxiproxyControl Toxiproxy => fixture.Toxiproxy;
  private const string Db = NetworkChaosAppFixture.DatabaseProxy;
  private readonly List<ChaosPlayer> _players = [];

  async Task IAsyncLifetime.InitializeAsync()
  {
    await Toxiproxy.ResetAsync();
    await InitializeAsync();
  }

  async Task IAsyncLifetime.DisposeAsync()
  {
    foreach (var player in _players) await player.DisposeAsync();
    await Toxiproxy.ResetAsync();
    await DisposeAsync();
  }

  [NetworkChaosFact]
  public async Task PlayAFullTurnThroughASlowDatabase()
  {
    var alice = await PlayerAsync("Alice");
    var bob = await PlayerAsync("Bob");
    var gameId = await StartGameAsync();
    await alice.JoinAsync(gameId);
    await bob.JoinAsync(gameId);
    await alice.BeginAsync();

    await Toxiproxy.AddToxicAsync(Db, "slow", "latency", new { latency = 250, jitter = 0 });
    await alice.RollAndKeepAsync();
    await alice.PassAsync();
    await bob.WaitForBroadcastAsync("TurnChanged");
    await Toxiproxy.RemoveToxicAsync(Db, "slow");

    await AssertSteadyStateAsync(gameId, alice, bob);
    (await StreamAsync(gameId)).Should().ContainSingle(e => e.Contains("TurnPassed"));
  }

  // A database outage fails the command as a 500 (documented: the #310 retry covers conflicts only)
  // and reports the instance not ready; once the database is back, the pool's dead connections are
  // replaced and the same command lands exactly once.
  [NetworkChaosFact]
  public async Task FailCleanlyWhileTheDatabaseIsDownAndRecoverWhenItReturns()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    var before = await StreamAsync(gameId);
    var roll = $"/api/games/{gameId}/players/{player1}/rolls";

    await Toxiproxy.SetEnabledAsync(Db, false);
    HttpStatusCode down, ready;
    try
    {
      down = await PostStatusAsync(roll);
      ready = await ReadyStatusAsync();
    }
    finally
    {
      await Toxiproxy.SetEnabledAsync(Db, true);
    }

    down.Should().Be(HttpStatusCode.InternalServerError);
    ready.Should().Be(HttpStatusCode.ServiceUnavailable, "the readiness probe sees the outage");
    (await StreamAsync(gameId)).Should().Equal(before, "nothing was appended while the database was down");
    (await PostStatusAsync(roll)).Should().Be(HttpStatusCode.OK, "the pool recovers on its own");
    (await ReadyStatusAsync()).Should().Be(HttpStatusCode.OK);
    (await StreamAsync(gameId)).Count(e => e.Contains("DiceRolled")).Should().Be(1, "exactly once");
  }

  [NetworkChaosFact]
  public async Task AppendNothingWhenTheConnectionIsResetAndLandTheRetryOnce()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    var before = await StreamAsync(gameId);
    var roll = $"/api/games/{gameId}/players/{player1}/rolls";

    await Toxiproxy.AddToxicAsync(Db, "reset", "reset_peer", new { timeout = 0 });
    HttpStatusCode reset;
    try
    {
      reset = await PostStatusAsync(roll);
    }
    finally
    {
      await Toxiproxy.RemoveToxicAsync(Db, "reset");
    }

    reset.Should().Be(HttpStatusCode.InternalServerError);
    (await StreamAsync(gameId)).Should().Equal(before, "a reset connection commits nothing");
    (await PostStatusAsync(roll)).Should().Be(HttpStatusCode.OK);
    (await StreamAsync(gameId)).Count(e => e.Contains("DiceRolled")).Should().Be(1, "exactly once");
  }

  private async Task<ChaosPlayer> PlayerAsync(string name)
  {
    var player = await ChaosPlayer.CreateAsync(Host, name);
    _players.Add(player);
    return player;
  }

  private Task<IReadOnlyList<string>> StreamAsync(int gameId) =>
    SteadyState.StreamAsync(Host.Services.GetRequiredService<IDocumentStore>(), gameId);

  private async Task<HttpStatusCode> ReadyStatusAsync()
  {
    using var client = Host.Server.CreateClient();
    using var response = await client.GetAsync("/health/ready");
    return response.StatusCode;
  }

  private async Task AssertSteadyStateAsync(int gameId, params ChaosPlayer[] players)
  {
    async Task<HotDice.Contracts.HttpResponses.GameStateResponse> Server() => (await UiGameService.GetGameStateAsync(gameId))!;
    await SteadyState.ConvergeAsync(Server, players);
    SteadyState.NoStuckTurn(await Server(), players);
    SteadyState.Monotonic(players);
    players.SelectMany(p => p.DispatchFaults).Should().BeEmpty();
  }
}
