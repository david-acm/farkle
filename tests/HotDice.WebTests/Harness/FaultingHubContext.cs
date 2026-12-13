using System.Collections.Concurrent;
using HotDice.Realtime;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HotDice.WebTests.Harness;

// #437 — fault injection for the SignalR push. Decorates the real IHubContext<GameHub> so a test can
// make the next N pushes of one message to one game's group throw, the way a dropped backplane or a
// transient transport error would. Keyed by (game, message) so tests sharing the host never affect
// each other; every other push goes straight through to the real hub.
public sealed class BroadcastFaults
{
  private readonly ConcurrentDictionary<(int GameId, string Message), int> _remaining = new();
  private readonly ConcurrentDictionary<(int GameId, string Message), int> _thrown = new();

  public void Fail(int gameId, string message, int times) => _remaining[(gameId, message)] = times;

  public int FailuresFor(int gameId, string message) => _thrown.GetValueOrDefault((gameId, message));

  // #438 — holds the push for (game, message) until the host begins to stop, standing in for a process
  // that goes away (a deploy, a revision swap) after the commit but before the push. Started completes once the push is held.
  private readonly ConcurrentDictionary<(int GameId, string Message), TaskCompletionSource> _held = new();

  public Task Hold(int gameId, string message) =>
    _held.GetOrAdd((gameId, message), _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

  // The pushes that actually went out to a game's group, in order.
  private readonly ConcurrentQueue<(int GameId, string Message)> _sent = new();

  public IReadOnlyList<string> SentTo(int gameId) =>
    _sent.Where(s => s.GameId == gameId).Select(s => s.Message).ToList();

  private CancellationToken _stopping;

  internal async Task SendAsync(string groupName, string message, Func<Task> send, CancellationToken ct)
  {
    if (!groupName.StartsWith("game-", StringComparison.Ordinal)
        || !int.TryParse(groupName.AsSpan(5), out var gameId))
    {
      await send();
      return;
    }

    if (_held.TryGetValue((gameId, message), out var started))
    {
      started.TrySetResult();
      using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, _stopping);
      await Task.Delay(Timeout.Infinite, stop.Token); // released only by the host stopping
    }

    ThrowIfFaulted(gameId, message);
    await send();
    _sent.Enqueue((gameId, message));
  }

  private void ThrowIfFaulted(int gameId, string message)
  {
    var key = (gameId, message);
    while (_remaining.TryGetValue(key, out var left) && left > 0)
    {
      if (!_remaining.TryUpdate(key, left - 1, left)) continue;
      _thrown.AddOrUpdate(key, 1, (_, n) => n + 1);
      throw new HubException($"Injected push failure for {message} in game {gameId}");
    }
  }

  // Replaces the open-generic IHubContext<> registration for GameHub with a decorator over the
  // framework's own implementation (internal, so it is built from the registered implementation type).
  public static void Decorate(IServiceCollection services, BroadcastFaults faults)
  {
    var openImpl = services.Last(d => d.ServiceType == typeof(IHubContext<>)).ImplementationType!;
    var closedImpl = openImpl.MakeGenericType(typeof(GameHub));
    services.AddSingleton<IHubContext<GameHub>>(sp =>
    {
      faults._stopping = sp.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
      return new FaultingHubContext((IHubContext<GameHub>)ActivatorUtilities.CreateInstance(sp, closedImpl), faults);
    });
  }

  private sealed class FaultingHubContext(IHubContext<GameHub> inner, BroadcastFaults faults) : IHubContext<GameHub>
  {
    public IHubClients Clients { get; } = new FaultingClients(inner.Clients, faults);
    public IGroupManager Groups => inner.Groups;
  }

  private sealed class FaultingClients(IHubClients inner, BroadcastFaults faults) : IHubClients
  {
    public IClientProxy Group(string groupName) => new FaultingProxy(inner.Group(groupName), groupName, faults);
    public IClientProxy All => inner.All;
    public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => inner.AllExcept(excludedConnectionIds);
    public IClientProxy Client(string connectionId) => inner.Client(connectionId);
    public IClientProxy Clients(IReadOnlyList<string> connectionIds) => inner.Clients(connectionIds);
    public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
      inner.GroupExcept(groupName, excludedConnectionIds);
    public IClientProxy Groups(IReadOnlyList<string> groupNames) => inner.Groups(groupNames);
    public IClientProxy User(string userId) => inner.User(userId);
    public IClientProxy Users(IReadOnlyList<string> userIds) => inner.Users(userIds);
  }

  private sealed class FaultingProxy(IClientProxy inner, string groupName, BroadcastFaults faults) : IClientProxy
  {
    public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
      => faults.SendAsync(groupName, method, () => inner.SendCoreAsync(method, args, cancellationToken), cancellationToken);
  }
}
