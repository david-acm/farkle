using System.Text.Json;
using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness;
using Marten;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// #422 — every game snapshot a client can receive carries the stream version it was built from, so
/// the client can apply them monotonically whatever order they arrive in: the GET, each command
/// response (built in memory with GameState.Fold, so it must carry the post-append version: the
/// loaded version plus the events appended), and each SignalR broadcast. The HTTP paths are read
/// through the UI's own GameService adapter, so the version is proven to survive the Kiota client.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class SnapshotVersionShould(AppFixture fixture) : IntegrationTest(fixture)
{
  private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

  [Fact]
  public async Task StampTheStreamVersionOnTheGameSnapshot()
  {
    var (gameId, _, _) = await StartTwoPlayerGameAsync();

    var snapshot = await UiGameService.GetGameStateAsync(gameId);

    snapshot!.Version.Should().Be(await StreamVersionAsync(gameId)).And.BeGreaterThan(0);
  }

  [Fact]
  public async Task StampThePostAppendVersionOnTheLobbyResponses()
  {
    var gameId = await StartGameAsync();

    var joined = await UiGameService.JoinPlayerAsync(gameId, "David");
    joined.Version.Should().Be(await StreamVersionAsync(gameId));
    await UiGameService.JoinPlayerAsync(gameId, "Allison");

    var begun = await UiGameService.BeginGameAsync(gameId, joined.Id);
    begun.Version.Should().Be(await StreamVersionAsync(gameId));
  }

  // A winning pass appends two events (TurnPassed + GameWon), so a response that carried only the
  // loaded version + 1 — or the loaded version itself — would be caught here.
  [Fact]
  public async Task StampThePostAppendVersionOnACommandThatAppendsSeveralEvents()
  {
    var (gameId, player1, _) = await StartGameOnePassFromAWinAsync();
    var before = await StreamVersionAsync(gameId);

    var pass = await UiGameService.PassTurnAsync(gameId, player1);

    var after = await StreamVersionAsync(gameId);
    after.Should().BeGreaterThan(before + 1, "the winning pass appends more than one event");
    pass.Version.Should().Be(after);
  }

  [Fact]
  public async Task StampThePostAppendVersionOnTheRollResponse()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();

    var (_, body) = await PostForBodyAsync($"/api/games/{gameId}/players/{player1}/rolls");

    JsonSerializer.Deserialize<RollDiceResponse>(body, JsonSerializerOptions.Web)!.Version
      .Should().Be(await StreamVersionAsync(gameId));
  }

  [Fact]
  public async Task StampTheCommittedVersionOnTheBroadcast()
  {
    var (gameId, player1, _) = await StartTwoPlayerGameAsync();
    await using var listener = await ListenAsync(gameId);

    await TrackAsync(() => RollAsync(gameId, player1));
    var rolled = await listener.DiceRolled.Task.WaitAsync(Patience);
    rolled.Version.Should().Be(await StreamVersionAsync(gameId));

    var tracked = await TrackAsync(() => PassAsync(gameId, player1));
    tracked.Executed.SingleMessage<GameNotifications.TurnChanged>().GameId.Should().Be(gameId);
    var turned = await listener.TurnChanged.Task.WaitAsync(Patience);
    turned.Version.Should().Be(await StreamVersionAsync(gameId)).And.BeGreaterThan(rolled.Version);
  }

  private async Task<long> StreamVersionAsync(int gameId)
  {
    await using var session = Host.Services.GetRequiredService<IDocumentStore>().QuerySession();
    return (await session.Events.FetchStreamStateAsync($"game-{gameId}"))!.Version;
  }

  private async Task<Listener> ListenAsync(int gameId)
  {
    var connection = new HubConnectionBuilder()
      .WithUrl(new Uri(Host.Server.BaseAddress, "/hubs/game"), o =>
      {
        o.HttpMessageHandlerFactory = _ => Host.Server.CreateHandler();
        o.Transports = HttpTransportType.LongPolling; // the in-memory TestServer has no WebSockets
      })
      .Build();
    var listener = new Listener(connection);
    connection.On<GameStateResponse, string?>("DiceRolled", (payload, _) => listener.DiceRolled.TrySetResult(payload));
    connection.On<PassTurnResponse, string?>("TurnChanged", (payload, _) => listener.TurnChanged.TrySetResult(payload));
    await connection.StartAsync();
    await connection.InvokeAsync("JoinGame", gameId);
    return listener;
  }

  private sealed class Listener(HubConnection connection) : IAsyncDisposable
  {
    public TaskCompletionSource<GameStateResponse> DiceRolled { get; } =
      new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource<PassTurnResponse> TurnChanged { get; } =
      new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ValueTask DisposeAsync() => connection.DisposeAsync();
  }
}
