using System.Collections.Concurrent;
using HotDice.Application;
using Microsoft.Extensions.Logging;

namespace HotDice.WebTests.Harness;

// #242 — stands in for the domain-event telemetry logger (category GameTelemetryMarker) so an
// integration test can assert exactly what the post-commit telemetry handler logged, with its
// structured properties, without depending on Serilog's provider forwarding. Thread-safe: Wolverine
// runs the handler off the request thread. Tests filter by GameId rather than clearing, so they never
// share mutable state.
public sealed class TelemetryCapture : ILogger<GameTelemetryMarker>
{
  private readonly ConcurrentQueue<IReadOnlyDictionary<string, object?>> _entries = new();

  public IReadOnlyList<IReadOnlyDictionary<string, object?>> ForGame(int gameId) =>
    _entries.Where(e => Equals(e.GetValueOrDefault("GameId"), gameId)).ToList();

  // #417 — fault injection, keyed by game so tests sharing the host never affect each other: a
  // domain-event log for a game in FailFor throws, and one for a game in BlockFor waits on its gate.
  // Lets a test prove the broadcast never depends on the telemetry handler succeeding or finishing.
  private readonly ConcurrentDictionary<int, bool> _failing = new();
  private readonly ConcurrentDictionary<int, Task> _blocking = new();
  private readonly ConcurrentQueue<(int? GameId, Exception? Exception)> _warnings = new();

  public void FailFor(int gameId) => _failing[gameId] = true;
  public void BlockFor(int gameId, Task gate) => _blocking[gameId] = gate;

  // The warnings (with their exception) the telemetry handler logged for a game.
  public IReadOnlyList<Exception?> WarningsForGame(int gameId) =>
    _warnings.Where(w => w.GameId == gameId).Select(w => w.Exception).ToList();

  public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
  public bool IsEnabled(LogLevel logLevel) => true;

  public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
    Func<TState, Exception?, string> formatter)
  {
    if (state is not IReadOnlyList<KeyValuePair<string, object?>> props) return;
    var entry = props.ToDictionary(p => p.Key, p => p.Value);
    var gameId = entry.GetValueOrDefault("GameId") as int?;

    if (logLevel >= LogLevel.Warning)
    {
      _warnings.Enqueue((gameId, exception));
      return;
    }

    if (gameId is { } id && entry.ContainsKey("EventType"))
    {
      if (_blocking.TryGetValue(id, out var gate)) gate.GetAwaiter().GetResult();
      if (_failing.ContainsKey(id)) throw new InvalidOperationException($"Injected telemetry failure for game {id}");
    }

    _entries.Enqueue(entry);
  }
}
