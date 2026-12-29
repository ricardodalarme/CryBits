using System.Runtime.CompilerServices;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Equipment;

namespace CryBits.Gameplay.Shared.Social;

/// <summary>The inline storage of the worn items one inspection carries.</summary>
[InlineArray(EquipmentState.Capacity)]
public struct InspectedItems
{
    private ContentId<ItemDefinition> _element0;
}

/// <summary>A fact for one player: what another one leaves open. Clients get <see cref="InspectionNotice"/>.</summary>
/// <param name="Viewer">Who asked.</param>
/// <param name="Name">The name of the player looked at.</param>
/// <param name="Class">Their class.</param>
/// <param name="Title">The key of the words under their name, or empty.</param>
/// <param name="Level">Their level, or zero when they keep it to themself.</param>
/// <param name="ShowsEquipment">Whether they let others see what they wear.</param>
/// <param name="Items">The worn items, by slot.</param>
/// <param name="About">The words about themself.</param>
/// <param name="Tick">The tick.</param>
public readonly record struct PlayerInspectedEvent(
    EntityHandle Viewer,
    FixedString64 Name,
    ContentId<ClassDefinition> Class,
    FixedString64 Title,
    int Level,
    bool ShowsEquipment,
    InspectedItems Items,
    FixedString256 About,
    Tick Tick
);
