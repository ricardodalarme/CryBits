using CryBits.Core.Ids;

namespace CryBits.Content.Maps;

/// <summary>
/// How a map appears on the player's minimap.
/// </summary>
/// <remarks>
/// By default every map shows a minimap drawn from its own tiles. A game maker can turn the minimap
/// off for a map or choose a picture asset to draw instead of the tiles.
/// </remarks>
public readonly record struct MapMinimap
{
    private readonly bool _disabled;

    /// <summary>The default minimap settings: shown and drawn from the map's tiles.</summary>
    public static readonly MapMinimap Default = default;

    /// <summary>Creates minimap settings for a map.</summary>
    /// <param name="enabled">Whether the minimap is shown while players are on this map.</param>
    /// <param name="picture">An optional texture asset drawn instead of the map's tiles.</param>
    public MapMinimap(bool enabled = true, AssetId? picture = null)
    {
        _disabled = !enabled;
        Picture = picture;
    }

    /// <summary>Whether the minimap is shown while players are on this map.</summary>
    public bool Enabled
    {
        get => !_disabled;
        init => _disabled = !value;
    }

    /// <summary>An optional texture asset drawn instead of the map's tiles.</summary>
    public AssetId? Picture { get; init; }
}
