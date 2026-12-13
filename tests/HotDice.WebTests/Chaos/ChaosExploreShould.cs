using System.Globalization;
using FluentAssertions;
using HotDice.Features;
using HotDice.WebTests.Harness.Chaos;
using Xunit.Abstractions;

namespace HotDice.WebTests.Chaos;

/// <summary>
/// #424 phase 2 — the exploratory run. A scripted three-player game is played while a fault schedule,
/// drawn from a seeded RNG (<c>CHAOS_SEED</c>), holds, duplicates and delays broadcasts, notifications
/// and restores, and sends players to the background or away and back. Every fault is released at the
/// end, then the steady state must hold. The seed and the schedule are written to the test output, so a
/// failure reproduces exactly with the same seed and becomes a deterministic experiment.
/// </summary>
/// <remarks>
/// Runs only when <c>CHAOS_SEED</c> is set (the nightly sets it). Faults with an open bug stay out of
/// the schedule until it is fixed, so the run reports new problems: a failing push (#437) and a
/// player abandoning the game (#433).
/// </remarks>
[Collection(ChaosCollection.Name)]
[Trait("Category", "ChaosExplore")]
public class ChaosExploreShould(ChaosAppFixture fixture, ITestOutputHelper output) : ChaosExperiment(fixture)
{
  private const int Moves = 40;
  private const int MaxOpenHolds = 2; // each held notification occupies a Wolverine worker

  private static readonly string[] Pushes = ["DiceRolled", "TableChanged", "TurnChanged"];

