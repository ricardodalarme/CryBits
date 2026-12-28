using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Social;

/// <summary>What the player who looked is told; see <see cref="PlayerInspectedEvent"/>.</summary>
/// <param name="Viewer">Who asked.</param>
/// <param name="Name">The name of the player looked at.</param>
/// <param name="Class">Their class.</param>
/// <param name="Title">The key of the words under their name, or empty.</param>
/// <param name="Level">Their level, or zero when they keep it to themself.</param>
/// <param name="ShowsEquipment">Whether they let others see what they wear.</param>
/// <param name="Items">The worn items, by slot.</param>
/// <param name="About">The words about themself.</param>
/// <param name="Tick">The tick.</param>
[Event("rpg.player_inspected")]
public readonly partial record struct InspectionNotice(
    EntityHandle Viewer,
    string Name,
    ContentId<ClassDefinition> Class,
    string Title,
    int Level,
    bool ShowsEquipment,
    InspectedItems Items,
    string About,
    Tick Tick
);
