using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Shared.Tests.Components;

/// <summary>Verifies that component defaults are meaningful and that names round-trip.</summary>
public sealed class ComponentDefaultsTests
{
    /// <summary>A default entity state never claims to be alive, placed, or engaged.</summary>
    [Fact]
    public void Default_component_values_are_safe()
    {
        Assert.True(default(Position).Map.IsEmpty);
        Assert.Equal(TilePosition.Zero, default(Position).Tile);
        Assert.Equal(WorldPosition.Zero, default(Position).World);
        Assert.Equal(Direction.None, default(Position).Facing);

        Assert.False(default(MovementState).Moving);
        Assert.Equal(0, default(MovementState).SpeedUnitsPerTick);
        Assert.Equal(MovementMode.Walk, default(MovementState).Mode);

        Assert.True(default(VitalPools).IsDead);
        Assert.Equal(0, default(VitalPools).MaxHp);

        Assert.True(default(Appearance).Sprite.IsEmpty);

        Assert.True(default(PlayerProfile).Name.IsEmpty);
        Assert.True(default(PlayerProfile).Class.IsEmpty);
        Assert.Equal(0, default(PlayerProfile).AccessLevel);

        Assert.True(default(NpcState).Definition.IsEmpty);

        // A default handle is not EntityHandle.None, so handle-bearing components are always
        // constructed with the explicit sentinel instead of relying on default.
        Assert.False(default(EntityHandle).IsNone);
        Assert.Equal(EntityHandle.None, new NpcState(default, EntityHandle.None, -1, 0).Target);
        Assert.Equal(EntityHandle.None, new Aggro(EntityHandle.None, 0, 0).Target);
        Assert.Equal(EntityHandle.None, new AttackState(EntityHandle.None, 0, 0).Target);

        Assert.Equal(0, default(ProgressionState).Level);
        Assert.Equal(0, default(ProgressionState).Experience);
        Assert.Equal(0, default(ProgressionState).StatPoints);

        Assert.True(default(Spawn).Definition.IsEmpty);
        Assert.Equal(0, default(Spawn).RespawnSeconds);

        Assert.False(default(ZoneTransfer).HasTarget);
        Assert.True(default(ZoneTransfer).TargetZone.IsEmpty);
        Assert.True(default(ZoneTransfer).TargetMap.IsEmpty);
        Assert.Equal(TransferState.Requested, default(ZoneTransfer).State);

        Assert.False(default(ShopSession).IsOpen);
        Assert.True(default(ShopSession).Shop.IsEmpty);

        Assert.False(default(PathFollow).Active);
    }

    /// <summary>A default slot collection can be read without a null reference or an exception.</summary>
    [Fact]
    public void Default_slot_collections_are_readable()
    {
        var inventory = default(InventoryState);
        var equipment = default(EquipmentState);
        var hotbar = default(HotbarState);

        Assert.Equal(InventoryState.Capacity, inventory.Slots.Length);
        Assert.Equal(EquipmentState.Capacity, equipment.Slots.Length);
        Assert.Equal(HotbarState.Capacity, hotbar.Slots.Length);

        Assert.True(inventory.GetSlot(0).IsEmpty);
        Assert.True(inventory.GetSlot(InventoryState.Capacity - 1).IsEmpty);
        Assert.True(equipment.Get(EquipmentSlot.Accessory).IsEmpty);
        Assert.True(hotbar.Get(HotbarState.Capacity - 1).IsEmpty);
    }

    /// <summary>The enum defaults name the safest member instead of an invalid value.</summary>
    [Fact]
    public void Enum_defaults_are_valid_members()
    {
        Assert.True(Enum.IsDefined(default(MovementMode)));
        Assert.True(Enum.IsDefined(default(TransferState)));
        Assert.True(Enum.IsDefined(default(SlotType)));
        Assert.Equal(MovementMode.Walk, default);
        Assert.Equal(TransferState.Requested, default);
        Assert.Equal(SlotType.Inventory, default);
    }

    /// <summary>An open session requires a non-empty shop and the open flag together.</summary>
    [Fact]
    public void Shop_session_only_reports_open_when_both_fields_agree()
    {
        var shop = ContentId<ShopDefinition>.New();

        Assert.True(new ShopSession(shop, Open: true).IsOpen);
        Assert.False(new ShopSession(shop, Open: false).IsOpen);
        Assert.False(new ShopSession(default, Open: true).IsOpen);
        Assert.False(default(ShopSession).IsOpen);
    }

    /// <summary>The hotbar binding carries no slot index; its position in the hotbar is the index.</summary>
    [Fact]
    public void Hotbar_binding_is_positional_and_carries_no_index()
    {
        var item = ContentId<ItemDefinition>.New();
        var binding = new HotbarSlot(item, SlotType.Equipment);
        var hotbar = HotbarState.Empty.With(7, binding);

        Assert.Equal(binding, hotbar.Get(7));
        Assert.NotEqual(binding, hotbar.Get(6));
        Assert.Equal(SlotType.Equipment, hotbar.Get(7).Type);
    }

    /// <summary>A player name round-trips through the inline fixed string.</summary>
    [Fact]
    public void Player_profile_round_trips_a_name()
    {
        var classId = ContentId<ClassDefinition>.New();
        var profile = new PlayerProfile(FixedString64.From("Aragorn"), classId, 3);

        Assert.Equal("Aragorn", profile.Name.ToString());
        Assert.Equal(7, profile.Name.Length);
        Assert.Equal(classId, profile.Class);
        Assert.Equal(3, profile.AccessLevel);
        Assert.Equal(FixedString64.From("Aragorn"), profile.Name);
    }

    /// <summary>A multi-byte name round-trips unchanged.</summary>
    [Fact]
    public void Player_profile_round_trips_a_multibyte_name()
    {
        var profile = new PlayerProfile(FixedString64.From("Éomer"), default, 0);

        Assert.Equal("Éomer", profile.Name.ToString());
        Assert.Equal(6, profile.Name.Length);
        Assert.False(profile.Name.IsEmpty);
    }

    /// <summary>A name longer than the fixed capacity is truncated without breaking UTF-8.</summary>
    [Fact]
    public void Player_profile_truncates_a_long_name()
    {
        var profile = new PlayerProfile(FixedString64.From(new string('a', 200)), default, 0);

        Assert.Equal(FixedString64.Capacity, profile.Name.Length);
        Assert.Equal(new string('a', FixedString64.Capacity), profile.Name.ToString());
    }

    /// <summary>A component with a name compares by value, including the name bytes.</summary>
    [Fact]
    public void Player_profile_equality_includes_the_name()
    {
        var classId = ContentId<ClassDefinition>.New();
        var first = new PlayerProfile(FixedString64.From("Aragorn"), classId, 0);
        var second = new PlayerProfile(FixedString64.From("Aragorn"), classId, 0);
        var other = new PlayerProfile(FixedString64.From("Boromir"), classId, 0);

        Assert.Equal(first, second);
        Assert.NotEqual(first, other);
    }
}