  [ChaosExploreFact]
  public async Task KeepTheSteadyStateUnderASeededFaultSchedule()
  {
    var seed = ChaosExploreFactAttribute.Seed;
    output.WriteLine($"CHAOS_SEED={seed}  (repro: CHAOS_SEED={seed} dotnet test tests/HotDice.WebTests --filter Category=ChaosExplore)");
    var rng = new Random(seed); // seeded on purpose: the schedule is the experiment's input

    ChaosPlayer[] players = [await PlayerAsync("Alice"), await PlayerAsync("Bob"), await PlayerAsync("Carol")];
    var seats = new Dictionary<ChaosPlayer, int>();
    var gameId = await StartGameWithAsync(players);
    foreach (var p in players) seats[p] = p.PlayerId;

    var open = new List<(int ReleaseAt, string What, Action Release, Func<Task> Settle)>();
    var away = new Dictionary<ChaosPlayer, Func<Task>>();
    // A player's restores run one at a time (SerialSnapshotReads): while one read is held, every later
    // restore of theirs waits behind it. So each player has at most one held read, it is released
    // before that player leaves or comes back, and restores are awaited only once all are released.
    var heldReads = new Dictionary<ChaosPlayer, HeldResponse>();
    var restores = new List<Task>();
    try
    {
      for (var move = 0; move < Moves; move++)
      {
        await ReleaseDueAsync(move);
        var server = await ReadServerAsync(gameId);
        var inTurn = players.Single(p => seats[p] == server.CurrentPlayerId);
        output.WriteLine($"       server v{server.Version}: {inTurn.Name} in turn, {server.Stage}, table [{string.Join(",", server.TableCenter)}] kept [{string.Join(",", server.DiceKept)}]");
        await InjectAsync(move, inTurn);
        if (away.ContainsKey(inTurn)) await ComeBackAsync(inTurn); // a player away can't take their turn
        await PlayAsync(move, inTurn, server.Stage, server.TurnScore);
      }
    }
    finally
    {
      await ReleaseDueAsync(int.MaxValue);
      foreach (var p in away.Keys.ToList()) await ComeBackAsync(p);
      await Task.WhenAll(restores);
    }

    await AssertSteadyStateAsync(gameId, players);
    output.WriteLine($"steady state held after {Moves} moves");

    async Task InjectAsync(int move, ChaosPlayer inTurn)
    {
      var spectators = players.Where(p => p != inTurn && !away.ContainsKey(p)).ToList();
      var roll = rng.Next(10);
      var holds = open.Count;
      switch (roll)
      {
        case 0 when holds < MaxOpenHolds:
        {
          var message = Pushes[rng.Next(Pushes.Length)];
          var held = Broadcasts.Hold(gameId, message);
          Open(move, $"hold push {message}", held.Release, () => Task.CompletedTask);
          break;
        }

        case 1 when holds < MaxOpenHolds:
        {
          var (name, held) = rng.Next(3) switch
          {
            0 => ("DiceRolled", (IDisposable)Notifications.Hold<GameNotifications.DiceRolled>(gameId)),
            1 => ("TableChanged", Notifications.Hold<GameNotifications.TableChanged>(gameId)),
            _ => ("TurnChanged", Notifications.Hold<GameNotifications.TurnChanged>(gameId)),
          };
          Open(move, $"hold notification {name} before its load", held.Dispose, () => Task.CompletedTask);
          break;
        }

        case 2:
        {
          var message = Pushes[rng.Next(Pushes.Length)];
          Broadcasts.Duplicate(gameId, message);
          Log(move, $"duplicate every {message}");
          break;
        }

        case 3 when spectators.Count > 0:
        {
          var p = spectators[rng.Next(spectators.Count)];
          if (heldReads.ContainsKey(p)) break;
          heldReads[p] = p.Http.HoldResponse(ClientHttpFaults.GameRead(gameId));
          restores.Add(p.RestoreAsync());
          Open(move, $"slow restore for {p.Name}", () => ReleaseRead(p), () => Task.CompletedTask);
          break;
        }

        case 4 when spectators.Count > 0:
        {
          var p = spectators[rng.Next(spectators.Count)];
          ReleaseRead(p);
          await p.Lifecycle.OnBackgroundedAsync();
          away[p] = () => p.Lifecycle.OnForegroundedAsync();
          Log(move, $"{p.Name} goes to the background");
          break;
        }

        case 5 when spectators.Count > 0:
        {
          var p = spectators[rng.Next(spectators.Count)];
          ReleaseRead(p);
          await p.LeaveAsync();
          away[p] = () => p.ReturnAsync(gameId, seats[p]);
          Log(move, $"{p.Name} navigates away");
          break;
        }

        default:
          break;
      }
    }

    async Task PlayAsync(int move, ChaosPlayer p, string stage, int turnScore)
    {
      if (stage == "Keeping")
      {
        await p.SetAsideAScoringDieAsync();
        await p.KeepAsync();
        Log(move, $"{p.Name} keeps");
      }
      else if (turnScore > 0 && rng.Next(2) == 0)
      {
        // the server's turn score: a spectator's local one can be stale
        await p.PassAsync();
        Log(move, $"{p.Name} passes");
      }
      else
      {
        await p.RollAsync();
        Log(move, $"{p.Name} rolls");
      }
    }

    void ReleaseRead(ChaosPlayer p)
    {
      if (heldReads.Remove(p, out var held)) held.Release();
    }

    async Task ComeBackAsync(ChaosPlayer p)
    {
      ReleaseRead(p);
      await away[p]();
      away.Remove(p);
      output.WriteLine($"       {p.Name} comes back");
    }

    async Task ReleaseDueAsync(int move)
    {
      foreach (var due in open.Where(o => o.ReleaseAt <= move).ToList())
      {
        due.Release();
        await due.Settle();
        open.Remove(due);
        output.WriteLine($"       release: {due.What}");
      }
    }

    void Open(int move, string what, Action release, Func<Task> settle)
    {
      var releaseAt = move + 1 + rng.Next(4);
      open.Add((releaseAt, what, release, settle));
      Log(move, $"{what} (until move {releaseAt.ToString(CultureInfo.InvariantCulture)})");
    }

    void Log(int move, string what) => output.WriteLine($"[{move,2}] {what}");
  }
}

/// <summary>The exploratory run: only with <c>CHAOS_SEED</c> set (the nightly sets it from the run).</summary>
public sealed class ChaosExploreFactAttribute : FactAttribute
{
  public static int Seed =>
    int.Parse(Environment.GetEnvironmentVariable("CHAOS_SEED")!, CultureInfo.InvariantCulture);

  public ChaosExploreFactAttribute()
  {
    if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHAOS_SEED")))
      Skip = "Exploratory chaos runs in the chaos nightly; set CHAOS_SEED=<n> to run it locally.";
  }
}
