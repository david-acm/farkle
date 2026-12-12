using BlazorState;
using Blazor.Dice;
using MediatR;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using MudBlazor.Services;
using HotDice.Ui.Services;
using HotDice.Ui.Telemetry;
using HotDice.ApiClient;
using HotDice.Client.Lifecycle;
using HotDice.Client.Realtime;
using HotDice.Contracts;

namespace HotDice.Ui;

public static class ClientServiceExtensions
{
  public static void RegisterClientServices(this IServiceCollection services)
  {
    services.AddMudServices();
    services.AddBlazorDice();
    services.AddScoped<HotDiceApiClient>(sp =>
    {
      var baseAddress = sp.GetRequiredService<HttpClient>().BaseAddress;
      var httpClient  = new HttpClient(new EmptyBodyJsonHandler(new HttpClientHandler()))
      {
        BaseAddress = baseAddress
      };
      var adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: httpClient);
      adapter.BaseUrl = httpClient.BaseAddress?.ToString().TrimEnd('/') ?? string.Empty;
      return new HotDiceApiClient(adapter);
    });
    services.AddScoped<IGameService, GameService>();
    services.AddScoped<IGameHubService, GameHubService>();
    // #422 — one game-snapshot read at a time per client (RestoreGameState); scoped = per store.
    services.TryAddScoped<SerialSnapshotReads<int, HttpResponses.GameStateResponse?>>();
    services.AddGameSessionLifecycle();
    // #242 — the client clock the hub service measures latency and connection durations with.
    services.TryAddSingleton(TimeProvider.System);
    services.AddScoped<IShareService, ShareService>();
    services.AddScoped<IUiTelemetry, UiTelemetry>();
    services.AddScoped<IFeedbackService, FeedbackService>();
    // #277 — the clock behind rage-click detection. A seam so tests drive time by hand; TryAdd so a
    // host that already registered one keeps it.
    services.TryAddSingleton(TimeProvider.System);

    // The BlazorState actions/handlers live in this RCL, not in whichever host is running it —
    // the WASM site and the MAUI shell both get the same store from here.
    var assembly = typeof(ClientServiceExtensions).Assembly;
    services.AddBlazorState(o => o.Assemblies = [assembly]);

    // #225 — emit a UI intent custom event for every dispatched action. Registered after
    // AddBlazorState so it runs closest to the handler (it reads post-action state). Open-generic,
    // so it wraps current and future actions without per-handler wiring.
    services.AddTransient(typeof(IPipelineBehavior<,>), typeof(UiTelemetryBehavior<,>));
  }

  /// <summary>
  /// #419 — the game page's realtime session: the shared lifecycle rules (ADR 0010) over the page's
  /// own hub, scoped so they live where the page and its hub live (a BlazorWebView's scope on a
  /// phone), and the app-wide signal the MAUI shell raises — a root singleton, so the shell and every
  /// scope share one. On the web nothing raises it.
  /// </summary>
  public static void AddGameSessionLifecycle(this IServiceCollection services)
  {
    services.TryAddSingleton<AppLifecycleSignal>();
    services.TryAddScoped<GameSnapshotRefresher>();
    services.TryAddScoped<IGameSnapshotRefresher>(sp => sp.GetRequiredService<GameSnapshotRefresher>());
    services.TryAddScoped(sp => new GameSessionLifecycle(
      sp.GetRequiredService<IGameHubService>(), sp.GetRequiredService<IGameSnapshotRefresher>()));
  }
}
