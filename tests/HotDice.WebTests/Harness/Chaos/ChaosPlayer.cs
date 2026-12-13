using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Alba;
using BlazorState;
using HotDice.ApiClient;

using HotDice.Client.Lifecycle;
using HotDice.Client.Realtime;
using HotDice.Ui;
using HotDice.Ui.Features;
using HotDice.Ui.Services;
using MediatR;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 — one player's real client, driven against the chaos host: the <c>HotDice.Ui</c> BlazorState
/// store and action handlers, the real <see cref="GameService"/> over the generated client, the real
/// <see cref="GameHubService"/> on a SignalR connection to the host, and the real
/// <see cref="GameSessionLifecycle"/>. Broadcasts are dispatched to the store the way the game page
/// does it (Game.razor.cs), so an experiment exercises the same versioned path a browser does (#422).
/// </summary>
/// <remarks>
/// Every dispatch runs on one exclusive scheduler, standing in for the renderer's synchronization
/// context (shared by all players, see the field): handlers never run at the same moment, but a handler that awaits (a restore waiting on
/// its GET) lets broadcasts in, exactly the interleaving the #422 failure modes need. The player
/// records the store's applied version after every dispatch, so an experiment can assert the view
/// never moved backwards.
/// </remarks>
public sealed class ChaosPlayer : IAsyncDisposable
{
  private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

  private readonly ServiceProvider _root;
  private readonly AsyncServiceScope _scope;
  private readonly HttpClient _http;
  private readonly HttpClientRequestAdapter _adapter;
  // One renderer for every player in the process. Each real client runs its store on one UI thread
  // (WebAssembly, or the MAUI dispatcher), so its BlazorState clones never overlap. Several stores in
  // one test process would clone on different threads at once, and AnyClone's shared cache is not
  // thread-safe ("An item with the same key has already been added", found by CHAOS_SEED=1): a race
  // that only this harness can produce. Sharing the renderer keeps the harness faithful.
  private static readonly TaskFactory _renderer = new(new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
  private readonly ConcurrentQueue<(int Session, long Version)> _versions = new();
  private readonly ConcurrentDictionary<string, int> _applied = new();
  private readonly ConcurrentQueue<Exception> _faults = new();
  private TaskCompletionSource _changed = NewSignal();
  private int _session;

  private ChaosPlayer(IAlbaHost host, string name, TimeProvider clock)
  {
    Name = name;
    Http = new ClientHttpFaults(new EmptyBodyJsonHandler(host.Server.CreateHandler()));
    _http = new HttpClient(Http) { BaseAddress = host.Server.BaseAddress };
    _adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: _http)
    {
      BaseUrl = host.Server.BaseAddress.ToString().TrimEnd('/'),
    };

    var services = new ServiceCollection();
    // Errors the store's pipeline logs (BlazorState logs a handler's exception before it rolls back)
    // go into the dispatch log, so a failing experiment shows why a dispatch moved the view.
    services.AddLogging(b => b.AddProvider(new ErrorLog(_log)));
    services.AddSingleton(new HotDiceApiClient(_adapter));
    services.AddScoped<IGameService, GameService>();
    services.AddSingleton<IUiTelemetry>(Telemetry);
    services.AddScoped<IGameHubService>(_ => new GameHubService(
      new HttpClient { BaseAddress = host.Server.BaseAddress }, Telemetry, clock)
    {
      ConfigureConnection = o =>
      {
        o.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
        o.Transports = HttpTransportType.LongPolling; // the in-memory TestServer has no WebSockets
      },
    });
    services.AddScoped<SerialSnapshotReads<int, GameStateResponse?>>();
    services.AddGameSessionLifecycle();
    services.AddBlazorState(o => o.Assemblies = [typeof(GameState).Assembly]);

    _root = services.BuildServiceProvider();
    _scope = _root.CreateAsyncScope();

    var refresher = _scope.ServiceProvider.GetRequiredService<GameSnapshotRefresher>();
    refresher.Dispatch = work => OnRenderer(work); // as the page sets it to its InvokeAsync
    ListenToTheHub(_scope.ServiceProvider.GetRequiredService<IGameHubService>());
  }

  public string Name { get; }

  /// <summary>Faults on this player's own HTTP calls (held restore reads, held command responses).</summary>
  public ClientHttpFaults Http { get; }

  /// <summary>The Realtime.* and UI telemetry this client emitted.</summary>
  public RecordingUiTelemetry Telemetry { get; } = new();

