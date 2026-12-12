using Microsoft.AspNetCore.SignalR;

namespace HotDice.Realtime;

public class GameHub(TimeProvider clock) : Hub
{
    public Task JoinGame(int gameId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"game-{gameId}");

    public Task LeaveGame(int gameId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"game-{gameId}");

    // #242 — the server's clock (Unix ms), so a client can estimate its offset from the server NTP-style
    // and correct broadcast latency for clock skew. Carries nothing about the game or the player.
    public long ServerTime() => clock.GetUtcNow().ToUnixTimeMilliseconds();
}
