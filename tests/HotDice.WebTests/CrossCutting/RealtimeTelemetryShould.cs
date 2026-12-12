using System.Collections.Concurrent;
using FluentAssertions;
using System.Globalization;
using HotDice.Ui.Services;
using HotDice.WebTests.Harness;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// #242 — the real-time signals the shared client emits, proven against the real hub: the client
/// (the same GameHubService the web app and the mobile shell run) connects to the test host over
/// SignalR, a command broadcasts, and the client records the broadcast with a skew-corrected transit
/// time, plus connect / disconnect health with durations. Telemetry goes to a recording fake; nothing
/// here touches Application Insights.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class RealtimeTelemetryShould(AppFixture fixture) : IntegrationTest(fixture)
{
  private readonly RecordingTelemetry _telemetry = new();

  private GameHubService ConnectClient() =>
    new(new HttpClient { BaseAddress = Host.Server.BaseAddress }, _telemetry, TimeProvider.System)
    {
      ConfigureConnection = o =>
      {
        o.HttpMessageHandlerFactory = _ => Host.Server.CreateHandler();
        o.Transports = HttpTransportType.LongPolling; // the in-memory TestServer has no WebSockets
      },
    };

  [Fact]
  public async Task RecordEachBroadcastWithItsTransitTimeAndOriginatingCommand()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();
    await using var spectator = ConnectClient();
    await spectator.ConnectAsync(gameId, player2);

    await RollAsync(gameId, player1);

    var received = await _telemetry.WaitForAsync("Realtime.BroadcastReceived");
    received["messageType"].Should().Be("DiceRolled");
    received["GameId"].Should().Be(gameId.ToString(CultureInfo.InvariantCulture));
    received["PlayerId"].Should().Be(player2.ToString(CultureInfo.InvariantCulture));
    // The clock was synced on connect, so the transit is measured, with its uncertainty alongside.
    long.Parse(received["transitMs"]!, CultureInfo.InvariantCulture).Should().BeGreaterThanOrEqualTo(0);
    long.Parse(received["clockRttMs"]!, CultureInfo.InvariantCulture).Should().BeGreaterThanOrEqualTo(0);
    received.Should().ContainKey("clockOffsetMs");
  }

  [Fact]
  public async Task MeasureTheAbandonBroadcastLikeEveryOther()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();
    await using var spectator = ConnectClient();
    await spectator.ConnectAsync(gameId, player1);

    await AbandonAsync(gameId, player2);

    var received = await _telemetry.WaitForAsync("Realtime.BroadcastReceived");
    received["messageType"].Should().Be("PlayerAbandoned");
    received["transitMs"].Should().NotBeNull("the abandon broadcast carries the server send time too");
  }

  [Fact]
  public async Task RecordConnectAndACleanDisconnectWithTheConnectionsDuration()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await using var client = ConnectClient();

    await client.ConnectAsync(gameId, player1);
    await client.DisconnectAsync();

    (await _telemetry.WaitForAsync("Realtime.Connected"))["PlayerId"]
      .Should().Be(player1.ToString(CultureInfo.InvariantCulture));
    var closed = await _telemetry.WaitForAsync("Realtime.Disconnected");
    closed["detail"].Should().Be("clean");
    long.Parse(closed["durationMs"]!, CultureInfo.InvariantCulture).Should().BeGreaterThanOrEqualTo(0);
  }

  [Fact]
  public async Task StillDeliverBroadcastsToAClientBuiltBeforeTheSendTimeExisted()
  {
    // A web tab left open across a deploy (or an installed app) binds the payload and the trace id
    // only. The send time must travel in a way such a client ignores, or SignalR drops the message.
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await using var old = new HubConnectionBuilder()
      .WithUrl(new Uri(Host.Server.BaseAddress, "/hubs/game"), o =>
      {
        o.HttpMessageHandlerFactory = _ => Host.Server.CreateHandler();
        o.Transports = HttpTransportType.LongPolling;
      })
      .Build();
    var received = new TaskCompletionSource<HotDice.Contracts.HttpResponses.GameStateResponse>();
    old.On<HotDice.Contracts.HttpResponses.GameStateResponse, string?>("DiceRolled",
      (payload, _) => received.TrySetResult(payload));
    await old.StartAsync();
    await old.InvokeAsync("JoinGame", gameId);

    await RollAsync(gameId, player1);

    var payload = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
    payload.GameId.Should().Be(gameId);
    payload.TableCenter.Should().HaveCount(6);
  }

  private sealed class RecordingTelemetry : IUiTelemetry
  {
    private readonly ConcurrentQueue<(string Name, IReadOnlyDictionary<string, string?> Props)> _events = new();

    public Task TrackIntentAsync(string name, IReadOnlyDictionary<string, string?> properties)
    {
      _events.Enqueue((name, properties));
      return Task.CompletedTask;
    }

    public Task StartOperationAsync(string commandName) => Task.CompletedTask;

    // The broadcast arrives on the SignalR receive loop, after the command's HTTP call returned —
    // poll for it (bounded) rather than sleep a fixed time.
    public async Task<IReadOnlyDictionary<string, string?>> WaitForAsync(string name)
    {
      using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
      while (true)
      {
        var match = _events.FirstOrDefault(e => e.Name == name);
        if (match.Props is not null) return match.Props;
        await Task.Delay(20, timeout.Token);
      }
    }
  }
}
