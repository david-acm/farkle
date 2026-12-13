using System.Collections.Concurrent;
using HotDice.ApiClient.Api.Games.Item.Players.Item;
using HotDice.ApiClient.Models;
using HotDice.LoadTests.Measurement;
using HotDice.LoadTests.Planning;
using NBomber.Contracts;
using NBomber.CSharp;

namespace HotDice.LoadTests.Runner;

/// <summary>
/// S5: many writers on one game. Each iteration reads the game, then either the player in turn
/// double-taps a legal command (two identical requests at once) or a player out of turn tries one.
/// Rejections are expected answers here; 5xx (retries exhausted, #310) fail the step. Every accepted
/// response's stream version is kept for the consistency check at the end. A game that finishes is
/// replaced by a fresh one, and each is checked on its own.
/// </summary>
internal sealed class HotStream(LoadRun run)
{
    private const double InTurnChance = 0.5;

    private readonly SemaphoreSlim                    _gate     = new(1, 1);
    private readonly List<HotGame>                    _games    = [];
    private readonly ConcurrentDictionary<string, int> _outcomes = new(StringComparer.Ordinal);
    private volatile HotGame?                         _current;

    private sealed class HotGame(int id, int[] players)
    {
        public int                  Id       { get; } = id;
        public int[]                Players  { get; } = players;
        public ConcurrentBag<long>  Versions { get; } = [];
        public volatile bool        Finished;
    }

    private delegate Task<long?> Command(WithPlayerItemRequestBuilder player, CancellationToken ct);

    public async Task<IResponse> WriteAsync(IScenarioContext ctx)
    {
        try
        {
            var game = await CurrentAsync(ctx);
            if (game is null) return Response.Fail(message: "could not set up the hot game");

            var (read, state) = await ApiStep.RunTolerant(Steps.GetGame, ctx,
                ct => run.Api.Api.Games[game.Id].GetAsync(cancellationToken: ct));
            if (!read.Accepted || state is null) return Response.Fail(statusCode: read.Code ?? "-100", message: "read failed");
            if (state.Stage == "Finished")
            {
                game.Finished = true;
                return Response.Ok();
            }

            var current = state.CurrentPlayerId ?? game.Players[0];
            if (ctx.Random.NextDouble() < InTurnChance)
            {
                var (step, command) = InTurn(state, ctx.Random);
                await Task.WhenAll(Fire(ctx, game, current, step, command), Fire(ctx, game, current, step, command));
            }
            else
            {
                var others = game.Players.Where(p => p != current).ToArray();
                var (step, command) = OutOfTurn(ctx.Random);
                await Fire(ctx, game, others[ctx.Random.Next(others.Length)], step, command);
            }

            await run.Think(ctx);
            return Response.Ok();
        }
        catch (OperationCanceledException) when (ctx.ScenarioCancellationToken.IsCancellationRequested)
        {
            return Response.Ok();
        }
    }

    /// <summary>Reads every hot game back once the hammering stopped and checks it.</summary>
    public async Task<HotStreamResult> FinishAsync(CancellationToken ct)
    {
        var reports = new List<HotGameReport>();
        foreach (var game in _games)
        {
            var final = await run.Api.Api.Games[game.Id].GetAsync(cancellationToken: ct);
            reports.Add(new HotGameReport(game.Id, StreamConsistency.Check(game.Versions.ToArray(), final?.Version ?? 0)));
        }

        return new HotStreamResult(reports, new Dictionary<string, int>(_outcomes));
    }

    private async Task Fire(IScenarioContext ctx, HotGame game, int playerId, string step, Command command)
    {
        var player = run.Api.Api.Games[game.Id].Players[playerId];
        var (outcome, version) = await ApiStep.RunTolerant(step, ctx, ct => command(player, ct));
        if (outcome.Code is null) return; // Cut off when the run ended: NBomber reports it as -100.
        _outcomes.AddOrUpdate(outcome.Label, 1, (_, n) => n + 1);
        if (outcome.Accepted && version is { } v) game.Versions.Add(v);
    }

