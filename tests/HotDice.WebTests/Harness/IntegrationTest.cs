using System.Net.Http.Headers;
using System.Text;
using Alba;
using HotDice.ApiClient;
using HotDice.ApiClient.Models;
using HotDice.Domain.GameAggregate;
using HotDice.SharedKernel.Scoring;
using HotDice.SharedKernel.Turns;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Wolverine;
using Wolverine.Tracking;

namespace HotDice.WebTests.Harness;

// Base class for the per-slice Alba integration tests. Drives requests through the generated Kiota
// HotDiceApiClient (so the shared client stays covered at runtime — the layer that caught the #303
// mapping bugs) pointed at the shared IAlbaHost's in-memory TestServer, exactly as the old
// WebApplicationFactory tests did. Alba adds two things on top: the shared host, and TrackedSession
// waits for the broadcast cascade (Executed<T>() below) instead of Task.Delay.
public abstract class IntegrationTest : IAsyncLifetime
{
  protected AppFixture Fixture { get; }
  protected IAlbaHost Host => Fixture.Host;
  protected HotDiceApiClient Client { get; }

  // The UI's own adapter over the same Kiota client — what the WASM/MAUI game screen actually calls.
  protected HotDice.Ui.Services.GameService UiGameService =>
    new(Client, Microsoft.Extensions.Logging.Abstractions.NullLogger<HotDice.Ui.Services.GameService>.Instance);

  private readonly HttpClient _http;
  private readonly HttpClientRequestAdapter _adapter;