  public GameState State => _scope.ServiceProvider.GetRequiredService<IStore>().GetState<GameState>();
  public int PlayerId => State.PlayerId.Value;
  public GameSessionLifecycle Lifecycle => _scope.ServiceProvider.GetRequiredService<GameSessionLifecycle>();

  /// <summary>The shared view this client shows right now (see <see cref="SharedView"/>).</summary>
  public SharedView View => SharedView.Of(State);

  /// <summary>Every applied version, per page mount (a leave starts a new one), in the order the store reached them.</summary>
  public IReadOnlyList<(int Session, long Version)> AppliedVersions => [.. _versions];

  /// <summary>Exceptions a broadcast dispatch raised (the page logs and swallows these).</summary>
  public IReadOnlyList<Exception> DispatchFaults => [.. _faults];

  /// <summary>Creates a player with its own registered account, so its calls carry their own token.</summary>
  public static async Task<ChaosPlayer> CreateAsync(IAlbaHost host, string name, TimeProvider? clock = null)
  {
    var player = new ChaosPlayer(host, name, clock ?? TimeProvider.System);
    var client = player._scope.ServiceProvider.GetRequiredService<HotDiceApiClient>();
    var email = $"chaos-{Guid.NewGuid():N}@farkle.dev";
    const string password = "Test@123!";
    await client.Api.Auth.Register.PostAsync(new HotDice.ApiClient.Models.RegisterRequest { Email = email, Password = password });
    var login = await client.Api.Auth.Login.PostAsync(new HotDice.ApiClient.Models.LoginRequest { Email = email, Password = password });
    player._http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
    return player;
  }

  // --- What the game page does. ---

  /// <summary>Opens the game, joins it by name and connects the realtime session (JoinAsync + ConnectHubAsync).</summary>
  public async Task JoinAsync(int gameId)
  {
    await DispatchAsync(new GameState.SetGameId.Action(new GameId(gameId)));
    await DispatchAsync(new GameState.JoinPlayer.Action(new PlayerName(Name)));
    if (!State.HasJoined) throw new InvalidOperationException($"{Name} could not join game {gameId}.");
    await ConnectAsync();
  }

  /// <summary>The page's ConnectHubAsync: start the session, then resync against the snapshot (#236).</summary>
  public async Task ConnectAsync()
  {
    await Lifecycle.StartSessionAsync(State.GameId.Value, PlayerId);
    await DispatchAsync(new GameState.RestoreGameState.Action(PlayerId, Name, IsResync: true));
  }

  /// <summary>Navigating away: the page disposes (ends the session) and the store resets (LeaveGame).</summary>
  public async Task LeaveAsync()
  {
    await Lifecycle.EndSessionAsync();
    Interlocked.Increment(ref _session); // the store resets: the next mount's versions start over
    await DispatchAsync(new GameState.LeaveGame.Action());
  }

  /// <summary>Coming back to the game page with the stored session: set the game, restore, reconnect.</summary>
  public async Task ReturnAsync(int gameId, int playerId)
  {
    await DispatchAsync(new GameState.SetGameId.Action(new GameId(gameId)));
    await DispatchAsync(new GameState.RestoreGameState.Action(playerId, Name));
    await ConnectAsync();
  }

  public Task BeginAsync() => DispatchAsync(new GameState.BeginGame.Action());
  public Task RollAsync() => DispatchAsync(new GameState.RollDice.Action());
  public Task KeepAsync() => DispatchAsync(new GameState.KeepDice.Action());
  public Task PassAsync() => DispatchAsync(new GameState.PassTurn.Action());
  public Task AbandonAsync() => DispatchAsync(new GameState.AbandonGame.Action());
  /// <summary>The lifecycle's refresh (after a resume or an automatic reconnect), through GameSnapshotRefresher.</summary>
  public Task RefreshAsync() =>
    _scope.ServiceProvider.GetRequiredService<GameSnapshotRefresher>().RefreshAsync(State.GameId.Value);

  public Task RestoreAsync() => DispatchAsync(new GameState.RestoreGameState.Action(PlayerId, Name, IsResync: true));

  /// <summary>Taps the first scoring die on the board (the scripted dice are all ones, so any die scores).</summary>
  public Task SetAsideAScoringDieAsync()
  {
    var die = State.DiceInPlay.First(d => !d.IsSelected && (int)d.Value is 1 or 5);
    return DispatchAsync(new GameState.SetDiceAside.Action(die, true));
  }

  /// <summary>Rolls, sets a scoring die aside and keeps it: the turn now has points and may be passed.</summary>
  public async Task RollAndKeepAsync()
  {
    await RollAsync();
    await SetAsideAScoringDieAsync();
    await KeepAsync();
  }

