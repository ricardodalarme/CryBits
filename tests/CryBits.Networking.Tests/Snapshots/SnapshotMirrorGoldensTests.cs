using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>
/// Goldens that pin the protocol-local mirror of simulation wire identities.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="EntityKind"/>, <see cref="SnapshotComponentId"/>, and
/// <see cref="SnapshotFlags"/> duplicate numeric values owned by
/// <c>CryBits.Contracts</c> because the protocol layer must not
/// reference the simulation (layer inversion). The architectural guard project
/// has no project references either, so a cross-assembly comparison is not
/// possible without adding a reference that is out of scope for W5-D.
/// </para>
/// <para>
/// These goldens pin the wire numbers on the protocol side. They cannot detect a
/// simulation renumbering: a drift there would still pass here. The residual risk
/// is recorded for the composition-root owner who maps simulation kinds and
/// component ids onto these values.
/// </para>
/// </remarks>
public sealed class SnapshotMirrorGoldensTests
{
    [Theory]
    [InlineData(EntityKind.Player, 0)]
    [InlineData(EntityKind.Npc, 1)]
    [InlineData(EntityKind.GroundItem, 2)]
    [InlineData(EntityKind.Effect, 3)]
    public void EntityKind_NumericValuesArePinned(EntityKind kind, byte expected)
    {
        Assert.Equal(expected, (byte)kind);
    }

