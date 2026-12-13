using System.Globalization;
using HotDice.ApiClient.Models;
using Microsoft.Kiota.Abstractions;
using NBomber.Contracts;
using NBomber.CSharp;

namespace HotDice.LoadTests.Runner;

/// <summary>
/// The outcome of one HTTP call: "200", "400 &lt;ProblemDetails title&gt;", "500", "transport". Code is
/// null when the call never finished because the run ended (NBomber counts that as -100).
/// </summary>
internal readonly record struct CallOutcome(string Code, string? Title)
{
    public bool Accepted     => Code == "200";
    public bool Rejected     => Code == "400";
    public bool ServerError  => Code is not null && (Code.StartsWith('5') || Code == "transport");
    public string Label      => Title is null ? Code : $"{Code} {Title}";
}

/// <summary>Runs one HTTP call as an NBomber step, so the report gets a latency row per endpoint.</summary>
internal static class ApiStep
{
    /// <summary>
    /// A call that must succeed for the game to go on (S1–S4, S6): anything but 2xx fails the step.
    /// </summary>
    public static async Task<(bool Ok, T? Value)> Run<T>(string name, IScenarioContext ctx, Func<CancellationToken, Task<T?>> call)
    {
        T? value = default;
        var response = await Step.Run(name, ctx, async () =>
        {
            var (outcome, result) = await Invoke(call, ctx.ScenarioCancellationToken);
            value = result;
            return outcome.Accepted
                ? Response.Ok()
                : Response.Fail(statusCode: outcome.Code, message: outcome.Title ?? outcome.Code);
        });
        return (!response.IsError, value);
    }

    /// <summary>
    /// A call whose 400 is an expected answer (the S5 hot stream): 2xx and 400 are OK steps, labelled
    /// with the status; only 5xx and transport errors fail the step.
    /// </summary>
    public static async Task<(CallOutcome Outcome, T? Value)> RunTolerant<T>(
        string name, IScenarioContext ctx, Func<CancellationToken, Task<T?>> call)
    {
        CallOutcome outcome = default;
        T? value = default;
        await Step.Run(name, ctx, async () =>
        {
            (outcome, value) = await Invoke(call, ctx.ScenarioCancellationToken);
            return outcome.ServerError
                ? Response.Fail(statusCode: outcome.Code, message: outcome.Title ?? outcome.Code)
                : Response.Ok(statusCode: outcome.Code);
        });
        return (outcome, value);
    }

    private static async Task<(CallOutcome, T?)> Invoke<T>(Func<CancellationToken, Task<T?>> call, CancellationToken ct)
    {
        try
        {
            return (new CallOutcome("200", null), await call(ct));
        }
        catch (HttpValidationProblemDetails problem)
        {
            return (new CallOutcome("400", problem.Title), default);
        }
        catch (ApiException ex)
        {
            return (new CallOutcome(ex.ResponseStatusCode.ToString(CultureInfo.InvariantCulture), null), default);
        }
        catch (HttpRequestException)
        {
            return (new CallOutcome("transport", null), default);
        }
    }
}
