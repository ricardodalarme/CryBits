using CryBits.Contracts.Common;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>
/// Goldens that pin the snapshot wire identities.
/// </summary>
/// <remarks>
/// <see cref="EntityKind"/> is the shared contract enum; <see cref="SnapshotComponentId"/> and
/// <see cref="SnapshotFlags"/> are protocol-local wire values. These goldens pin the wire numbers, so a
/// renumbering is a deliberate protocol revision rather than a silent drift.
/// </remarks>
public sealed class SnapshotMirrorGoldensTests
{
    [Theory]
    [InlineData(EntityKind.Player, 0)]
    [InlineData(EntityKind.Npc, 1)]
    [InlineData(EntityKind.GroundItem, 2)]
    [InlineData(EntityKind.Effect, 3)]
    [InlineData(EntityKind.Area, 4)]
    public void EntityKind_NumericValuesArePinned(EntityKind kind, byte expected)
    {
        Assert.Equal(expected, (byte)kind);
    }

    [Theory]
    [InlineData(SnapshotComponentId.Position, 1)]
    [InlineData(SnapshotComponentId.Movement, 2)]
    [InlineData(SnapshotComponentId.Appearance, 3)]
    [InlineData(SnapshotComponentId.Progression, 4)]
    [InlineData(SnapshotComponentId.Inventory, 5)]
    [InlineData(SnapshotComponentId.Equipment, 6)]
    public void ComponentId_NumericValuesArePinned(ushort actual, ushort expected)
    {
        Assert.Equal(expected, actual);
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
    public void DefaultSpawnPolicy_GroundItem_RequiresPosition()
    {
        var required = SnapshotSpawnPolicy.Default.Required(EntityKind.GroundItem);

        Assert.Equal(1, required.Count);
        Assert.True(required.Has(SnapshotComponentId.Position));
    }
}
