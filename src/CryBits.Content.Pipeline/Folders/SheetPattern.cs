using System.Collections.Immutable;
using CryBits.Content.Assets;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>A ready way to cut a character sheet.</summary>
public enum SheetPatternKind
{
    /// <summary>3 columns by 4 rows: up, right, down, left. The first column stands.</summary>
    Walk3x4,

    /// <summary>One RPG Maker VX, Ace, MV or MZ character: 3 columns by 4 rows, the middle one stands.</summary>
    RpgMakerSingle,

    /// <summary>Eight RPG Maker VX, Ace, MV or MZ characters on one sheet: 12 columns by 8 rows.</summary>
    RpgMakerEight,

    /// <summary>One RPG Maker XP character: 4 columns by 4 rows, the first one stands.</summary>
    RpgMakerXp,

    /// <summary>Each row is a direction, each column a picture. The first picture stands.</summary>
    DirectionRows,

    /// <summary>Each column is a direction, each row a picture. The first picture stands.</summary>
    DirectionColumns,

    /// <summary>One row of pictures that looks the same in every direction.</summary>
    Strip,
}

/// <summary>What to cut out of a sheet.</summary>
/// <param name="Pattern">The layout of the sheet.</param>
/// <param name="Character">Which character of an eight character sheet, from 1.</param>
/// <param name="Pictures">How many pictures each direction has, for the patterns that do not fix it.</param>
/// <param name="Order">
/// The directions in the order the sheet lists them, as the letters U, R, D and L, for the patterns
/// that do not fix it. A sheet that draws only one side names three of them, and the other side is its
/// mirror.
/// </param>
/// <param name="Edge">Empty pixels around the whole sheet.</param>
/// <param name="Gap">Empty pixels between two pictures.</param>
public sealed record SheetCutOptions(
    SheetPatternKind Pattern,
    int Character = 1,
    int Pictures = 4,
    string Order = "DLRU",
    int Edge = 0,
    int Gap = 0
);

/// <summary>The pictures and animations of a sheet.</summary>
/// <param name="Frames">The pictures, in the order the animations index them.</param>
/// <param name="Sheet">The named animations.</param>
public sealed record SheetCut(ImmutableArray<AnimationFrame> Frames, SpriteSheetDefinition Sheet);

/// <summary>One animation as pictures, before they are numbered.</summary>
/// <param name="Name">The animation name.</param>
/// <param name="Loop">Whether it repeats.</param>
/// <param name="Directions">The pictures of each direction, all of the same count.</param>
/// <param name="FrameTicks">One time for every picture, or <see langword="null"/> to use each picture's own.</param>
/// <param name="Next">The animation that follows one that does not repeat.</param>
/// <param name="Marks">What happens at which step.</param>
public sealed record SheetClip(
    string Name,
    bool Loop,
    IReadOnlyList<IReadOnlyList<AnimationFrame>> Directions,
    int? FrameTicks = null,
    string? Next = null,
    ImmutableArray<AnimationMark> Marks = default
);

/// <summary>Cuts character sheets into named animations.</summary>
public static class SheetPatterns
{
    /// <summary>How long a cut picture lasts, in ticks.</summary>
    public const int DefaultTicks = 6;

    /// <summary>The pattern that most likely fits an image of this size.</summary>
    public static SheetCutOptions Guess(int width, int height)
    {
        if (
            width > 0
            && height > 0
            && width % 12 == 0
            && height % 8 == 0
            && width / 12 is 32 or 48
            && height / 8 == width / 12
        )
        {
            return new SheetCutOptions(SheetPatternKind.RpgMakerEight);
        }

        // One row of square pictures, which no four row sheet is.
        if (height > 0 && width >= 2 * height && width % height == 0)
        {
            return new SheetCutOptions(SheetPatternKind.Strip, Pictures: width / height);
        }

        if (width % 3 == 0 && height % 4 == 0)
        {
            return new SheetCutOptions(SheetPatternKind.Walk3x4);
        }

        if (width % 4 == 0 && height % 4 == 0)
        {
            return new SheetCutOptions(SheetPatternKind.RpgMakerXp);
        }

        var pictures = height > 0 && width % height == 0 ? width / height : 1;
        return new SheetCutOptions(SheetPatternKind.Strip, Pictures: pictures);
    }

