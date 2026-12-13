using System.Globalization;
using System.Text.RegularExpressions;

namespace HotDice.LoadTests.Planning;

/// <summary>
/// Turns <c>--key value</c> (or <c>--key=value</c>) arguments, with environment fallbacks, into
/// <see cref="LoadOptions"/>. Pure: the environment and the clock are passed in.
/// </summary>
public static partial class LoadOptionsParser
{
    private static readonly string[] Keys =
    [
        "target", "scenario", "games", "players", "duration", "think", "turns", "warm-up", "ramp-step", "max-games",
        "spike-factor", "writers", "readers", "allow-production", "production-hosts", "allowed-hosts", "report-dir", "run-id",
    ];

    // Only these fall back to the environment: the CI workflow passes them that way.
    private static readonly Dictionary<string, string> EnvironmentFallbacks = new()
    {
        ["target"]           = "LOAD_TARGET_URL",
        ["allow-production"] = "LOAD_ALLOW_PRODUCTION",
        ["production-hosts"] = "LOAD_PRODUCTION_HOSTS",
        ["allowed-hosts"]    = "LOAD_ALLOWED_HOSTS",
    };

    public static ParseResult Parse(IReadOnlyList<string> args, Func<string, string?> env, DateTimeOffset now)
    {
        var errors = new List<string>();
        var values = ReadArguments(args, errors);

        string? Get(string key) =>
            values.TryGetValue(key, out var v) ? v
            : EnvironmentFallbacks.TryGetValue(key, out var name) ? NullIfBlank(env(name))
            : null;

        var target   = ParseTarget(Get("target"), errors);
        var scenario = ParseScenario(Get("scenario"), errors);

        var games       = PositiveInt(Get("games"), "games", 5, errors);
        var players     = ParsePlayers(Get("players"), errors);
        var duration    = Get("duration") is { } d ? ParseDuration(d, "duration", errors) : DefaultDuration(scenario);
        var think       = ParseThink(Get("think"), errors);
        var turns       = PositiveInt(Get("turns"), "turns", 3, errors);
        var warmUp      = Get("warm-up") switch
        {
            null => DefaultWarmUp(scenario),
            "0"  => TimeSpan.Zero,
            var w => ParseDuration(w, "warm-up", errors),
        };
        var rampStep    = PositiveInt(Get("ramp-step"), "ramp-step", 2, errors);
        var maxGames    = PositiveInt(Get("max-games"), "max-games", 50, errors);
        var spikeFactor = PositiveInt(Get("spike-factor"), "spike-factor", 10, errors);
        var writers     = PositiveInt(Get("writers"), "writers", 20, errors);
        var readers     = PositiveInt(Get("readers"), "readers", games, errors);
        var allowProd   = ParseBool(Get("allow-production"), "allow-production", errors);
        var prodHosts   = HostList(Get("production-hosts"));
        var allowed     = HostList(Get("allowed-hosts"));
        var reportDir   = Get("report-dir") ?? "load-report";
        var runId       = Get("run-id") ?? now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        if (!RunIdPattern().IsMatch(runId))
            errors.Add($"--run-id must be letters, digits, '-' or '_' (got '{runId}').");

        if (errors.Count > 0 || target is null) return new ParseResult(null, errors);

        return new ParseResult(new LoadOptions(
            target, scenario, games, players, duration, think, turns, warmUp, rampStep, maxGames, spikeFactor,
            writers, readers, allowProd, prodHosts, allowed, reportDir, runId), errors);
    }

