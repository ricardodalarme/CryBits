using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Records;
using CryBits.Server.Saving;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Zones;

namespace CryBits.Server.Tests.Saving;

/// <summary>How what a tick captured is put onto the loaded record.</summary>
public sealed class CharacterSavesTests
{
    private static readonly DateTimeOffset Written = DateTimeOffset.UnixEpoch.AddHours(1);

    [Fact]
    public void The_record_carries_the_captured_state_and_keeps_what_was_not_captured()
    {
        var owed = new OwedItemState(new ContentId<ItemDefinition>(Guid.CreateVersion7()), 2, 10);
        var baseline = With(PersistenceTestKit.Record(), state => state with { PlayedTicks = 900, Owed = [owed] });
        var save = PersistenceTestKit.Snapshot();

        var record = Apply(baseline, save);

        Assert.Equal(baseline.Id, record.Id);
        Assert.Equal(baseline.Version, record.Version);
        Assert.Equal(PersistenceTestKit.Revision, record.ContentRevision);
        Assert.Equal(save.Zone, record.State.Zone);
        Assert.Equal(save.Position.World, record.State.World);
        Assert.Equal(save.Position.Facing, record.State.Facing);
        Assert.Equal(baseline.State.DisplayName, record.State.DisplayName);
        Assert.Equal(8, record.State.Level);
        Assert.Equal(90, record.State.Vitals.Hp);
        Assert.Equal(4321, record.State.Experience);
        Assert.Equal(900, record.State.PlayedTicks);
        Assert.Equal((3, 2), (record.State.Inventory.Single().Slot, record.State.Inventory.Single().Amount));
        Assert.Equal(EquipmentSlot.Weapon, record.State.Equipment.Single().Slot);
        Assert.Equal(owed, record.State.Owed.Single());
        Assert.Equal(baseline.State.Data("rpg.hotbar"), record.State.Data("rpg.hotbar"));
        Assert.Equal(Written, record.UpdatedAt);
        Assert.Equal(Written, record.LastSeenAt);
    }

    // A walking player is saved by moving the last record, which must not differ from applying it all again.
    [Fact]
    public void A_move_writes_the_same_record_as_a_full_save()
    {
        var first = PersistenceTestKit.Snapshot();
        var moved = PersistenceTestKit.Snapshot(tick: 13, at: new WorldPosition(2048, 4096));
        Assert.True(moved.SameExceptPosition(in first));
        var applied = Apply(PersistenceTestKit.Record(), first);

        var shortcut = CharacterSaves.Move(applied, in moved, Written, playedTicks: 6);
        Assert.True(CharacterSaves.TryApply(applied, in moved, Written, 6, out var full, out _));

        Assert.Equal(JsonSerializer.Serialize(full), JsonSerializer.Serialize(shortcut));
        Assert.Equal(new WorldPosition(2048, 4096), shortcut.State.World);
    }

    [Fact]
    public void Anything_but_the_position_is_not_a_move()
    {
        var first = PersistenceTestKit.Snapshot();

        Assert.False(PersistenceTestKit.Snapshot(hp: 89).SameExceptPosition(in first));
        Assert.False(PersistenceTestKit.Snapshot(experience: 4322).SameExceptPosition(in first));
        Assert.False(PersistenceTestKit.Snapshot(inventorySlot: 4).SameExceptPosition(in first));
        Assert.False(
            PersistenceTestKit
                .Snapshot(sections: [new ModuleSaveSection("test.kept", 1, "1")])
                .SameExceptPosition(in first)
        );
    }

    [Fact]
    public void A_stored_section_nothing_captured_stays_and_so_does_a_property_nothing_wrote()
    {
        var baseline = With(PersistenceTestKit.Record(), state =>
            state
                .With(
                    new StoredModuleSection(
                        "mygame.mining",
                        1, /*lang=json,strict*/
                        """{"level":1,"ores":{"gold":4,"tin":1}}"""
                    )
                )
                .With(
                    new StoredModuleSection(
                        "mygame.removed",
                        1, /*lang=json,strict*/
                        """{"kept":true}"""
                    )
                )
        );
        var save = PersistenceTestKit.Snapshot(
            sections:
            [
                new ModuleSaveSection(
                    "mygame.mining",
                    1, /*lang=json,strict*/
                    """{"level":5,"ores":{"tin":2}}"""
                ),
            ]
        );

        var record = Apply(baseline, save);

        Assert.Equal( /*lang=json,strict*/
            """{"kept":true}""",
            record.State.Data("mygame.removed")
        );
        Assert.Equal( /*lang=json,strict*/
            """{"level":5,"ores":{"tin":2,"gold":4}}""",
            record.State.Data("mygame.mining")
        );
    }

    [Fact]
    public void A_changed_class_is_saved_on_the_row_too()
    {
        var other = new ContentId<ClassDefinition>(Guid.CreateVersion7());

        var record = Apply(PersistenceTestKit.Record(), PersistenceTestKit.Snapshot(classId: other));

        Assert.Equal(other, record.State.ClassId);
        Assert.Equal(other, record.ClassId);
    }

    // Entering without it would save a default over what is stored.
    [Theory]
    [InlineData("rpg.hotbar", 2, "{}")]
    [InlineData("rpg.progression", 1, "{}")]
    [InlineData(
        "rpg.vitals",
        2, /*lang=json,strict*/
        """{"hp":1,"mp":1,"maxHp":1,"maxMp":1}"""
    )]
    public void A_section_this_build_cannot_read_keeps_the_character_out(string name, int version, string data)
    {
        var content = OnlineServerHarness.BuildContent();
        var zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var record = With(TestData.Character(), state => state.With(new StoredModuleSection(name, version, data)));

        var result = new CharacterSpawner().Spawn(zone, content, TestSpawns.Spawn(record), new Tick(1));

        Assert.True(result.IsFailure);
        Assert.Equal(0, zone.Spatial.Count);
    }

    [Theory]
    [InlineData("rpg.vitals")]
    [InlineData("rpg.progression")]
    public void A_character_without_a_required_section_stays_out(string name)
    {
        var content = OnlineServerHarness.BuildContent();
        var zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var record = With(TestData.Character(), state =>
            state with
            {
                Sections = [.. state.Sections.Where(section => section.Name != name)],
            }
        );

        var result = new CharacterSpawner().Spawn(zone, content, TestSpawns.Spawn(record), new Tick(1));

        Assert.True(result.IsFailure);
    }

    private static CharacterRecord Apply(CharacterRecord baseline, Gameplay.Server.Saving.CharacterSave save)
    {
        Assert.True(
            CharacterSaves.TryApply(
                baseline,
                in save,
                Written,
                baseline.State.PlayedTicks,
                out var record,
                out var error
            ),
            error
        );
        Assert.True(CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(record.State)).IsSuccess);
        return record;
    }

    private static CharacterRecord With(CharacterRecord record, Func<CharacterState, CharacterState> change) =>
        record.WithState(change(record.State), record.ContentRevision, record.UpdatedAt, record.LastSeenAt);
}
