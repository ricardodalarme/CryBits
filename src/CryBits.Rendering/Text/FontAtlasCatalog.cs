using CryBits.Core.Ids;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Rendering.Text;

/// <summary>
/// An immutable lookup of baked font atlases by font asset identity.
/// </summary>
/// <remarks>
/// The catalog is revision-scoped, like <see cref="CryBits.Rendering.Assets.IAssetImageSource"/>: the host rebuilds it when a
/// new content revision activates. It holds no mutable state and performs no I/O.
/// </remarks>
public sealed class FontAtlasCatalog
{
    private readonly Dictionary<AssetId, FontAtlas> _byFont;

    /// <summary>Creates a catalog from a sequence of atlases.</summary>
    /// <param name="atlases">The atlases. The sequence is copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="atlases"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The sequence contains a <see langword="null"/> atlas or a duplicate font identity.</exception>
    public FontAtlasCatalog(IEnumerable<FontAtlas> atlases)
    {
        ArgumentNullException.ThrowIfNull(atlases);

        _byFont = new Dictionary<AssetId, FontAtlas>();
        foreach (var atlas in atlases)
        {
            if (atlas is null)
            {
                throw new ArgumentException("A font atlas catalog cannot contain null entries.", nameof(atlases));
            }

            if (!_byFont.TryAdd(atlas.Font, atlas))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"Duplicate font atlas for asset '{atlas.Font.Value:D}'."),
                    nameof(atlases));
            }
        }
    }

    /// <summary>A catalog with no atlases.</summary>
    public static FontAtlasCatalog Empty { get; } = new([]);

    /// <summary>The number of atlases in the catalog.</summary>
    public int Count => _byFont.Count;

    /// <summary>Gets one atlas by font identity.</summary>
    /// <param name="font">The font asset identity.</param>
    /// <param name="atlas">The atlas, or <see langword="null"/> when the font is absent.</param>
    /// <returns><see langword="true"/> when the font has an atlas.</returns>
    public bool TryGet(AssetId font, [NotNullWhen(true)] out FontAtlas? atlas) =>
        _byFont.TryGetValue(font, out atlas);
}