    private static Dictionary<string, string> ReadArguments(IReadOnlyList<string> args, List<string> errors)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                errors.Add($"Unexpected argument '{arg}': options are --key value.");
                continue;
            }

            var body = arg[2..];
            var eq   = body.IndexOf('=');
            var key  = eq >= 0 ? body[..eq] : body;
            if (!Keys.Contains(key))
            {
                errors.Add($"Unknown option --{key}.");
                if (eq < 0 && i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) i++;
                continue;
            }

            if (eq >= 0) values[key] = body[(eq + 1)..];
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) values[key] = args[++i];
            else errors.Add($"--{key} needs a value.");
        }

        return values;
    }

    private static Uri? ParseTarget(string? text, List<string> errors)
    {
        if (text is null)
        {
            errors.Add("--target is required (or LOAD_TARGET_URL): the app's base URL, e.g. http://localhost:5000.");
            return null;
        }

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            return uri;

        errors.Add($"--target must be an absolute http(s) URL (got '{text}').");
        return null;
    }

    private static LoadScenario ParseScenario(string? text, List<string> errors)
    {
        if (text is null) return LoadScenario.S1;
        if (Enum.TryParse<LoadScenario>(text, ignoreCase: true, out var s) && Enum.IsDefined(s) && !int.TryParse(text, out _))
            return s;

        errors.Add($"--scenario must be one of s1–s6 (got '{text}').");
        return LoadScenario.S1;
    }

    private static TimeSpan DefaultDuration(LoadScenario scenario) => scenario switch
    {
        LoadScenario.S1 or LoadScenario.S6 => TimeSpan.FromMinutes(15),
        LoadScenario.S4                    => TimeSpan.FromHours(2),
        _                                  => TimeSpan.FromMinutes(2), // S2/S3: the hold; S5: the hammering
    };

    // NBomber's warm-up replays the first load phase unmeasured: right for a steady load, wrong for
    // S2 (it would pre-load the ramp) and S3 (it would pre-spike).
    private static TimeSpan DefaultWarmUp(LoadScenario scenario) =>
        scenario is LoadScenario.S2 or LoadScenario.S3 ? TimeSpan.Zero : TimeSpan.FromSeconds(30);

    private static int PositiveInt(string? text, string key, int fallback, List<string> errors)
    {
        if (text is null) return fallback;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0) return n;

        errors.Add($"--{key} must be a whole number above 0 (got '{text}').");
        return fallback;
    }

    // Two to four seats is what the game's lobby is built for (#423: "2–4 players").
    private static IntRange ParsePlayers(string? text, List<string> errors)
    {
        if (text is null) return new IntRange(2, 4);

        var parts = text.Split('-');
        if (parts.Length is 1 or 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var min)
            && int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var max)
            && min >= 2 && max <= 4 && min <= max)
            return new IntRange(min, max);

        errors.Add($"--players must be a count or a range within 2-4, e.g. 3 or 2-4 (got '{text}').");
        return new IntRange(2, 4);
    }

    private static TimeSpan ParseDuration(string text, string key, List<string> errors)
    {
        var match = DurationPattern().Match(text);
        if (match.Success)
        {
            var amount = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            return match.Groups[2].Value switch
            {
                "ms" => TimeSpan.FromMilliseconds(amount),
                "s"  => TimeSpan.FromSeconds(amount),
                "m"  => TimeSpan.FromMinutes(amount),
                _    => TimeSpan.FromHours(amount),
            };
        }

        errors.Add($"--{key} must be a number with a unit ms, s, m or h, e.g. 90s or 15m (got '{text}').");
        return TimeSpan.Zero;
    }

    // Seconds: "1-3", "0.5-1" or a single "0".
    private static ThinkTime ParseThink(string? text, List<string> errors)
    {
        if (text is null) return new ThinkTime(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));

        var parts = text.TrimEnd('s').Split('-');
        if (parts.Length is 1 or 2
            && double.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var min)
            && double.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var max)
            && min <= max)
            return new ThinkTime(TimeSpan.FromSeconds(min), TimeSpan.FromSeconds(max));

        errors.Add($"--think must be seconds or a range of seconds, e.g. 0 or 1-3 (got '{text}').");
        return new ThinkTime(TimeSpan.Zero, TimeSpan.Zero);
    }

    private static bool ParseBool(string? text, string key, List<string> errors)
    {
        if (text is null) return false;
        if (bool.TryParse(text, out var b)) return b;

        errors.Add($"--{key} must be true or false (got '{text}').");
        return false;
    }

    private static string[] HostList(string? text) =>
        (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)(ms|s|m|h)$")]
    private static partial Regex DurationPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex RunIdPattern();
}
