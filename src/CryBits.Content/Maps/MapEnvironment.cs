using CryBits.Core.Ids;

namespace CryBits.Content.Maps;

/// <summary>
/// The ambient presentation settings of a map.
/// </summary>
/// <param name="Music">The ambient music asset, or <see langword="null"/> when the map has no music.</param>
/// <param name="Darkness">
/// How dark the map is without any light, from 0 (full daylight) to <see cref="MapEnvironment.MaxDarkness"/>
/// (black). Lights on tiles and around players open holes in it.
/// </param>
/// <param name="Weather">The weather effect applied to the map.</param>
/// <param name="FogTexture">The fog overlay asset, or <see langword="null"/> when the map has no fog.</param>
public readonly record struct MapEnvironment(AssetId? Music, int Darkness, WeatherKind Weather, AssetId? FogTexture)
{
    /// <summary>The darkest a map can be.</summary>
    public const int MaxDarkness = 100;

    /// <summary>The environment with no music, no darkness, no weather, and no fog.</summary>
    public static readonly MapEnvironment Default = new(null, 0, WeatherKind.None, null);
}
