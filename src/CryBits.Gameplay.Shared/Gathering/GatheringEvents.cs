using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Gathering;

/// <summary>A fact for one player: a gathering finished and gave this.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Spot">The kind of spot.</param>
/// <param name="Item">The item received, or empty when nothing was found.</param>
/// <param name="Amount">How many.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.gathered")]
public readonly partial record struct GatheredEvent(
    EntityHandle Entity,
    ContentId<GatheringDefinition> Spot,
    ContentId<ItemDefinition> Item,
    int Amount,
    Tick Tick
);
