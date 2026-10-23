using CryBits.Core.Ids;

namespace CryBits.Content.Maps;

/// <summary>
/// The ambient presentation settings of a map.
/// </summary>
/// <param name="Music">The ambient music asset, or <see langword="null"/> when the map has no music.</param>
/// <param name="AmbientLight">The ambient light level of the map.</param>
/// <param name="Weather">The weather effect applied to the map.</param>
/// <param name="FogTexture">The fog overlay asset, or <see langword="null"/> when the map has no fog.</param>
public readonly record struct MapEnvironment(AssetId? Music, int AmbientLight, WeatherKind Weather, AssetId? FogTexture)
{
    /// <summary>The environment with no music, zero ambient light, no weather, and no fog.</summary>
    public static readonly MapEnvironment Default = new(null, 0, WeatherKind.None, null);
}
