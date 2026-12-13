using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace HotDice.WebTests.Harness;

// A thread-safe logger for one category that keeps each entry's level, structured properties and
// exception, so a test can assert what was logged and how (e.g. "at Error, with the gameId").
public sealed class LogCapture<T> : ILogger<T>
{
  private readonly ConcurrentQueue<(LogLevel Level, IReadOnlyDictionary<string, object?> Properties, Exception? Exception)> _entries = new();

  public IReadOnlyList<(LogLevel Level, IReadOnlyDictionary<string, object?> Properties, Exception? Exception)> ForGame(int gameId) =>
    _entries.Where(e => Equals(e.Properties.GetValueOrDefault("GameId"), gameId)).ToList();

  public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
  public bool IsEnabled(LogLevel logLevel) => true;

  public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
    Func<TState, Exception?, string> formatter)
  {
    var props = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
    _entries.Enqueue((logLevel, props.ToDictionary(p => p.Key, p => p.Value), exception));
  }
}
