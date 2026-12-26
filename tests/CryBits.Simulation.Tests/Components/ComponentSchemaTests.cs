using CryBits.Contracts.Ai;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Events;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Statuses;
using CryBits.Contracts.Vitals;
using CryBits.Contracts.Spells;
using CryBits.Contracts.Components;
using System.Runtime.CompilerServices;
using MovementComponent = CryBits.Contracts.Movement.MovementState;
using VitalPools = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Simulation.Tests.Components;

/// <summary>Verifies the component catalog and the unmanaged layout of every component.</summary>
public sealed class ComponentSchemaTests
{
    /// <summary>Every component is an unmanaged struct with no managed references inside it.</summary>
    [Fact]
    public void Every_component_is_unmanaged()
    {
        AssertUnmanaged<Position>();
        AssertUnmanaged<MovementComponent>();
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
