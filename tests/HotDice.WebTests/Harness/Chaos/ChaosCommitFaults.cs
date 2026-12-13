using System.Collections.Concurrent;
using Marten;
using Marten.Services;
using Npgsql;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 — fault seams F5/F6: a Marten session listener that faults the commit of a game's stream just
/// before it is written. Covers what an endpoint sees when Postgres is slow (a held commit), down
/// (an <see cref="NpgsqlException"/>) or contended (a <see cref="JasperFx.ConcurrencyException"/>, the
/// exception Marten raises on an optimistic-concurrency conflict). Only sessions that append to the
/// faulted stream are touched, so other games (and Wolverine's own message storage) carry on.
/// </summary>
public sealed class ChaosCommitFaults : DocumentSessionListenerBase
{
  private readonly ConcurrentDictionary<string, CommitFault> _faults = new();
  private readonly ConcurrentDictionary<string, int> _attempts = new();

  /// <summary>Holds the next commit to the game's stream until released (Postgres latency).</summary>
  public HeldCommit Hold(int gameId)
  {
    var held = new HeldCommit();
    _faults[StreamKey(gameId)] = new CommitFault.Hold(held);
    return held;
  }

  /// <summary>The next <paramref name="times"/> commits to the game's stream fail as if Postgres were unreachable.</summary>
  public void FailWithDatabaseError(int gameId, int times) =>
    _faults[StreamKey(gameId)] = new CommitFault.Throw(times, () => new NpgsqlException("Injected: the database is unreachable"));

  /// <summary>The next <paramref name="times"/> commits to the game's stream lose an optimistic-concurrency race.</summary>
  public void FailWithConcurrencyConflict(int gameId, int times) =>
    _faults[StreamKey(gameId)] = new CommitFault.Throw(times, () =>
      new JasperFx.ConcurrencyException($"Injected: game-{gameId} was appended to concurrently", null));

  /// <summary>How many commits to the game's stream reached the listener (attempts, including faulted ones).</summary>
  public int CommitAttemptsFor(int gameId) => _attempts.GetValueOrDefault(StreamKey(gameId));

  public override async Task BeforeSaveChangesAsync(IDocumentSession session, CancellationToken token)
  {
    foreach (var key in session.PendingChanges.Streams().Select(s => s.Key).OfType<string>().Distinct())
    {
      _attempts.AddOrUpdate(key, 1, (_, n) => n + 1);
      if (!_faults.TryGetValue(key, out var fault)) continue;

      switch (fault)
      {
        case CommitFault.Hold hold:
          _faults.TryRemove(key, out _); // one-shot
          await hold.Commit.WaitForReleaseAsync(token);
          break;
        case CommitFault.Throw thrower when thrower.TryTake():
          throw thrower.Create();
      }
    }
  }

  private static string StreamKey(int gameId) => $"game-{gameId}";

  private abstract record CommitFault
  {
    public sealed record Hold(HeldCommit Commit) : CommitFault;

    public sealed record Throw(int Times, Func<Exception> Create) : CommitFault
    {
      private int _taken;

      public bool TryTake()
      {
        lock (this)
        {
          if (_taken >= Times) return false;
          _taken++;
          return true;
        }
      }
    }
  }
}

/// <summary>A commit waiting at the listener; <see cref="Reached"/> completes once it is waiting.</summary>
public sealed class HeldCommit : IDisposable
{
  private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

  public Task Reached => _reached.Task;

  internal Task WaitForReleaseAsync(CancellationToken ct)
  {
    _reached.TrySetResult();
    return _released.Task.WaitAsync(ct);
  }

  public void Release() => _released.TrySetResult();
  public void Dispose() => Release();
}
