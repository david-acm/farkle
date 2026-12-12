using System.Collections.Generic;
using System.Linq;
using HotDice.Application;
using HotDice.Domain.GameAggregate;
using HotDice.SharedKernel.Turns;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HotDice.Tests.Application;

public class GameTelemetryShould
{
  [Fact]
  public void EmitAStructuredEventWithQueryableProperties()
  {
    // Arrange
    var logger = new CapturingLogger();
    var rolled = new GameEvents.V2.DiceRolled(PlayerId: 2, Dice: [1, 5, 3], TurnScore: new Score(150), Stage: GameStage.Keeping);

    // Act
    GameTelemetry.Log(logger, gameId: 42, @event: rolled, position: 7);

    // Assert — one Information event whose structured state carries queryable properties.
    var entry = logger.Entries.Should().ContainSingle().Subject;
    entry.Level.Should().Be(LogLevel.Information);
    entry.Properties.Should().Contain(p => p.Key == "EventType" && Equals(p.Value, "DiceRolled"));
    entry.Properties.Should().Contain(p => p.Key == "GameId" && Equals(p.Value, 42));
    // PlayerId is promoted to a top-level dimension (#219) so usage is queryable per player/seat.
    entry.Properties.Should().Contain(p => p.Key == "PlayerId" && Equals(p.Value, 2));
    entry.Properties.Should().Contain(p => p.Key == "Position");
    // The event itself is attached for destructuring (the "@" prefix is kept in the
    // Microsoft.Extensions.Logging state key and stripped by Serilog downstream), so its
    // fields become queryable properties in Azure Monitor.
    entry.Properties.Should().Contain(p => p.Key == "@GameEvent");
  }

  // #392 — a departure (and its rejection) is sliceable per player like every other
  // player-attributed event.
  [Fact]
  public void PromoteTheAbandoningPlayerToThePlayerIdDimension()
  {
    var logger = new CapturingLogger();

    GameTelemetry.Log(logger, gameId: 42, @event: new GameEvents.V1.PlayerAbandoned(42, 3), position: 9);
    GameTelemetry.Log(logger, gameId: 42, @event: new GameEvents.V1.PlayerNotInGame(3), position: 10);

    logger.Entries.Should().HaveCount(2);
    logger.Entries[0].Properties.Should().Contain(p => p.Key == "EventType" && Equals(p.Value, "PlayerAbandoned"));
    logger.Entries.Should().AllSatisfy(e =>
      e.Properties.Should().Contain(p => p.Key == "PlayerId" && Equals(p.Value, 3)));
  }

  [Fact]
  public void LeavePlayerIdNull_ForEventsWithoutAPlayer()
  {
    var logger = new CapturingLogger();

    // GameStarted carries the game id, not a player — PlayerId must be null (absent dimension).
    GameTelemetry.Log(logger, gameId: 42, @event: new GameEvents.V1.GameStarted(42), position: 1);

    var entry = logger.Entries.Should().ContainSingle().Subject;
    entry.Properties.Should().Contain(p => p.Key == "PlayerId" && p.Value == null);
  }

  [Fact]
  public void LogARejectedCommandInTheSameShapeUnderItsRuleName()
  {
    var logger = new CapturingLogger();

    GameTelemetry.LogRejected(logger, new HotDice.Features.GameNotifications.CommandRejected(42, 2, "RolledTwice"));

    var entry = logger.Entries.Should().ContainSingle().Subject;
    entry.Level.Should().Be(LogLevel.Information);
    entry.Properties.Should().Contain(p => p.Key == "EventType" && Equals(p.Value, "RolledTwice"));
    entry.Properties.Should().Contain(p => p.Key == "GameId" && Equals(p.Value, 42));
    entry.Properties.Should().Contain(p => p.Key == "PlayerId" && Equals(p.Value, 2));
    // Nothing was appended, so there is no position; the rejection itself is the attached event.
    entry.Properties.Should().Contain(p => p.Key == "Position" && p.Value == null);
    entry.Properties.Should().Contain(p => p.Key == "@GameEvent");
  }

  // A display name is free text a player typed: it must never reach telemetry (#242). PlayerJoined
  // carries it directly, TurnPassed inside its player order.
  [Theory]
  [MemberData(nameof(EventsCarryingAName))]
  public void NeverAttachAPlayersDisplayName(object @event)
  {
    var logger = new CapturingLogger();

    GameTelemetry.Log(logger, gameId: 42, @event: @event, position: 3);

    var attached = logger.Entries.Single().Properties.Single(p => p.Key == "@GameEvent").Value;
    System.Text.Json.JsonSerializer.Serialize(attached).Should().NotContain("Alice");
  }

  public static TheoryData<object> EventsCarryingAName() => new()
  {
    new GameEvents.V1.PlayerJoined(2, "Alice"),
    new GameEvents.V2.PlayerJoined(2, "Alice", "#ff0"),
    new GameEvents.V1.TurnPassed(2, [new Player(1, "Bob", "#0f0"), new Player(2, "Alice", "#ff0")], 300),
  };

  [Theory]
  [MemberData(nameof(RejectionsWithAPlayer))]
  public void NameTheSeatThatTriedForEveryRejectionThatHasOne(object rejection, int expected) =>
    GameTelemetry.PlayerIdOf(rejection).Should().Be(expected);

  public static TheoryData<object, int> RejectionsWithAPlayer() => new()
  {
    { new GameEvents.V1.PlayedOutOfTurn(3, 1), 3 },
    { new GameEvents.V1.RolledTwice(3), 3 },
    { new GameEvents.V1.PassedWithoutRolling(3), 3 },
    { new GameEvents.V1.DieNotAvailableToSetAside(3, 5), 3 },
    { new GameEvents.V1.DieNotSetAside(3, 5), 3 },
    { new GameEvents.V1.OnlyHostCanStartGame(3, 1), 3 },
  };

  private sealed class CapturingLogger : ILogger
  {
    public List<(LogLevel Level, IReadOnlyList<KeyValuePair<string, object?>> Properties)> Entries { get; } = [];

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
      Func<TState, Exception?, string> formatter)
    {
      var props = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
      Entries.Add((logLevel, props.ToList()));
    }

    private sealed class NullScope : IDisposable
    {
      public static readonly NullScope Instance = new();
      public void Dispose() { }
    }
  }
}

public class GameTelemetryHandlerShould
{
  [Fact]
  public async Task LogNothing_WhenTheCommittedRangeIsUnknown()
  {
    // A snapshot stored before GameState.Version existed leaves the range unstamped (0): logging
    // "versions 1..n" would report the wrong events, so nothing is read and nothing is logged.
    var logger = new Moq.Mock<ILogger<GameTelemetryMarker>>();

    await GameTelemetryHandler.Handle(new HotDice.Features.GameNotifications.TableChanged(42), query: null!, logger.Object, default);

    logger.Invocations.Should().BeEmpty();
  }
}
