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

  public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
  public bool IsEnabled(LogLevel logLevel) => true;

  public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
    Func<TState, Exception?, string> formatter)
  {
    if (state is IReadOnlyList<KeyValuePair<string, object?>> props)
      _entries.Enqueue(props.ToDictionary(p => p.Key, p => p.Value));
  }
}
