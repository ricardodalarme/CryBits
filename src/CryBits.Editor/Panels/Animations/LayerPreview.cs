using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;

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

/// <summary>One layer's picture and where it goes.</summary>
/// <param name="Layer">The layer.</param>
/// <param name="Frame">The picture, already flipped where the game flips it.</param>
/// <param name="Before">The picture of the step before, for showing it lightly; none when it cannot line up.</param>
/// <param name="X">Art pixels from the left of the body's picture.</param>
/// <param name="Y">Art pixels from the top of the body's picture.</param>
public sealed record PlacedPicture(PreviewLayer Layer, AnimationFrame Frame, AnimationFrame? Before, int X, int Y);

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
            layers.Insert(
                0,
                new LookLayer
                {
                    Role = LookLayerRole.Body,
                    Sheet = chosen,
                    Order = body?.Order ?? 0,
                }
            );
        }

        foreach (var appearance in worn)
        {
            layers.RemoveAll(layer => layer.Sheet != chosen && appearance.HideRoles.Contains(layer.Role));
            layers.AddRange(appearance.AddLayers);
        }

        return layers;
    }

    /// <summary>The facing the game orders layers by for a direction row.</summary>
    public static Direction Facing(SpriteSheetDirections directions, int direction) =>
        directions switch
        {
            SpriteSheetDirections.Four => direction switch
            {
                0 => Direction.Up,
                1 => Direction.Right,
                3 => Direction.Left,
                _ => Direction.Down,
            },
            SpriteSheetDirections.Eight => direction switch
            {
                0 => Direction.Up,
                < 4 => Direction.Right,
                4 => Direction.Down,
                _ => Direction.Left,
            },
            _ => Direction.Down,
        };

    /// <summary>The row of a layer that shows while the body shows a row.</summary>
    public static int Row(SpriteSheetDirections body, int direction, SpriteSheetDirections layer)
    {
        if (body == layer)
        {
            return direction;
        }

        var cardinal = Facing(body, direction) switch
        {
            Direction.Up => 0,
            Direction.Right => 1,
            Direction.Left => 3,
            _ => 2,
        };
        return layer switch
        {
            SpriteSheetDirections.Four => cardinal,
            SpriteSheetDirections.Eight => cardinal * 2,
            _ => 0,
        };
    }

    /// <summary>The pictures of a dressed character at one moment, in the order they are drawn.</summary>
    /// <param name="body">The sheet that leads.</param>
    /// <param name="layers">What is drawn, the body included.</param>
    /// <param name="animation">The animation name; a layer without it stands.</param>
    /// <param name="direction">The body's direction row.</param>
    /// <param name="pictureOf">Which picture a sheet shows for a clip and direction row.</param>
    public static IEnumerable<PlacedPicture> Place(
        AssetDescriptor body,
        IReadOnlyList<PreviewLayer> layers,
        string animation,
        int direction,
        Func<AssetDescriptor, SpriteSheetAnimation, int, int> pictureOf
    )
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(pictureOf);
        var sheet = body.SpriteSheet!;
        if (!sheet.TryGetAnimation(animation, out var clip))
        {
            yield break;
        }

        var facing = Facing(sheet.Directions, direction);
        var pose = body.Frames[
            clip!.FrameIndices[
                (direction * clip.FramesPerDirection(sheet.Directions)) + pictureOf(body, clip, direction)
            ]
        ];
        foreach (var layer in layers.OrderBy(layer => layer.Layer.OrderFor(facing)))
        {
            var theirs = layer.Asset.SpriteSheet;
            AnimationFrame frame;
            AnimationFrame? before = null;
            if (theirs is null)
            {
                // One image shows whole, and only a held layer may be one.
                if (layer.Layer.HeldAt == AnchorPoint.None)
                {
                    continue;
                }

                frame = new AnimationFrame(0, 0, layer.Asset.Width, layer.Asset.Height, 1);
            }
            else if (theirs.TryGetAnimation(animation, out var played) || theirs.TryGetAnimation("idle", out played))
            {
                var row = Row(sheet.Directions, direction, theirs.Directions);
                var picture = pictureOf(layer.Asset, played!, row);
                var count = played!.FramesPerDirection(theirs.Directions);
                frame = layer.Asset.Frames[played.FrameIndices[(row * count) + picture]];
                if (count > 1)
                {
                    before = layer.Asset.Frames[played.FrameIndices[(row * count) + ((picture + count - 1) % count)]];
                }
            }
            else
            {
                continue;
            }

            // Layers meet at their pivots, as in the game.
            var x = body.PivotX - layer.Asset.PivotX;
            var y = body.PivotY - layer.Asset.PivotY;
            if (layer.Layer.HeldAt is var held and not AnchorPoint.None)
            {
                var (atX, atY) = SheetAnchors.On(body, pose, direction, held);
                var grip = theirs?.AnchorOn(frame, held) ?? (frame.Width / 2, frame.Height / 2);
                var flipped =
                    theirs is null or { Directions: SpriteSheetDirections.One }
                    && SheetAnchors.FacesLeft(sheet.Directions, direction);
                x = atX - (flipped ? frame.Width - grip.X : grip.X);
                y = atY - grip.Y;
                if (flipped)
                {
                    frame = frame with { Mirrored = !frame.Mirrored };
                    before = null;
                }
            }

            yield return new PlacedPicture(layer, frame, before, x, y);
        }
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
                $"its pictures are {other.Width}×{other.Height}, this sheet's are {size.Width}×{size.Height}. Check that it lines up."
            );
        }

        if (mine.Directions != theirs.Directions)
        {
            yield return FormattableString.Invariant(
                $"it has {(int)theirs.Directions} direction(s), this sheet has {(int)mine.Directions}."
            );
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
                    $"{clip.Name} has {others.Length} step(s), this sheet has {steps.Length}."
                );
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
            .. Enumerable
                .Range(0, clip.FramesPerDirection(asset.SpriteSheet!.Directions))
                .Select(step => clip.FrameTicks ?? asset.Frames[clip.FrameIndices[step]].DurationTicks),
        ];
}
