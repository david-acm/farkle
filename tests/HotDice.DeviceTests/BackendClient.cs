using System.Net.Http.Json;
using System.Text.Json;

namespace HotDice.DeviceTests;

/// <summary>
/// A tiny HTTP client that acts as a SECOND player from outside the device, hitting the same
/// backend the app talks to. Joining a game this way makes the device observe a real
/// SignalR-pushed <c>LobbyChanged</c> update with no on-device interaction — that is the
/// "one SignalR-pushed update observed" acceptance criterion, exercised on a single device.
/// </summary>
internal sealed class BackendClient(Uri backendUri) : IDisposable
{
    private readonly HttpClient _http = new() { BaseAddress = backendUri };

    public async Task JoinAsync(int gameId, string playerName)
    {
        // Matches JoinPlayerRequest(int GameId, string PlayerName); game endpoints are anonymous
        // unless Auth:RequireAuthorization is on (the device gate backend runs with it off).
        using var response = await _http.PostAsJsonAsync(
            $"api/games/{gameId}/players",
            new { gameId, playerName });
        response.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// The current roll, in tray order (<c>GameStateResponse.TableCenter</c>, die faces 1–6). Read
    /// from the backend because die faces are not in the DOM — see <see cref="ScoringPick"/>.
    /// </summary>
    public async Task<IReadOnlyList<int>> TableCenterAsync(int gameId)
    {
        using var doc = JsonDocument.Parse(await _http.GetStringAsync($"api/games/{gameId}"));
        var table = doc.RootElement.EnumerateObject()
            .First(p => p.Name.Equals("tableCenter", StringComparison.OrdinalIgnoreCase)).Value;
        return table.EnumerateArray().Select(d => d.GetInt32()).ToArray();
    }

    public void Dispose() => _http.Dispose();
}
