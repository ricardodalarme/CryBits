using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Animations;

/// <summary>One sheet of a dressed character, ready to draw.</summary>
/// <param name="ImagePath">The image file.</param>
/// <param name="Asset">The sheet as the game plays it.</param>
/// <param name="Layer">Where it is drawn: its order and colour.</param>
public sealed record PreviewLayer(string? ImagePath, AssetDescriptor Asset, LookLayer Layer);

/// <summary>A sheet worn over another, with the name the maker knows it by.</summary>
/// <param name="Name">The item or look that wears it.</param>
/// <param name="Sheet">The sheet.</param>
public sealed record WornSheet(string Name, AssetId Sheet);

/// <summary>Dresses a sheet the way the game does, and says which layers do not fit it.</summary>
public static class LayerPreview
{
    /// <summary>The layers of a character, in the order they are listed.</summary>
    /// <param name="chosen">The sheet being edited. It takes the body's place unless the look has it.</param>
    /// <param name="look">The class look to start from, if any.</param>
    /// <param name="worn">What the worn items add and hide.</param>
    public static IReadOnlyList<LookLayer> Dress(AssetId chosen, LookDefinition? look, IEnumerable<ItemAppearance> worn)
    {
        ArgumentNullException.ThrowIfNull(worn);
        var layers = look?.Layers.ToList() ?? [];
        if (!layers.Exists(layer => layer.Sheet == chosen))
        {
            var body = layers.Find(static layer => layer.Role == LookLayerRole.Body);
            layers.RemoveAll(static layer => layer.Role == LookLayerRole.Body);
            layers.Insert(0, new LookLayer { Role = LookLayerRole.Body, Sheet = chosen, Order = body?.Order ?? 0 });
        }

        foreach (var appearance in worn)
        {
            layers.RemoveAll(layer => layer.Sheet != chosen && appearance.HideRoles.Contains(layer.Role));
            layers.AddRange(appearance.AddLayers);
        }

        return layers;
    }

    /// <summary>The facing the game orders layers by for a direction row.</summary>
    public static Direction Facing(SpriteSheetDirections directions, int direction) => directions switch
    {
        SpriteSheetDirections.Four => direction switch { 0 => Direction.Up, 1 => Direction.Right, 3 => Direction.Left, _ => Direction.Down },
        SpriteSheetDirections.Eight => direction switch { 0 => Direction.Up, < 4 => Direction.Right, 4 => Direction.Down, _ => Direction.Left },
        _ => Direction.Down,
    };

    /// <summary>The row of a layer that shows while the body shows a row.</summary>
    public static int Row(SpriteSheetDirections body, int direction, SpriteSheetDirections layer)
    {
        if (body == layer)
        {
            return direction;
        }

        var cardinal = Facing(body, direction) switch { Direction.Up => 0, Direction.Right => 1, Direction.Left => 3, _ => 2 };
        return layer switch
        {
            SpriteSheetDirections.Four => cardinal,
            SpriteSheetDirections.Eight => cardinal * 2,
            _ => 0,
        };
    }

    /// <summary>What does not match between a sheet and one worn with it, in words.</summary>
    public static IEnumerable<string> Mismatches(AssetDescriptor body, AssetDescriptor layer)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(layer);
        if (body.SpriteSheet is not { } mine || layer.SpriteSheet is not { } theirs)
        {
            yield break;
        }

        var (size, other) = (body.Frames[0], layer.Frames[0]);
        if (size.Width != other.Width || size.Height != other.Height)
        {
            yield return FormattableString.Invariant(
                $"its pictures are {other.Width}×{other.Height}, this sheet's are {size.Width}×{size.Height}. Check that it lines up.");
        }

        if (mine.Directions != theirs.Directions)
        {
            yield return FormattableString.Invariant(
                $"it has {(int)theirs.Directions} direction(s), this sheet has {(int)mine.Directions}.");
        }

        foreach (var clip in mine.Animations)
        {
            if (!theirs.TryGetAnimation(clip.Name, out var match))
            {
                yield return $"it has no {clip.Name}, so it stands still during it.";
                continue;
            }

            var (steps, others) = (Times(body, clip), Times(layer, match!));
            if (steps.Length != others.Length)
            {
                yield return FormattableString.Invariant(
                    $"{clip.Name} has {others.Length} step(s), this sheet has {steps.Length}.");
            }
            // Walking and running step by distance, so their times do not matter.
            else if (clip.Name is not ("walk" or "run") && !steps.SequenceEqual(others))
            {
                yield return $"{clip.Name} runs at a different speed.";
            }
        }
    }

    private static int[] Times(AssetDescriptor asset, SpriteSheetAnimation clip) =>
    [
        .. Enumerable.Range(0, clip.FramesPerDirection(asset.SpriteSheet!.Directions))
            .Select(step => clip.FrameTicks ?? asset.Frames[clip.FrameIndices[step]].DurationTicks),
    ];
}
