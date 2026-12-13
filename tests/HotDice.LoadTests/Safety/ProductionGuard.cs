namespace HotDice.LoadTests.Safety;

public sealed record GuardDecision(bool Allowed, bool IsProduction, string Reason);

/// <summary>
/// Refuses to load a production host unless the run says so explicitly (#423). A host counts as
/// production when it is listed, or when its first DNS label is the production Container App's name
/// pattern (<c>ca-hotdice-web-prod</c>, from infra/modules/workload.bicep) or ends in <c>-prod</c>.
/// </summary>
public static class ProductionGuard
{
    public static GuardDecision Evaluate(Uri target, bool allowProduction, IReadOnlyCollection<string> productionHosts) =>
        throw new NotImplementedException();
}
