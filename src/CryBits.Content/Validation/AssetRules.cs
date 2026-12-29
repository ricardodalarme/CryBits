using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>
/// Asset rules: descriptor metadata, required dimensions, and animation frame placement.
/// </summary>
/// <remarks>
/// <see cref="AssetDescriptor"/> already rejects most malformed input at construction. Validation
/// re-checks the metadata at the snapshot boundary and adds the rules a descriptor cannot enforce on
/// its own, such as requiring positive dimensions for every visual asset kind and requiring an
/// animation asset or an animated tile to resolve frames (ADR-027).
/// </remarks>
internal static class AssetRules
{
    /// <summary>Runs the asset rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        foreach (var asset in context.Assets.All)
        {
            ValidateDescriptor(context, asset);
            ValidateFrames(context, asset);
            ValidateMarks(context, asset);
        }

        foreach (var map in context.Maps.All)
        {
            ValidateAnimatedTiles(context, map);
        }
    }

    // A mark names a sound or an effect that has to be there.
    private static void ValidateMarks(ValidationContext context, AssetDescriptor asset)
    {
        foreach (var animation in asset.SpriteSheet?.Animations ?? [])
        {
            foreach (var mark in animation.Marks)
            {
                var missing =
                    mark.Reference != Guid.Empty
                    && mark.Kind switch
                    {
                        AnimationMarkKind.Sound => !context.Assets.TryGet(new AssetId(mark.Reference), out var sound)
                            || sound.Kind != AssetKind.Sound,
                        AnimationMarkKind.Effect => !context.Definitions.VisualEffects.TryGet(
                            new ContentId<VisualEffectDefinition>(mark.Reference),
                            out _
                        ),
                        _ => false,
                    };
                if (missing)
                {
                    context.Error(
                        ValidationCodes.MissingAsset,
                        FormattableString.Invariant(
                            $"Step {mark.Step + 1} of the animation '{animation.Name}' uses a {mark.Kind.ToString().ToLowerInvariant()} that is gone."
                        ),
                        ValidationSources.Asset(asset.Id)
                    );
                }
            }
        }
    }

    private static void ValidateDescriptor(ValidationContext context, AssetDescriptor asset)
    {
        var source = ValidationSources.Asset(asset.Id);

        if (!Enum.IsDefined(asset.Kind))
        {
            context.Error(
                ValidationCodes.UndefinedEnum,
                FormattableString.Invariant($"The asset kind value '{asset.Kind}' is not defined by its enum."),
                source
            );
        }

        if (asset.ContentHash == ContentHash.Empty)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                "The asset descriptor requires a non-empty content hash.",
                source
            );
        }

        if (asset.Width < 0 || asset.Height < 0)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant(
                    $"The asset dimensions must not be negative, but they are {asset.Width}x{asset.Height}."
                ),
                source
            );
        }
        else if (IsVisual(asset.Kind) && (asset.Width == 0 || asset.Height == 0))
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant(
                    $"A {asset.Kind} asset requires a positive width and height, but they are {asset.Width}x{asset.Height}."
                ),
                source
            );
        }

        if (asset.PivotX < 0 || asset.PivotY < 0)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant(
                    $"The asset pivot must not be negative, but it is {asset.PivotX},{asset.PivotY}."
                ),
                source
            );
        }

        if (asset.AtlasPage < 0)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant($"The atlas page must not be negative, but it is {asset.AtlasPage}."),
                source
            );
        }
    }

    private static void ValidateFrames(ValidationContext context, AssetDescriptor asset)
    {
        var source = ValidationSources.Asset(asset.Id);

        if (asset.Kind == AssetKind.Animation && asset.Frames.Length == 0)
        {
            context.Error(
                ValidationCodes.AnimatedWithoutFrames,
                "An Animation asset must declare at least one animation frame.",
                source
            );
        }

        if (asset.Frames.Length == 0)
        {
            return;
        }

        if (asset.Width <= 0 || asset.Height <= 0)
        {
            context.Error(
                ValidationCodes.InvalidFrame,
                "An animated asset must declare the positive sheet dimensions its frames are placed inside.",
                source
            );
            return;
        }

        foreach (var frame in asset.Frames)
        {
            if (frame.Width <= 0 || frame.Height <= 0)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame size must be positive, but it is {frame.Width}x{frame.Height}."
                    ),
                    source
                );
                continue;
            }

            if (frame.DurationTicks <= 0)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame must last at least one tick, but it lasts {frame.DurationTicks}."
                    ),
                    source
                );
                continue;
            }

            if (frame.X < 0 || frame.Y < 0)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame must start at a non-negative coordinate, but it starts at {frame.X},{frame.Y}."
                    ),
                    source
                );
                continue;
            }

            if ((long)frame.X + frame.Width > asset.Width || (long)frame.Y + frame.Height > asset.Height)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame {frame.X},{frame.Y},{frame.Width}x{frame.Height} does not fit inside the {asset.Width}x{asset.Height} sheet."
                    ),
                    source
                );
            }
        }
    }

    /// <summary>Validates that every tile flagged animated resolves an asset that declares frames.</summary>
    /// <remarks>
    /// An out-of-range palette index and a missing palette asset are reported by
    /// <see cref="ReferenceRules"/>; this rule only judges assets that resolve, so one defect yields
    /// one diagnostic.
    /// </remarks>
    private static void ValidateAnimatedTiles(ValidationContext context, MapContent map)
    {
        var palette = map.Definition.AssetPalette;

        foreach (var coord in MapIteration.SortedChunkCoordinates(map))
        {
            var chunk = map.Chunks[coord];
            ValidateAnimatedLayer(context, map, coord, chunk.Ground, palette);
            ValidateAnimatedLayer(context, map, coord, chunk.Fringe, palette);
        }
    }

    private static void ValidateAnimatedLayer(
        ValidationContext context,
        MapContent map,
        ChunkCoord coord,
        TileLayer layer,
        ImmutableArray<AssetId> palette
    )
    {
        if (layer.IsEmpty)
        {
            return;
        }

        var reported = new HashSet<ushort>();
        for (var i = 0; i < layer.AssetIndex.Length; i++)
        {
            if ((layer.Flags[i] & TileFlags.Animated) == 0)
            {
                continue;
            }

            var index = layer.AssetIndex[i];
            if (
                !map.Definition.IsValidAssetIndex(index)
                || !context.Assets.TryGet(palette[index], out var asset)
                || asset.Frames.Length > 0
                || !reported.Add(index)
            )
            {
                continue;
            }

            context.Error(
                ValidationCodes.AnimatedWithoutFrames,
                FormattableString.Invariant(
                    $"The animated tile references the asset '{palette[index].Value:D}', which declares no animation frames."
                ),
                ValidationSources.Chunk(map.Definition.Id, coord)
            );
        }
    }

    private static bool IsVisual(AssetKind kind) =>
        kind is AssetKind.Texture or AssetKind.SpriteSheet or AssetKind.Animation or AssetKind.UiAtlas;
}
