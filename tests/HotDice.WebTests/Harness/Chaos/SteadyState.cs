using System.Net;
using FluentAssertions;
using HotDice.SharedKernel.Turns;
using HotDice.Ui.Features;
using Marten;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 — the part of the game every player shares and only the server decides: phase, whose turn,
/// the turn ordinal, the scoreboard, the winner, and the stream version it was built from. The
/// in-turn player's dice, selection and turn score are local and deliberately left out (#422).
/// </summary>
public sealed record SharedView(string Phase, int CurrentPlayerId, int TurnNumber, string Scoreboard, string? Winner, long Version)
{
  public static SharedView Of(GameState s) => new(
    s.IsInLobby ? "lobby" : "play",
    s.CurrentPlayerId,
    s.TurnNumber,
    Standings(s.Scoreboard.Select(p => (p.PlayerId, p.Name, p.Score))),
    s.WinnerName,
    s.AppliedVersion);

  public static SharedView Of(GameStateResponse s) => new(
    s.Stage == nameof(GameStage.WaitingForPlayers) ? "lobby" : "play",
    s.CurrentPlayerId,
    s.TurnNumber,
    Standings(s.Scoreboard.Select(p => (p.PlayerId, p.Name, p.Score))),
    s.Winner?.Name,
    s.Version);

  private static string Standings(IEnumerable<(int Id, string Name, int Score)> scoreboard) =>
    string.Join(", ", scoreboard.OrderBy(p => p.Id).Select(p => $"{p.Id}:{p.Name}:{p.Score}"));
}

/// <summary>
/// #424 — the steady-state hypothesis of every chaos experiment, as reusable assertions: convergence,
/// no stuck turn, exactly-once moves, no leaked 5xx and a monotonic view. An experiment injects its
/// fault, clears it (in <c>finally</c>), then asserts these.
/// </summary>
public static class SteadyState
{
  /// <summary>N for the in-process harness: how long after the fault clears the players may take to converge.</summary>
  public static readonly TimeSpan ConvergenceWindow = TimeSpan.FromSeconds(5);

  /// <summary>
  /// Convergence: within <see cref="ConvergenceWindow"/> every player's store shows the server
  /// snapshot (GET /api/games/{id}). Waits on the players' own dispatches, never on a fixed sleep;
  /// the server is quiescent by now, so only a client can still move.
  /// </summary>
  public static async Task ConvergeAsync(Func<Task<GameStateResponse>> readServer, params ChaosPlayer[] players)
  {
    using var window = new CancellationTokenSource(ConvergenceWindow);
    var server = SharedView.Of(await readServer());
    while (true)
    {
      // Signals first, then the check: a change landing in between still wakes this wait.
      var anyChange = Task.WhenAny(players.Select(p => p.NextChangeAsync(window.Token)).ToList());
      var diverged = players.Where(p => p.View != server).ToList();
      if (diverged.Count == 0) return;

      try
      {
        await (await anyChange);
      }
      catch (OperationCanceledException)
      {
        diverged = players.Where(p => p.View != server).ToList();
        if (diverged.Count == 0) return;
        diverged.ToDictionary(p => p.Name, p => p.View).Should().BeEmpty(
          $"every player converges on the server snapshot {server} within {ConvergenceWindow.TotalSeconds:0}s of the fault clearing");
      }
    }
  }

  /// <summary>
  /// No stuck turn: unless the game is over, the player whose turn it is has a legal action in their
  /// own store (TurnActionPolicy), offers a roll exactly when the server would accept one, and has
  /// dice to keep when the server is waiting for a keep; and every player agrees whose turn it is.
  /// </summary>
  public static void NoStuckTurn(GameStateResponse server, params ChaosPlayer[] players)
  {
    players.Should().OnlyContain(p => p.State.CurrentPlayerId == server.CurrentPlayerId,
      "every player sees whose turn it is");
    if (server.Winner is not null || server.Stage == nameof(GameStage.WaitingForPlayers)) return;

    var inTurn = players.SingleOrDefault(p => p.PlayerId == server.CurrentPlayerId);
    if (inTurn is null) return; // the in-turn seat has no client in this experiment
    (inTurn.State.CanRoll || inTurn.State.CanKeep || inTurn.State.CanPass).Should().BeTrue(
      $"{inTurn.Name} is in turn and must have a legal action");
    var serverRolls = server.Stage == nameof(GameStage.Rolling);
    inTurn.State.CanRoll.Should().Be(serverRolls,
      $"{inTurn.Name}'s Roll button must match the server, which is in {server.Stage}");
    if (server.Stage == nameof(GameStage.Keeping))
      inTurn.State.DiceInPlay.Count(d => !d.IsSelected).Should().BeGreaterThan(0,
        $"{inTurn.Name} must have the rolled dice to keep");
  }

  /// <summary>Monotonic view: within one page mount no player's applied version ever went backwards.</summary>
  public static void Monotonic(params ChaosPlayer[] players)
  {
    foreach (var player in players)
      foreach (var session in player.AppliedVersions.GroupBy(v => v.Session))
        session.Select(v => v.Version).Should().BeInAscendingOrder(
          $"{player.Name}'s view must never move back to an older snapshot (mount {session.Key}); dispatches: {string.Join(", ", player.DispatchLog)}");
  }

  /// <summary>No leaked 5xx: a game POST returns a 2xx or a 400 ProblemDetails, never a server error.</summary>
  public static void NoServerErrors(IEnumerable<HttpStatusCode> statuses) =>
    statuses.Should().OnlyContain(s => (int)s < 500, "a game command never leaks a 5xx");

  /// <summary>The event types in a game's stream, in order: the exactly-once ledger.</summary>
  public static async Task<IReadOnlyList<string>> StreamAsync(IDocumentStore store, int gameId)
  {
    await using var session = store.QuerySession();
    var events = await session.Events.FetchStreamAsync($"game-{gameId}");
    return events.Select(e => e.EventType.Name).ToList();
  }
}
