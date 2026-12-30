using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;

namespace CryBits.Editor.Panels.Animations;

/// <summary>Changes to an animation that need nothing but the animation.</summary>
internal static class AnimationClipMath
{
    // Times live on the pictures, so one shared time is first copied onto each of them.
    public static SheetClip Timed(SheetClip clip, Func<int, int, int> ticks) =>
        clip with
        {
            FrameTicks = null,
            Directions =
            [
                .. clip.Directions.Select(pictures =>
                    (IReadOnlyList<AnimationFrame>)
                        [
                            .. pictures.Select(
                                (frame, step) =>
                                    frame with
                                    {
                                        DurationTicks = ticks(step, clip.FrameTicks ?? frame.DurationTicks),
                                    }
                            ),
                        ]
                ),
            ],
        };

    // The change is made to the step numbers, so every direction and the marks move alike.
    public static SheetClip Reordered(SheetClip clip, int at, Action<List<int>, int> change)
    {
        var order = Enumerable.Range(0, clip.Directions[0].Count).ToList();
        change(order, at);
        return clip with
        {
            Directions =
            [
                .. clip.Directions.Select(pictures =>
                    (IReadOnlyList<AnimationFrame>)[.. order.Select(from => pictures[from])]
                ),
            ],
            // A repeated step starts without marks; a removed one takes its marks with it.
            Marks =
            [
                .. order
                    .Select((from, to) => (From: from, To: to))
                    .DistinctBy(static step => step.From)
                    .SelectMany(step =>
                        (clip.Marks.IsDefault ? [] : clip.Marks)
                            .Where(mark => mark.Step == step.From)
                            .Select(mark => mark with { Step = step.To })
                    ),
            ],
        };
    }

    // One picture of one direction changed, or the same step of every direction.
    public static SheetClip WithStep(SheetClip clip, int step, Func<AnimationFrame, int, AnimationFrame> change) =>
        clip with
        {
            Directions =
            [
                .. clip.Directions.Select(
                    (pictures, direction) =>
                        (IReadOnlyList<AnimationFrame>)
                            [.. pictures.Select((frame, at) => at == step ? change(frame, direction) : frame)]
                ),
            ],
        };

    // The pictures of a step move to the picture at a pixel of the sheet; a click in a gap picks nothing.
    public static SheetClip? WithPictureAt(
        SheetClip clip,
        AssetDescriptor asset,
        (int Facing, int Step) at,
        (int X, int Y) pixel,
        bool allDirections
    )
    {
        if (asset.Frames is not [var cell, ..] || pixel.X < 0 || pixel.Y < 0)
        {
            return null;
        }

        var grid = SheetPatterns.Grid(asset.Frames);
        var left = grid.Left + ((pixel.X - grid.Left) / grid.Across * grid.Across);
        var top = grid.Top + ((pixel.Y - grid.Top) / grid.Down * grid.Down);
        if (
            pixel.X < left
            || pixel.Y < top
            || pixel.X >= left + cell.Width
            || pixel.Y >= top + cell.Height
            || left + cell.Width > asset.Width
            || top + cell.Height > asset.Height
            || at.Facing >= clip.Directions.Count
            || at.Step >= clip.Directions[at.Facing].Count
        )
        {
            return null;
        }

        var chosen = clip.Directions[at.Facing][at.Step];
        var (across, down) = (left - chosen.X, top - chosen.Y);
        return WithStep(clip, at.Step, (frame, direction) =>
        {
            var moved = frame with { X = frame.X + across, Y = frame.Y + down };
            // A direction with no picture there keeps its own.
            return
                (direction == at.Facing || allDirections)
                && moved.X >= 0
                && moved.Y >= 0
                && moved.X + moved.Width <= asset.Width
                && moved.Y + moved.Height <= asset.Height
                ? moved
                : frame;
        });
    }

    public static SheetClip Mirrored(SheetClip clip, int target, int source) =>
        clip with
        {
            Directions =
            [
                .. clip.Directions.Select(
                    (pictures, direction) =>
                        direction == target
                            ?
                            [
                                .. clip.Directions[source]
                                    .Select(static frame => frame with { Mirrored = !frame.Mirrored }),
                            ]
                            : pictures
                ),
            ],
        };

    // Left and right are each other's mirror; so are the diagonals of one height.
    public static int? OtherSide(int directions, int facing) =>
        (directions, facing) switch
        {
            (4, 1 or 3) => 4 - facing,
            (8, 1 or 2 or 3 or 5 or 6 or 7) => 8 - facing,
            _ => null,
        };

    // Rows are up, right, down, left, or clockwise from up when there are eight.
    public static IReadOnlyList<IReadOnlyList<AnimationFrame>> Turn(
        IReadOnlyList<IReadOnlyList<AnimationFrame>> from,
        int count
    )
    {
        var four = from.Count switch
        {
            1 => [from[0], from[0], from[0], from[0]],
            8 => [from[0], from[2], from[4], from[6]],
            _ => from,
        };
        return count switch
        {
            1 => [four[2]],
            4 => four,
            _ => [four[0], four[1], four[1], four[1], four[2], four[3], four[3], four[3]],
        };
    }
}
