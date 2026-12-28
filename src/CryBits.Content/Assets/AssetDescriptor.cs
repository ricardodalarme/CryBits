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
    /// <param name="contentHash">The hash of the asset bytes. Must not be <see cref="ContentHash.Empty"/>.</param>
    /// <param name="width">The pixel width of the asset, or zero for non-visual assets. Must not be negative.</param>
    /// <param name="height">The pixel height of the asset, or zero for non-visual assets. Must not be negative.</param>
    /// <param name="pivotX">The horizontal pivot in pixels. Must not be negative.</param>
    /// <param name="pivotY">The vertical pivot in pixels. Must not be negative.</param>
    /// <param name="atlasPage">The atlas page index, or zero when the asset is not atlased. Must not be negative.</param>
    /// <param name="frames">
    /// The animation frames, or the default value to mean no frames. A default value is stored as an
    /// empty array. Every frame must have positive dimensions and duration, a non-negative origin, and
    /// must fit inside the sheet when <paramref name="width"/> and <paramref name="height"/> are known.
    /// </param>
    /// <param name="spriteSheet">
    /// The named animation definition of a sprite sheet, or <see langword="null"/> for a legacy sheet.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="id"/> is empty, <paramref name="contentHash"/> is
    /// <see cref="ContentHash.Empty"/>, a frame is invalid, a sprite sheet animation references a
    /// missing frame, or <paramref name="spriteSheet"/> is supplied for a kind other than
    /// <see cref="AssetKind.SpriteSheet"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A dimension, pivot, or atlas page is negative.
    /// </exception>
    public AssetDescriptor(
        AssetId id,
        AssetKind kind,
        ContentHash contentHash,
        int width,
        int height,
        int pivotX,
        int pivotY,
        int atlasPage,
        ImmutableArray<AnimationFrame> frames = default,
        SpriteSheetDefinition? spriteSheet = null
    )
    {
        if (id.IsEmpty)
        {
            throw new ArgumentException("An asset descriptor requires a non-empty asset identity.", nameof(id));
        }

        if (contentHash == ContentHash.Empty)
        {
            throw new ArgumentException("An asset descriptor requires a non-empty content hash.", nameof(contentHash));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        ArgumentOutOfRangeException.ThrowIfNegative(pivotX);
        ArgumentOutOfRangeException.ThrowIfNegative(pivotY);
        ArgumentOutOfRangeException.ThrowIfNegative(atlasPage);
        if (spriteSheet is not null && kind != AssetKind.SpriteSheet)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"Only a {AssetKind.SpriteSheet} asset may carry a sprite sheet definition; kind {kind} cannot."
                ),
                nameof(spriteSheet)
            );
        }

        var normalizedFrames = ContentArrays.Normalize(frames);
        ValidateFrames(normalizedFrames, width, height);
        spriteSheet?.ValidateFrames(normalizedFrames.Length);

        Id = id;
        Kind = kind;
        ContentHash = contentHash;
        Width = width;
        Height = height;
        PivotX = pivotX;
        PivotY = pivotY;
        AtlasPage = atlasPage;
        Frames = normalizedFrames;
        SpriteSheet = spriteSheet;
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

    /// <summary>
    /// The named animation definition of a sprite sheet, or <see langword="null"/> for a legacy sheet.
    /// </summary>
    public SpriteSheetDefinition? SpriteSheet { get; }

    private static void ValidateFrames(ImmutableArray<AnimationFrame> frames, int width, int height)
    {
        if (frames.IsDefaultOrEmpty)
        {
            return;
        }

        var hasKnownSheet = width > 0 && height > 0;
        foreach (var frame in frames)
        {
            if (frame.Width <= 0 || frame.Height <= 0)
            {
                throw new ArgumentException(
                    "Every animation frame must have a positive width and height.",
                    nameof(frames)
                );
            }

            if (frame.DurationTicks <= 0)
            {
                throw new ArgumentException("Every animation frame must last at least one tick.", nameof(frames));
            }

            if (frame.X < 0 || frame.Y < 0)
            {
                throw new ArgumentException(
                    "Every animation frame must start at a non-negative coordinate.",
                    nameof(frames)
                );
            }

            if (hasKnownSheet && ((long)frame.X + frame.Width > width || (long)frame.Y + frame.Height > height))
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"The animation frame ({frame.X}, {frame.Y}, {frame.Width}x{frame.Height}) does not fit inside the {width}x{height} sheet."
                    ),
                    nameof(frames)
                );
            }
        }
    }
}
