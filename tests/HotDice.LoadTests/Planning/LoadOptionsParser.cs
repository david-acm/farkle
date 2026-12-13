namespace HotDice.LoadTests.Planning;

/// <summary>
/// Turns <c>--key value</c> (or <c>--key=value</c>) arguments, with environment fallbacks, into
/// <see cref="LoadOptions"/>. Pure: the environment and the clock are passed in.
/// </summary>
public static class LoadOptionsParser
{
    public static ParseResult Parse(IReadOnlyList<string> args, Func<string, string?> env, DateTimeOffset now) =>
        throw new NotImplementedException();
}
