using BlazorState;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HotDice.Ui.Features;
using HotDice.Ui.Services;

namespace HotDice.SpaTests.Handlers;

/// <summary>
/// Minimal host for BlazorState action handlers. No bUnit, no DOM.
/// Use when the test's question is "what does the store look like after
/// dispatching this action against a mocked IGameService?".
/// </summary>
public abstract class HandlerTestContext : IDisposable
{
  private readonly IServiceScope _scope;

  protected readonly IGameService GameService;
  protected readonly Mock<IUiTelemetry> Telemetry = new();

  protected HandlerTestContext()
  {
    var services = new ServiceCollection();
    GameService = Mock.Of<IGameService>();
    services.AddScoped<IGameService>(_ => GameService);
    services.AddScoped(_ => Telemetry.Object);
    services.AddLogging(b => b.AddDebug());
    services.AddBlazorState(o => o.Assemblies = [typeof(GameState).Assembly]);
    services.AddScoped<HotDice.Client.Realtime.SerialSnapshotReads<int, HotDice.Contracts.HttpResponses.GameStateResponse?>>();

    var provider = services.BuildServiceProvider();
    _scope = provider.CreateScope();
  }

  protected ISender   Sender => _scope.ServiceProvider.GetRequiredService<ISender>();
  protected IStore    Store  => _scope.ServiceProvider.GetRequiredService<IStore>();
  protected GameState State  => Store.GetState<GameState>();

  public void Dispose() => _scope.Dispose();
}
