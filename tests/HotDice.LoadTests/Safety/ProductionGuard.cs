using System.Net;

namespace HotDice.LoadTests.Safety;

public sealed record GuardDecision(bool Allowed, bool IsProduction, string Reason);

/// <summary>
/// Decides whether a run may load its target (#423). It fails closed:
/// <list type="bullet">
/// <item>Production is the live app's host, a listed production host, or a host whose first label
/// ends in <c>-prod</c>. It is loaded only with <c>--allow-production true</c>, even if allow-listed.</item>
/// <item>Loopback (<c>localhost</c>, 127.0.0.0/8, ::1) is always allowed.</item>
/// <item>Any other host is refused unless it is allow-listed for load (<c>--allowed-hosts</c> /
/// <c>LOAD_ALLOWED_HOSTS</c>), for example an ephemeral environment built for the test, or the run
/// passes <c>--allow-production true</c>.</item>
/// </list>
/// </summary>
public static class ProductionGuard
{
    /// <summary>
    /// The hosts that serve real players. The live app is named "dev" (infra/env/dev.bicepparam), so no
    /// naming rule finds it: it is listed here, and LOAD_PRODUCTION_HOSTS can add more.
    /// </summary>
    public static readonly IReadOnlyList<string> KnownProductionHosts =
        ["ca-hotdice-web-dev.bluetree-017e5a60.eastus2.azurecontainerapps.io"];

    public static GuardDecision Evaluate(
        Uri target, bool allowProduction, IReadOnlyCollection<string> productionHosts, IReadOnlyCollection<string> allowedHosts)
    {
        var host  = target.IdnHost.Trim('[', ']');
        var label = host.Split('.')[0];

        var productionWhy =
            Listed(host, KnownProductionHosts) ? "it is the live app"
            : Listed(host, productionHosts)    ? "it is in the production host list"
            : label.EndsWith("-prod", StringComparison.OrdinalIgnoreCase) ? $"its name '{label}' ends in -prod"
            : null;

        if (productionWhy is not null)
        {
            return allowProduction
                ? new GuardDecision(true, true, $"{host} is production ({productionWhy}); allowed by --allow-production true.")
                : new GuardDecision(false, true,
                    $"Refusing to load {host}: it is production ({productionWhy}). Only --allow-production true " +
                    "(and, in the workflow, a reviewer on load-test-production) lets a run through.");
        }

        if (IsLoopback(host))
            return new GuardDecision(true, false, $"{host} is this machine.");

        if (Listed(host, allowedHosts))
            return new GuardDecision(true, false, $"{host} is allow-listed for load.");

        return allowProduction
            ? new GuardDecision(true, false, $"{host} is not allow-listed; allowed by --allow-production true.")
            : new GuardDecision(false, false,
                $"Refusing to load {host}: a remote host must be allow-listed for load with --allowed-hosts " +
                "(or LOAD_ALLOWED_HOSTS), for example an environment built for the test.");
    }

    private static bool Listed(string host, IEnumerable<string> hosts) =>
        hosts.Any(h => string.Equals(h.Trim(), host, StringComparison.OrdinalIgnoreCase));

    private static bool IsLoopback(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
}
