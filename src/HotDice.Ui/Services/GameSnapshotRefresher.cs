using BlazorState;
using MediatR;
using HotDice.Client.Lifecycle;
using HotDice.Ui.Features;

namespace HotDice.Ui.Services;

/// <summary>
/// Re-fetches the game for <see cref="GameSessionLifecycle"/> (after a resume or an automatic
/// reconnect) through the same <see cref="GameState.RestoreGameState"/> path every other restore
/// takes, so it is serialized and applied only if newer (#422).
/// </summary>
public sealed class GameSnapshotRefresher(ISender sender, IStore store) : IGameSnapshotRefresher
{
  /// <summary>
  /// Runs the refresh where the store may be changed. SignalR raises an automatic reconnect off the
  /// renderer's thread, so the page that owns the session sets this to its <c>InvokeAsync</c>.
  /// </summary>
  public Func<Func<Task>, Task> Dispatch { get; set; } = work => work();

  public Task RefreshAsync(int gameId, CancellationToken ct = default) =>
    Dispatch(async () =>
    {
      var state = store.GetState<GameState>();
      // The player left (or opened another game) since the session started: nothing to refresh.
      if (!state.HasJoined || state.GameId.Value != gameId) return;
      await sender.Send(new GameState.RestoreGameState.Action(
        state.PlayerId.Value, state.PlayerName.Value, IsResync: true), ct);
    });
}
