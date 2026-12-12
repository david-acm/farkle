using Microsoft.Extensions.Logging;
using Moq;
using RichardSzalay.MockHttp;
using HotDice.Ui.Services;
using static HotDice.Contracts.HttpResponses;
using static HotDice.SpaTests.Services.MockHttpClientBUnitHelpers;

namespace HotDice.SpaTests.Services;

// #391 — the client adapter over GET /api/games/history.
public class GetGameHistoryShould
{
  private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

  [Fact]
  public async Task MapAPageOfFinishedGamesFromTheApiAsync()
  {
    // Given
    var mock = GetMockHttpClient();
    mock.Expect(HttpMethod.Get, "http://localhost/api/games/history")
      .WithQueryString("page=2&pageSize=10&player=Alice")
      .RespondJson(new GameHistoryResponse(2, 10, 11,
      [
        new GameHistoryEntry(123456, Start, Start.AddMinutes(20),
          [new PlayerScore(1, "Alice", 5100, "#FFE600"), new PlayerScore(2, "Bob", 900, "#40C4FF")],
          WinnerPlayerId: 1, TopScore: 5100),
      ]));
    var sut = new GameService(mock.ToHotDiceApiClient(), Mock.Of<ILogger<GameService>>());

    // When
    var result = await sut.GetGameHistoryAsync(page: 2, pageSize: 10, player: "Alice");

    // Then
    result.Page.Should().Be(2);
    result.PageSize.Should().Be(10);
    result.TotalCount.Should().Be(11);
    var game = result.Games.Should().ContainSingle().Subject;
    game.GameId.Should().Be(123456);
    game.StartedAt.Should().Be(Start);
    game.FinishedAt.Should().Be(Start.AddMinutes(20));
    game.WinnerPlayerId.Should().Be(1);
    game.TopScore.Should().Be(5100);
    game.Players.Should().Equal(
      new PlayerScore(1, "Alice", 5100, "#FFE600"), new PlayerScore(2, "Bob", 900, "#40C4FF"));
    mock.VerifyNoOutstandingExpectation();
  }

  [Fact]
  public async Task LeaveOutTheBlankPlayerFilterAsync()
  {
    // Given
    var mock = GetMockHttpClient();
    mock.Expect(HttpMethod.Get, "http://localhost/api/games/history")
      .WithExactQueryString("page=1&pageSize=20")
      .RespondJson(new GameHistoryResponse(1, 20, 0, []));
    var sut = new GameService(mock.ToHotDiceApiClient(), Mock.Of<ILogger<GameService>>());

    // When
    var result = await sut.GetGameHistoryAsync(page: 1, pageSize: 20, player: "  ");

    // Then
    result.Games.Should().BeEmpty();
    mock.VerifyNoOutstandingExpectation();
  }
}
