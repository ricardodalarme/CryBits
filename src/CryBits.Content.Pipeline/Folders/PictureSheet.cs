using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Assets;
using SkiaSharp;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>A character sheet put together from single pictures.</summary>
/// <param name="Name">What to call the file.</param>
/// <param name="Png">The image.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
/// <param name="Cut">Its pictures and animations.</param>
/// <param name="Notes">What was made up for pictures that were not given.</param>
public sealed record PictureSheet(
    string Name,
    ImmutableArray<byte> Png,
    int Width,
    int Height,
    SheetCut Cut,
    IReadOnlyList<string> Notes
)
{
    private const int MaxSide = 4096;

    private static readonly string[] Directions = ["up", "right", "down", "left"];

    private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
    {
        ["idle"] = "idle",
        ["stand"] = "idle",
        ["walk"] = "walk",
        ["run"] = "run",
        ["attack"] = "attack",
        ["cast"] = "cast",
        ["hurt"] = "hurt",
        ["death"] = "death",
        ["die"] = "death",
        ["dead"] = "death",
    };

    private static readonly Dictionary<string, string> Sides = new(StringComparer.Ordinal)
    {
        ["up"] = "up",
        ["back"] = "up",
        ["right"] = "right",
        ["down"] = "down",
        ["front"] = "down",
        ["left"] = "left",
    };

    /// <summary>
    /// Makes one sheet of many pictures. A file name says the animation, the direction and the order,
    /// such as <c>hero_walk_down_2.png</c>; a name without a direction is for every direction.
    /// </summary>
    /// <param name="files">The image files.</param>
    /// <exception cref="ProjectFolderException">The pictures cannot make a sheet; the message says why.</exception>
    public static PictureSheet Build(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            throw new ProjectFolderException("Choose the pictures of one character.");
        }

        var names = files.Select(static file => Tokens(Path.GetFileNameWithoutExtension(file))).ToArray();
        // Words every name starts with are the character's name, unless they say what the pictures show.
        var shared = 0;
        while (
            files.Count > 1
            && names.All(name => name.Length > shared && name[shared] == names[0][shared])
            && !Words.ContainsKey(names[0][shared])
            && !Sides.ContainsKey(names[0][shared])
            && !int.TryParse(names[0][shared], out _)
        )
        {
            shared++;
        }

        var pictures = files
            .Select(
                (file, index) =>
                {
                    var words = names[index][shared..];
                    var side = words.LastOrDefault(Sides.ContainsKey);
                    var animation = words.LastOrDefault(Words.ContainsKey) is { } known
                        ? Words[known]
                        : words.FirstOrDefault(static word => !Sides.ContainsKey(word) && !int.TryParse(word, out _))
                            ?? "walk";
                    var number = words
                        .Reverse()
                        .Select(static word =>
                            int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1
                        )
                        .FirstOrDefault(static n => n >= 0);
                    return (File: file, Animation: animation, Side: side is null ? null : Sides[side], Number: number);
                }
            )
            .OrderBy(static picture => picture.Number)
            .ThenBy(static picture => picture.File, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Sizes come from the headers, so pictures too large to use are never unpacked.
        var (cellWidth, cellHeight) = (0, 0);
        foreach (var picture in pictures)
        {
            using var codec = SKCodec.Create(picture.File) ?? throw Unreadable(picture.File);
            (cellWidth, cellHeight) = (Math.Max(cellWidth, codec.Info.Width), Math.Max(cellHeight, codec.Info.Height));
        }

        var columns = (int)Math.Ceiling(Math.Sqrt(pictures.Length));
        var rows = (pictures.Length + columns - 1) / columns;
        var (width, height) = ((long)columns * cellWidth, (long)rows * cellHeight);
        if (width > MaxSide || height > MaxSide)
        {
            throw new ProjectFolderException(
                $"Together the pictures make a {width}x{height} sheet, larger than {MaxSide}x{MaxSide}. Use fewer or smaller pictures."
            );
        }

        var images = new List<SKBitmap>();
        try
        {
            foreach (var picture in pictures)
            {
                images.Add(SKBitmap.Decode(picture.File) ?? throw Unreadable(picture.File));
            }

            using var surface = SKSurface.Create(
                new SKImageInfo((int)width, (int)height, SKColorType.Rgba8888, SKAlphaType.Premul)
            );
            surface.Canvas.Clear(SKColors.Transparent);
            var frames = new AnimationFrame[images.Count];
            for (var index = 0; index < images.Count; index++)
            {
                var (x, y) = (index % columns * cellWidth, index / columns * cellHeight);
                var image = images[index];
                // Smaller pictures stand on the same ground, in the middle.
                surface.Canvas.DrawBitmap(image, x + ((cellWidth - image.Width) / 2), y + cellHeight - image.Height);
                frames[index] = new AnimationFrame(x, y, cellWidth, cellHeight, SheetPatterns.DefaultTicks);
            }

            using var shot = surface.Snapshot();
            using var data = shot.Encode(SKEncodedImageFormat.Png, 100);

            var notes = new List<string>();
            var sides = pictures.Any(static picture => picture.Side is not null) ? Directions : ["down"];
            var clips = pictures
                .Select(static picture => picture.Animation)
                .Distinct()
                .Select(animation =>
                    Clip(animation, sides, frames, [.. pictures.Select(static p => (p.Animation, p.Side))], notes)
                )
                .ToList();
            if (!clips.Exists(static clip => clip.Name == SpriteSheetDefinition.IdleAnimationName))
            {
                var from = clips.Find(static clip => clip.Name == "walk") ?? clips[0];
                clips.Insert(
                    0,
                    new SheetClip(
                        SpriteSheetDefinition.IdleAnimationName,
                        true,
                        [.. from.Directions.Select(static steps => (IReadOnlyList<AnimationFrame>)[steps[0]])]
                    )
                );
                notes.Add($"Standing uses the first picture of {from.Name}.");
            }

            var name =
                shared > 0 ? string.Join('-', names[0][..shared])
                : Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(files[0]))) is { Length: > 0 } folder ? folder
                : "character";
            return new PictureSheet(
                name,
                [.. data.ToArray()],
                (int)width,
                (int)height,
                SheetPatterns.Build(clips),
                notes
            );
        }
        finally
        {
            foreach (var image in images)
            {
                image.Dispose();
            }
        }
    }

    private static ProjectFolderException Unreadable(string file) =>
        new($"{Path.GetFileName(file)} is not an image that can be read.");

    private static SheetClip Clip(
        string animation,
        IReadOnlyList<string> sides,
        AnimationFrame[] frames,
        (string Animation, string? Side)[] pictures,
        List<string> notes
    )
    {
        List<AnimationFrame> Given(string side) =>
            [
                .. Enumerable
                    .Range(0, pictures.Length)
                    .Where(index => pictures[index].Animation == animation && (pictures[index].Side ?? side) == side)
                    .Select(index => frames[index]),
            ];

        var given = sides.ToDictionary(static side => side, Given);
        var directions = sides
            .Select(side =>
            {
                if (given[side].Count > 0)
                {
                    return given[side];
                }

                var other = side switch
                {
                    "left" => "right",
                    "right" => "left",
                    _ => null,
                };
                if (other is not null && given.GetValueOrDefault(other) is { Count: > 0 } mirror)
                {
                    notes.Add($"{animation} {side} is {other}, mirrored.");
                    return [.. mirror.Select(static frame => frame with { Mirrored = true })];
                }

                var (from, steps) = given
                    .OrderByDescending(static pair => pair.Key == "down")
                    .First(static pair => pair.Value.Count > 0);
                notes.Add($"{animation} {side} has no pictures and shows {from}.");
                return steps;
            })
            .ToArray();

        // Every direction needs the same number of steps: a shorter one holds its last picture.
        var count = directions.Max(static steps => steps.Count);
        if (directions.Any(steps => steps.Count != count))
        {
            notes.Add($"{animation} has more pictures in some directions; the others hold their last one.");
        }

        return new SheetClip(
            animation,
            animation is not ("attack" or "cast" or "hurt" or "death"),
            [
                .. directions.Select(steps =>
                    (IReadOnlyList<AnimationFrame>)[.. steps, .. Enumerable.Repeat(steps[^1], count - steps.Count)]
                ),
            ]
        );
    }

    // "Hero_walkDown-02" reads as hero, walk, down, 02.
    private static string[] Tokens(string name)
    {
        var words = new List<string>();
        var start = 0;
        for (var index = 0; index <= name.Length; index++)
        {
            var end = index == name.Length || !char.IsLetterOrDigit(name[index]);
            var turns =
                !end
                && index > start
                && (
                    char.IsDigit(name[index]) != char.IsDigit(name[index - 1])
                    || (char.IsUpper(name[index]) && char.IsLower(name[index - 1]))
                );
            if (end || turns)
            {
                if (index > start)
                {
                    words.Add(name[start..index].ToLowerInvariant());
                }

                start = end ? index + 1 : index;
            }
        }

        return [.. words];
    }
}
