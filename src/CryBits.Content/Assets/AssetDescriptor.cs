using System.Collections.Immutable;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Assets;

/// <summary>
/// The immutable metadata of one binary asset.
/// </summary>
/// <remarks>
/// The descriptor never holds the asset bytes; it identifies them by <see cref="ContentHash"/> so a
/// content snapshot can be compared and transferred without loading the payload.
/// </remarks>
public sealed record AssetDescriptor
{
    /// <summary>Creates an asset descriptor.</summary>
    /// <param name="id">The stable asset identity. Must not be empty.</param>
    /// <param name="kind">The kind of asset.</param>
    /// <param name="contentHash">The hash of the asset bytes.</param>
    /// <param name="width">The pixel width of the asset, or zero for non-visual assets.</param>
    /// <param name="height">The pixel height of the asset, or zero for non-visual assets.</param>
    /// <param name="pivotX">The horizontal pivot in pixels.</param>
    /// <param name="pivotY">The vertical pivot in pixels.</param>
    /// <param name="atlasPage">The atlas page index, or zero when the asset is not atlased.</param>
    /// <param name="frames">
    /// The animation frames, or the default value to mean no frames. A default value is stored as an
    /// empty array.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty.</exception>
    public AssetDescriptor(
        AssetId id,
        AssetKind kind,
        ContentHash contentHash,
        int width,
        int height,
        int pivotX,
        int pivotY,
        int atlasPage,
        ImmutableArray<AnimationFrame> frames = default)
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException("An asset descriptor requires a non-empty asset identity.", nameof(id));
        }

        Id = id;
        Kind = kind;
        ContentHash = contentHash;
        Width = width;
        Height = height;
        PivotX = pivotX;
        PivotY = pivotY;
        AtlasPage = atlasPage;
        Frames = frames.IsDefault ? [] : frames;
    }

    /// <summary>The stable asset identity.</summary>
    public AssetId Id { get; }

    /// <summary>The kind of asset.</summary>
    public AssetKind Kind { get; }

    /// <summary>The hash of the asset bytes.</summary>
    public ContentHash ContentHash { get; }

    /// <summary>The pixel width of the asset, or zero for non-visual assets.</summary>
    public int Width { get; }

    /// <summary>The pixel height of the asset, or zero for non-visual assets.</summary>
    public int Height { get; }

    /// <summary>The horizontal pivot in pixels.</summary>
    public int PivotX { get; }

    /// <summary>The vertical pivot in pixels.</summary>
    public int PivotY { get; }

    /// <summary>The atlas page index, or zero when the asset is not atlased.</summary>
    public int AtlasPage { get; }

    /// <summary>The animation frames, empty for a single-frame asset.</summary>
    public ImmutableArray<AnimationFrame> Frames { get; }
}
