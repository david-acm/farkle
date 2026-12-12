using HotDice.Features;
using HotDice.WebTests.Harness;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace HotDice.WebTests.Slices;

// JoinPlayer slice (POST /api/games/{id}/players): adds a player to the lobby and broadcasts the
// roster change. The broadcast half is asserted via TrackedSession — the endpoint cascades a
// LobbyChanged notification through the Marten outbox, and ExecuteAndWaitAsync waits for the
// GameBroadcastHandler to process it, no sleep.
[Collection(IntegrationCollection.Name)]
public class JoinPlayerShould(AppFixture fixture) : IntegrationTest(fixture)
{
  [Fact]
  public async Task ReturnTheLobbyRoster()
  {
    var gameId = await StartGameAsync();
    await JoinAsync(gameId, "David");
    var second = await Client.Api.Games[gameId].Players.PostAsync(
      new ApiClient.Models.JoinPlayerRequest { PlayerName = "Allison" });

    Assert.NotNull(second);
    Assert.Equal("WaitingForPlayers", second!.Stage);
    Assert.Equal(1, second.HostPlayerId);
    Assert.NotNull(second.Roster);
    Assert.Equal(2, second.Roster!.Count);
    Assert.Contains(second.Roster, p => p.Name == "David");
    Assert.Contains(second.Roster, p => p.Name == "Allison");
  }

  [Fact]
  public async Task BroadcastLobbyChangedWhenAPlayerJoins()
  {
    var gameId = await StartGameAsync();

    var tracked = await TrackAsync(() => JoinAsync(gameId, "David"));

    var msg = tracked.Executed.SingleMessage<GameNotifications.LobbyChanged>();
    Assert.Equal(gameId, msg.GameId);
  }

  // Once the host has begun the game the lobby is closed: a late join is a 400 naming the rule, and
  // nothing is appended — the roster (and whoever is in turn) is untouched.
  [Fact]
  public async Task RejectJoiningAGameAlreadyInPlay()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    var store = Host.Services.GetRequiredService<IDocumentStore>();
    var versionBefore = (await store.QuerySession().Events.FetchStreamStateAsync($"game-{gameId}"))!.Version;

    var problem = await Assert.ThrowsAsync<HotDice.ApiClient.Models.HttpValidationProblemDetails>(
      () => JoinAsync(gameId, "Mallory"));

    Assert.Equal(400, problem.ResponseStatusCode);
    Assert.Equal("GameAlreadyInPlay", problem.Title);
    var versionAfter = (await store.QuerySession().Events.FetchStreamStateAsync($"game-{gameId}"))!.Version;
    Assert.Equal(versionBefore, versionAfter);
    var snapshot = await Client.Api.Games[gameId].GetAsync();
    Assert.Equal(2, snapshot!.Scoreboard!.Count);
    Assert.Equal(player1, snapshot.CurrentPlayerId);
  }

  // A rejected late join must not cascade a LobbyChanged: the broadcast rides the outbox only for
  // events that committed, and a rejection commits none.
  [Fact]
  public async Task BroadcastNothingForARejectedLateJoin()
  {
    var (gameId, _, _) = await StartTwoPlayerGameAsync();

    var tracked = await TrackAsync(async () =>
      await Assert.ThrowsAsync<HotDice.ApiClient.Models.HttpValidationProblemDetails>(
        () => JoinAsync(gameId, "Mallory")));

    Assert.Empty(tracked.Executed.MessagesOf<GameNotifications.LobbyChanged>());
  }

  // Before this fix a late join appended an inert GameHasNotStarted event, so stored streams can hold
  // one. Marking it IErrorEvent changes no stored shape: such a stream still replays and plays on.
  [Fact]
  public async Task ReplayAStreamHoldingAStoredGameHasNotStartedEvent()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await AppendToGameAsync(gameId,
      new HotDice.Domain.GameAggregate.GameHasNotStarted(HotDice.SharedKernel.Turns.GameStage.Rolling));

    var store = Host.Services.GetRequiredService<IDocumentStore>();
    await using var session = store.QuerySession();
    var replayed = await session.Events.AggregateStreamAsync<HotDice.Domain.GameAggregate.GameState>($"game-{gameId}");

    Assert.NotNull(replayed);
    Assert.Equal(HotDice.SharedKernel.Turns.GameStage.Rolling, replayed!.GameStage);
    Assert.Equal(2, replayed.Players.Length);
    var roll = await RollAsync(gameId, player1); // the snapshot still accepts the next command
    Assert.NotEmpty(roll!.DiceValues!);
  }
}
