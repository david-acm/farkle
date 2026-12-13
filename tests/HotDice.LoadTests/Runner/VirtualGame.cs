using HotDice.ApiClient.Models;
using HotDice.LoadTests.Planning;
using NBomber.Contracts;
using NBomber.CSharp;

namespace HotDice.LoadTests.Runner;

/// <summary>
/// One scenario iteration = one whole game, the shape #423 describes: create, 2–4 players connect to
/// /hubs/game and join, the host begins, each player plays --turns turns (roll → set-aside → keep →
/// pass, now and then a put-back or a GET), and the players abandon until the game is over.
/// Needs Dice:Scripted=true on the target so every roll has a scoring die.
/// </summary>
internal static class VirtualGame
{
    private const double PutBackChance = 0.2;
    private const double ReadChance    = 0.2;

    public static async Task<IResponse> PlayAsync(LoadRun run, IScenarioContext ctx)
    {
        var api         = run.Api.Api.Games;
        var connections = new List<PlayerConnection>();
        try
        {
            var (created, start) = await ApiStep.Run(Steps.Create, ctx, ct => api.PostAsync(cancellationToken: ct));
            if (!created || start?.Id is not { } gameId) return Response.Fail(message: "create failed");
            run.Created(gameId);

            var seats   = ctx.Random.Next(run.Options.Players.Min, run.Options.Players.Max + 1);
            var players = new List<int>();
            for (var seat = 1; seat <= seats; seat++)
            {
                var hub = await Step.Run(Steps.HubConnect, ctx, async () =>
                {
                    connections.Add(await PlayerConnection.ConnectAsync(
                        run.Options.Target, gameId, run.Transit, run.Time, ctx.ScenarioCancellationToken));
                    return Response.Ok();
                });
                if (hub.IsError) return Response.Fail(message: "hub connect failed");

                var name = run.Options.PlayerName(seat);
                var (joined, join) = await ApiStep.Run(Steps.Join, ctx,
                    ct => api[gameId].Players.PostAsync(new JoinPlayerRequest { PlayerName = name }, cancellationToken: ct));
                if (!joined || join?.Id is not { } playerId) return Response.Fail(message: "join failed");
                players.Add(playerId);
                await run.Think(ctx);
            }

            var (begun, lobby) = await ApiStep.Run(Steps.Begin, ctx,
                ct => api[gameId].Start.PostAsync(new BeginGameRequest { PlayerId = players[0] }, cancellationToken: ct));
            if (!begun) return Response.Fail(message: "begin failed");
            var current = lobby?.CurrentPlayerId ?? players[0];

            for (var turn = 0; turn < run.Options.TurnsPerPlayer * players.Count; turn++)
            {
                var (ok, next, won) = await PlayTurnAsync(run, ctx, gameId, current);
                if (!ok) return Response.Fail(message: "turn failed");
                if (won) return Response.Ok();
                current = next;
            }

            return await AbandonAsync(run, ctx, gameId, players);
        }
        catch (OperationCanceledException) when (ctx.ScenarioCancellationToken.IsCancellationRequested)
        {
            return Response.Ok(); // The run ended mid-game.
        }
        finally
        {
            foreach (var connection in connections) await connection.DisposeAsync();
        }
    }

    private static async Task<(bool Ok, int Next, bool Won)> PlayTurnAsync(
        LoadRun run, IScenarioContext ctx, int gameId, int playerId)
    {
        var player = run.Api.Api.Games[gameId].Players[playerId];

        var (rolled, roll) = await ApiStep.Run(Steps.Roll, ctx, ct => player.Rolls.PostAsync(cancellationToken: ct));
        if (!rolled) return (false, 0, false);
        await run.Think(ctx);

        if (roll?.DiceValues?.FirstOrDefault(v => v is 1 or 5) is { } scoring)
        {
            if (ctx.Random.NextDouble() < PutBackChance)
            {
                if (!await SetAside(run, ctx, player, scoring)) return (false, 0, false);
                var (returned, _) = await ApiStep.Run(Steps.PutBack, ctx,
                    ct => player.Putbacks.PostAsync(new ReturnDiceRequest { DieValue = scoring }, cancellationToken: ct));
                if (!returned) return (false, 0, false);
                await run.Think(ctx);
            }

            if (!await SetAside(run, ctx, player, scoring)) return (false, 0, false);
            var (kept, _) = await ApiStep.Run(Steps.Keep, ctx,
                ct => player.Keeps.PostAsync(new KeepDiceRequest { DiceValues = [scoring] }, cancellationToken: ct));
            if (!kept) return (false, 0, false);
            await run.Think(ctx);
        }

        if (ctx.Random.NextDouble() < ReadChance)
        {
            var (read, _) = await ApiStep.Run(Steps.GetGame, ctx, ct => run.Api.Api.Games[gameId].GetAsync(cancellationToken: ct));
            if (!read) return (false, 0, false);
        }

        var (passed, pass) = await ApiStep.Run(Steps.Pass, ctx, ct => player.Turns.PostAsync(cancellationToken: ct));
        if (!passed) return (false, 0, false);
        await run.Think(ctx);
        return (true, pass?.CurrentPlayerId ?? playerId, pass?.Winner is not null);
    }

    private static async Task<bool> SetAside(
        LoadRun run, IScenarioContext ctx, ApiClient.Api.Games.Item.Players.Item.WithPlayerItemRequestBuilder player, int die)
    {
        var (ok, _) = await ApiStep.Run(Steps.SetAside, ctx,
            ct => player.Setasides.PostAsync(new SetDiceAsideRequest { DieValue = die }, cancellationToken: ct));
        if (ok) await run.Think(ctx);
        return ok;
    }

    // Players leave one by one until the game is over: the last two-player departure hands the win
    // to the opponent (#392), which also ends the game for the history read model.
    private static async Task<IResponse> AbandonAsync(LoadRun run, IScenarioContext ctx, int gameId, List<int> players)
    {
        foreach (var playerId in players)
        {
            var (ok, left) = await ApiStep.Run(Steps.Abandon, ctx,
                ct => run.Api.Api.Games[gameId].Players[playerId].Abandon.PostAsync(cancellationToken: ct));
            if (!ok) return Response.Fail(message: "abandon failed");
            if (left?.Stage == "Finished") return Response.Ok();
            await run.Think(ctx);
        }

        return Response.Ok();
    }
}
