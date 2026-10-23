using CryBits.Simulation.Contracts.Components;
using System.Runtime.CompilerServices;
using Vitals = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Tests.Components;

/// <summary>Verifies the component catalog and the unmanaged layout of every component.</summary>
public sealed class ComponentSchemaTests
{
    /// <summary>Every component is an unmanaged struct with no managed references inside it.</summary>
    [Fact]
    public void Every_component_is_unmanaged()
    {
        AssertUnmanaged<Position>();
        AssertUnmanaged<Movement>();
        AssertUnmanaged<Vitals>();
        AssertUnmanaged<Appearance>();
        AssertUnmanaged<PlayerProfile>();
        AssertUnmanaged<NpcState>();
        AssertUnmanaged<PathFollow>();
        AssertUnmanaged<Aggro>();
        AssertUnmanaged<Combat>();
        AssertUnmanaged<Progression>();
        AssertUnmanaged<Spawn>();
        AssertUnmanaged<ZoneTransfer>();
        AssertUnmanaged<InventoryState>();
        AssertUnmanaged<EquipmentState>();
        AssertUnmanaged<HotbarState>();
        AssertUnmanaged<ShopSession>();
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
        AssertSchema<Movement>(ComponentId.Movement, ComponentFlags.Replicated);
        AssertSchema<Vitals>(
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
        AssertSchema<Combat>(ComponentId.Combat, ComponentFlags.ServerOnly);
        AssertSchema<Progression>(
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
    }

    /// <summary>The catalog registers every component exactly once, in ascending identity order.</summary>
    [Fact]
    public void Catalog_registers_every_component_once()
    {
        var schemas = ComponentSchemaCatalog.All;

        Assert.Equal(16, schemas.Length);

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

    /// <summary>An unknown identity is rejected by both lookup paths.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(17)]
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
        Assert.Equal(nameof(Vitals), schema.Name);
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
