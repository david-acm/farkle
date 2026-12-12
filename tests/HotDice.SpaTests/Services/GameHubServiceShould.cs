using Moq;
using HotDice.Ui.Services;

namespace HotDice.SpaTests.Services;

// The realtime client is otherwise only exercised end to end (browser + real hub). This pins the one
// thing a unit test can: wiring the broadcast listeners (#392 added "PlayerAbandoned") does not
// itself fail, and a hub that cannot be reached surfaces as an error instead of a silent no-op.
public class GameHubServiceShould
{
  [Fact]
  public async Task SurfaceAnUnreachableHubAsync()
  {
    // Port 1 on loopback: nothing listens there, so the negotiate request is refused at once.
    using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:1/") };
    await using var sut = new GameHubService(http, Mock.Of<IUiTelemetry>(), TimeProvider.System);
    sut.OnPlayerAbandoned += (_, _) => { };

    var act = () => sut.ConnectAsync(gameId: 7, playerId: 2);

    await act.Should().ThrowAsync<HttpRequestException>();
    sut.IsConnected.Should().BeFalse();
  }
}
