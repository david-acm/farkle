using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Kiota.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;
using static HotDice.SpaTests.Services.MockHttpClientBUnitHelpers;

namespace HotDice.SpaTests.Services;

// #392 — the client adapter for POST /api/games/{gameId}/players/{playerId}/abandon.
public class AbandonGameShould
{
  private const string Url = "http://localhost/api/games/7/players/2/abandon";

  private static GameService Sut(MockHttpMessageHandler mock) =>
    new(mock.ToHotDiceApiClient(), Mock.Of<ILogger<GameService>>());

  [Fact]
  public async Task PostToTheAbandonEndpointAsync()
  {
    var mock = GetMockHttpClient();
    mock.Expect(HttpMethod.Post, Url)
      .RespondJson(new PlayerAbandonedResponse(7, 2, "Bob", "Rolling", 1, [new PlayerScore(1, "Alice", 0)], null));

    await Sut(mock).AbandonGameAsync(7, 2);

    mock.VerifyNoOutstandingExpectation();
  }

  [Fact]
  public async Task TreatARejectedAbandonAsAlreadyGoneAsync()
  {
    // 400 = the server says this player is not an active player of a game in play (already
    // abandoned, or the game just finished). There is nothing left to abandon, so leaving locally
    // is the correct outcome rather than an error the player cannot act on.
    var mock = GetMockHttpClient();
    mock.Expect(HttpMethod.Post, Url).Respond(HttpStatusCode.BadRequest);

    var act = () => Sut(mock).AbandonGameAsync(7, 2);

    await act.Should().NotThrowAsync();
    mock.VerifyNoOutstandingExpectation();
  }

  [Fact]
  public async Task SurfaceAServerFailureAsync()
  {
    var mock = GetMockHttpClient();
    mock.When(HttpMethod.Post, Url).Respond(HttpStatusCode.InternalServerError);

    var act = () => Sut(mock).AbandonGameAsync(7, 2);

    (await act.Should().ThrowAsync<ApiException>()).Which.ResponseStatusCode.Should().Be(500);
  }
}