  /// <summary>Dispatches an action on the renderer and records the version the store reached.</summary>
  public Task DispatchAsync(IAction action) =>
    OnRenderer(() => _scope.ServiceProvider.GetRequiredService<ISender>().Send(action), action);

  /// <summary>Each dispatch in completion order: the action and the version the store showed after it.</summary>
  public IReadOnlyList<string> DispatchLog => [.. _log];
  private readonly ConcurrentQueue<string> _log = new();

  /// <summary>Completes once this client's store has applied <paramref name="count"/> broadcasts of the message.</summary>
  public async Task WaitForBroadcastAsync(string message, int count = 1)
  {
    using var timeout = new CancellationTokenSource(Patience);
    while (_applied.GetValueOrDefault(message) < count)
      await NextChangeAsync(timeout.Token);
  }

  /// <summary>Completes on the next dispatch this client finishes (any source).</summary>
  public Task NextChangeAsync(CancellationToken ct) => Volatile.Read(ref _changed).Task.WaitAsync(ct);

  private async Task OnRenderer(Func<Task> work, IAction? action = null)
  {
    try
    {
      await _renderer.StartNew(work).Unwrap();
    }
    finally
    {
      _versions.Enqueue((Volatile.Read(ref _session), State.AppliedVersion));
      _log.Enqueue($"{action?.GetType().DeclaringType?.Name ?? "refresh"} -> v{State.AppliedVersion}");
      Interlocked.Exchange(ref _changed, NewSignal()).TrySetResult();
    }
  }

  // Game.razor.cs's ConnectHubAsync subscriptions: each broadcast becomes a Remote* action.
  private void ListenToTheHub(IGameHubService hub)
  {
    hub.OnTurnChanged     += (p, t) => Apply("TurnChanged", new GameState.RemoteTurnChanged.Action(p, t));
    hub.OnPlayerJoined    += (p, t) => Apply("PlayerJoined", new GameState.RemotePlayerJoined.Action(p, t));
    hub.OnGameBegan       += (p, t) => Apply("GameBegan", new GameState.RemoteGameBegan.Action(p, t));
    hub.OnTableChanged    += (p, t) => Apply("TableChanged", new GameState.RemoteTableChanged.Action(p, CausedByOperationId: t));
    hub.OnDiceRolled      += (p, t) => Apply("DiceRolled", new GameState.RemoteTableChanged.Action(p, Animate: true, CausedByOperationId: t));
    hub.OnPlayerAbandoned += (p, t) => Apply("PlayerAbandoned", new GameState.RemotePlayerAbandoned.Action(p, t));
  }

  // The page's handlers are async void; so is this, but a fault is kept for the experiment to see.
  private async void Apply(string message, IAction action)
  {
    try
    {
      await DispatchAsync(action);
    }
    catch (Exception ex)
    {
      _faults.Enqueue(ex);
    }
    finally
    {
      _applied.AddOrUpdate(message, 1, (_, n) => n + 1);
      Interlocked.Exchange(ref _changed, NewSignal()).TrySetResult();
    }
  }

  private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

  public async ValueTask DisposeAsync()
  {
    try
    {
      await Lifecycle.EndSessionAsync();
    }
    finally
    {
      await _scope.DisposeAsync(); // disposes the hub connection with it
      await _root.DisposeAsync();
      _adapter.Dispose();
      _http.Dispose();
    }
  }
}

internal sealed class ErrorLog(ConcurrentQueue<string> log) : Microsoft.Extensions.Logging.ILoggerProvider
{
  public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new Logger(log);
  public void Dispose() { }

  private sealed class Logger(ConcurrentQueue<string> log) : Microsoft.Extensions.Logging.ILogger
  {
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
      TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
      if (IsEnabled(logLevel))
        log.Enqueue($"[{logLevel}: {formatter(state, exception)} {exception?.GetType().Name}: {exception?.Message}]");
    }
  }
}

/// <summary>Records what the client reported, for the telemetry half of an experiment.</summary>
public sealed class RecordingUiTelemetry : IUiTelemetry
{
  private readonly ConcurrentQueue<(string Name, IReadOnlyDictionary<string, string?> Properties)> _events = new();

  public IReadOnlyList<IReadOnlyDictionary<string, string?>> Named(string name) =>
    _events.Where(e => e.Name == name).Select(e => e.Properties).ToList();

  public Task TrackIntentAsync(string name, IReadOnlyDictionary<string, string?> properties)
  {
    _events.Enqueue((name, properties));
    return Task.CompletedTask;
  }

  public Task StartOperationAsync(string commandName) => Task.CompletedTask;
}