    /// <summary>
    /// The pixel of a picture that stands on the character's position: the middle, a little above the
    /// bottom.
    /// </summary>
    public static (int X, int Y) Pivot(int frameWidth, int frameHeight, int tileSize) =>
        (frameWidth / 2, Math.Max(frameHeight / 2, frameHeight - (tileSize * 3 / 8)));

    /// <summary>Cuts the idle and walk animations of an image.</summary>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="options">The pattern.</param>
    /// <returns>The two animations.</returns>
    /// <exception cref="ArgumentException">The image cannot be cut that way; the message says why.</exception>
    public static IReadOnlyList<SheetClip> Cut(int width, int height, SheetCutOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var (columns, rows) = options.Pattern switch
        {
            SheetPatternKind.Walk3x4 or SheetPatternKind.RpgMakerSingle => (3, 4),
            SheetPatternKind.RpgMakerEight => (12, 8),
            SheetPatternKind.RpgMakerXp => (4, 4),
            SheetPatternKind.DirectionRows => (options.Pictures, options.Order.Length),
            SheetPatternKind.DirectionColumns => (options.Order.Length, options.Pictures),
            SheetPatternKind.Strip => (options.Pictures, 1),
            _ => throw new ArgumentException("Unknown pattern.", nameof(options)),
        };
        if (columns < 1 || rows < 1)
        {
            throw new ArgumentException("Use at least one picture per direction.", nameof(options));
        }

        var (edge, gap) = (options.Edge, options.Gap);
        if (edge < 0 || gap < 0)
        {
            throw new ArgumentException("The edge and the gap cannot be negative.", nameof(options));
        }

        // What is left for pictures once the edge and the gaps are taken away.
        var across = width - (2L * edge) - ((long)gap * (columns - 1));
        var down = height - (2L * edge) - ((long)gap * (rows - 1));
        if (across < columns || down < rows || across % columns != 0 || down % rows != 0)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"A {width}x{height} image does not divide into {columns} columns and {rows} rows{(edge + gap > 0 ? " with that edge and gap" : string.Empty)}."
                ),
                nameof(options)
            );
        }

        var (cellWidth, cellHeight) = ((int)(across / columns), (int)(down / rows));
        var (left, top) = (0, 0);
        if (options.Pattern == SheetPatternKind.RpgMakerEight)
        {
            if (options.Character is < 1 or > 8)
            {
                throw new ArgumentException("Pick a character from 1 to 8.", nameof(options));
            }

            left = (options.Character - 1) % 4 * 3;
            top = (options.Character - 1) / 4 * 4;
        }

        AnimationFrame Cell(int column, int row) =>
            new(
                edge + ((left + column) * (cellWidth + gap)),
                edge + ((top + row) * (cellHeight + gap)),
                cellWidth,
                cellHeight,
                DefaultTicks
            );

        var order = options.Pattern switch
        {
            SheetPatternKind.Walk3x4 => "URDL",
            SheetPatternKind.RpgMakerSingle or SheetPatternKind.RpgMakerEight or SheetPatternKind.RpgMakerXp => "DLRU",
            SheetPatternKind.Strip => "U",
            _ => options.Order,
        };
        int[] walk = options.Pattern switch
        {
            SheetPatternKind.Walk3x4 => [1, 2],
            SheetPatternKind.RpgMakerSingle or SheetPatternKind.RpgMakerEight => [1, 2, 1, 0],
            _ => [.. Enumerable.Range(0, options.Pattern == SheetPatternKind.RpgMakerXp ? 4 : options.Pictures)],
        };
        var idle = options.Pattern is SheetPatternKind.RpgMakerSingle or SheetPatternKind.RpgMakerEight ? 1 : 0;

        var lines =
            options.Pattern == SheetPatternKind.Strip ? [(Line: 0, Mirrored: false)] : LinesInEngineOrder(order);
        AnimationFrame At((int Line, bool Mirrored) side, int picture) =>
            (
                options.Pattern == SheetPatternKind.DirectionColumns
                    ? Cell(side.Line, picture)
                    : Cell(picture, side.Line)
            ) with
            {
                Mirrored = side.Mirrored,
            };

        return
        [
            new SheetClip("idle", true, [.. lines.Select(line => (IReadOnlyList<AnimationFrame>)[At(line, idle)])]),
            new SheetClip(
                "walk",
                true,
                [.. lines.Select(line => (IReadOnlyList<AnimationFrame>)[.. walk.Select(picture => At(line, picture))])]
            ),
        ];
    }

    /// <summary>
    /// The grid a sheet's pictures lie on: where its first cell starts and how far apart cells are.
    /// </summary>
    /// <param name="frames">The pictures of the sheet, all of one size.</param>
    public static (int Left, int Top, int Across, int Down) Grid(ImmutableArray<AnimationFrame> frames)
    {
        var first = frames[0];
        var (left, across) = Line(frames.Select(static frame => frame.X), first.Width);
        var (top, down) = Line(frames.Select(static frame => frame.Y), first.Height);
        return (left, top, across, down);

        // Neighbouring pictures tell the distance between cells; a single one leaves no gap.
        static (int Start, int Pitch) Line(IEnumerable<int> starts, int size)
        {
            var sorted = starts.Distinct().Order().ToArray();
            var pitch = sorted
                .Zip(sorted.Skip(1), static (a, b) => b - a)
                .Where(step => step >= size)
                .DefaultIfEmpty(size)
                .Min();
            return (sorted[0] % pitch, pitch);
        }
    }

    /// <summary>The animations of a cut sheet as pictures: the reverse of <see cref="Build"/>.</summary>
    /// <param name="asset">A sheet with animations.</param>
    public static ImmutableArray<SheetClip> Read(AssetDescriptor asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(asset.SpriteSheet);
        var directions = (int)asset.SpriteSheet.Directions;
        return
        [
            .. asset.SpriteSheet.Animations.Select(clip =>
            {
                var count = clip.FramesPerDirection(asset.SpriteSheet.Directions);
                return new SheetClip(
                    clip.Name,
                    clip.Loop,
                    [
                        .. Enumerable
                            .Range(0, directions)
                            .Select(direction =>
                                (IReadOnlyList<AnimationFrame>)
                                    [
                                        .. clip
                                            .FrameIndices.Skip(direction * count)
                                            .Take(count)
                                            .Select(index => asset.Frames[index]),
                                    ]
                            ),
                    ],
                    clip.FrameTicks,
                    clip.Next,
                    clip.Marks
                );
            }),
        ];
    }

    /// <summary>Numbers the pictures of animations, each different picture once.</summary>
    /// <param name="clips">The animations, all with the same number of directions.</param>
    /// <param name="anchors">Where the hand and head are on the pictures.</param>
    /// <returns>The pictures and animations.</returns>
    public static SheetCut Build(IReadOnlyList<SheetClip> clips, ImmutableArray<SheetAnchor> anchors = default)
    {
        ArgumentNullException.ThrowIfNull(clips);
        var frames = new List<AnimationFrame>();
        var numbers = new Dictionary<AnimationFrame, int>();

        int Number(AnimationFrame frame)
        {
            if (!numbers.TryGetValue(frame, out var index))
            {
                numbers[frame] = index = frames.Count;
                frames.Add(frame);
            }

            return index;
        }

        // A follower that was deleted, and marks past the last step, go with it.
        var names = clips.Select(static clip => clip.Name).ToHashSet(StringComparer.Ordinal);
        var animations = clips
            .Select(clip => new SpriteSheetAnimation(
                clip.Name,
                [.. clip.Directions.SelectMany(static direction => direction).Select(Number)],
                clip.Loop,
                clip.FrameTicks,
                clip.Next is { } next && names.Contains(next) ? next : null,
                clip.Marks.IsDefault ? [] : [.. clip.Marks.Where(mark => mark.Step < clip.Directions[0].Count)]
            ))
            .ToImmutableArray();
        var directions = (SpriteSheetDirections)clips[0].Directions.Count;
        return new SheetCut([.. frames], new SpriteSheetDefinition(directions, animations, anchors));
    }

    // The row or column of the sheet for up, right, down and left, and whether it is flipped.
    private static (int Line, bool Mirrored)[] LinesInEngineOrder(string order)
    {
        (int Line, bool Mirrored) Side(char direction)
        {
            var line = order.IndexOf(direction, StringComparison.Ordinal);
            if (line >= 0)
            {
                return (line, false);
            }

            var other = direction switch
            {
                'L' => 'R',
                'R' => 'L',
                _ => ' ',
            };
            return (order.IndexOf(other, StringComparison.Ordinal), true);
        }

        (int Line, bool Mirrored)[] lines = [.. "URDL".Select(Side)];
        return
            order.Length is 3 or 4
            && order.Distinct().Count() == order.Length
            && !lines.Any(static side => side.Line < 0)
            ? lines
            : throw new ArgumentException(
                "A direction order names U, R, D and L once each; L or R may be left out.",
                nameof(order)
            );
    }
}
