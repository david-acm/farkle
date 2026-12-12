using HotDice.Domain.GameAggregate;

namespace HotDice.Features.AbandonGame;

// The AbandonGame slice's write-side input, built by the endpoint from the route.
public record AbandonGameCommand(GameId GameId, PlayerId PlayerId);
