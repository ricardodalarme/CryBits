using CryBits.Gameplay.Shared.Quests;
using System.Text.Json;
using CryBits.Core.Collections;
using CryBits.Core.Math;
using CryBits.Core.Ids;
using CryBits.Content.Definitions;
using CryBits.Server.Persistence;
using CryBits.Persistence.Models;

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

    // A walking player is saved by moving the last record, which must not differ from projecting it all again.
    [Fact]
    public void AMoveProjectsTheSameRecordAsAFullProjection()
    {
        var first = PersistenceTestKit.Snapshot();
        var moved = PersistenceTestKit.Snapshot(tick: 13, at: new WorldPosition(2048, 4096));
        Assert.True(moved.SameExceptPosition(in first));
        Assert.True(
            CharacterSnapshotProjector.TryProject(
                PersistenceTestKit.Record(), in first, Written, out var projected, out _, playedTicks: 5));

        var shortcut = CharacterSnapshotProjector.ProjectMove(projected, in moved, Written, playedTicks: 6);
        Assert.True(
            CharacterSnapshotProjector.TryProject(projected, in moved, Written, out var full, out _, playedTicks: 6));

        Assert.Equal(JsonSerializer.Serialize(full), JsonSerializer.Serialize(shortcut));
        Assert.Equal(new WorldPosition(2048, 4096), shortcut.State.World);
    }

    [Fact]
    public void AnythingButThePositionIsNotAMove()
    {
        var first = PersistenceTestKit.Snapshot();

        Assert.False(PersistenceTestKit.Snapshot(hp: 89).SameExceptPosition(in first));
        Assert.False(PersistenceTestKit.Snapshot(experience: 4322).SameExceptPosition(in first));
        Assert.False(PersistenceTestKit.Snapshot(inventorySlot: 4).SameExceptPosition(in first));
        Assert.False(
            PersistenceTestKit.Snapshot(sections: [new CryBits.Contracts.Modules.ModuleSaveSection("test.kept", 1, "1")])
                .SameExceptPosition(in first));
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

    // Periodic and logout saves both project onto the record the previous save produced.
    [Fact]
    public void ProjectionKeepsTheLookAcrossSuccessiveSaves()
    {
        var lookId = Guid.CreateVersion7();
        var baseline = PersistenceTestKit.Record();
        baseline = baseline.WithState(
            baseline.State with { LookId = lookId },
            baseline.ContentRevision,
            baseline.UpdatedAt,
            baseline.LastSeenAt);

        var periodic = PersistenceTestKit.Snapshot();
        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in periodic, Written, out var saved, out var error),
            error);
        var logout = PersistenceTestKit.Snapshot(tick: 13);
        Assert.True(
            CharacterSnapshotProjector.TryProject(saved, in logout, Written.AddMinutes(1), out var final, out error),
            error);

        Assert.Equal(lookId, saved.State.LookId);
        Assert.Equal(lookId, final.State.LookId);
    }

    [Fact]
    public void ProjectionMergesCapturedSectionsAndPreservesUnknownOnes()
    {
        var baseline = PersistenceTestKit.Record();
        baseline = baseline.WithState(
            baseline.State with
            {
                Sections =
                [
                    new ModuleSaveSection("mygame.mining", 1, "{\"level\":1}"),
                    new ModuleSaveSection("mygame.removed", 1, "{\"kept\":true}"),
                ],
            },
            baseline.ContentRevision,
            baseline.UpdatedAt,
            baseline.LastSeenAt);
        var snapshot = PersistenceTestKit.Snapshot(
            sections: [new CryBits.Contracts.Modules.ModuleSaveSection("mygame.mining", 1, "{\"level\":5}")]);

        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out var error),
            error);

        Assert.Equal(2, record.State.Sections.Length);
        Assert.Equal("mygame.mining", record.State.Sections[0].Name);
        Assert.Equal("{\"level\":5}", record.State.Sections[0].Data);
        Assert.Equal("mygame.removed", record.State.Sections[1].Name);
        Assert.Equal("{\"kept\":true}", record.State.Sections[1].Data);
    }

    [Fact]
    public void ProjectionWritesTheCurrentSchemaEvenFromALegacyBaseline()
    {
        var baseline = PersistenceTestKit.Record().WithState(
            PersistenceTestKit.Record().State with { SchemaVersion = 1, Quests = [] },
            PersistenceTestKit.Revision,
            Written,
            null);
        var quest = new ContentId<QuestDefinition>(Guid.Parse("c1000000-0000-4000-8000-000000000002"));
        var snapshot = PersistenceTestKit.Snapshot(
            quests: default(QuestLog).With(0, new QuestEntry(quest, 1, 0, 0, 0, Done: false)));

        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out var error),
            error);

        Assert.Equal(CharacterState.CurrentSchemaVersion, record.State.SchemaVersion);
        Assert.Equal(CharacterState.CurrentSchemaVersion, record.StateSchemaVersion);
        Assert.Single(record.State.Quests);
    }

    [Fact]
    public void ProjectionSavesAChangedClass()
    {
        var baseline = PersistenceTestKit.Record();
        var otherClass = new ContentId<ClassDefinition>(Guid.CreateVersion7());
        var snapshot = PersistenceTestKit.Snapshot(classId: otherClass);

        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out _));

        Assert.Equal(otherClass, record.State.ClassId);
        Assert.Equal(otherClass, record.ClassId);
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

    [Fact]
    public void ProjectionCarriesQuestEntriesIncludingUnknownIds()
    {
        var baseline = PersistenceTestKit.Record();
        var known = new ContentId<QuestDefinition>(Guid.Parse("c1000000-0000-4000-8000-000000000001"));
        var unknown = new ContentId<QuestDefinition>(Guid.Parse("c1000000-0000-4000-8000-0000000000ff"));
        var quests = default(QuestLog)
            .With(0, new QuestEntry(known, 2, 1, 0, 0, Done: false))
            .With(20, new QuestEntry(unknown, 0, 0, 3, 0, Done: true));
        var snapshot = PersistenceTestKit.Snapshot(quests: quests);

        Assert.True(
            CharacterSnapshotProjector.TryProject(baseline, in snapshot, Written, out var record, out var error),
            error);

        Assert.Equal(CharacterState.CurrentSchemaVersion, record.State.SchemaVersion);
        Assert.Equal(2, record.State.Quests.Length);
        var first = Assert.Single(record.State.Quests, slot => slot.Slot == 0);
        Assert.Equal(known, first.Quest);
        Assert.Equal(2, first.Kills(0));
        Assert.Equal(1, first.Kills(1));
        Assert.False(first.Done);
        var second = Assert.Single(record.State.Quests, slot => slot.Slot == 20);
        Assert.Equal(unknown, second.Quest);
        Assert.Equal(3, second.Kills(2));
        Assert.True(second.Done);
    }
}
