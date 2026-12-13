using System.Collections.Concurrent;
using System.Text.Json;
using HotDice.Realtime;
using Microsoft.AspNetCore.SignalR;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 — fault seam F2/F4/F7: stands in for <c>IHubContext&lt;GameHub&gt;</c> in the chaos host, so a
/// test can hold, duplicate or fail the SignalR push of one message for one game. The payload has
/// already been built (GameNotifier loaded the snapshot) when it reaches this point, so a held message
/// keeps the version it was loaded at: exactly a broadcast that is slow on the wire.
/// </summary>
/// <remarks>
/// It talks to <see cref="HubLifetimeManager{THub}"/> (public SignalR API) rather than wrapping the
/// framework's internal hub context, and only the group send GameNotifier uses is supported. Every
/// fault is keyed by game, the way <see cref="TelemetryCapture"/> scopes its faults, so experiments
/// sharing the host never affect each other.
/// </remarks>
public sealed class ChaosHubContext(HubLifetimeManager<GameHub> lifetime) : IHubContext<GameHub>
{
  private readonly ConcurrentDictionary<(int GameId, string Message), Fault> _faults = new();
  private readonly ConcurrentDictionary<int, ConcurrentQueue<SentBroadcast>> _sent = new();

  public IHubClients Clients => new GroupClients(this);
  public IGroupManager Groups => new GroupManager(lifetime);

  /// <summary>Holds the next push of <paramref name="message"/> for the game until released.</summary>
  public HeldBroadcast Hold(int gameId, string message)
  {
    var held = new HeldBroadcast(message);
    _faults[(gameId, message)] = new Fault.Hold(held);
    return held;
  }

  /// <summary>Sends every push of <paramref name="message"/> for the game twice.</summary>
  public void Duplicate(int gameId, string message) => _faults[(gameId, message)] = new Fault.Duplicate();

  /// <summary>The next <paramref name="times"/> pushes of <paramref name="message"/> throw, like a failing send.</summary>
  public void Fail(int gameId, string message, int times) => _faults[(gameId, message)] = new Fault.Failing(times);

  /// <summary>What actually left for the game's group, in send order, with the version it carried.</summary>
  public IReadOnlyList<SentBroadcast> SentFor(int gameId) =>
    _sent.TryGetValue(gameId, out var sent) ? [.. sent] : [];

  /// <summary>How many pushes of a message failed by injection for the game.</summary>
  public int FailuresFor(int gameId, string message) =>
    _faults.TryGetValue((gameId, message), out var f) && f is Fault.Failing failing ? failing.Thrown : 0;

  private async Task SendToGroupAsync(string group, string method, object?[] args, CancellationToken ct)
  {
    var gameId = GameIdOf(group);
    if (gameId is { } id && _faults.TryGetValue((id, method), out var fault))
    {
      switch (fault)
      {
        case Fault.Hold hold:
          _faults.TryRemove((id, method), out _); // one-shot: later pushes pass straight through
          await hold.Held.WaitAsync(ct);
          break;
        case Fault.Duplicate:
          await DeliverAsync(id, group, method, args, ct);
          break;
        case Fault.Failing failing when failing.TryThrow():
          throw new HubException($"Injected broadcast failure: {method} for game {id}");
      }
    }

    await DeliverAsync(gameId, group, method, args, ct);
  }

  private async Task DeliverAsync(int? gameId, string group, string method, object?[] args, CancellationToken ct)
  {
    await lifetime.SendGroupAsync(group, method, args, ct);
    if (gameId is { } id)
      _sent.GetOrAdd(id, _ => new()).Enqueue(new SentBroadcast(method, VersionOf(args)));
  }

  private static int? GameIdOf(string group) =>
    group.StartsWith("game-", StringComparison.Ordinal) && int.TryParse(group.AsSpan(5), out var id) ? id : null;

  private static long VersionOf(object?[] args) =>
    args is [{ } payload, ..]
      && JsonSerializer.SerializeToElement(payload, payload.GetType(), JsonSerializerOptions.Web)
           .TryGetProperty("version", out var v)
      ? v.GetInt64()
      : 0;

  // Only the group send GameNotifier uses is supported; the rest fail loudly.
  private sealed class GroupClients(ChaosHubContext owner) : IHubClients
  {
    public IClientProxy Group(string groupName) => new GroupProxy(owner, groupName);
    public IClientProxy All => throw Unsupported();
    public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw Unsupported();
    public IClientProxy Client(string connectionId) => throw Unsupported();
    public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw Unsupported();
    public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw Unsupported();
    public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw Unsupported();
    public IClientProxy User(string userId) => throw Unsupported();
    public IClientProxy Users(IReadOnlyList<string> userIds) => throw Unsupported();

    private static NotSupportedException Unsupported() =>
      new("The chaos hub context supports only the group send GameNotifier uses.");
  }

  private sealed class GroupProxy(ChaosHubContext owner, string group) : IClientProxy
  {
    public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default) =>
      owner.SendToGroupAsync(group, method, args, cancellationToken);
  }

  private sealed class GroupManager(HubLifetimeManager<GameHub> lifetime) : IGroupManager
  {
    public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken ct = default) =>
      lifetime.AddToGroupAsync(connectionId, groupName, ct);

    public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken ct = default) =>
      lifetime.RemoveFromGroupAsync(connectionId, groupName, ct);
  }

  private abstract record Fault
  {
    public sealed record Hold(HeldBroadcast Broadcast) : Fault
    {
      public Task Held => Broadcast.WaitForReleaseAsync();
    }

    public sealed record Duplicate : Fault;

    public sealed record Failing(int Times) : Fault
    {
      private int _thrown;
      public int Thrown => Volatile.Read(ref _thrown);
      public bool TryThrow()
      {
        lock (this)
        {
          if (_thrown >= Times) return false;
          _thrown++;
          return true;
        }
      }
    }
  }
}

/// <summary>A message that actually left for a game's group.</summary>
public sealed record SentBroadcast(string Message, long Version);

/// <summary>
/// One held push. <see cref="Reached"/> completes once the send is waiting (its payload is built),
/// <see cref="Release"/> lets it go. Disposing releases it too, so a failed test never strands a send.
/// </summary>
public sealed class HeldBroadcast(string message) : IDisposable
{
  private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

  public string Message { get; } = message;
  public Task Reached => _reached.Task;

  internal Task WaitForReleaseAsync()
  {
    _reached.TrySetResult();
    return _released.Task;
  }

  public void Release() => _released.TrySetResult();
  public void Dispose() => Release();
}
