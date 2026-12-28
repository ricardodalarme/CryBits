using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.State;

namespace CryBits.Gameplay.Server.Tests.Variables;

public sealed class VariableStoreTests
{
    [Fact]
    public void A_saved_section_follows_every_change()
    {
        var store = new VariableStore();
        var alice = new EntityKey(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        store.SetNumber(VariableScope.Character, alice.Value, "gold", 1);
        var first = store.CaptureCharacterSection(alice)!.Data;

        // A switch that is off is the same as the value of a variable never set, and is still a new key.
        store.SetSwitch(VariableScope.Character, alice.Value, "door", false);
        var second = store.CaptureCharacterSection(alice)!.Data;
        store.SetNumber(VariableScope.Character, alice.Value, "gold", 2);
        var third = store.CaptureCharacterSection(alice)!.Data;

        Assert.DoesNotContain("door", first, StringComparison.Ordinal);
        Assert.Contains("door", second, StringComparison.Ordinal);
        Assert.NotEqual(second, third);

        store.ClearOwner(VariableScope.Character, alice.Value);
        Assert.Null(store.CaptureCharacterSection(alice));
        store.SetNumber(VariableScope.Character, alice.Value, "gold", 3);
        Assert.Contains("3", store.CaptureCharacterSection(alice)!.Data, StringComparison.Ordinal);
    }

    [Fact]
    public void Character_switch_tracks_once_per_character_and_round_trips_save_section()
    {
        var store = new VariableStore();
        var alice = new EntityKey(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        var bob = new EntityKey(Guid.Parse("22222222-2222-2222-2222-222222222222"));

        Assert.False(store.GetCharacterSwitch(alice, "chest_01_opened"));
        Assert.True(store.SetSwitch(VariableScope.Character, alice.Value, "chest_01_opened", true));
        Assert.True(store.GetCharacterSwitch(alice, "chest_01_opened"));
        Assert.False(store.GetCharacterSwitch(bob, "chest_01_opened"));

        var section = store.CaptureCharacterSection(alice);
        Assert.NotNull(section);
        Assert.Equal(VariableStore.CharacterSectionName, section!.Name);

        var reloaded = new VariableStore();
        Assert.True(reloaded.TryRestoreCharacterSection(alice, section.Data));
        Assert.True(reloaded.GetCharacterSwitch(alice, "chest_01_opened"));
        Assert.False(reloaded.GetCharacterSwitch(bob, "chest_01_opened"));
    }

    [Fact]
    public void World_variable_accumulates_donations_from_multiple_players_and_survives_restart()
    {
        var store = new VariableStore();

        for (var i = 0; i < 60; i++)
        {
            Assert.True(
                store.ApplyOperation(VariableScope.World, Guid.Empty, "town.donated_logs", VariableOperation.Add, 1)
            );
        }

        for (var i = 0; i < 40; i++)
        {
            Assert.True(
                store.ApplyOperation(VariableScope.World, Guid.Empty, "town.donated_logs", VariableOperation.Add, 1)
            );
        }

        Assert.Equal(100, store.GetWorldNumber("town.donated_logs"));

        var json = store.ExportWorldJson();
        var restarted = new VariableStore();
        Assert.True(restarted.TryImportWorldJson(json));
        Assert.Equal(100, restarted.GetWorldNumber("town.donated_logs"));
    }

    [Fact]
    public void Operations_clamp_to_bounds_and_random_is_deterministic()
    {
        var store = new VariableStore();
        var player = new EntityKey(Guid.Parse("33333333-3333-3333-3333-333333333333"));

        store.ApplyOperation(
            VariableScope.Character,
            player.Value,
            "reputation",
            VariableOperation.Set,
            150,
            minValue: 0,
            maxValue: 100
        );
        Assert.Equal(100, store.GetCharacterNumber(player, "reputation"));

        store.ApplyOperation(
            VariableScope.Character,
            player.Value,
            "reputation",
            VariableOperation.Subtract,
            250,
            minValue: 0,
            maxValue: 100
        );
        Assert.Equal(0, store.GetCharacterNumber(player, "reputation"));

        var storeA = new VariableStore();
        var storeB = new VariableStore();
        var rngA = DeterministicRandom.Create(999);
        var rngB = DeterministicRandom.Create(999);

        storeA.ApplyOperation(VariableScope.Character, player.Value, "roll", VariableOperation.Random, 1, 100, rngA);
        storeB.ApplyOperation(VariableScope.Character, player.Value, "roll", VariableOperation.Random, 1, 100, rngB);
        Assert.Equal(storeA.GetCharacterNumber(player, "roll"), storeB.GetCharacterNumber(player, "roll"));
    }

    [Fact]
    public void Formulas_and_text_interpolation_read_character_and_world_variables_respecting_visibility()
    {
        var store = new VariableStore();
        var player = new EntityKey(Guid.Parse("44444444-4444-4444-4444-444444444444"));

        store.SetNumber(VariableScope.Character, player.Value, "bonus", 7);
        store.SetNumber(VariableScope.World, Guid.Empty, "town_tier", 3);
        store.SetNumber(VariableScope.Character, player.Value, "secret", 99);

        var formula = Formula.Parse("var.bonus * 2 + world.town_tier * 10");
        var ctx = new FormulaContext(store.CreateFormulaResolver(player));
        Assert.Equal(44, formula.Evaluate(in ctx).Value);

        var shown = store.InterpolateText(
            "Bonus={var.bonus}, Tier={world.town_tier}, Secret={var.secret}",
            player,
            isVisible: (scope, key) => key != "secret"
        );
        Assert.Equal("Bonus=7, Tier=3, Secret=", shown);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData( /*lang=json,strict*/
        """{"gift":{"k":"s","v":true},"later":{"k":"z","v":1}}"""
    )]
    public void A_save_section_that_cannot_be_read_whole_is_saved_back_as_it_was(string saved)
    {
        var store = new VariableStore();
        var character = new EntityKey(Guid.Parse("11111111-1111-4111-8111-111111111111"));

        Assert.False(store.TryRestoreCharacterSection(character, saved));
        store.SetSwitch(VariableScope.Character, character.Value, "new", true);

        Assert.Equal(saved, store.CaptureCharacterSection(character)?.Data);
        store.ClearOwner(VariableScope.Character, character.Value);
        Assert.Null(store.CaptureCharacterSection(character));
    }

    [Fact]
    public void A_cancelled_tick_takes_its_writes_back()
    {
        var store = new VariableStore();
        var owner = Guid.Parse("11111111-1111-1111-1111-111111111111");
        store.SetNumber(VariableScope.World, Guid.Empty, "doors", 1);
        store.SetNumber(VariableScope.Character, owner, "kills", 2);
        var saved = store.CaptureCharacterSection(new EntityKey(owner))!;
        var revision = store.WorldRevision;
        var changes = store.PendingChanges.Count;
        var tick = (ITickUndo)store;

        tick.Mark();
        store.SetNumber(VariableScope.World, Guid.Empty, "doors", 5);
        store.SetNumber(VariableScope.World, Guid.Empty, "doors", 6);
        store.SetNumber(VariableScope.Character, owner, "kills", 3);
        store.SetSwitch(VariableScope.Character, owner, "met", true);
        tick.Undo();

        Assert.Equal(1, store.GetWorldNumber("doors"));
        Assert.Equal(2, store.GetNumber(VariableScope.Character, owner, "kills"));
        Assert.False(store.TryGet(VariableScope.Character, owner, "met", out _));
        Assert.Equal(saved, store.CaptureCharacterSection(new EntityKey(owner)));
        Assert.True(store.WorldRevision > revision);
        Assert.Equal(changes, store.PendingChanges.Count);
    }
}
