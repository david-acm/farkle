using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using HotDice.Domain.GameAggregate;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Toxiproxy;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 phase 2, option (b) — the real app on a real Postgres reached only through Toxiproxy, so an
/// experiment can slow, cut or reset the app's database connections at the socket. Postgres and
/// Toxiproxy run as Testcontainers on one private network; the app (both stores, Marten and Identity)
/// connects to Toxiproxy's mapped port. Nothing here can reach Azure.
/// </summary>
/// <remarks>
/// The containers start only when <c>CHAOS_NETWORK=1</c> (the nightly sets it), so a PR run, or a
/// machine without Docker, never pays for them: the experiments skip themselves too
/// (<see cref="NetworkChaosFactAttribute"/>).
/// </remarks>
public sealed class NetworkChaosAppFixture : AppFixture
{
  public const string ToxiproxyImage = "ghcr.io/shopify/toxiproxy:2.12.0";
  public const string DatabaseProxy = "postgres";
  private const ushort ProxyPort = 8666;
  private const ushort ControlPort = 8474;

  private INetwork? _network;
  private IContainer? _database;
  private ToxiproxyContainer? _toxiproxy;

  public ToxiproxyControl Toxiproxy { get; private set; } = null!;

  protected override string MartenSchema => "farkle_network";

  public override Task InitializeAsync() =>
    NetworkChaosFactAttribute.Enabled ? base.InitializeAsync() : Task.CompletedTask;

  protected override async Task<string> ResolvePostgresAsync()
  {
    _network = new NetworkBuilder().Build();
    await _network.CreateAsync();

    _database = new ContainerBuilder("postgres:16-alpine")
      .WithNetwork(_network)
      .WithNetworkAliases("postgres")
      .WithEnvironment("POSTGRES_USER", "farkle_test")
      .WithEnvironment("POSTGRES_PASSWORD", "farkle_test")
      .WithEnvironment("POSTGRES_DB", "farkle_test")
      .WithWaitStrategy(Wait.ForUnixContainer()
        .UntilCommandIsCompleted("pg_isready", "-h", "127.0.0.1", "-U", "farkle_test"))
      .Build();
    await _database.StartAsync();

    _toxiproxy = new ToxiproxyBuilder(ToxiproxyImage).WithNetwork(_network).Build();
    await _toxiproxy.StartAsync();

    Toxiproxy = new ToxiproxyControl(new HttpClient
    {
      BaseAddress = new Uri($"http://{_toxiproxy.Hostname}:{_toxiproxy.GetMappedPublicPort(ControlPort)}"),
    });
    await Toxiproxy.CreateProxyAsync(DatabaseProxy, $"0.0.0.0:{ProxyPort}", "postgres:5432");

    // A short connect timeout so a cut database fails a command in seconds, not after Npgsql's 15 s.
    return $"Host={_toxiproxy.Hostname};Port={_toxiproxy.GetMappedPublicPort(ProxyPort)};Database=farkle_test;" +
           "Username=farkle_test;Password=farkle_test;Timeout=3;Command Timeout=10";
  }

  protected override void ConfigureTestServices(IServiceCollection services)
  {
    services.RemoveAll<IRandom>();
    services.AddSingleton<IRandom, ScriptedRandomProvider>();
  }

  public override async Task DisposeAsync()
  {
    if (!NetworkChaosFactAttribute.Enabled) return;
    await base.DisposeAsync();
    Toxiproxy.Dispose();
    if (_toxiproxy is not null) await _toxiproxy.DisposeAsync();
    if (_database is not null) await _database.DisposeAsync();
    if (_network is not null) await _network.DeleteAsync();
  }
}

[CollectionDefinition(Name)]
public sealed class NetworkChaosCollection : ICollectionFixture<NetworkChaosAppFixture>
{
  public const string Name = "chaos-network";
}

/// <summary>A network chaos experiment: runs only with <c>CHAOS_NETWORK=1</c> (it needs Docker).</summary>
public sealed class NetworkChaosFactAttribute : FactAttribute
{
  public static bool Enabled => Environment.GetEnvironmentVariable("CHAOS_NETWORK") == "1";

  public NetworkChaosFactAttribute()
  {
    if (!Enabled) Skip = "Network chaos runs in the chaos nightly; set CHAOS_NETWORK=1 (needs Docker) to run it locally.";
  }
}
