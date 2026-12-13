using Alba;
using FluentAssertions;
using HotDice.Domain.GameAggregate;
using HotDice.Realtime;
using Marten;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 — the chaos host: the real Program, as every integration test boots it, plus the in-process
/// fault seams (option a). The seams are registered here and nowhere else — production code never
/// references them, which <c>ChaosIsolationShould</c> in the architecture tests proves. Dice are
/// scripted (every roll is six ones, so any die scores), so experiments never depend on luck.
/// </summary>
public class ChaosAppFixture : AppFixture
{
  protected override string MartenSchema => "farkle_chaos";

  public ChaosHubContext Broadcasts => Host.Services.GetRequiredService<ChaosHubContext>();
  public ChaosNotificationGates Notifications => Host.Services.GetRequiredService<ChaosNotificationGates>();
  public ChaosCommitFaults Commits => Host.Services.GetRequiredService<ChaosCommitFaults>();

  protected override void ConfigureTestServices(IServiceCollection services)
  {
    UseScriptedDice(services);

    services.AddSingleton(sp => new ChaosHubContext(sp.GetRequiredService<HubLifetimeManager<GameHub>>()));
    services.RemoveAll<IHubContext<GameHub>>();
    services.AddSingleton<IHubContext<GameHub>>(sp => sp.GetRequiredService<ChaosHubContext>());

    services.AddSingleton<ChaosNotificationGates>();
    services.ConfigureWolverine(o =>
      o.Policies.AddMiddleware(typeof(ChaosNotificationMiddleware), ChaosNotificationMiddleware.AppliesTo));

    var commits = new ChaosCommitFaults();
    services.AddSingleton(commits);
    services.ConfigureMarten(o => o.Listeners.Add(commits));
  }

  /// <summary>
  /// #422 mode 6 — a second instance of the app on the same database and schema, with no SignalR
  /// backplane between the two: what runs while Container Apps overlaps two revisions. No fault seams;
  /// a client connected here never hears a broadcast the first host sends, and vice versa.
  /// </summary>
  public Task<IAlbaHost> StartSecondInstanceAsync() =>
    HotDiceTestHost.StartAsync(ConnectionString, MartenSchema, UseScriptedDice);

  private static void UseScriptedDice(IServiceCollection services)
  {
    services.RemoveAll<IRandom>();
    services.AddSingleton<IRandom, ScriptedRandomProvider>();
  }
}

[CollectionDefinition(Name)]
public sealed class ChaosCollection : ICollectionFixture<ChaosAppFixture>
{
  public const string Name = "chaos";
}

/// <summary>
/// #424 — base for a chaos experiment: an integration test on the chaos host, with the fault seams at
/// hand and the players it creates disposed at the end (which also ends their hub sessions).
/// </summary>
public abstract class ChaosExperiment(ChaosAppFixture fixture) : IntegrationTest(fixture), IAsyncLifetime
{
  private readonly List<ChaosPlayer> _players = [];

  protected new ChaosAppFixture Fixture => fixture;
  protected ChaosHubContext Broadcasts => fixture.Broadcasts;
  protected ChaosNotificationGates Notifications => fixture.Notifications;
  protected ChaosCommitFaults Commits => fixture.Commits;
  protected IDocumentStore Store => Host.Services.GetRequiredService<IDocumentStore>();

  protected async Task<ChaosPlayer> PlayerAsync(string name, IAlbaHost? on = null)
  {
    var player = await ChaosPlayer.CreateAsync(on ?? Host, name);
    _players.Add(player);
    return player;
  }

  /// <summary>
  /// A game with the given players seated (in order, so the first is the host and starts), begun, and
  /// every player's store connected and caught up.
  /// </summary>
  protected async Task<int> StartGameWithAsync(params ChaosPlayer[] players)
  {
    var gameId = await StartGameAsync();
    foreach (var player in players) await player.JoinAsync(gameId);
    await TrackAsync(() => players[0].BeginAsync());
    await SteadyState.ConvergeAsync(() => ReadServerAsync(gameId), players);
    return gameId;
  }

  protected async Task<HotDice.Contracts.HttpResponses.GameStateResponse> ReadServerAsync(int gameId) =>
    (await UiGameService.GetGameStateAsync(gameId))!;

  /// <summary>The full steady-state check once the fault has cleared.</summary>
  protected async Task AssertSteadyStateAsync(int gameId, params ChaosPlayer[] players)
  {
    await SteadyState.ConvergeAsync(() => ReadServerAsync(gameId), players);
    SteadyState.NoStuckTurn(await ReadServerAsync(gameId), players);
    SteadyState.Monotonic(players);
    players.SelectMany(p => p.DispatchFaults).Should().BeEmpty("no broadcast failed to apply");
  }

  async Task IAsyncLifetime.DisposeAsync()
  {
    foreach (var player in _players) await player.DisposeAsync();
    await base.DisposeAsync();
  }
}
