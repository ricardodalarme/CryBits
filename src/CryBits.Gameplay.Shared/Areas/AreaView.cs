using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Areas;

/// <summary>
/// The public, client-visible state of one persistent ground area or trap. It carries everything the game
/// window needs to draw the shape and its warning runway, without exposing the server-only effects or
/// the owner's durable identity. A player's own and party areas are named separately in that player's
/// <see cref="AreaFriends"/> component, which only that player receives, so hidden owners and hidden
/// traps do not leak keys through the public view.
/// </summary>
/// <param name="Definition">The area definition the entity was created from.</param>
/// <param name="Shape">The shape of the area.</param>
/// <param name="RadiusTiles">The current circle radius in tiles.</param>
/// <param name="LengthTiles">The current line or cone length in tiles.</param>
/// <param name="WidthTiles">The current line or rectangle width in tiles.</param>
/// <param name="HeightTiles">The current rectangle height in tiles.</param>
/// <param name="StartTick">The tick the area was created and its warning began.</param>
/// <param name="WarningUntilTick">The tick the warning ends and the first pulse may fire.</param>
/// <param name="NextPulseTick">The tick the next pulse runs.</param>
/// <param name="PulseIntervalTicks">The pause between pulses, in ticks.</param>
/// <param name="PulsesLeft">How many pulses remain, or <c>-1</c> until the source leaves.</param>
/// <param name="Targets">Who the area affects; a non-identity audience marker shared with future hidden-trap rules.</param>
[Component("rpg.area_view", SeenBy = Audience.Everyone)]
public readonly record struct AreaView(
    ContentId<AreaDefinition> Definition,
    AreaShape Shape,
    int RadiusTiles,
    int LengthTiles,
    int WidthTiles,
    int HeightTiles,
    long StartTick,
    long WarningUntilTick,
    long NextPulseTick,
    int PulseIntervalTicks,
    int PulsesLeft,
    AreaTargets Targets
);