    [Theory]
    [InlineData(SnapshotComponentId.Position, 1)]
    [InlineData(SnapshotComponentId.Movement, 2)]
    [InlineData(SnapshotComponentId.Vitals, 3)]
    [InlineData(SnapshotComponentId.Appearance, 4)]
    [InlineData(SnapshotComponentId.PlayerProfile, 5)]
    [InlineData(SnapshotComponentId.NpcState, 6)]
    [InlineData(SnapshotComponentId.PathFollow, 7)]
    [InlineData(SnapshotComponentId.Aggro, 8)]
    [InlineData(SnapshotComponentId.Combat, 9)]
    [InlineData(SnapshotComponentId.Progression, 10)]
    [InlineData(SnapshotComponentId.Spawn, 11)]
    [InlineData(SnapshotComponentId.ZoneTransfer, 12)]
    [InlineData(SnapshotComponentId.Inventory, 13)]
    [InlineData(SnapshotComponentId.Equipment, 14)]
    [InlineData(SnapshotComponentId.Hotbar, 15)]
    [InlineData(SnapshotComponentId.ShopSession, 16)]
    [InlineData(SnapshotComponentId.GroundItem, 17)]
    [InlineData(SnapshotComponentId.DialogueSession, 18)]
    [InlineData(SnapshotComponentId.QuestLog, 19)]
    public void ComponentId_NumericValuesArePinned(ushort actual, ushort expected)
    {
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ComponentId_HighestIsTheLastDeclaredId()
    {
        Assert.Equal(19, SnapshotComponentId.Highest);
        Assert.True(SnapshotComponentId.IsKnown(SnapshotComponentId.Position));
        Assert.True(SnapshotComponentId.IsKnown(SnapshotComponentId.Highest));
        Assert.False(SnapshotComponentId.IsKnown(0));
        Assert.False(SnapshotComponentId.IsKnown(SnapshotComponentId.Highest + 1));
    }

    [Fact]
    public void SnapshotFlags_NumericValuesArePinned()
    {
        Assert.Equal(0, (byte)SnapshotFlags.None);
        Assert.Equal(1, (byte)SnapshotFlags.Keyframe);
        Assert.Equal(2, (byte)SnapshotFlags.Fragment);
        Assert.Equal(4, (byte)SnapshotFlags.HasSocial);
    }

    [Fact]
    public void DefaultSpawnPolicy_NeverRequiresServerOnlyComponents()
    {
        ulong serverOnly = SnapshotComponentId.Mask(SnapshotComponentId.PathFollow)
            | SnapshotComponentId.Mask(SnapshotComponentId.Aggro);

        foreach (EntityKind kind in Enum.GetValues<EntityKind>())
        {
            Assert.Equal(0UL, SnapshotSpawnPolicy.Default.RequiredMask(kind) & serverOnly);
        }
    }

    [Fact]
    public void DefaultSpawnPolicy_GroundItem_RequiresPositionAndTheGroundItemBody()
    {
        ulong expected = SnapshotComponentId.Mask(SnapshotComponentId.Position)
            | SnapshotComponentId.Mask(SnapshotComponentId.GroundItem);

        Assert.Equal(expected, SnapshotSpawnPolicy.Default.RequiredMask(EntityKind.GroundItem));
        Assert.Equal(0UL, SnapshotSpawnPolicy.Default.RequiredMask(EntityKind.GroundItem)
            & SnapshotComponentId.Mask(SnapshotComponentId.Appearance));
    }

    [Fact]
    public void DefaultSpawnPolicy_Npc_UsesSimulationCoreAndProjectsAppearance()
    {
        ulong expected = SnapshotComponentId.Mask(SnapshotComponentId.Position)
            | SnapshotComponentId.Mask(SnapshotComponentId.Movement)
            | SnapshotComponentId.Mask(SnapshotComponentId.Vitals)
            | SnapshotComponentId.Mask(SnapshotComponentId.NpcState);

        Assert.Equal(expected, SnapshotSpawnPolicy.Default.RequiredMask(EntityKind.Npc));
        Assert.Equal(0UL, SnapshotSpawnPolicy.Default.RequiredMask(EntityKind.Npc)
            & SnapshotComponentId.Mask(SnapshotComponentId.Appearance));
    }

    [Fact]
    public void NpcSpawn_WithoutAppearance_IsAcceptedByTheDefaultPolicy()
    {
        byte[] components = ComponentSet(
            (SnapshotComponentId.Position, [1]),
            (SnapshotComponentId.Movement, [2]),
            (SnapshotComponentId.Vitals, [3]),
            (SnapshotComponentId.NpcState, [4]));

        SnapshotReadResult result = Decode(
            Encode(Header(), [new EntitySpawnSnapshot(new WireEntityId(1), KeyOne, EntityKind.Npc, components)]));

        Assert.True(result.Success, result.Error?.ToString());
        Assert.Equal(components, Assert.Single(result.Spawns).Components.ToArray());
    }

    [Fact]
    public void ServerOnlyComponents_StayEncodableWhenAServerChoosesToReplicateThem()
    {
        byte[] components = ComponentSet(
            (SnapshotComponentId.Position, [1]),
            (SnapshotComponentId.Movement, [2]),
            (SnapshotComponentId.Vitals, [3]),
            (SnapshotComponentId.Appearance, [4]),
            (SnapshotComponentId.PlayerProfile, [5]),
            (SnapshotComponentId.PathFollow, [0xA1]),
            (SnapshotComponentId.Aggro, [0xB2]));
        EntitySpawnSnapshot spawn = new(new WireEntityId(1), KeyOne, EntityKind.Player, components);

        SnapshotReadResult result = Decode(Encode(Header(), [spawn]));

        Assert.True(result.Success);
        Assert.Equal(components, Assert.Single(result.Spawns).Components.ToArray());
    }

    [Fact]
    public void Inventory_FieldMaskAndBodyAreOpaqueToTheProtocolCodec()
    {
        // W7-F and W4-H own the inventory changed-field mask and the component body
        // format. The protocol codec treats both as opaque bytes and only validates
        // the envelope and the component-id mask bit.
        byte[] inventoryBody = [0xDE, 0xAD, 0xBE, 0xEF];
        ulong mask = SnapshotComponentId.Mask(SnapshotComponentId.Inventory);
        EntityUpdateSnapshot update = Update(1, mask, (SnapshotComponentId.Inventory, inventoryBody));

        SnapshotReadResult result = Decode(Encode(Header(), updates: [update]));

        Assert.True(result.Success);
        EntityUpdateSnapshot decoded = Assert.Single(result.Updates);
        Assert.Equal(mask, decoded.ComponentMask);
        Assert.Equal(update.Components.ToArray(), decoded.Components.ToArray());
        Assert.Equal(inventoryBody, decoded.Components.ToArray().AsSpan(4).ToArray());
    }
}
