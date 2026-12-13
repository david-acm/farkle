namespace HotDice.LoadTests.Planning;

/// <summary>NBomber step names: one per HTTP call (and the hub connect), so the report has a row each.</summary>
public static class Steps
{
    public const string Create     = "create";
    public const string Join       = "join";
    public const string HubConnect = "hub-connect";
    public const string Begin      = "begin";
    public const string Roll       = "roll";
    public const string SetAside   = "set-aside";
    public const string PutBack    = "put-back";
    public const string Keep       = "keep";
    public const string Pass       = "pass";
    public const string Abandon    = "abandon";
    public const string GetGame    = "get-game";
    public const string History    = "history";

    /// <summary>The POST /api/games/** commands the command-latency SLO is about.</summary>
    public static readonly IReadOnlySet<string> Commands =
        new HashSet<string> { Create, Join, Begin, Roll, SetAside, PutBack, Keep, Pass, Abandon };
}
