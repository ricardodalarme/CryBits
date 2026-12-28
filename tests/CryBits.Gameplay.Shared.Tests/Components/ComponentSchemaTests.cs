using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Contracts.Components;
using System.Runtime.CompilerServices;

namespace CryBits.Gameplay.Shared.Tests.Components;

/// <summary>Verifies the component catalog and the unmanaged layout of every component.</summary>
public sealed class ComponentSchemaTests
{
    /// <summary>Every component is an unmanaged struct with no managed references inside it.</summary>
    [Fact]
    public void Every_component_is_unmanaged()
    {
        AssertUnmanaged<Position>();
        AssertUnmanaged<MovementState>();
        AssertUnmanaged<VitalPools>();
        AssertUnmanaged<Appearance>();
        AssertUnmanaged<PlayerProfile>();
        AssertUnmanaged<NpcState>();
        AssertUnmanaged<PathFollow>();
        AssertUnmanaged<Aggro>();
        AssertUnmanaged<AttackState>();
        AssertUnmanaged<ProgressionState>();
        AssertUnmanaged<Spawn>();
        AssertUnmanaged<ZoneTransfer>();
        AssertUnmanaged<InventoryState>();
        AssertUnmanaged<EquipmentState>();
        AssertUnmanaged<HotbarState>();
        AssertUnmanaged<ShopSession>();
        AssertUnmanaged<GroundItem>();
        AssertUnmanaged<DialogueSession>();
        AssertUnmanaged<QuestLog>();
        AssertUnmanaged<CustomVitals>();
        AssertUnmanaged<MapAreaContact>();
        AssertUnmanaged<AreaState>();
        AssertUnmanaged<AreaContact>();
        AssertUnmanaged<AreaView>();
        AssertUnmanaged<AreaFriends>();
        AssertUnmanaged<QuestEntry>();
        AssertUnmanaged<ItemStack>();
        AssertUnmanaged<HotbarSlot>();
        AssertUnmanaged<MovementMode>();
        AssertUnmanaged<TransferState>();
        AssertUnmanaged<SlotType>();
    }

    private static void AssertUnmanaged<T>()
        where T : unmanaged
    {
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<T>());
    }
}
