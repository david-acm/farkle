using HotDice.Client.Api;
using HotDice.LoadTests.Measurement;
using HotDice.LoadTests.Planning;
using HotDice.LoadTests.Runner;
using HotDice.LoadTests.Safety;
using NBomber.Contracts;
using NBomber.Contracts.Stats;
using NBomber.CSharp;

// HotDice load and stress runner (#423). See README.md for the quickstart and docs/load-testing.md
// for the scenarios, the proposed SLOs and how to read a run. Exit codes: 0 ran (the SLOs are
// reported, not enforced), 2 bad options, 3 refused by the production guard, 4 target not ready.
var parsed = LoadOptionsParser.Parse(args, Environment.GetEnvironmentVariable, DateTimeOffset.UtcNow);
if (!parsed.IsValid)
{
    foreach (var error in parsed.Errors) Console.Error.WriteLine(error);
    return 2;
}

var options = parsed.Options!;
var guard   = ProductionGuard.Evaluate(options.Target, options.AllowProduction, options.ProductionHosts, options.AllowedHosts);
Console.WriteLine(guard.Reason);
if (!guard.Allowed) return 3;

using var api = new HotDiceApiConnection(options.Target.ToString());
if (!await IsReadyAsync(options.Target))
{
    Console.Error.WriteLine($"{new Uri(options.Target, "health/ready")} is not answering 2xx: start the app first.");
    return 4;
}

Directory.CreateDirectory(options.ReportDir);
var run  = new LoadRun(options, api.Client, TimeProvider.System);
var plan = LoadPlan.For(options);
var hot  = new HotStream(run);

var scenarios = new List<ScenarioProps>();
if (plan.Games.Count > 0)
    scenarios.Add(Shape(Scenario.Create("games", ctx => VirtualGame.PlayAsync(run, ctx)), plan.Games));
if (plan.HotWriters.Count > 0)
    scenarios.Add(Shape(Scenario.Create("hot-stream", hot.WriteAsync), plan.HotWriters));
if (plan.HistoryReaders.Count > 0)
    scenarios.Add(Shape(Scenario.Create("history", ctx => ReadHistoryAsync(run, ctx)), plan.HistoryReaders));

var stats = NBomberRunner
    .RegisterScenarios([.. scenarios])
    .WithTestSuite("hotdice")
    .WithTestName($"{options.Scenario}-{options.RunId}")
    .WithReportFolder(options.ReportDir)
    .WithReportFormats(ReportFormat.Html, ReportFormat.Csv, ReportFormat.Md)
    .Run();

var steps = stats.ScenarioStats
    .SelectMany(s => s.StepStats.Select(step => new StepRow(
        s.ScenarioName, step.StepName,
        step.Ok.Request.Count, step.Fail.Request.Count,
        step.Fail.StatusCodes.Where(c => c.StatusCode.StartsWith('5')).Sum(c => (long)c.Count),
        step.Ok.Latency.Percent50, step.Ok.Latency.Percent95, step.Ok.Latency.Percent99,
        step.Ok.Request.RPS)))
    .ToArray();

var transit   = run.Transit.Summarize();
var hotResult = plan.HotWriters.Count > 0 ? await hot.FinishAsync(CancellationToken.None) : null;
var summary   = SummaryReport.Markdown(
    new RunHeader(options.RunId, options.Scenario, options.Target.ToString(), options),
    steps, transit, SloEvaluator.Evaluate(steps, transit), hotResult);

await File.WriteAllTextAsync(Path.Combine(options.ReportDir, "summary.md"), summary);
await File.WriteAllLinesAsync(Path.Combine(options.ReportDir, "transit.csv"),
    [
        "message_type,received,measured,p50_ms,p95_ms,max_ms",
        .. transit.Select(t => $"{t.MessageType},{t.Received},{t.Measured},{t.P50},{t.P95},{t.Max}"),
    ]);
await File.WriteAllLinesAsync(Path.Combine(options.ReportDir, "load-games.txt"),
    run.CreatedGames.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)));

Console.WriteLine(summary);
Console.WriteLine($"Report: {Path.GetFullPath(options.ReportDir)} · {run.CreatedGames.Count} load games (see cleanup.sql)");
return 0;

ScenarioProps Shape(ScenarioProps scenario, IReadOnlyList<LoadPhase> phases) =>
    (options.WarmUp > TimeSpan.Zero ? scenario.WithWarmUpDuration(options.WarmUp) : scenario.WithoutWarmUp())
        .WithLoadSimulations(
        [
            .. phases.Select(p => p.Kind == PhaseKind.Ramp
                ? Simulation.RampingConstant(p.Copies, p.During)
                : Simulation.KeepConstant(p.Copies, p.During)),
        ]);

static async Task<IResponse> ReadHistoryAsync(LoadRun run, IScenarioContext ctx)
{
    try
    {
        var page = ctx.Random.Next(1, 6);
        var (ok, _) = await ApiStep.Run(Steps.History, ctx, ct => run.Api.Api.Games.History.GetAsync(c =>
        {
            c.QueryParameters.Page     = page;
            c.QueryParameters.PageSize = 20;
        }, ct));
        await run.Think(ctx);
        return ok ? Response.Ok() : Response.Fail(message: "history read failed");
    }
    catch (OperationCanceledException) when (ctx.ScenarioCancellationToken.IsCancellationRequested)
    {
        return Response.Ok();
    }
}

static async Task<bool> IsReadyAsync(Uri target)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    try
    {
        return (await http.GetAsync(new Uri(target, "health/ready"))).IsSuccessStatusCode;
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        return false;
    }
}
