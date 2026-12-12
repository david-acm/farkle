using System.Net;
using System.Text.Json;
using HotDice.ApiClient.Models;
using HotDice.Features;
using HotDice.WebTests.Harness;
using Microsoft.Kiota.Abstractions;

namespace HotDice.WebTests.Slices;

// AbandonGame slice (POST .../abandon, #392): a player leaves a game in play. Proves the HTTP
// contract, the Marten round trip of the new stored event (the Inline snapshot GET reads back what
// the endpoint folded in memory), and the outbox broadcast — the rules themselves are covered by
// AbandonGameDeciderShould / PlayerAbandonedShould.
[Collection(IntegrationCollection.Name)]
public class AbandonGameShould(AppFixture fixture) : IntegrationTest(fixture)
{
  private async Task<(int gameId, int player1, int player2, int player3)> StartThreePlayerGameAsync()
  {
    var gameId  = await StartGameAsync();
    var player1 = await JoinAsync(gameId, "David");
    var player2 = await JoinAsync(gameId, "Allison");
    var player3 = await JoinAsync(gameId, "Sam");
    await BeginAsync(gameId);
    return (gameId, player1, player2, player3);
  }

  [Fact]
  public async Task RemoveThePlayerAndBroadcastTheDeparture()
  {
    var (gameId, player1, player2, player3) = await StartThreePlayerGameAsync();

    PlayerAbandonedResponse? response = null;
    var tracked = await TrackAsync(async () => response = await AbandonAsync(gameId, player2));

    // The HTTP response and the tracked broadcast, asserted in one session.
    Assert.NotNull(response);
    Assert.Equal(gameId, response!.GameId);
    Assert.Equal(player2, response.PlayerId);
    Assert.Equal("Allison", response.PlayerName);
    Assert.Equal("Rolling", response.Stage);
    Assert.Equal(player1, response.CurrentPlayerId); // a waiting player left — the turn stays put
    Assert.Equal(1, response.TurnNumber);
    Assert.Null(response.Winner);
    Assert.Equal([player1, player3], response.Scoreboard!.Select(p => p.PlayerId!.Value));

    var msg = tracked.Executed.SingleMessage<GameNotifications.PlayerAbandoned>();
    Assert.Equal(gameId, msg.GameId);
    Assert.Equal(player2, msg.PlayerId);

    // Read-your-own-writes through Marten: the stored snapshot agrees with the in-memory fold.
    var snapshot = await Client.Api.Games[gameId].GetAsync();
    Assert.Equal("Rolling", snapshot!.Stage);
    Assert.Equal(player1, snapshot.CurrentPlayerId);
    Assert.Equal([player1, player3], snapshot.Scoreboard!.Select(p => p.PlayerId!.Value));
  }

  [Fact]
  public async Task HandTheTurnToTheNextPlayer_WhenTheInTurnPlayerAbandons()
  {
    var (gameId, player1, player2, player3) = await StartThreePlayerGameAsync();
    await RollAsync(gameId, player1); // player 1 is mid-turn

    var response = await AbandonAsync(gameId, player1);

    Assert.Equal(player2, response!.CurrentPlayerId);
    Assert.Equal("Rolling", response.Stage);
    Assert.Equal(2, response.TurnNumber);
    Assert.Equal([player2, player3], response.Scoreboard!.Select(p => p.PlayerId!.Value));

    // The game carries on from the stored stream: player 2 rolls a fresh six dice.
    var roll = await RollAsync(gameId, player2);
    Assert.Equal(6, roll!.DiceValues!.Count);
  }

  [Fact]
  public async Task DeclareTheOpponentTheWinner_InATwoPlayerGame()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();

    // Read the raw JSON: the generated Kiota model cannot materialise the nullable `winner` (it is
    // emitted as a oneOf with no discriminator), so the wire format is asserted directly.
    var (status, body) = await PostForBodyAsync($"/api/games/{gameId}/players/{player1}/abandon");

    Assert.Equal(HttpStatusCode.OK, status);
    using var json = JsonDocument.Parse(body);
    Assert.Equal("Finished", json.RootElement.GetProperty("stage").GetString());
    var winner = json.RootElement.GetProperty("winner");
    Assert.Equal(player2, winner.GetProperty("playerId").GetInt32());
    Assert.Equal("Allison", winner.GetProperty("name").GetString());

    // GameWon was stored alongside PlayerAbandoned: the snapshot Marten rebuilt is finished too.
    var snapshot = await Client.Api.Games[gameId].GetAsync();
    Assert.Equal("Finished", snapshot!.Stage);
    Assert.Equal([player2], snapshot.Scoreboard!.Select(p => p.PlayerId!.Value));
  }

  [Fact]
  public async Task RejectAPlayerWhoAlreadyAbandoned()
  {
    var (gameId, _, player2, _) = await StartThreePlayerGameAsync();
    // Tracked so the first abandon's cascaded PlayerAbandoned broadcast has run before the second
    // tracked session opens; untracked, it can land inside that session and fail Assert.Empty.
    await TrackAsync(() => AbandonAsync(gameId, player2));

    // The removed player can no longer act: a second abandon is a 400 ProblemDetails naming the
    // rule, nothing is appended and nothing is broadcast.
    (HttpStatusCode Status, string Body) result = (default, "");
    var tracked = await TrackAsync(async () =>
      result = await PostForBodyAsync($"/api/games/{gameId}/players/{player2}/abandon"));

    Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    using var problem = JsonDocument.Parse(result.Body);
    Assert.Equal("PlayerNotInGame", problem.RootElement.GetProperty("title").GetString());
    Assert.Empty(tracked.Executed.MessagesOf<GameNotifications.PlayerAbandoned>());

    // …and neither can they play a turn.
    var ex = await Assert.ThrowsAsync<ApiException>(() => RollAsync(gameId, player2));
    Assert.Equal(400, ex.ResponseStatusCode);
  }
}
