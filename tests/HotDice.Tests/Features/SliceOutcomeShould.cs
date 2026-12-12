using FluentAssertions;
using HotDice.Domain.GameAggregate;
using HotDice.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;
using V1 = HotDice.Domain.GameAggregate.GameEvents.V1;

namespace HotDice.Tests.Features;

// #242 — SliceOutcome is where every mutating slice turns decided events into the HTTP result, the
// events to append and the cascaded notifications, so it is where the telemetry contract is stamped.
public class SliceOutcomeShould
{
  private static readonly GameState Loaded = new() { Code = 42, Version = 5 };

  [Fact]
  public void StampTheNotificationWithTheVersionsTheCommandAppends()
  {
    var (_, _, notification, rejected) = SliceOutcome.From(
      Loaded, [new V1.DiceSetAside(1, 5), new V1.DiceReturned(1, 5)], _ => 0,
      new GameNotifications.TableChanged(42));

    notification!.FirstVersion.Should().Be(6);
    notification.LastVersion.Should().Be(7);
    notification.GameId.Should().Be(42);
    rejected.Should().BeNull();
  }

  [Fact]
  public void LeaveTheRangeUnknown_WhenTheSnapshotPredatesVersion()
  {
    var stale = Loaded with { Version = 0 };

    var (_, _, notification, _) = SliceOutcome.From(
      stale, [new V1.DiceSetAside(1, 5)], _ => 0, new GameNotifications.TableChanged(42));

    notification!.FirstVersion.Should().Be(0);
    notification.LastVersion.Should().Be(0);
  }

  // #422 — the response is mapped from the in-memory fold, so it must carry the version the stream
  // reaches after the append (loaded + events), the same one the broadcast's re-read carries.
  [Fact]
  public void MapTheResponseFromTheStateAtItsPostAppendVersion()
  {
    var (result, _, _, _) = SliceOutcome.From(
      Loaded, [new V1.DiceSetAside(1, 5), new V1.DiceReturned(1, 5)], s => s.Version,
      new GameNotifications.TableChanged(42));

    result.Result.Should().BeOfType<Ok<long>>().Which.Value.Should().Be(7);
  }

  [Fact]
  public void MapTheResponseWithAnUnknownVersion_WhenTheSnapshotPredatesVersion()
  {
    var (result, _, _, _) = SliceOutcome.From(
      Loaded with { Version = 0 }, [new V1.DiceSetAside(1, 5)], s => s.Version,
      new GameNotifications.TableChanged(42));

    result.Result.Should().BeOfType<Ok<long>>().Which.Value.Should().Be(0);
  }

  [Fact]
  public void CascadeTheRejectedRuleInsteadOfTheNotification_WhenTheDeciderRejects()
  {
    var (result, events, notification, rejected) = SliceOutcome.From(
      Loaded, [new V1.PlayedOutOfTurn(TriedToPlay: 2, ExpectedPlayer: 1)], _ => 0,
      new GameNotifications.DiceRolled(42));

    result.Result.Should().BeOfType<ProblemHttpResult>().Which.ProblemDetails.Title.Should().Be("PlayedOutOfTurn");
    events.Should().BeEmpty();
    notification.Should().BeNull();
    rejected.Should().Be(new GameNotifications.CommandRejected(42, 2, "PlayedOutOfTurn"));
  }
}
