using System.Collections.Concurrent;
using HotDice.Features;
using Wolverine;
using Wolverine.Runtime.Handlers;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 — fault seam F2/F9: holds a post-commit notification <em>before</em> its handler chain runs,
/// so before GameNotifier loads the snapshot. A held notification therefore broadcasts whatever the
/// stream holds when it is released: a later snapshot under an earlier notification, the coalescing
/// #422 mode 2 describes. Also lets a test observe whether other notifications are processed while
/// one is held (Wolverine local-queue parallelism).
/// </summary>
/// <remarks>
/// Applied to every notification chain by <see cref="ChaosNotificationMiddleware"/>, a Wolverine
/// middleware the chaos host adds through <c>ConfigureWolverine</c>; production never registers it.
/// Holds are one-shot and keyed by game and notification type.
/// </remarks>
public sealed class ChaosNotificationGates
{
  private readonly ConcurrentDictionary<(int GameId, Type Notification), HeldNotification> _holds = new();

  public HeldNotification Hold<TNotification>(int gameId) where TNotification : GameNotifications.GameNotification
  {
    var held = new HeldNotification(typeof(TNotification));
    _holds[(gameId, typeof(TNotification))] = held;
    return held;
  }

  internal Task BeforeAsync(object? message, CancellationToken ct) =>
    message is GameNotifications.GameNotification n && _holds.TryRemove((n.GameId, n.GetType()), out var held)
      ? held.WaitForReleaseAsync(ct)
      : Task.CompletedTask;
}

/// <summary>A notification waiting at the gate; <see cref="Reached"/> completes once it is waiting.</summary>
public sealed class HeldNotification(Type notification) : IDisposable
{
  private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

  public Type Notification { get; } = notification;
  public Task Reached => _reached.Task;

  internal Task WaitForReleaseAsync(CancellationToken ct)
  {
    _reached.TrySetResult();
    return _released.Task.WaitAsync(ct);
  }

  public void Release() => _released.TrySetResult();
  public void Dispose() => Release();
}

/// <summary>The Wolverine middleware that runs every notification through <see cref="ChaosNotificationGates"/>.</summary>
public static class ChaosNotificationMiddleware
{
  public static Task BeforeAsync(Envelope envelope, ChaosNotificationGates gates, CancellationToken cancellation) =>
    gates.BeforeAsync(envelope.Message, cancellation);

  public static bool AppliesTo(HandlerChain chain) =>
    typeof(GameNotifications.GameNotification).IsAssignableFrom(chain.MessageType);
}
