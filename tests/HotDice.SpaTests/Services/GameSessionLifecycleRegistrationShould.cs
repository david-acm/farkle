using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Moq;
using HotDice.Client.Lifecycle;
using HotDice.Ui;
using HotDice.Ui.Services;

namespace HotDice.SpaTests.Services;

// #419 — what every host gets from RegisterClientServices: one app-wide signal shared by the root
// (where the MAUI shell's bridge lives) and every scope, and a lifecycle per scope over that scope's
// own hub — the one the game page listens to.
public class GameSessionLifecycleRegistrationShould
{
  private static ServiceProvider BuildHost()
  {
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddScoped(_ => new HttpClient { BaseAddress = new Uri("http://localhost/") });
    services.AddScoped(_ => Mock.Of<IJSRuntime>());
    services.RegisterClientServices();
    return services.BuildServiceProvider();
  }

  [Fact]
  public void ShareOneSignal_BetweenTheRootAndEveryScope()
  {
    using var host  = BuildHost();
    using var scope = host.CreateScope();

    scope.ServiceProvider.GetRequiredService<AppLifecycleSignal>()
      .Should().BeSameAs(host.GetRequiredService<AppLifecycleSignal>());
  }

  [Fact]
  public async Task GiveEachScopeItsOwnLifecycle()
  {
    // The hub service is IAsyncDisposable-only, so the scopes are disposed asynchronously.
    await using var host = BuildHost();
    await using var a    = host.CreateAsyncScope();
    await using var b    = host.CreateAsyncScope();

    var lifecycle = a.ServiceProvider.GetRequiredService<GameSessionLifecycle>();

    lifecycle.Should().BeSameAs(a.ServiceProvider.GetRequiredService<GameSessionLifecycle>());
    lifecycle.Should().NotBeSameAs(b.ServiceProvider.GetRequiredService<GameSessionLifecycle>());
    a.ServiceProvider.GetRequiredService<IGameSnapshotRefresher>()
      .Should().BeSameAs(a.ServiceProvider.GetRequiredService<GameSnapshotRefresher>());
  }
}
