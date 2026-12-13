namespace HotDice.LoadTests.Planning;

/// <summary>The scenarios of #423. S6 is S1 plus history readers.</summary>
public enum LoadScenario
{
    S1,
    S2,
    S3,
    S4,
    S5,
    S6,
}

/// <summary>An inclusive whole-number range, such as players per game.</summary>
public sealed record IntRange(int Min, int Max);

/// <summary>The pause between two actions of one virtual player, drawn uniformly from the range.</summary>
public sealed record ThinkTime(TimeSpan Min, TimeSpan Max);

/// <summary>Everything one run needs, after parsing and defaults.</summary>
public sealed record LoadOptions(
    Uri                   Target,
    LoadScenario          Scenario,
    int                   Games,
    IntRange              Players,
    TimeSpan              Duration,
    ThinkTime             Think,
    int                   TurnsPerPlayer,
    TimeSpan              WarmUp,
    int                   RampStep,
    int                   MaxGames,
    int                   SpikeFactor,
    int                   Writers,
    int                   Readers,
    bool                  AllowProduction,
    IReadOnlyList<string> ProductionHosts,
    IReadOnlyList<string> AllowedHosts,
    string                ReportDir,
    string                RunId)
{
    /// <summary>Every load player's name starts with this, so load data can be told apart and removed.</summary>
    public const string NamePrefix = "load-";

    public string PlayerName(int seat) => $"{NamePrefix}{RunId}-p{seat}";
}

public sealed record ParseResult(LoadOptions? Options, IReadOnlyList<string> Errors)
{
    public bool IsValid => Options is not null && Errors.Count == 0;
}
