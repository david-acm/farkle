namespace HotDice.SharedKernel.Turns;

/// <summary>Which of the three turn actions are valid right now.</summary>
public readonly record struct ActionAvailability(bool CanRoll, bool CanKeep, bool CanPass);

/// <summary>
/// Pure, infra-free single source of truth for "which turn actions are allowed at this stage".
/// Shared by the domain (<c>GameValidator</c>'s <c>SingleRoll</c> / <c>PlayerCanPass</c> delegate
/// to it, still emitting their specific error events) and the client (<c>GameState</c> maps its
/// state into it to gate the Roll / Keep / Pass buttons). Mirrors the existing
/// <c>ScoreCalculator</c> precedent, which is shared the same way.
///
/// This owns only the stage rule; layering "it's my turn" on top is each side's own concern, so
/// off-turn everything is disabled regardless of what this returns.
/// </summary>
public static class TurnActionPolicy
{
    /// <summary>
    /// Evaluates which of the three turn actions (Roll / Keep / Pass) are valid right now, from
    /// the game stage plus whether the player has acted this turn and whether the staged selection
    /// scores. Layer "it's my turn" on top of the result — off-turn, every action is disabled.
    /// </summary>
    /// <param name="stage">The game stage.</param>
    /// <param name="hasActedThisTurn">
    /// Whether the player has already rolled or kept this turn (the domain's "last event is a
    /// Roll or Keep"). Gates Pass: you may only pass once you've committed to a roll this turn.
    /// </param>
    /// <param name="selectionScores">
    /// Whether the currently staged dice selection scores (the shared <c>ScoreCalculator.CanKeep</c>).
    /// Gates Keep.
    /// </param>
    /// <param name="diceKeptThisTurn">
    /// How many dice the player has kept so far this turn (#409). With <paramref name="hasActedThisTurn"/>
    /// it tells whether leftover dice of the current roll can still be kept while awaiting a roll —
    /// see <see cref="CanSelectDice"/>. Defaults to 0 (nothing kept), which keeps Keep off in Rolling.
    /// </param>
    public static ActionAvailability Evaluate(
        GameStage stage, bool hasActedThisTurn, bool selectionScores, int diceKeptThisTurn = 0) =>
        stage switch
        {
            // Awaiting a roll (turn start, or after a keep) — you can roll, and you can pass only
            // once you've acted this turn. After a keep you may also keep more scoring dice left
            // over from the same roll (#409) until you roll again.
            GameStage.Rolling => new ActionAvailability(
                CanRoll: true,
                CanKeep: selectionScores && CanSelectDice(stage, hasActedThisTurn, diceKeptThisTurn),
                CanPass: hasActedThisTurn),

            // Dice are on the table — no second roll before a keep; keep only if the selection
            // scores; pass allowed.
            GameStage.Keeping => new ActionAvailability(
                CanRoll: false,
                CanKeep: selectionScores,
                CanPass: hasActedThisTurn),

            // None / Finished / WaitingForPlayers — no in-turn action is valid.
            _ => new ActionAvailability(false, false, false)
        };

    /// <summary>
    /// Whether the dice on the table are the unkept dice of the in-turn player's latest roll, so they
    /// may be set aside and kept (#409). True while keeping a fresh roll, and after a keep until the
    /// next roll — unless that keep used every remaining die (hot dice: the table only echoes the
    /// kept dice). False at turn start, where the table still shows the previous player's dice.
    /// </summary>
    /// <param name="stage">The game stage.</param>
    /// <param name="hasActedThisTurn">Whether the player has rolled or kept this turn.</param>
    /// <param name="diceKeptThisTurn">
    /// How many dice the player has kept so far this turn. A multiple of six means the last keep used
    /// every die of its roll (each roll throws six minus the dice kept since the last hot dice).
    /// </param>
    public static bool CanSelectDice(GameStage stage, bool hasActedThisTurn, int diceKeptThisTurn) =>
        stage switch
        {
            GameStage.Keeping => true,
            GameStage.Rolling => hasActedThisTurn && diceKeptThisTurn % 6 != 0,
            _ => false
        };
}
