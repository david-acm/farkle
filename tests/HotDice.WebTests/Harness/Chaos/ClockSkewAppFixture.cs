using HotDice.Domain.GameAggregate;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace HotDice.WebTests.Harness.Chaos;

/// <summary>
/// #424 F11 — a host whose clock (the TimeProvider GameNotifier stamps sentAtMs with and the hub's
/// ServerTime answers from) is a <see cref="FakeTimeProvider"/> an hour ahead of real time, frozen
/// until a test advances it. Its own collection, because the skew is the whole host's.
/// </summary>
public sealed class ClockSkewAppFixture : AppFixture
{
  public static readonly TimeSpan Skew = TimeSpan.FromHours(1);

  // Ahead, not behind: login stamps the token with the real clock, so a server clock behind it would
  // see a token from the future. An hour ahead stays inside the token's four-hour lifetime.
  public FakeTimeProvider ServerClock { get; } = new(DateTimeOffset.UtcNow + Skew);

  protected override string MartenSchema => "farkle_clock";

  protected override void ConfigureTestServices(IServiceCollection services)
  {
    services.RemoveAll<TimeProvider>();
    services.AddSingleton<TimeProvider>(ServerClock);
    services.RemoveAll<IRandom>();
    services.AddSingleton<IRandom, ScriptedRandomProvider>();
  }
}

[CollectionDefinition(Name)]
public sealed class ClockSkewCollection : ICollectionFixture<ClockSkewAppFixture>
{
  public const string Name = "chaos-clock-skew";
}
