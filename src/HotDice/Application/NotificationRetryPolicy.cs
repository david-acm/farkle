using HotDice.Features;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace HotDice.Application;

/// <summary>
/// #437 — the error policy for the post-commit notification chains (<see cref="GameNotifications"/>):
/// a failed SignalR push (or snapshot load) is retried instead of dead-lettered on its first throw.
/// Two immediate retries absorb a blip; three cooled-down ones ride out a short outage. Only when that
/// budget is spent does the notification go to the dead-letter queue, reported at Error with its game.
///
/// Retrying is safe: <see cref="GameNotifier"/> re-reads the latest snapshot on every attempt, and
/// clients apply only a newer version (#422), so a late or repeated push is dropped. The domain-event
/// telemetry shares the chain but runs after the push and never throws (#417), so a retried push has
/// not logged yet and logs exactly once when it succeeds.
///
/// Scoped to handler chains of notification types: it never touches Wolverine.HTTP endpoint chains
/// (whose concurrency retry is the ASP.NET middleware in Program.cs, #310) nor any other message.
/// </summary>
public sealed class NotificationRetryPolicy : IHandlerPolicy
{
  internal static readonly TimeSpan[] Cooldowns =
    [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)];

  public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
  {
    foreach (var chain in chains.Where(c => IsNotification(c.MessageType)))
    {
      // #438 — a push cancelled because the host is stopping has not failed: hand the message back to
      // its durable queue, which the stopping node releases to the next one, instead of spending the
      // retry budget on a token that is already cancelled and dead-lettering a deliverable update.
      chain.OnException<OperationCanceledException>().Requeue();

      chain.OnException<Exception>()
        .RetryTimes(2)
        .Then.RetryWithCooldown(Cooldowns)
        .Then.MoveToErrorQueue()
        .And(ReportDeadLetteredAsync, "Log the dead-lettered notification at Error with its game");
    }
  }

  internal static bool IsNotification(Type messageType) => messageType.DeclaringType == typeof(GameNotifications);

  internal static IEnumerable<Type> NotificationTypes =>
    typeof(GameNotifications).GetNestedTypes().Where(t => !t.IsAbstract && IsNotification(t));

  private static ValueTask ReportDeadLetteredAsync(IWolverineRuntime runtime, IEnvelopeLifecycle lifecycle, Exception ex)
  {
    var logger = runtime.Services.GetRequiredService<ILogger<GameNotifier>>();
    var message = lifecycle.Envelope?.Message;
    var gameId = (message as GameNotifications.GameNotification)?.GameId ?? (message as GameNotifications.CommandRejected)?.GameId;
    logger.LogError(ex,
      "Live update {NotificationType} for game {GameId} was dead-lettered after {Attempts} attempts",
      message?.GetType().Name, gameId, lifecycle.Envelope?.Attempts);
    return ValueTask.CompletedTask;
  }
}
