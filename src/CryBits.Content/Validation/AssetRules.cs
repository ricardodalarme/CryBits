using CryBits.Content.Assets;
using CryBits.Core.Hashing;

namespace CryBits.Content.Validation;

/// <summary>
/// Asset rules: descriptor metadata, required dimensions, and animation frame placement.
/// </summary>
/// <remarks>
/// <see cref="AssetDescriptor"/> already rejects most malformed input at construction. Validation
/// re-checks the metadata at the snapshot boundary and adds the rules a descriptor cannot enforce on
/// its own, such as requiring positive dimensions for every visual asset kind.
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
        }
    }

    private static void ValidateDescriptor(ValidationContext context, AssetDescriptor asset)
    {
        var source = ValidationSources.Asset(asset.Id);

        if (asset.ContentHash == ContentHash.Empty)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                "The asset descriptor requires a non-empty content hash.",
                source);
        }

        if (asset.Width < 0 || asset.Height < 0)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant(
                    $"The asset dimensions must not be negative, but they are {asset.Width}x{asset.Height}."),
                source);
        }
        else if (IsVisual(asset.Kind) && (asset.Width == 0 || asset.Height == 0))
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant(
                    $"A {asset.Kind} asset requires a positive width and height, but they are {asset.Width}x{asset.Height}."),
                source);
        }

        if (asset.PivotX < 0 || asset.PivotY < 0)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant(
                    $"The asset pivot must not be negative, but it is {asset.PivotX},{asset.PivotY}."),
                source);
        }

        if (asset.AtlasPage < 0)
        {
            context.Error(
                ValidationCodes.InvalidDescriptor,
                FormattableString.Invariant($"The atlas page must not be negative, but it is {asset.AtlasPage}."),
                source);
        }
    }

    private static void ValidateFrames(ValidationContext context, AssetDescriptor asset)
    {
        if (asset.Frames.Length == 0)
        {
            return;
        }

        var source = ValidationSources.Asset(asset.Id);

        if (asset.Width <= 0 || asset.Height <= 0)
        {
            context.Error(
                ValidationCodes.InvalidFrame,
                "An animated asset must declare the positive sheet dimensions its frames are placed inside.",
                source);
            return;
        }

        foreach (var frame in asset.Frames)
        {
            if (frame.Width <= 0 || frame.Height <= 0)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame size must be positive, but it is {frame.Width}x{frame.Height}."),
                    source);
                continue;
            }

            if (frame.DurationTicks <= 0)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame must last at least one tick, but it lasts {frame.DurationTicks}."),
                    source);
                continue;
            }

            if (frame.X < 0 || frame.Y < 0)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame must start at a non-negative coordinate, but it starts at {frame.X},{frame.Y}."),
                    source);
                continue;
            }

            if ((long)frame.X + frame.Width > asset.Width || (long)frame.Y + frame.Height > asset.Height)
            {
                context.Error(
                    ValidationCodes.InvalidFrame,
                    FormattableString.Invariant(
                        $"The animation frame {frame.X},{frame.Y},{frame.Width}x{frame.Height} does not fit inside the {asset.Width}x{asset.Height} sheet."),
                    source);
            }
        }
    }

    private static bool IsVisual(AssetKind kind) =>
        kind is AssetKind.Texture or AssetKind.SpriteSheet or AssetKind.Animation or AssetKind.UiAtlas;
}
