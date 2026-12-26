using CryBits.Gameplay.Server.Maps;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Variables;

namespace CryBits.Gameplay.Server.Tests.Variables;

public sealed class ExploredTests
{
    private static readonly MapId Map = new(Guid.Parse("8b0b3a3e-9a3a-4f9f-9b0a-3a2c3f0c9a11"));
    private static readonly EntityKey Alice = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));

    [Fact]
    public void Walking_uncovers_the_ground_around_and_nothing_far_away()
    {
        var variables = new VariableStore();

        Explored.Reveal(variables, Alice, Map, new TileRect(0, 0, 300, 300), new TilePosition(128, 128));

        Assert.True(Explored.Has(variables, Alice, Map, new TilePosition(128, 128)));
        Assert.True(Explored.Has(variables, Alice, Map, new TilePosition(128 - 8, 128)));
        Assert.False(Explored.Has(variables, Alice, Map, new TilePosition(128 + 24, 128)));
        Assert.False(Explored.Has(variables, new EntityKey(Guid.NewGuid()), Map, new TilePosition(128, 128)));

        // Explored ground is nothing quests or events react to.
        Assert.Empty(variables.PendingChanges);
    }

    [Fact]
    public void What_was_explored_stays_when_the_map_changes_size_or_reaches_below_zero()
    {
        var variables = new VariableStore();
        Explored.Reveal(variables, Alice, Map, new TileRect(0, 0, 40, 40), new TilePosition(2, 2));

        var grown = new TileRect(-200, -200, 500, 500);
        Explored.Reveal(variables, Alice, Map, grown, new TilePosition(-150, -150));

        Assert.True(Explored.Has(variables, Alice, Map, new TilePosition(2, 2)));
        Assert.True(Explored.Has(variables, Alice, Map, new TilePosition(-150, -150)));
        Assert.False(Explored.Has(variables, Alice, Map, new TilePosition(-60, -60)));
        Assert.Equal(
            ExploredCells.TextLength,
            Explored.Chunk(variables, Alice, Map, 0, 0).Length);
    }

    [Fact]
    public void Notes_and_explored_ground_never_take_the_room_of_game_variables()
    {
        var variables = new VariableStore();
        var filled = 0;
        while (variables.SetText(VariableScope.Character, Alice.Value, $"sys.note.n{filled}.0", string.Empty)
               && variables.SetText(VariableScope.Character, Alice.Value, $"sys.seen.s{filled}.0.0", "0"))
        {
            filled++;
        }

        Assert.Equal(VariableStore.MaxMapVariablesPerOwner / 2, filled);
        Assert.True(variables.SetNumber(VariableScope.Character, Alice.Value, "loot.paid", 1));

        var restored = new VariableStore();
        Assert.True(restored.TryRestoreCharacterSection(Alice, variables.CaptureCharacterSection(Alice)!.Data));

        Assert.Equal(1, restored.GetCharacterNumber(Alice, "loot.paid"));
        Assert.True(restored.SetNumber(VariableScope.Character, Alice.Value, "quest.step", 2));
        Assert.False(restored.SetText(VariableScope.Character, Alice.Value, "sys.note.more.0", string.Empty));
    }
}
