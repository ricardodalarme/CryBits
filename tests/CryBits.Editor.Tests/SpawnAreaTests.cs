using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Tools;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>A spawn area placed with the content tools survives saving and reopening.</summary>
public sealed class SpawnAreaTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void Radius_counts_and_other_kinds_survive_reopening()
    {
        var before = EditorProjects.Open(_game).Snapshot;
        var map = before.Maps.Items.First(static map => map.Definition.Npcs.Length > 0).Definition;
        var npcs = before.Definitions.Npcs.Items.Take(2).Select(static npc => npc.Id).ToArray();
        var free = Free(map);

        ContentProject
            .Open(_game)
            .PlaceNpc(
                map.Id,
                npcs[0].Value,
                free.X,
                free.Y,
                30,
                radius: 4,
                count: 3,
                nightCount: 6,
                nightX: free.X,
                nightY: free.Y,
                also: [$"{npcs[1].Value:D}:2"]
            );

        var reopened = EditorProjects
            .Open(_game)
            .Snapshot.Maps.Get(map.Id)
            .Definition.Npcs.Single(npc => npc.Position == free);
        Assert.Equal((4, 3, 6, 30), (reopened.Radius, reopened.Count, reopened.NightCount, reopened.RespawnSeconds));
        Assert.Equal(free, reopened.NightPosition);
        Assert.Equal(new SpawnChoice(npcs[1], 2), Assert.Single(reopened.Others));
    }

    // A walkable tile next to an NPC that is already placed.
    private static Core.Math.TilePosition Free(MapDefinition map)
    {
        var used = map.Npcs.Select(static npc => npc.Position).ToHashSet();
        return map
            .Npcs.Select(static npc => new Core.Math.TilePosition(npc.Position.X + 1, npc.Position.Y))
            .First(tile => !used.Contains(tile));
    }
}
