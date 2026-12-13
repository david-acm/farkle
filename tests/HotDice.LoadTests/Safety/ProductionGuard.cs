namespace HotDice.LoadTests.Safety;

public sealed record GuardDecision(bool Allowed, bool IsProduction, string Reason);

/// <summary>
/// Refuses to load a production host unless the run says so explicitly (#423). A host counts as
/// production when it is listed, or when its first DNS label is the production Container App's name
/// pattern (<c>ca-hotdice-web-prod</c>, from infra/modules/workload.bicep) or ends in <c>-prod</c>.
/// </summary>
public static class ProductionGuard
{
    public static GuardDecision Evaluate(
        Uri target, bool allowProduction, IReadOnlyCollection<string> productionHosts, IReadOnlyCollection<string> allowedHosts)
    {
        var host      = target.Host;
        var listed    = productionHosts.Any(h => string.Equals(h.Trim(), host, StringComparison.OrdinalIgnoreCase));
        var label     = host.Split('.')[0];
        var named     = label.EndsWith("-prod", StringComparison.OrdinalIgnoreCase);
        var isProd    = listed || named;

        if (!isProd)
            return new GuardDecision(true, false, $"{host} is not a production host.");

        var why = listed ? "it is in the production host list" : $"its name '{label}' ends in -prod";
        return allowProduction
            ? new GuardDecision(true, true, $"{host} is production ({why}); allowed by --allow-production true.")
            : new GuardDecision(false, true,
                $"Refusing to load {host}: it is production ({why}). Pass --allow-production true " +
                "(the workflow also requires the reviewer-gated environment) if you really mean it.");
    }
}
