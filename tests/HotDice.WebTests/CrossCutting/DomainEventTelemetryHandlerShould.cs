using HotDice.Features;
using HotDice.WebTests.Harness;
using Microsoft.Kiota.Abstractions;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// #242 — server-side domain-event telemetry, end to end through the real host: the endpoint
/// cascades a notification on the Marten outbox, and after the commit <c>GameTelemetryHandler</c>
/// re-reads exactly the events the command appended and logs each in the shape
/// <c>DomainEventLogProcessor</c> promotes to <c>HotDice.&lt;EventType&gt;</c>. TrackedSession waits
/// for the handler, so there is no sleep. Rejections are logged under the rule's name.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class DomainEventTelemetryHandlerShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Fact]
  public async Task LogGameStartedWhenAGameIsCreated()
  {
    var gameId = 0;
    await TrackAsync(async () => gameId = await StartGameAsync());

    var logged = Fixture.Telemetry.ForGame(gameId);
    Assert.Equal(["GameStarted"], logged.Select(e => e["EventType"]));
    Assert.Null(logged[0]["PlayerId"]);
  }

  [Fact]
  public async Task LogTheCommittedEventsOfACommandWithTheActingPlayer()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();

    await TrackAsync(() => RollAsync(gameId, player1));

    var rolled = Assert.Single(Fixture.Telemetry.ForGame(gameId), e => Equals(e["EventType"], "DiceRolled"));
    Assert.Equal(player1, rolled["PlayerId"]);
    Assert.True(rolled["Position"] is ulong position && position > 0);
    Assert.True(rolled.ContainsKey("@GameEvent"));
  }

  [Fact]
  public async Task LogEveryCommittedEventExactlyOnce()
  {
    var gameId = 0;
    await TrackAsync(async () => (gameId, _, _) = await StartTwoPlayerGameAsync());

    // GameStarted, two joins and the begin — each logged once, by its own command's notification,
    // at its own position (the notifications may be handled in any order, so compare as a set).
    var logged = Fixture.Telemetry.ForGame(gameId);
    Assert.Equal(
      ["GamePlayStarted", "GameStarted", "PlayerJoined", "PlayerJoined"],
      logged.Select(e => (string)e["EventType"]!).Order());
    Assert.Equal(4, logged.Select(e => e["Position"]).Distinct().Count());
  }

  [Fact]
  public async Task LogARejectedCommandUnderItsRuleName()
  {
    var (gameId, _, player2) = await StartTwoPlayerGameAsync();

    var tracked = await TrackAsync(async () =>
      await Assert.ThrowsAsync<ApiException>(() => RollAsync(gameId, player2)));

    var rejected = tracked.Executed.SingleMessage<GameNotifications.CommandRejected>();
    Assert.Equal("PlayedOutOfTurn", rejected.Rule);
    var logged = Assert.Single(Fixture.Telemetry.ForGame(gameId), e => Equals(e["EventType"], "PlayedOutOfTurn"));
    Assert.Equal(player2, logged["PlayerId"]);
    Assert.Null(logged["Position"]);
  }

  [Fact]
  public async Task LogAnAbandonmentWithTheSeatThatLeft()
  {
    // #392 landed after this telemetry; its notification rides the same shared base, so leaving a
    // game reaches the funnel's "abandoned" outcome (usage-08 / usage-09) as HotDice.PlayerAbandoned.
    var (gameId, _, player2) = await StartTwoPlayerGameAsync();

    await TrackAsync(() => AbandonAsync(gameId, player2));

    var abandoned = Assert.Single(Fixture.Telemetry.ForGame(gameId), e => Equals(e["EventType"], "PlayerAbandoned"));
    Assert.Equal(player2, abandoned["PlayerId"]);
  }
}