  protected IntegrationTest(AppFixture fixture)
  {
    Fixture = fixture;
    _http = new HttpClient(new EmptyBodyJsonHandler(fixture.Host.Server.CreateHandler()))
    {
      BaseAddress = fixture.Host.Server.BaseAddress,
    };
    _adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: _http);
    _adapter.BaseUrl = _http.BaseAddress?.ToString().TrimEnd('/') ?? string.Empty;
    Client = new HotDiceApiClient(_adapter);
  }

  // Reset Marten data for isolation, then register + log in so the client carries a bearer token for
  // the authorized game endpoints. Identity users accumulate (each test uses a fresh Guid email) —
  // ResetAllData only clears Marten, which is what the assertions read.
  public async Task InitializeAsync()
  {
    await Fixture.ResetAsync();
    await AuthenticateAsync();
  }

  public Task DisposeAsync()
  {
    _adapter.Dispose();
    _http.Dispose();
    return Task.CompletedTask;
  }

  private async Task AuthenticateAsync()
  {
    var email = $"it-{Guid.NewGuid():N}@farkle.dev";
    const string password = "Test@123!";

    await Client.Api.Auth.Register.PostAsync(new RegisterRequest { Email = email, Password = password });
    var login = await Client.Api.Auth.Login.PostAsync(new LoginRequest { Email = email, Password = password });

    _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
  }

  // Runs the given request against the host and waits — deterministically, no sleep — for every
  // Wolverine message it cascades (the post-commit broadcast notifications) to finish processing,
  // then returns the tracked session so the test can assert which notification fired.
  protected Task<ITrackedSession> TrackAsync(Func<Task> request) =>
    Host.ExecuteAndWaitAsync(request);

  // Fires a raw authorized POST (empty JSON body, like the WASM client) and returns just the status
  // code — the Kiota client throws on non-2xx, which is awkward when a test wants to inspect the code
  // (e.g. asserting a concurrency race never surfaces 412/500).
  protected async Task<System.Net.HttpStatusCode> PostStatusAsync(string relativeUrl)
  {
    using var response = await _http.PostAsync(relativeUrl, content: null);
    return response.StatusCode;
  }

  // Fires a raw authorized POST (empty body) and returns the status code together with the raw
  // response body — for asserting the ProblemDetails a rejected command carries, which the Kiota
  // client collapses into a bare ApiException.
  protected async Task<(System.Net.HttpStatusCode Status, string Body)> PostForBodyAsync(string relativeUrl)
  {
    using var response = await _http.PostAsync(relativeUrl, content: null);
    return (response.StatusCode, await response.Content.ReadAsStringAsync());
  }

  // Fires a raw authorized POST with a caller-supplied JSON body — used to send input the strongly
  // typed Kiota models can't express (e.g. an out-of-range die) so a test can assert the input
  // validation status (400 ValidationProblem) rather than a 500 from the domain mapping.
  protected async Task<System.Net.HttpStatusCode> PostJsonAsync(string relativeUrl, string json)
  {
    using var content = new StringContent(json, Encoding.UTF8, "application/json");
    using var response = await _http.PostAsync(relativeUrl, content);
    return response.StatusCode;
  }

  // Drops the client's bearer token for the duration of the action (to assert the 401 path).
  protected async Task AsAnonymous(Func<Task> action)
  {
    var saved = _http.DefaultRequestHeaders.Authorization;
    _http.DefaultRequestHeaders.Authorization = null;
    try { await action(); }
    finally { _http.DefaultRequestHeaders.Authorization = saved; }
  }

  // --- Shared game-driving helpers (Kiota) so each slice test sets up just enough state. ---

  protected async Task<int> StartGameAsync() =>
    (await Client.Api.Games.PostAsync())?.Id ?? 0;

  protected async Task<int> JoinAsync(int gameId, string playerName) =>
    (await Client.Api.Games[gameId].Players.PostAsync(new JoinPlayerRequest { PlayerName = playerName }))?.Id ?? 0;

  protected Task<LobbyStateResponse?> BeginAsync(int gameId, int hostId = 1) =>
    Client.Api.Games[gameId].Start.PostAsync(new BeginGameRequest { PlayerId = hostId });

  protected Task<RollDiceResponse?> RollAsync(int gameId, int playerId) =>
    Client.Api.Games[gameId].Players[playerId].Rolls.PostAsync();

  protected Task<KeepDiceResponse?> KeepAsync(int gameId, int playerId, IEnumerable<int> dice) =>
    Client.Api.Games[gameId].Players[playerId].Keeps.PostAsync(
      new KeepDiceRequest { DiceValues = dice.Select(v => (int?)v).ToList() });

  protected Task<SetAsideResponse?> SetAsideAsync(int gameId, int playerId, int die) =>
    Client.Api.Games[gameId].Players[playerId].Setasides.PostAsync(new SetDiceAsideRequest { DieValue = die });

  protected Task<PassTurnResponse?> PassAsync(int gameId, int playerId) =>
    Client.Api.Games[gameId].Players[playerId].Turns.PostAsync();

  // Appends events straight to a game's stream — arrangement only, for states the random dice can't
  // reach deterministically through the API (e.g. a turn score high enough to win on the next pass).
  // Appended through FetchForWriting, as every command appends (Wolverine's [WriteAggregate]), so the
  // Inline snapshot is stamped with the stream version it reaches (#422); a bare Events.Append
  // leaves the stored snapshot's Version at 0.
  protected async Task AppendToGameAsync(int gameId, params object[] events)
  {
    await using var session = Host.Services.GetRequiredService<IDocumentStore>().LightweightSession();
    var stream = await session.Events.FetchForWriting<GameState>($"game-{gameId}");
    stream.AppendMany(events);
    await session.SaveChangesAsync();
  }

  // Puts player 1 of a fresh two-player game one pass away from winning: an arranged keep sets their
  // turn score straight to the winning threshold (PassTurnDecider.WinningScore = 5,000) — the dice
  // in it are filler, not a scoring roll.
  protected async Task<(int gameId, int player1, int player2)> StartGameOnePassFromAWinAsync()
  {
    var (gameId, player1, player2) = await StartTwoPlayerGameAsync();
    await AppendToGameAsync(gameId,
      new GameEvents.V2.DiceKept(player1, [1, 1, 1, 1, 1], [2], 5_000, GameStage.Keeping));
    return (gameId, player1, player2);
  }

  protected Task<PlayerAbandonedResponse?> AbandonAsync(int gameId, int playerId) =>
    Client.Api.Games[gameId].Players[playerId].Abandon.PostAsync();

  // Starts a two-player game with player 1 in turn, ready to roll.
  protected async Task<(int gameId, int player1, int player2)> StartTwoPlayerGameAsync()
  {
    var gameId  = await StartGameAsync();
    var player1 = await JoinAsync(gameId, "David");
    var player2 = await JoinAsync(gameId, "Allison");
    await BeginAsync(gameId);
    return (gameId, player1, player2);
  }

  // Starts a two-player game and rolls once, retrying until the roll has a scoring trick, then returns
  // the dice the greedy MachinePlayer would keep (the highest-scoring trick).
  protected async Task<(int gameId, int player1, IReadOnlyList<int> bestKeep)> StartGameAndRollBestKeepAsync()
  {
    for (var attempt = 0; attempt < 10; attempt++)
    {
      var (gameId, player1, _) = await StartTwoPlayerGameAsync();

      var roll = await RollAsync(gameId, player1);
      var dice = (roll!.DiceValues ?? []).Select(v => v ?? 0).ToList();
      var bestKeep = MachinePlayer.ChooseBestKeep(dice);
      if (bestKeep.Count > 0) return (gameId, player1, bestKeep);

      await Fixture.ResetAsync(); // clear the HotDice attempt's streams before retrying
    }

    throw new InvalidOperationException("No scoring trick was rolled after 10 attempts.");
  }
}

// Kiota issues body-less POSTs (StartGame, Rolls, Turns) with no Content-Type; inject an empty JSON
// body so the server binds them, mirroring the WASM production client's EmptyBodyJsonHandler.
internal sealed class EmptyBodyJsonHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
  {
    if (request.Method == HttpMethod.Post && request.Content == null)
      request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
    return base.SendAsync(request, ct);
  }
}
