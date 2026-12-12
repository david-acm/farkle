namespace HotDice.Ui.Pages.Legal;

/// <summary>
/// Every fact on the privacy policy and support pages that only the app's owner can supply, kept
/// in one place. A <c>null</c> value renders as a highlighted "to be provided by the owner"
/// placeholder (see <see cref="OwnerValue"/>), and while any remain the privacy policy shows a
/// draft notice listing them — so the pages are never relied on for a store submission with a
/// gap nobody noticed. Fill these in (and remove nothing else) to finalise the pages.
/// None of this is legal advice: the owner should have the finished text reviewed.
/// </summary>
public static class OwnerDetails
{
  /// <summary>The person or legal entity that operates HotDice and is responsible for the data.</summary>
  public static readonly string? OperatorName = null;

  /// <summary>The address players write to for support and privacy requests.</summary>
  public static readonly string? ContactEmail = null;

  /// <summary>The country (and, where relevant, state) whose law governs the policy.</summary>
  public static readonly string? Jurisdiction = null;

  /// <summary>The Azure region the database and telemetry are hosted in.</summary>
  public static readonly string? HostingRegion = null;

  /// <summary>How long game records, player names and feedback are kept.</summary>
  public static readonly string? GameDataRetention = null;

  /// <summary>How long Application Insights telemetry and server logs are kept.</summary>
  public static readonly string? TelemetryRetention = null;

  /// <summary>Who the app is intended for — in particular whether children are an intended audience.</summary>
  public static readonly string? AudienceStatement = null;

  /// <summary>The date this version of the policy takes effect.</summary>
  public static readonly string? EffectiveDate = null;

  public const string OperatorNameLabel       = "operator or legal entity name";
  public const string ContactEmailLabel       = "contact email address";
  public const string JurisdictionLabel       = "governing jurisdiction";
  public const string HostingRegionLabel      = "hosting region";
  public const string GameDataRetentionLabel  = "retention period for game data and feedback";
  public const string TelemetryRetentionLabel = "retention period for telemetry and logs";
  public const string AudienceStatementLabel  = "intended audience, including whether children are an intended audience";
  public const string EffectiveDateLabel      = "effective date";

  /// <summary>Labels of every owner fact not yet filled in.</summary>
  public static IReadOnlyList<string> Missing { get; } =
    new (string? Value, string Label)[]
    {
      (OperatorName, OperatorNameLabel),
      (ContactEmail, ContactEmailLabel),
      (Jurisdiction, JurisdictionLabel),
      (HostingRegion, HostingRegionLabel),
      (GameDataRetention, GameDataRetentionLabel),
      (TelemetryRetention, TelemetryRetentionLabel),
      (AudienceStatement, AudienceStatementLabel),
      (EffectiveDate, EffectiveDateLabel),
    }
    .Where(f => string.IsNullOrWhiteSpace(f.Value))
    .Select(f => f.Label)
    .ToArray();
}
