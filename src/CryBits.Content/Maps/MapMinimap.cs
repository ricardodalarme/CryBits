using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Content.Maps;

/// <summary>
/// How a map appears on the player's minimap.
/// </summary>
/// <remarks>
/// By default every map shows a minimap drawn from its own tiles. A game maker can turn the minimap
/// off for a map, choose a picture asset to draw instead of the tiles, or show the whole map without fog.
/// </remarks>
public readonly record struct MapMinimap
{
    private readonly bool _disabled;
    private readonly bool _clear;

    /// <summary>The default minimap settings: shown and drawn from the map's tiles.</summary>
    public static readonly MapMinimap Default = default;

    /// <summary>Creates minimap settings for a map.</summary>
    /// <param name="enabled">Whether the minimap is shown while players are on this map.</param>
    /// <param name="picture">An optional texture asset drawn instead of the map's tiles.</param>
    /// <param name="fog">Whether places a character has not been to are covered.</param>
    public MapMinimap(bool enabled = true, AssetId? picture = null, bool fog = true)
    {
        _disabled = !enabled;
        Picture = picture;
        _clear = !fog;
    }

    /// <summary>Whether places a character has not been to are covered.</summary>
    [Form(
        "Fog on unvisited places",
        "Cover the parts of this map a character has not been to, on the minimap and the map.",
        Group = "Minimap"
    )]
    public bool Fog
    {
        get => !_clear;
        init => _clear = !value;
    }

    /// <summary>Whether the minimap is shown while players are on this map.</summary>
    [Form("Show minimap", "Show the small map in the corner while players are on this map.", Group = "Minimap")]
    public bool Enabled
    {
        get => !_disabled;
        init => _disabled = !value;
    }

    /// <summary>An optional texture asset drawn instead of the map's tiles.</summary>
    [Form(
        "Minimap picture",
        "An image drawn on the minimap instead of the map's tiles. Empty draws the map itself.",
        Group = "Minimap",
        Asset = AssetFamily.Image
    )]
    public AssetId? Picture { get; init; }
}
