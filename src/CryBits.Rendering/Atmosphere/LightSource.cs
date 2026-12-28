using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Atmosphere;

/// <summary>One light in the world.</summary>
/// <param name="X">The centre, in world units.</param>
/// <param name="Y">The centre, in world units.</param>
/// <param name="Radius">How far the light reaches, in world units.</param>
/// <param name="Color">The colour of the light; alpha is not used.</param>
/// <param name="Flickers">Whether the light wavers like a flame.</param>
public readonly record struct LightSource(int X, int Y, int Radius, Rgba Color, bool Flickers)
{
    /// <summary>How bright the light is, from 0 to 1; a fading light is in between.</summary>
    public float Strength { get; init; } = 1f;

    /// <summary>
    /// Whether lights like this one merge into one glow as bright as the brightest of them, instead of
    /// adding up. So many of them never brighten or darken a place faster than one does.
    /// </summary>
    public bool Blends { get; init; }

    /// <summary>The colour of a tile light whose maker chose none.</summary>
    public static readonly Rgba Warm = new(255, 168, 82, 255);

    /// <summary>The lights painted on the tiles of a map.</summary>
    /// <param name="map">The published map.</param>
    /// <returns>One source per lit tile, centred on the tile.</returns>
    public static ImmutableArray<LightSource> FromTiles(MapContent map)
    {
        ArgumentNullException.ThrowIfNull(map);

        var lights = ImmutableArray.CreateBuilder<LightSource>();
        foreach (var chunk in map.Chunks.Values)
        {
            var origin = chunk.Coord.ToTileRect();
            foreach (var (index, attribute) in chunk.Attributes)
            {
                if (attribute.Light == 0)
                {
                    continue;
                }

                var x = origin.X + (index % ChunkCoord.SizeInTiles);
                var y = origin.Y + (index / ChunkCoord.SizeInTiles);
                lights.Add(
                    new LightSource(
                        (x * WorldUnits.PerTile) + (WorldUnits.PerTile / 2),
                        (y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2),
                        attribute.Light * WorldUnits.PerTile,
                        attribute.LightColor is { } tint ? new Rgba(tint.R, tint.G, tint.B, 255) : Warm,
                        attribute.LightFlickers
                    )
                );
            }
        }

        return lights.ToImmutable();
    }
}
