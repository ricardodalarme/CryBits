using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Rendering.Map;

/// <summary>The shapes of the minimap's marks, told apart without their colours.</summary>
internal static class MinimapGlyphs
{
    private const int Size = 7;

    /// <summary>How far a shape and its rim reach from its centre, in interface pixels.</summary>
    public const int Reach = Size + 2;

    private static readonly Rgba Outline = new(12, 14, 22, 240);

    // One string per row; '#' is a lit pixel.
    private static readonly string[] Enemy =
    [
        "##...##",
        ".##.##.",
        "..###..",
        "...#...",
        "..###..",
        ".##.##.",
        "##...##",
    ];
    private static readonly string[] Boss =
    [
        ".#####.",
        "#######",
        "#..#..#",
        "#######",
        "###.###",
        ".#####.",
        ".#.#.#.",
    ];
    private static readonly string[] Friendly =
    [
        ".......",
        "..###..",
        ".#####.",
        ".#####.",
        ".#####.",
        "..###..",
        ".......",
    ];
    private static readonly string[] Shop =
    [
        ".##.##.",
        "..###..",
        "..###..",
        ".#####.",
        "##...##",
        "#######",
        ".#####.",
    ];
    private static readonly string[] QuestOffer =
    [
        "..###..",
        "..###..",
        "..###..",
        "..###..",
        ".......",
        "..###..",
        "..###..",
    ];
    private static readonly string[] QuestReady =
    [
        ".#####.",
        "##...##",
        "....##.",
        "...##..",
        "...##..",
        ".......",
        "...##..",
    ];
    private static readonly string[] Death =
    [
        "..###..",
        "..###..",
        "#######",
        "#######",
        "..###..",
        "..###..",
        "..###..",
    ];
    private static readonly string[] Own =
    [
        "##.....",
        "#####..",
        "#######",
        "#####..",
        "##.....",
        "##.....",
        "##.....",
    ];
    private static readonly string[] Party =
    [
        "...#...",
        "..###..",
        ".##.##.",
        "##...##",
        ".##.##.",
        "..###..",
        "...#...",
    ];

    /// <summary>Draws a mark's shape centred on a pixel, in pixels of side unit with a dark rim.</summary>
    public static void Append(
        DrawListBuilder builder,
        MinimapMarkKind kind,
        float cx,
        float cy,
        int unit,
        int rim,
        int sort
    )
    {
        (var rows, var color) = kind switch
        {
            MinimapMarkKind.Enemy => (Enemy, new Rgba(240, 82, 70, 255)),
            MinimapMarkKind.Boss => (Boss, new Rgba(226, 100, 232, 255)),
            MinimapMarkKind.Shop => (Shop, new Rgba(255, 164, 62, 255)),
            MinimapMarkKind.QuestOffer => (QuestOffer, new Rgba(255, 238, 70, 255)),
            MinimapMarkKind.QuestReady => (QuestReady, new Rgba(255, 238, 70, 255)),
            MinimapMarkKind.Death => (Death, new Rgba(196, 196, 214, 255)),
            MinimapMarkKind.Own => (Own, new Rgba(255, 92, 164, 255)),
            MinimapMarkKind.Party => (Party, new Rgba(108, 232, 118, 255)),
            _ => (Friendly, new Rgba(244, 244, 236, 255)),
        };

        var left = cx - (Size * unit / 2);
        var top = cy - (Size * unit / 2);

        // The dark rim goes under the whole shape, then the shape on top.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    if (rows[y][x] != '#')
                    {
                        continue;
                    }

                    var length = 1;
                    while (x + length < Size && rows[y][x + length] == '#')
                    {
                        length++;
                    }

                    var grow = pass == 0 ? rim : 0;
                    builder.Add(
                        new DrawQuad(
                            new RectF(
                                left + (x * unit) - grow,
                                top + (y * unit) - grow,
                                (length * unit) + (grow * 2),
                                unit + (grow * 2)
                            ),
                            pass == 0 ? Outline : color,
                            SceneLayers.Overlays,
                            sort + pass
                        )
                    );
                    x += length;
                }
            }
        }
    }
}
