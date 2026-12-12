using FluentAssertions;
using HotDice.Infrastructure.Identity;
using HotDice.WebTests.Harness;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WebApp.Auth;

namespace HotDice.WebTests.CrossCutting;

/// <summary>
/// Server logs are exported to Application Insights, so an account's email address must never appear
/// in what the auth endpoints log — not in the message, not in any structured property (Refs #341:
/// the privacy policy and the store data-safety answers say no email reaches diagnostics). Each log
/// event itself is kept, at its level, so failed sign-ins stay observable. The endpoints run against
/// the real Identity stores of the integration host; only the logger is a capturing one.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class AuthLoggingShould(AppFixture fixture)
{
  private const string Password = "Pass@word1";

  [Fact]
  public async Task NotLogTheEmail_WhenRegistrationSucceeds()
  {
    var (email, logs) = (UniqueEmail(), new CapturingLoggerFactory());

    await Register(email, logs);

    logs.Records.Should().ContainSingle(r => r.Level == LogLevel.Information);
    logs.ShouldNotMention(email);
  }

  [Fact]
  public async Task NotLogTheEmail_WhenRegistrationFails()
  {
    var email = UniqueEmail();
    await Register(email, new CapturingLoggerFactory());
    var logs = new CapturingLoggerFactory();

    await Register(email, logs); // duplicate → Identity rejects it

    logs.Records.Should().ContainSingle(r => r.Level == LogLevel.Warning);
    logs.ShouldNotMention(email);
  }

  [Fact]
  public async Task NotLogTheEmail_WhenLoginSucceeds()
  {
    var email = UniqueEmail();
    await Register(email, new CapturingLoggerFactory());
    var logs = new CapturingLoggerFactory();

    await Login(email, Password, logs);

    logs.Records.Should().ContainSingle(r => r.Level == LogLevel.Information);
    logs.ShouldNotMention(email);
  }

  [Fact]
  public async Task NotLogTheEmail_WhenTheAccountDoesNotExist()
  {
    var (email, logs) = (UniqueEmail(), new CapturingLoggerFactory());

    await Login(email, Password, logs);

    logs.Records.Should().ContainSingle(r => r.Level == LogLevel.Warning);
    logs.ShouldNotMention(email);
  }

  [Fact]
  public async Task NotLogTheEmail_WhenThePasswordIsWrong()
  {
    var email = UniqueEmail();
    await Register(email, new CapturingLoggerFactory());
    var logs = new CapturingLoggerFactory();

    await Login(email, "Wrong@word9", logs);

    logs.Records.Should().ContainSingle(r => r.Level == LogLevel.Warning);
    logs.ShouldNotMention(email);
  }

  private static string UniqueEmail() => $"privacy-{Guid.NewGuid():N}@example.com";

  private async Task Register(string email, ILoggerFactory logs)
  {
    using var scope = fixture.Host.Services.CreateScope();
    var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
    await RegisterEndpoint.Post(new RegisterRequest(email, Password), users, logs, CancellationToken.None);
  }

  private async Task Login(string email, string password, ILoggerFactory logs)
  {
    using var scope = fixture.Host.Services.CreateScope();
    var sp = scope.ServiceProvider;
    await LoginEndpoint.Post(new LoginRequest(email, password),
      sp.GetRequiredService<UserManager<AppUser>>(), sp.GetRequiredService<SignInManager<AppUser>>(),
      sp.GetRequiredService<IConfiguration>(), logs, CancellationToken.None);
  }

  private sealed record LogRecord(LogLevel Level, string Message, IReadOnlyList<string> Values);

  private sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
  {
    public List<LogRecord> Records { get; } = [];

    public void ShouldNotMention(string email)
    {
      foreach (var record in Records)
      {
        record.Message.Should().NotContainEquivalentOf(email);
        record.Values.Should().NotContain(v => v.Contains(email, StringComparison.OrdinalIgnoreCase));
      }
    }

    public ILogger CreateLogger(string categoryName) => this;
    public void AddProvider(ILoggerProvider provider) { }
    public void Dispose() { }
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
      Func<TState, Exception?, string> formatter)
    {
      var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
        ? pairs.Select(p => p.Value switch
          {
            null                => string.Empty,
            string s            => s,
            System.Collections.IEnumerable e => string.Join(",", e.Cast<object?>()),
            var v               => v.ToString() ?? string.Empty,
          }).ToList()
        : [];
      Records.Add(new LogRecord(logLevel, formatter(state, exception), values));
    }
  }
}
