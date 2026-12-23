using CryBits.Content.Definitions;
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
/// <param name="Weather">The weather of the map, or <see langword="null"/> for clear skies.</param>
/// <param name="FogTexture">The fog overlay asset, or <see langword="null"/> when the map has no fog.</param>
public readonly record struct MapEnvironment(
    AssetId? Music,
    int Darkness,
    ContentId<WeatherDefinition>? Weather,
    AssetId? FogTexture)
{
    /// <summary>The darkest a map can be.</summary>
    public const int MaxDarkness = 100;

    /// <summary>The fog thickness of a map that names a fog picture and no thickness.</summary>
    public const int DefaultFogOpacity = 40;

    /// <summary>The environment with no music, no darkness, no weather, and no fog.</summary>
    public static readonly MapEnvironment Default = new(null, 0, null, null);

    private readonly int? _weatherChance;
    private readonly int? _fogOpacity;

    /// <summary>
    /// The share of the time the weather is there, in percent. The sky changes every few minutes, the
    /// same for everyone on the map.
    /// </summary>
    public int WeatherChance
    {
        get => _weatherChance ?? 100;
        init => _weatherChance = value;
    }

    /// <summary>How much <see cref="FogTexture"/> hides, in percent.</summary>
    public int FogOpacity
    {
        get => _fogOpacity ?? DefaultFogOpacity;
        init => _fogOpacity = value;
    }

    /// <summary>Whether the map is under a roof: no weather and no daylight reach it.</summary>
    public bool Indoors { get; init; }

    /// <summary>A sound that repeats while a player is on the map, such as wind or a waterfall.</summary>
    public AssetId? AmbientSound { get; init; }

    /// <summary>The sound of a step on this map, or <see langword="null"/> for the game's default.</summary>
    public AssetId? StepSound { get; init; }
}