    // A command the player in turn could legally send now; sent twice at once it is a double tap.
    private static (string, Command) InTurn(GameStateResponse state, Random random)
    {
        var setAside = state.DiceSetAside?.OfType<int>().ToArray() ?? [];
        var scoring  = state.TableCenter?.OfType<int>().FirstOrDefault(v => v is 1 or 5) ?? 0;

        if (state.Stage == "Rolling")
            return (state.TurnScore ?? 0) > 0 && random.NextDouble() < 0.5 ? Pass() : Roll();

        if (setAside.Length > 0)
        {
            return random.NextDouble() switch
            {
                < 0.5  => Keep(setAside),
                < 0.75 => PutBack(setAside[0]),
                _      => Pass(),
            };
        }

        return scoring != 0 ? SetAside(scoring) : Pass();
    }

    // Whatever an impatient player out of turn might press.
    private static (string, Command) OutOfTurn(Random random) => random.Next(4) switch
    {
        0 => Roll(),
        1 => Pass(),
        2 => SetAside(1),
        _ => Keep([1]),
    };

    private static (string, Command) Roll() =>
        (Steps.Roll, async (p, ct) => (await p.Rolls.PostAsync(cancellationToken: ct))?.Version);

    private static (string, Command) Pass() =>
        (Steps.Pass, async (p, ct) => (await p.Turns.PostAsync(cancellationToken: ct))?.Version);

    private static (string, Command) SetAside(int die) =>
        (Steps.SetAside, async (p, ct) =>
            (await p.Setasides.PostAsync(new SetDiceAsideRequest { DieValue = die }, cancellationToken: ct))?.Version);

    private static (string, Command) PutBack(int die) =>
        (Steps.PutBack, async (p, ct) =>
            (await p.Putbacks.PostAsync(new ReturnDiceRequest { DieValue = die }, cancellationToken: ct))?.Version);

    private static (string, Command) Keep(int[] dice) =>
        (Steps.Keep, async (p, ct) =>
            (await p.Keeps.PostAsync(new KeepDiceRequest { DiceValues = dice.Select(d => (int?)d).ToList() }, cancellationToken: ct))?.Version);

    private async Task<HotGame?> CurrentAsync(IScenarioContext ctx)
    {
        if (_current is { Finished: false } live) return live;

        await _gate.WaitAsync(ctx.ScenarioCancellationToken);
        try
        {
            if (_current is { Finished: false } raced) return raced;

            var game = await CreateAsync(ctx);
            if (game is not null)
            {
                _games.Add(game);
                _current = game;
            }

            return game;
        }
        finally
        {
            _gate.Release();
        }
    }

    // A four-seat game, begun, with the set-up writes' versions recorded too.
    private async Task<HotGame?> CreateAsync(IScenarioContext ctx)
    {
        var api = run.Api.Api.Games;
        var (created, start) = await ApiStep.Run(Steps.Create, ctx, ct => api.PostAsync(cancellationToken: ct));
        if (!created || start?.Id is not { } gameId) return null;
        run.Created(gameId);

        var versions = new List<long?> { start.Version };
        var players  = new List<int>();
        for (var seat = 1; seat <= run.Options.Players.Max; seat++)
        {
            var name = run.Options.PlayerName(seat);
            var (joined, join) = await ApiStep.Run(Steps.Join, ctx,
                ct => api[gameId].Players.PostAsync(new JoinPlayerRequest { PlayerName = name }, cancellationToken: ct));
            if (!joined || join?.Id is not { } playerId) return null;
            players.Add(playerId);
            versions.Add(join.Version);
        }

        var (begun, lobby) = await ApiStep.Run(Steps.Begin, ctx,
            ct => api[gameId].Start.PostAsync(new BeginGameRequest { PlayerId = players[0] }, cancellationToken: ct));
        if (!begun) return null;
        versions.Add(lobby?.Version);

        var game = new HotGame(gameId, [.. players]);
        foreach (var v in versions.OfType<long>()) game.Versions.Add(v);
        return game;
    }
}
