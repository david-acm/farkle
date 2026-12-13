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
/// FINDING (filed as #438, fixed there): every notification used to go to a
/// <see cref="EndpointMode.BufferedInMemory"/> local queue, which the Marten outbox released from memory
/// after the commit and never stored, so a process that stopped between the commit and the push lost the
/// broadcast. The notification queues are now <see cref="EndpointMode.Durable"/>: the envelope is stored
/// in the command's transaction. This checks the routing; the restart experiment itself (a committed,
/// unpushed TurnChanged delivered by the next host) is <c>CrossCutting.NotificationDurabilityShould</c>.
/// </remarks>
[Collection(ChaosCollection.Name)]
[Trait("Category", "Chaos")]
public class OutboxDurabilityShould(ChaosAppFixture fixture) : ChaosExperiment(fixture)
{
  [Fact]
  public void RouteEveryNotificationToADurableLocalQueueThatARestartRecovers()
  {
    foreach (var notification in AllNotifications())
    {
      var routes = Bus.PreviewSubscriptions(notification);
      routes.Should().ContainSingle($"{notification.GetType().Name} has one route")
        .Which.Destination!.Scheme.Should().Be("local");
      var endpoint = Runtime.Options.Transports.AllEndpoints().Single(e => e.Uri == routes[0].Destination);
      endpoint.Mode.Should().Be(EndpointMode.Durable, $"{notification.GetType().Name} is stored before it is handled");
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
