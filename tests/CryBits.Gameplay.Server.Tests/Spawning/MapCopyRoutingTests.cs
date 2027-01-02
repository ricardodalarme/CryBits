using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Spawning;

/// <summary>Which zone runs which map once maps can be copied.</summary>
public sealed class MapCopyRoutingTests
{
    private static readonly ZoneId Shared = new(Guid.Parse("21000000-0000-4000-8000-000000000001"));

    [Fact]
    public void A_copied_map_never_shares_a_zone_with_another_map()
    {
        var village = Map(MapCopies.Shared);
        var cave = Map(MapCopies.Party);
        var wilds = Map(MapCopies.Shared);

        Assert.True(village.SharesZoneWith(wilds));
        Assert.False(village.SharesZoneWith(cave));
        Assert.False(cave.SharesZoneWith(village));
        Assert.True(cave.SharesZoneWith(cave));
    }

    [Fact]
    public void A_shared_zone_skips_copied_maps_and_a_copy_runs_only_its_map()
    {
        var village = Map(MapCopies.Shared);
        var cave = Map(MapCopies.Party);
        var content = Content.Catalogs.ContentSnapshot.Empty;
        var shared = new ZoneState(Shared, content);
        var copy = new ZoneState(new ZoneId(Guid.NewGuid()), content) { CopyOf = cave.Id };

        Assert.True(shared.Simulates(village));
        Assert.False(shared.Simulates(cave));
        Assert.True(copy.Simulates(cave));
        Assert.False(copy.Simulates(village));
    }

    private static MapDefinition Map(MapCopies copies) =>
        new()
        {
            Id = new MapId(Guid.NewGuid()),
            Zone = Shared,
            Layers = MapLayer.Defaults,
            Name = new LocalizationKey("map.test"),
            Bounds = new TileRect(0, 0, 8, 8),
            Environment = new MapEnvironment(),
            Copy = new MapCopyRule(copies),
        };
}
