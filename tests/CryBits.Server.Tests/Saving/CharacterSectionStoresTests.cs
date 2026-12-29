using System.Collections.Immutable;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.Models;
using CryBits.Server.Saving;
using CryBits.Simulation.State;
using ModuleSaveSection = CryBits.Contracts.Modules.ModuleSaveSection;

namespace CryBits.Server.Tests.Saving;

public sealed class CharacterSectionStoresTests
{
    [Fact]
    public void Every_feature_store_round_trips_and_clears_last_entry_without_resurrection()
    {
        var characterId = Guid.Parse("22222222-3333-4444-5555-666666666666");
        var key = new EntityKey(characterId);
        CharacterSectionStore[] stores =
        [
            new MapNotesStore(),
            new ExploredStore(),
            new QuestHistoryStore(),
            new CutsceneHistoryStore(),
            new ChatCooldownStore(),
            new EventStateStore(),
        ];

        var account = TestData.Account();
        var baseline = TestData.Character("Alice", account.Id, characterId);
        var now = DateTimeOffset.UtcNow;

        foreach (var store in stores)
        {
            Assert.Null(store.CaptureCharacterSection(key));
            Assert.True(store.SetText(characterId, "entry", "saved-value"));
            var captured = store.CaptureCharacterSection(key);
            Assert.NotNull(captured);

            store.ClearOwner(characterId);
            Assert.Equal(string.Empty, store.GetText(characterId, "entry"));
            Assert.True(store.TryRestoreCharacterSection(key, captured.Data));
            Assert.Equal("saved-value", store.GetText(characterId, "entry"));

            // Save once with the entry present, then remove the last entry and save again.
            var withEntry = Apply(baseline, [captured], now);
            Assert.Contains(withEntry.State.Sections, s =>
                s.Name == store.SectionName && s.Data.Contains("saved-value", StringComparison.Ordinal)
            );

            Assert.True(store.Remove(characterId, "entry"));
            var cleared = store.CaptureCharacterSection(key);
            Assert.NotNull(cleared);
            Assert.Equal("{}", cleared.Data);

            var afterClear = Apply(withEntry, [cleared], now);
            var stored = Assert.Single(afterClear.State.Sections, s => s.Name == store.SectionName);
            Assert.Equal("{}", stored.Data);
        }
    }

    [Fact]
    public void Tick_undo_rolls_back_character_section_store_mutations()
    {
        var owner = Guid.Parse("33333333-4444-5555-6666-777777777777");
        var store = new EventStateStore();
        ITickUndo undo = store;
        store.SetText(owner, "run", "before");

        undo.Mark();
        store.SetText(owner, "run", "after");
        store.SetNumber(owner, "q.count", 3);
        store.Remove(owner, "run");
        undo.Undo();

        Assert.Equal("before", store.GetText(owner, "run"));
        Assert.Equal(0, store.GetNumber(owner, "q.count"));
    }

    [Fact]
    public void Death_and_respawn_locations_round_trip_through_component_saves()
    {
        var content = CharacterSaveRoundTripTests.Content("luck");
        var world = RpgWorld.Create();
        var handle = world.Create(new EntityKey(Guid.Parse("44444444-5555-6666-7777-888888888888")));
        var map = new MapId(Guid.Parse("55555555-6666-7777-8888-999999999999"));
        var death = new DeathLocation(map, new TilePosition(4, 7), HasPlace: true);
        var respawn = new RespawnLocation(map, new TilePosition(9, 2), HasPlace: true);
        world.Add(handle, death);
        world.Add(handle, respawn);

        var scope = new SaveScope(content, new Tick(10));
        var saved = new List<ModuleSaveSection>();
        world.Components.CaptureSaved(world, handle, in scope, saved);

        using (var w = world.Write<DeathLocation>(handle))
        {
            w.Value = default;
        }

        using (var w = world.Write<RespawnLocation>(handle))
        {
            w.Value = default;
        }

        foreach (var section in saved)
        {
            Assert.True(world.Components.TryRestoreSaved(world, handle, in scope, section));
        }

        Assert.Equal(death, world.Read<DeathLocation>(handle));
        Assert.Equal(respawn, world.Read<RespawnLocation>(handle));
    }

    private static CharacterRecord Apply(
        CharacterRecord baseline,
        ImmutableArray<ModuleSaveSection> sections,
        DateTimeOffset now
    )
    {
        var save = new CharacterSave(
            new EntityKey(baseline.Id),
            default,
            baseline.State.Zone,
            new Tick(1),
            baseline.ContentRevision,
            new Position(baseline.State.Map, baseline.State.World, baseline.State.Facing),
            new PlayerProfile(
                Core.Collections.FixedString64.From(baseline.State.DisplayName),
                baseline.State.ClassId,
                0
            ),
            baseline.State.Level,
            InventoryState.Empty,
            EquipmentState.Empty,
            sections
        );
        Assert.True(CharacterSaves.TryApply(baseline, in save, now, 1, out var updated, out var error), error);
        return updated;
    }
}
