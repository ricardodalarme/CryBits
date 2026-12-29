using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>
/// Goldens that pin the snapshot wire identities.
/// </summary>
/// <remarks>
/// <see cref="EntityKind"/> is the shared contract enum; the component numbers are the ones
/// <see cref="RpgShared"/> gives the built-in components, and <see cref="SnapshotFlags"/> is a protocol
/// wire value. These goldens pin the wire numbers, so a renumbering is a deliberate protocol revision
/// rather than a silent drift.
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

    [Fact]
    public void ComponentNumbers_ArePinned()
    {
        Assert.Equal(1, ComponentId.Position);
        Assert.Equal(2, ComponentId.Movement);
        Assert.Equal(3, RpgShared.Model.Components.NumberOf<Appearance>());
        Assert.Equal(4, RpgShared.Model.Components.NumberOf<ProgressionState>());
        Assert.Equal(5, RpgShared.Model.Components.NumberOf<InventoryState>());
        Assert.Equal(6, RpgShared.Model.Components.NumberOf<EquipmentState>());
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
    public void RpgShared_GroundItem_RequiresPosition()
    {
        var required = RpgShared.Model.RequiredComponents(EntityKind.GroundItem);

        Assert.Equal(1, required.Count);
        Assert.True(required.Has(ComponentId.Position));
    }
}
