using Microsoft.AspNetCore.Components;
using HotDice.Ui.Features;
using HotDice.Ui.Services;

namespace HotDice.Ui.Layout;

// #277 — global floating feedback widget (rendered in MainLayout, so it's on every page). Tapping
// it opens a small text + 👍/👎 form that posts to /api/feedback with the game context attached.
// A rage-click burst (detected by RageClickBoundary, which wraps the page in MainLayout) pulses the
// icon, surfaces a hint, and records a UI.RageClick custom event — no backend call.
public partial class FeedbackWidget : GameStateComponent
{
  private const string Up   = "Up";
  private const string Down = "Down";

  [Inject] public IFeedbackService         Feedback  { get; set; } = null!;
  [Inject] public IUiTelemetry             Telemetry { get; set; } = null!;
  [Inject] public NavigationManager        Nav       { get; set; } = null!;
  [Inject] public ILogger<FeedbackWidget>  Logger    { get; set; } = null!;

  private bool   _open;
  private bool   _pulsing;
  private bool   _hint;
  private bool   _sending;
  private bool   _sent;
  private bool   _failed;
  private string _message   = string.Empty;
  private string _sentiment = Up;

  // Called by MainLayout once per rage burst. Records a UI.RageClick custom event (for the
  // funnel/abandonment analysis) and nudges the user toward the feedback form.
  public async Task OnRageBurst(int clickCount)
  {
    await Telemetry.TrackIntentAsync("UI.RageClick", new Dictionary<string, string?>
    {
      ["clickCount"] = clickCount.ToString(),
      ["route"]      = CurrentRoute(),
      ["GameId"]     = CurrentGameId()?.ToString(),
    });

    if (_open) return; // already engaged — don't nag
    _pulsing = true;
    _hint    = true;
    await InvokeAsync(StateHasChanged);
  }

  private void Toggle()
  {
    _open    = !_open;
    _pulsing = false;
    _hint    = false;
    if (_open)
    {
      _sent   = false;
      _failed = false;
    }
  }

  private void Close()
  {
    _open    = false;
    _pulsing = false;
    _hint    = false;
  }

  private async Task SubmitAsync()
  {
    if (_sending || string.IsNullOrWhiteSpace(_message)) return;
    _sending = true;
    _failed  = false;
    try
    {
      await Feedback.SubmitFeedbackAsync(_message.Trim(), _sentiment, CurrentContext());
      _sent    = true;
      _message = string.Empty;
    }
    catch (Exception ex)
    {
      // Keep the text so the user can retry; say so rather than failing silently.
      _failed = true;
      Logger.LogWarning(ex, "Submitting feedback failed");
    }
    finally
    {
      _sending = false;
    }
  }

  private FeedbackContext CurrentContext()
  {
    var joined = GameState.HasJoined;
    return new FeedbackContext(
      GameId:   CurrentGameId(),
      PlayerId: joined ? GameState.PlayerId.Value : null,
      Stage:    joined ? CurrentStage() : null,
      Route:    CurrentRoute());
  }

  // The stage as the player experiences it. The store's lobby string is only refreshed by lobby
  // events, so once play begins the locally tracked play stage is the truthful one.
  private string CurrentStage() =>
    GameState.IsGameOver ? nameof(SharedKernel.Turns.GameStage.Finished)
    : GameState.IsInLobby ? GameState.GameStage
    : GameState.PlayStage.ToString();

  private string CurrentRoute() => new Uri(Nav.Uri).AbsolutePath;

  // /games/{id} → id; elsewhere (scoring, about, …) the game the player is still joined to, if any.
  private int? CurrentGameId()
  {
    var segments = new Uri(Nav.Uri).AbsolutePath.Trim('/').Split('/');
    if (segments.Length >= 2 && segments[0] == "games" && int.TryParse(segments[1], out var id))
      return id;
    return GameState.HasJoined && GameState.GameId.Value != 0 ? GameState.GameId.Value : null;
  }
}
