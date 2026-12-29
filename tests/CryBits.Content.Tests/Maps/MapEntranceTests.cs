using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies where a character lands outside a copied map.</summary>
public sealed class MapEntranceTests
{
    private static readonly TilePosition Door = new(6, 6);
    private static readonly TilePosition Arrival = new(6, 8);

    /// <summary>The way back out of the copy says where outside is, so nobody is left standing on the door.</summary>
    [Fact]
    public void The_way_back_decides_where_outside_is()
    {
        Assert.Equal(
            Arrival,
            Outside(new WarpEdge(new TilePosition(1, 1), new WarpTarget(MapTestData.MapId, Arrival, Direction.Down)))
        );
    }

    /// <summary>A copy without a way back leaves the character on the door.</summary>
    [Fact]
    public void Without_a_way_back_the_door_is_outside()
    {
        Assert.Equal(Door, Outside(null));
    }

    private static TilePosition Outside(WarpEdge? back)
    {
        var outside = MapTestData.CreateDefinition(MapTestData.MapId) with
        {
            Warps = [new WarpEdge(Door, new WarpTarget(MapTestData.OtherMapId, new TilePosition(2, 2), Direction.Up))],
        };
        var inside = MapTestData.CreateDefinition(MapTestData.OtherMapId) with
        {
            Copy = new MapCopyRule(MapCopies.Party, null),
            Warps = back is { } way ? [way] : [],
        };
        var maps = new MapCatalog([Content(outside), Content(inside)]);

        Assert.True(MapEntrance.TryFind(maps, MapTestData.OtherMapId, out var source, out var tile));
        Assert.Equal(MapTestData.MapId, source);
        return tile;
    }

    private static MapContent Content(MapDefinition definition) =>
        new(definition with { Chunks = ChunkIndex.Empty }, []);
}
