using System.Collections.Concurrent;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// A chaos player's record of what its store has done: how many broadcasts of each message it has
/// applied, and a signal that completes on the next change (a broadcast, a dispatch). Experiments wait
/// on it instead of sleeping.
/// </summary>
public sealed class ChangeFeed
{
  private readonly ConcurrentDictionary<string, int> _applied = new();
  private TaskCompletionSource _changed = NewSignal();

  /// <summary>Test seam: runs after a wait has checked the count and before it awaits the next change.</summary>
  internal Action? BetweenCheckAndWait { get; set; }

  public int Applied(string message) => _applied.GetValueOrDefault(message);

  /// <summary>Records one change; with a message, it also counts one applied broadcast of it.</summary>
  public void Record(string? message = null)
  {
    if (message is not null) _applied.AddOrUpdate(message, 1, (_, n) => n + 1);
    Interlocked.Exchange(ref _changed, NewSignal()).TrySetResult();
  }

  /// <summary>Completes on the next recorded change.</summary>
  public Task NextChangeAsync(CancellationToken ct) => Volatile.Read(ref _changed).Task.WaitAsync(ct);

  /// <summary>Completes once <paramref name="count"/> broadcasts of the message have been applied.</summary>
  public async Task WaitForAsync(string message, int count, CancellationToken ct)
  {
    while (true)
    {
      // Take the signal BEFORE checking: a change recorded after the check completes this signal (it
      // is the one Record swaps out), so the wait cannot miss it.
      var next = Volatile.Read(ref _changed).Task;
      if (Applied(message) >= count) return;
      BetweenCheckAndWait?.Invoke();
      await next.WaitAsync(ct);
    }
  }

  private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
