using HotDice.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace WebApp.Auth;

// #303 — registration as a minimal-API endpoint (migrated off FastEndpoints, mapped in Program.cs).
// Anonymous. Creates an ASP.NET Identity user; identity errors become a 400 ValidationProblem. Auth
// endpoints stay minimal-API rather than Wolverine.HTTP because Identity's UserManager can't be
// resolved by Wolverine's static code-gen (its AppDbContext uses an opaque options factory). Never
// logs the password, and never logs the email address (logs reach Application Insights; the
// privacy policy says no email does, Refs #341) — the Identity user id identifies the account.
public static class RegisterEndpoint
{
  public static async Task<Results<NoContent, ValidationProblem>> Post(
    RegisterRequest body, UserManager<AppUser> userManager, ILoggerFactory loggerFactory, CancellationToken ct)
  {
    var logger = loggerFactory.CreateLogger("WebApp.Auth.Register");

    var user   = new AppUser { UserName = body.Email, Email = body.Email };
    var result = await userManager.CreateAsync(user, body.Password);

    if (!result.Succeeded)
    {
      // Structured telemetry (#33): only the identity error codes — no email, never the password.
      logger.LogWarning("Registration failed: {Errors}", result.Errors.Select(e => e.Code).ToArray());

      return TypedResults.ValidationProblem(new Dictionary<string, string[]>
      {
        ["Registration"] = result.Errors.Select(e => e.Description).ToArray()
      });
    }

    logger.LogInformation("Registration succeeded for user {UserId}", user.Id);
    return TypedResults.NoContent();
  }
}
