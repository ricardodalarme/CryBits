using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Testing.Hashing;
using MovementComponent = CryBits.Contracts.Movement.MovementState;
using VitalsComponent = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Simulation.Tests.Harness;

/// <summary>
/// Pins the canonical iteration of <see cref="CanonicalStateHasher"/>: the fingerprint depends only on the
/// logical state, never on insertion order, removal history, dense column order, or registration order.
/// </summary>
public sealed class CanonicalStateHasherTests
{
    private static readonly MapId Map = new(Guid.Parse("1a2b3c4d-5e6f-4071-82a3-b4c5d6e7f809"));

    private static readonly ContentId<ItemDefinition> Item =
        new(Guid.Parse("4d5e6f70-8192-43a4-95d6-e7f809101112"));

    /// <summary>Two worlds with the same logical state hash identically regardless of mutation order.</summary>
    [Fact]
    public void Hash_is_independent_of_insertion_removal_and_registration_order()
    {
        var (first, _) = BuildWorld(forward: true);
        var (second, _) = BuildWorld(forward: false);

        Assert.Equal(CanonicalStateHasher.Hash(first), CanonicalStateHasher.Hash(second));
    }

    /// <summary>A changed component field changes the fingerprint.</summary>
    [Fact]
    public void Hash_changes_when_a_component_field_changes()
    {
        var (world, first) = BuildWorld(forward: true);
        var (reference, _) = BuildWorld(forward: true);

        var baseline = CanonicalStateHasher.Hash(world);
        Assert.Equal(baseline, CanonicalStateHasher.Hash(reference));

        using (var write = world.Write<VitalsComponent>(first))
        {
            write.Value = new VitalsComponent(9, 9, 9, 9);
        }

        Assert.NotEqual(baseline, CanonicalStateHasher.Hash(world));
    }

    /// <summary>A changed inventory slot changes the fingerprint.</summary>
    [Fact]
    public void Hash_covers_every_inventory_slot()
    {
        var (world, first) = BuildWorld(forward: true);

        var baseline = CanonicalStateHasher.Hash(world);
        using (var write = world.Write<InventoryState>(first))
        {
            write.Value = write.Value.WithSlot(0, new ItemStack(Item, 9));
        }

        Assert.NotEqual(baseline, CanonicalStateHasher.Hash(world));
    }

    /// <summary>The component schema identity is stable, non-empty, and content-schema sensitive.</summary>
    [Fact]
    public void Schema_hashes_are_stable_and_version_sensitive()
    {
        var componentSchema = HarnessSchemaHashes.ComponentSchemaHash();

        Assert.Equal(componentSchema, HarnessSchemaHashes.ComponentSchemaHash());
        Assert.NotEqual(ContentHash.Empty, componentSchema);

        var current = HarnessSchemaHashes.Capture(HarnessFixtures.Content());
        var next = HarnessSchemaHashes.Capture(HarnessFixtures.Content(
            schemaVersion: new CryBits.Content.Catalogs.ContentSchemaVersion(
                CryBits.Content.Catalogs.ContentSchemaVersion.Current.Value + 1)));

        Assert.Equal(current.ComponentSchema, next.ComponentSchema);
        Assert.NotEqual(current.ContentSchema, next.ContentSchema);
        Assert.NotEqual(current.Combined, next.Combined);
    }

    /// <summary>Builds a world whose logical state is identical in both mutation orders.</summary>
    /// <param name="forward">
    /// <see langword="true"/> to register and add components in ascending order, <see langword="false"/> to
    /// reverse both and to churn one dense entry with a remove/add pair.
    /// </param>
    /// <returns>The world and its first entity.</returns>
    private static (World World, EntityHandle First) BuildWorld(bool forward)
    {
        var world = new World();

        if (forward)
        {
            world.Components.Register<Position>(ComponentId.Position);
            world.Components.Register<MovementComponent>(ComponentId.Movement);
            world.Components.Register<VitalsComponent>(CryBits.Contracts.Modules.RpgShared.Model.Components.NumberOf<CryBits.Contracts.Vitals.VitalPools>());
            world.Components.Register<InventoryState>(ComponentId.Inventory);
        }
        else
        {
            world.Components.Register<InventoryState>(ComponentId.Inventory);
            world.Components.Register<VitalsComponent>(CryBits.Contracts.Modules.RpgShared.Model.Components.NumberOf<CryBits.Contracts.Vitals.VitalPools>());
            world.Components.Register<MovementComponent>(ComponentId.Movement);
            world.Components.Register<Position>(ComponentId.Position);
        }

        var first = world.Create(Key(1));
        var second = world.Create(Key(2));
        var third = world.Create(Key(3));

        // A throwaway entity churns the entity slots and every registered column's dense order.
        var throwaway = world.Create(Key(4));
        world.Add(throwaway, new VitalsComponent(1, 2, 3, 4));
        world.Destroy(throwaway);

        var fourth = world.Create(Key(5));
        var handles = new[] { first, second, third, fourth };

        if (forward)
        {
            for (var index = 0; index < handles.Length; index++)
            {
                AddAll(world, handles[index], reverse: false);
            }
        }
        else
        {
            for (var index = handles.Length - 1; index >= 0; index--)
            {
                AddAll(world, handles[index], reverse: true);
            }

            // Removing and re-adding the same value moves the dense entry without changing the state.
            var vitals = world.Read<VitalsComponent>(second);
            world.Remove<VitalsComponent>(second);
            world.Add(second, vitals);
        }

        return (world, first);
    }

    /// <summary>Adds the fixed component set of one entity.</summary>
    private static void AddAll(World world, EntityHandle handle, bool reverse)
    {
        var slot = (int)handle.Index;
        var position = new Position(Map, new WorldPosition(slot * 32, slot * 32), Direction.Down);
        var movement = new MovementComponent(0, MovementMode.Walk, 140, Moving: false);
        var vitals = new VitalsComponent(100 + slot, 50, 100, 50);
        var inventory = InventoryState.Empty.WithSlot(0, new ItemStack(Item, slot + 1));

        if (reverse)
        {
            world.Add(handle, inventory);
            world.Add(handle, vitals);
            world.Add(handle, movement);
            world.Add(handle, position);
            return;
        }

        world.Add(handle, position);
        world.Add(handle, movement);
        world.Add(handle, vitals);
        world.Add(handle, inventory);
    }

    /// <summary>Creates a deterministic, non-empty entity key.</summary>
    private static EntityKey Key(byte value) => new(new Guid(value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
}
