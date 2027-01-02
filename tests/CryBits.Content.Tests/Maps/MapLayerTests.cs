using System.Collections.Immutable;
using CryBits.Content.Maps;

namespace CryBits.Content.Tests.Maps;

/// <summary>The rules a map's layer list follows.</summary>
public sealed class MapLayerTests
{
    /// <summary>A new map starts with one ground and one fringe layer.</summary>
    [Fact]
    public void Defaults_are_ground_and_fringe()
    {
        Assert.Equal(["Ground", "Fringe"], MapLayer.Defaults.Select(static layer => layer.Name));
        Assert.Equal([MapLayerKind.Ground, MapLayerKind.Fringe], MapLayer.Defaults.Select(static layer => layer.Kind));
        Assert.Null(MapLayer.Problem(MapLayer.Defaults));
    }

    /// <summary>Each kind needs one layer and takes no more than eight.</summary>
    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, true)]
    [InlineData(8, 8, true)]
    [InlineData(9, 1, false)]
    [InlineData(1, 9, false)]
    public void Each_kind_has_one_to_eight_layers(int ground, int fringe, bool valid)
    {
        var layers = Enumerable
            .Range(0, ground + fringe)
            .Select(i => Layer((byte)(i + 1), $"L{i}", i < ground ? MapLayerKind.Ground : MapLayerKind.Fringe))
            .ToImmutableArray();

        Assert.Equal(valid, MapLayer.Problem(layers) is null);
    }

    /// <summary>Ids and names are unique, names are written the way they are shown.</summary>
    [Theory]
    [InlineData(1, "Other")]
    [InlineData(3, "ground")]
    [InlineData(3, "")]
    [InlineData(3, " padded ")]
    [InlineData(0, "Zero")]
    public void Bad_ids_and_names_are_refused(byte id, string name)
    {
        var layers = MapLayer.Defaults.Add(Layer(id, name, MapLayerKind.Ground));

        Assert.NotNull(MapLayer.Problem(layers));
    }

    private static MapLayer Layer(byte id, string name, MapLayerKind kind) => new(new MapLayerId(id), name, kind);
}
