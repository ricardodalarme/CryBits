using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Maps;

namespace CryBits.Gameplay.Server.Tests.Variables;

public sealed class ExploredTests
{
    private static readonly MapId Map = new(Guid.Parse("8b0b3a3e-9a3a-4f9f-9b0a-3a2c3f0c9a11"));
    private static readonly EntityKey Alice = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));

    [Fact]
    public void Walking_uncovers_the_ground_around_and_nothing_far_away()
    {
        var explored = new ExploredStore();

        Explored.Reveal(explored, Alice, Map, new TileRect(0, 0, 300, 300), new TilePosition(128, 128));

        Assert.True(Explored.Has(explored, Alice, Map, new TilePosition(128, 128)));
        Assert.True(Explored.Has(explored, Alice, Map, new TilePosition(128 - 8, 128)));
        Assert.False(Explored.Has(explored, Alice, Map, new TilePosition(128 + 24, 128)));
        Assert.False(Explored.Has(explored, new EntityKey(Guid.NewGuid()), Map, new TilePosition(128, 128)));
    }

    [Fact]
    public void What_was_explored_stays_when_the_map_changes_size_or_reaches_below_zero()
    {
        var explored = new ExploredStore();
        Explored.Reveal(explored, Alice, Map, new TileRect(0, 0, 40, 40), new TilePosition(2, 2));

        var grown = new TileRect(-200, -200, 500, 500);
        Explored.Reveal(explored, Alice, Map, grown, new TilePosition(-150, -150));

        Assert.True(Explored.Has(explored, Alice, Map, new TilePosition(2, 2)));
        Assert.True(Explored.Has(explored, Alice, Map, new TilePosition(-150, -150)));
        Assert.False(Explored.Has(explored, Alice, Map, new TilePosition(-60, -60)));
        Assert.Equal(ExploredCells.TextLength, Explored.Chunk(explored, Alice, Map, 0, 0).Length);
    }

    [Fact]
    public void Engine_reserved_prefixes_are_refused_by_variable_store()
    {
        var variables = new VariableStore();

        Assert.False(variables.SetText(VariableScope.Character, Alice.Value, "sys.note.n0.0", "hi"));
        Assert.False(variables.SetText(VariableScope.Character, Alice.Value, "sys.seen.s0.0.0", "1"));
        Assert.False(variables.SetNumber(VariableScope.Character, Alice.Value, "rpg.event", 1));
        Assert.False(variables.SetNumber(VariableScope.World, Guid.Empty, "rpg.global", 1));
        Assert.True(variables.SetNumber(VariableScope.Character, Alice.Value, "loot.paid", 1));
        Assert.Equal(1, variables.GetCharacterNumber(Alice, "loot.paid"));
    }
}
