using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness.Chaos;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Runtime;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 F9 — verifies, rather than assumes, what a restart between a command's commit and its broadcast
/// does. Wolverine's outbox recovers a message on boot only if it was stored durably; this reads how
/// the post-commit notifications are actually routed in the running host.
/// </summary>
/// <remarks>
/// FINDING (filed as #438): the issue assumed durable outbox recovery. It does not apply: every notification goes to a
/// <see cref="EndpointMode.BufferedInMemory"/> local queue, which the Marten outbox releases from memory
/// after the commit and never stores. A process that dies between the commit and the push loses that
/// broadcast, and the telemetry re-read that shares its chain. Clients heal only by a restore: the
/// restart drops their socket, and the lifecycle refreshes after the automatic reconnect (#412, #419).
/// A client of another revision that stays connected (F10) is not healed until its next resync. If
/// that changes (durable local queues), this test fails and should be rewritten as a restart experiment.
/// </remarks>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class OutboxDurabilityShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public void RouteEveryNotificationToAnInMemoryLocalQueueThatARestartDoesNotRecover()
  {
    foreach (var notification in AllNotifications())
    {
      var routes = Bus.PreviewSubscriptions(notification);
      routes.Should().ContainSingle($"{notification.GetType().Name} has one route")
        .Which.Destination!.Scheme.Should().Be("local");
      var endpoint = Runtime.Options.Transports.AllEndpoints().Single(e => e.Uri == routes[0].Destination);
      endpoint.Mode.Should().Be(EndpointMode.BufferedInMemory, $"{notification.GetType().Name} is not stored before it is handled");
    }
  }

  private IWolverineRuntime Runtime => Host.Services.GetRequiredService<IWolverineRuntime>();
  private IMessageBus Bus => Host.Services.CreateScope().ServiceProvider.GetRequiredService<IMessageBus>();

  private static IEnumerable<GameNotifications.GameNotification> AllNotifications() =>
  [
    new GameNotifications.LobbyChanged(1), new GameNotifications.GameBegan(1),
    new GameNotifications.DiceRolled(1), new GameNotifications.TableChanged(1),
    new GameNotifications.TurnChanged(1, 1), new GameNotifications.PlayerAbandoned(1, 1),
  ];
}
