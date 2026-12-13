using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Alba;
using FluentAssertions;
using HotDice.WebTests.Harness;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Runtime;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// #438 — a live update whose command has committed must survive the process stopping before its push
/// (a deploy, a revision swap, a crash). The first host commits a pass but its TurnChanged push is held
/// until that host stops; a second host on the same database must then deliver it.
/// </summary>
/// <remarks>
/// Uses throwaway hosts (the shared fixture's Postgres, in their own Marten schema) because the test
/// stops a host, which the shared collection host must never do.
/// </remarks>
[Collection(IntegrationCollection.Name)]
public class NotificationDurabilityShould(AppFixture fixture)
{
  private const string Schema = "farkle_it_restart";
  private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

  [Fact]
  public async Task DeliverACommittedTurnChangeAfterTheHostRestarts()
  {
    var before = new BroadcastFaults();
    var first = await StartAsync(before);
    int gameId;
    try
    {
      await ClearAsync(first);
      using var api = await ApiAsync(first);
      gameId = await api.StartTwoPlayerGameAndRollAsync();
      var held = before.Hold(gameId, "TurnChanged");

      await api.PostAsync($"/api/games/{gameId}/players/1/turns");
      await held.WaitAsync(Patience);
    }
    finally
    {
      await HotDiceTestHost.StopTolerantlyAsync(first); // the push never went out from this host
    }
    before.SentTo(gameId).Should().NotContain("TurnChanged", "the first host stopped before the push");

    var after = new BroadcastFaults();
    var second = await StartAsync(after);
    try
    {
      var deadline = DateTime.UtcNow + Patience;
      while (!after.SentTo(gameId).Contains("TurnChanged") && DateTime.UtcNow < deadline)
        await Task.Delay(50);

      after.SentTo(gameId).Should().Contain("TurnChanged", "the restarted host delivers the committed update");
    }
    finally
    {
      await HotDiceTestHost.StopTolerantlyAsync(second);
    }
  }

  // Short durability timings so the new host recovers the first host's envelopes within seconds rather
  // than after Wolverine's production defaults (tens of seconds, a minute or more after a crash).
  private Task<IAlbaHost> StartAsync(BroadcastFaults faults) =>
    HotDiceTestHost.StartAsync(fixture.ConnectionString, Schema, services =>
    {
      BroadcastFaults.Decorate(services, faults);
      services.ConfigureWolverine(o =>
      {
        var quick = TimeSpan.FromMilliseconds(250);
        o.Durability.FirstHealthCheckExecution = TimeSpan.Zero;
        o.Durability.HealthCheckPollingTime = quick;
        o.Durability.CheckAssignmentPeriod = quick;
        o.Durability.ScheduledJobFirstExecution = TimeSpan.Zero;
        o.Durability.ScheduledJobPollingTime = quick;
        o.Durability.FirstNodeReassignmentExecution = TimeSpan.Zero;
        o.Durability.NodeReassignmentPollingTime = quick;
        // A stop does not always release the node's claim on its inbox (the row stays owned, as after a
        // crash); the next host then recovers it once it judges that node stale.
        o.Durability.StaleNodeTimeout = TimeSpan.FromSeconds(2);
      });
    });

  // A previous run's streams and envelopes would otherwise leak into this one.
  private static async Task ClearAsync(IAlbaHost host)
  {
    await host.Services.GetRequiredService<IDocumentStore>().Advanced.ResetAllData(CancellationToken.None);
    await host.Services.GetRequiredService<IWolverineRuntime>().Storage.Admin.ClearAllAsync();
  }

  private static async Task<Api> ApiAsync(IAlbaHost host)
  {
    var http = new HttpClient(host.Server.CreateHandler()) { BaseAddress = host.Server.BaseAddress };
    var credentials = new { email = $"it-{Guid.NewGuid():N}@farkle.dev", password = "Test@123!" };
    (await http.PostAsJsonAsync("/api/auth/register", credentials)).EnsureSuccessStatusCode();
    var login = await (await http.PostAsJsonAsync("/api/auth/login", credentials)).Content.ReadFromJsonAsync<JsonElement>();
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("token").GetString());
    return new Api(http);
  }

  private sealed class Api(HttpClient http) : IDisposable
  {
    public async Task<int> StartTwoPlayerGameAndRollAsync()
    {
      var game = await (await PostAsync("/api/games")).Content.ReadFromJsonAsync<JsonElement>();
      var gameId = game.GetProperty("id").GetInt32();
      await PostAsync($"/api/games/{gameId}/players", new { playerName = "Alice" });
      await PostAsync($"/api/games/{gameId}/players", new { playerName = "Bob" });
      await PostAsync($"/api/games/{gameId}/start", new { playerId = 1 });
      await PostAsync($"/api/games/{gameId}/players/1/rolls");
      return gameId;
    }

    public async Task<HttpResponseMessage> PostAsync(string url, object? body = null)
    {
      var response = await http.PostAsync(url, JsonContent.Create(body ?? new { }));
      response.EnsureSuccessStatusCode();
      return response;
    }

    public void Dispose() => http.Dispose();
  }
}
