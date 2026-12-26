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

    /// <summary>Every schema uses its stable identity, name, size, and policy.</summary>
    [Fact]
    public void Schemas_match_their_component_types()
    {
        AssertSchema<Position>(
            ComponentId.Position,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<MovementComponent>(ComponentId.Movement, ComponentFlags.Replicated);
        AssertSchema<VitalPools>(
            ComponentId.Vitals,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<Appearance>(
            ComponentId.Appearance,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<PlayerProfile>(
            ComponentId.PlayerProfile,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<NpcState>(ComponentId.NpcState, ComponentFlags.ServerOnly);
        AssertSchema<PathFollow>(ComponentId.PathFollow, ComponentFlags.ServerOnly);
        AssertSchema<Aggro>(ComponentId.Aggro, ComponentFlags.ServerOnly);
        AssertSchema<AttackState>(ComponentId.Combat, ComponentFlags.ServerOnly);
        AssertSchema<ProgressionState>(
            ComponentId.Progression,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<Spawn>(ComponentId.Spawn, ComponentFlags.ServerOnly);
        AssertSchema<ZoneTransfer>(ComponentId.ZoneTransfer, ComponentFlags.ServerOnly);
        AssertSchema<InventoryState>(
            ComponentId.Inventory,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<EquipmentState>(
            ComponentId.Equipment,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<HotbarState>(
            ComponentId.Hotbar,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<ShopSession>(ComponentId.ShopSession, ComponentFlags.Replicated);
        AssertSchema<GroundItem>(ComponentId.GroundItem, ComponentFlags.Replicated);
        AssertSchema<DialogueSession>(ComponentId.DialogueSession, ComponentFlags.ServerOnly);
        AssertSchema<QuestLog>(
            ComponentId.QuestLog,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<CustomVitals>(
            ComponentId.CustomVitals,
            ComponentFlags.Replicated | ComponentFlags.Persistent);
        AssertSchema<MapAreaContact>(ComponentId.MapAreaContact, ComponentFlags.ServerOnly);
    }

    /// <summary>The catalog registers every component exactly once, in ascending identity order.</summary>
    [Fact]
    public void Catalog_registers_every_component_once()
    {
        var schemas = ComponentSchemaCatalog.All;

        Assert.Equal(32, schemas.Length);

        for (var index = 0; index < schemas.Length; index++)
        {
            Assert.Equal((ushort)(index + 1), schemas[index].Id);
            Assert.False(string.IsNullOrWhiteSpace(schemas[index].Name));
            Assert.True(schemas[index].Size > 0);
        }

        Assert.Equal(schemas.Length, DistinctIdentityCount(schemas));
        Assert.Equal(schemas.Length, DistinctNameCount(schemas));
    }

    /// <summary>The catalog validates itself, including every declared component size.</summary>
    [Fact]
    public void Catalog_validate_succeeds() => ComponentSchemaCatalog.Validate();

    /// <summary>
    /// The registered identities, names, and sizes are a golden table, so an accidental layout or
    /// ordering change fails instead of silently rewriting a persisted contract.
    /// </summary>
    [Fact]
    public void Golden_component_size_table_is_stable()
    {
        (ushort Id, string Name, int Size)[] expected =
        [
            (ComponentId.Position, nameof(Position), 28),
            (ComponentId.Movement, "MovementState", 36),
            (ComponentId.Vitals, nameof(VitalPools), 16),
            (ComponentId.Appearance, nameof(Appearance), 40),
            (ComponentId.PlayerProfile, nameof(PlayerProfile), 88),
            (ComponentId.NpcState, nameof(NpcState), 40),
            (ComponentId.PathFollow, nameof(PathFollow), 12),
            (ComponentId.Aggro, nameof(Aggro), 24),
            (ComponentId.Combat, nameof(AttackState), 56),
            (ComponentId.Progression, nameof(ProgressionState), 168),
            (ComponentId.Spawn, nameof(Spawn), 56),
            (ComponentId.ZoneTransfer, nameof(ZoneTransfer), 44),
            (ComponentId.Inventory, nameof(InventoryState), 600),
            (ComponentId.Equipment, nameof(EquipmentState), 320),
            (ComponentId.Hotbar, nameof(HotbarState), 200),
            (ComponentId.ShopSession, nameof(ShopSession), 20),
            (ComponentId.GroundItem, nameof(GroundItem), 56),
            (ComponentId.DialogueSession, nameof(DialogueSession), 32),
            (ComponentId.QuestLog, nameof(QuestLog), 4608),
            (ComponentId.CustomVitals, nameof(CustomVitals), 112),
            (ComponentId.MapAreaContact, nameof(MapAreaContact), 4),
            (ComponentId.ActiveStatuses, nameof(ActiveStatuses), 896),
            (ComponentId.StatusImmunity, nameof(StatusImmunity), 128),
            (ComponentId.PendingLevelReward, nameof(PendingLevelReward), 8),
            (ComponentId.Spellbook, nameof(Spellbook), 768),
            (ComponentId.Casting, nameof(Casting), 336),
            (ComponentId.EventViews, nameof(EventViews), 560),
            (ComponentId.NpcMind, nameof(NpcMind), 472),
            (ComponentId.Emote, nameof(Emote), 48),
            (ComponentId.HiddenNpcs, nameof(HiddenNpcs), 516),
            (ComponentId.NameStyle, nameof(NameStyle), 72),
            (ComponentId.TextValues, nameof(TextValues), 521),
        ];

        var schemas = ComponentSchemaCatalog.All;

        Assert.Equal(expected.Length, schemas.Length);

        for (var index = 0; index < expected.Length; index++)
        {
            Assert.Equal(expected[index].Id, schemas[index].Id);
            Assert.Equal(expected[index].Name, schemas[index].Name);
            Assert.Equal(expected[index].Size, schemas[index].Size);
        }
    }

    /// <summary>
    /// Every component makes a definite authority-boundary decision: replicated or server-only, never
    /// both and never neither.
    /// </summary>
    [Fact]
    public void Every_component_declares_exactly_one_replication_policy()
    {
        var schemas = ComponentSchemaCatalog.All;

        foreach (var schema in schemas)
        {
            var replicated = schema.Flags.HasFlag(ComponentFlags.Replicated);
            var serverOnly = schema.Flags.HasFlag(ComponentFlags.ServerOnly);

            Assert.True(
                replicated ^ serverOnly,
                $"Component '{schema.Name}' must be exactly one of replicated or server-only.");
        }
    }

    /// <summary>An unknown identity is rejected by both lookup paths.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    [InlineData(ushort.MaxValue)]
    public void Unknown_identity_is_rejected(ushort id)
    {
        Assert.Throws<KeyNotFoundException>(() => ComponentSchemaCatalog.Get(id));
        Assert.False(ComponentSchemaCatalog.TryGet(id, out var schema));
        Assert.Equal(default, schema);
    }

    /// <summary>Known identities resolve through both lookup paths.</summary>
    [Fact]
    public void Known_identity_resolves()
    {
        Assert.True(ComponentSchemaCatalog.TryGet(ComponentId.Vitals, out var schema));
        Assert.Equal(ComponentId.Vitals, schema.Id);
        Assert.Equal(nameof(VitalPools), schema.Name);
        Assert.Equal(ComponentSchemaCatalog.Get(ComponentId.Vitals), schema);
    }

    /// <summary>Components that hold process-local handles or AI state never reach a client.</summary>
    [Fact]
    public void Server_only_components_never_replicate()
    {
        ushort[] serverOnly =
        [
            ComponentId.NpcState,
            ComponentId.PathFollow,
            ComponentId.Aggro,
            ComponentId.Combat,
            ComponentId.Spawn,
            ComponentId.ZoneTransfer,
            ComponentId.DialogueSession,
            ComponentId.MapAreaContact,
        ];

        foreach (var id in serverOnly)
        {
            var flags = ComponentSchemaCatalog.Get(id).Flags;

            Assert.True(flags.HasFlag(ComponentFlags.ServerOnly));
            Assert.False(flags.HasFlag(ComponentFlags.Replicated));
        }
    }

    /// <summary>Character state that must survive a restart is replicated and persistent.</summary>
    [Fact]
    public void Durable_character_components_are_replicated_and_persistent()
    {
        ushort[] durable =
        [
            ComponentId.Position,
            ComponentId.Vitals,
            ComponentId.Appearance,
            ComponentId.PlayerProfile,
            ComponentId.Progression,
            ComponentId.Inventory,
            ComponentId.Equipment,
            ComponentId.Hotbar,
            ComponentId.QuestLog,
            ComponentId.CustomVitals,
        ];

        foreach (var id in durable)
        {
            var flags = ComponentSchemaCatalog.Get(id).Flags;

            Assert.True(flags.HasFlag(ComponentFlags.Replicated));
            Assert.True(flags.HasFlag(ComponentFlags.Persistent));
            Assert.False(flags.HasFlag(ComponentFlags.ServerOnly));
        }
    }

    /// <summary>Ephemeral replicated state is visible to clients but never persisted.</summary>
    [Fact]
    public void Ephemeral_components_are_not_persistent()
    {
        Assert.Equal(ComponentFlags.Replicated, ComponentSchemaCatalog.Get(ComponentId.Movement).Flags);
        Assert.Equal(ComponentFlags.Replicated, ComponentSchemaCatalog.Get(ComponentId.ShopSession).Flags);
        Assert.Equal(ComponentFlags.Replicated, ComponentSchemaCatalog.Get(ComponentId.GroundItem).Flags);
    }

    private static void AssertSchema<T>(ushort id, ComponentFlags flags)
        where T : unmanaged
    {
        var schema = ComponentSchemaCatalog.Get(id);

        Assert.Equal(id, schema.Id);
        Assert.Equal(typeof(T).Name, schema.Name);
        Assert.Equal(Unsafe.SizeOf<T>(), schema.Size);
        Assert.Equal(flags, schema.Flags);
    }

    private static void AssertUnmanaged<T>()
        where T : unmanaged
    {
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<T>());
    }

    private static int DistinctIdentityCount(ReadOnlySpan<ComponentSchema> schemas)
    {
        var count = 0;

        for (var index = 0; index < schemas.Length; index++)
        {
            var seen = false;

            for (var earlier = 0; earlier < index && !seen; earlier++)
            {
                seen = schemas[earlier].Id == schemas[index].Id;
            }

            count += seen ? 0 : 1;
        }

        return count;
    }

    private static int DistinctNameCount(ReadOnlySpan<ComponentSchema> schemas)
    {
        var count = 0;

        for (var index = 0; index < schemas.Length; index++)
        {
            var seen = false;

            for (var earlier = 0; earlier < index && !seen; earlier++)
            {
                seen = string.Equals(schemas[earlier].Name, schemas[index].Name, StringComparison.Ordinal);
            }

            count += seen ? 0 : 1;
        }

        return count;
    }
}
