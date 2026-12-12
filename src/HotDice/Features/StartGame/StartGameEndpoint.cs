using HotDice.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Http;
using static HotDice.Contracts.HttpResponses;

namespace HotDice.Features.StartGame;

// StartGame slice endpoint (#303). Creates a new game — the only slice with no existing aggregate to
// load, so it delegates to IGameCreator (which allocates a unique id and StartStreams the game with a
// collision retry). No broadcast: nobody is in the game yet. It cascades GameCreated only so the
// creation reaches the domain-event telemetry (#242); the stream is already committed by then, and
// StartGameDecider's one GameStarted event is version 1 of the new stream.
public static class StartGameEndpoint
{
  [WolverinePost("/api/games")]
  public static async Task<(Ok<StartGameResponse>, GameNotifications.GameCreated)> Post(IGameCreator creator, CancellationToken ct)
  {
    var id = await creator.CreateGameAsync(ct);
    return (TypedResults.Ok(new StartGameResponse(id, Version: 1)),
      new GameNotifications.GameCreated(id) { FirstVersion = 1, LastVersion = 1 });
  }
}
