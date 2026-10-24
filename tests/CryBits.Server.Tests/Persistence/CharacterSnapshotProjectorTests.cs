using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Content.Definitions;
using CryBits.Server.Persistence;

namespace CryBits.Server.Tests.Durability;

public sealed class CharacterSnapshotProjectorTests
{
    private static readonly DateTimeOffset Written = DateTimeOffset.UnixEpoch.AddHours(1);

    [Fact]
    public void ProjectionCarriesTheSimulatedState()
    {
        var baseline = PersistenceTestKit.Record();
        var snapshot = PersistenceTestKit.Snapshot();

        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out var error),
            error);

        Assert.Equal(baseline.Id, record.Id);
        Assert.Equal(baseline.Version, record.Version);
        Assert.Equal(PersistenceTestKit.Revision, record.ContentRevision);
        Assert.Equal(snapshot.Zone, record.State.Zone);
        Assert.Equal(snapshot.Position.Tile, record.State.Tile);
        Assert.Equal(snapshot.Position.World, record.State.World);
        Assert.Equal(snapshot.Position.Facing, record.State.Facing);
        Assert.Equal(90, record.State.Vitals.Hp);
        Assert.Equal(8, record.State.Level);
        Assert.Equal(4321, record.State.Experience);
        Assert.Equal(2, record.State.StatPoints);
        Assert.Equal(Written, record.UpdatedAt);
        Assert.Equal(Written, record.LastSeenAt);
        Assert.Single(record.State.Inventory);
        Assert.Equal(3, record.State.Inventory[0].Slot);
        Assert.Equal(2, record.State.Inventory[0].Amount);
        Assert.Single(record.State.Equipment);
        Assert.Equal(EquipmentSlot.Weapon, record.State.Equipment[0].Slot);
        Assert.Single(record.State.Hotbar);
        Assert.Equal(1, record.State.Hotbar[0].Slot);
    }

    [Fact]
    public void ProjectionPreservesTheDurablePartyAndPlayedTicks()
    {
        var baseline = PersistenceTestKit.Record();
        var partyId = Guid.CreateVersion7();
        baseline = baseline.WithState(
            baseline.State with { PartyId = partyId, PlayedTicks = 900 },
            baseline.ContentRevision,
            baseline.UpdatedAt,
            baseline.LastSeenAt);

        var snapshot = PersistenceTestKit.Snapshot();

        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out var error),
            error);

        Assert.Equal(partyId, record.State.PartyId);
        Assert.Equal(900, record.State.PlayedTicks);
    }

    [Fact]
    public void ProjectionRefusesAChangedClass()
    {
        var baseline = PersistenceTestKit.Record();
        var otherClass = new ContentId<ClassDefinition>(Guid.CreateVersion7());
        var snapshot = PersistenceTestKit.Snapshot(classId: otherClass);

        Assert.False(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out var error));

        Assert.Equal("persistence.character.class_changed", error);
        Assert.Equal(baseline.State, record.State);
    }

    [Fact]
    public void ProjectionRefusesInvalidVitals()
    {
        var baseline = PersistenceTestKit.Record();
        var snapshot = PersistenceTestKit.Snapshot(hp: 500);

        Assert.False(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out _, out var error));

        Assert.Equal("persistence.character.invalid_vitals", error);
    }

    [Fact]
    public void ProjectionKeepsTheDurableDisplayNameWhenTheProfileIsEmpty()
    {
        var baseline = PersistenceTestKit.Record();
        var snapshot = PersistenceTestKit.Snapshot();

        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out _));

        Assert.Equal(baseline.State.DisplayName, record.State.DisplayName);
        Assert.False(FixedString64.From(record.State.DisplayName).IsEmpty);
    }
}
