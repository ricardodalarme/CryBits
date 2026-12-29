using System.Globalization;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Text;

namespace CryBits.Client.World;

/// <summary>Reads a text BMFont file, the kind Gum writes to its font cache, for world text.</summary>
public static class BitmapFont
{
    /// <summary>Reads the glyphs of a one-page font.</summary>
    /// <param name="text">The content of the <c>.fnt</c> file.</param>
    /// <param name="page">The asset identity of the glyph page.</param>
    /// <returns>The atlas, and the file name of its page image.</returns>
    /// <exception cref="FormatException">The file is not a one-page text BMFont.</exception>
    public static (FontAtlas Atlas, string PageFile) Parse(string text, AssetId page)
    {
        ArgumentNullException.ThrowIfNull(text);

        var glyphs = new List<RenderFontGlyph>();
        var lineHeight = 0;
        var ascent = 0;
        string? file = null;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields[0] == "common")
            {
                lineHeight = Number(fields, "lineHeight");
                ascent = Number(fields, "base");
            }
            else if (fields[0] == "page")
            {
                var start = line.IndexOf("file=\"", StringComparison.Ordinal) + 6;
                file = line[start..line.LastIndexOf('"', StringComparison.Ordinal)];
            }
            else if (fields[0] == "char")
            {
                glyphs.Add(
                    new RenderFontGlyph(
                        Number(fields, "id"),
                        page,
                        new RectF(
                            Number(fields, "x"),
                            Number(fields, "y"),
                            Number(fields, "width"),
                            Number(fields, "height")
                        ),
                        Number(fields, "xoffset"),
                        Number(fields, "yoffset"),
                        Number(fields, "xadvance")
                    )
                );
            }
        }

        return lineHeight > 0 && file is not null && glyphs.Count > 0
            ? (new FontAtlas(page, lineHeight, ascent, lineHeight - ascent, glyphs), file)
            : throw new FormatException("Not a text BMFont with one page.");
    }

    private static int Number(string[] fields, string name)
    {
        var field = Array.Find(fields, f => f.StartsWith(name + "=", StringComparison.Ordinal))
            ?? throw new FormatException($"The font line has no '{name}'.");
        return int.Parse(field.AsSpan(name.Length + 1), CultureInfo.InvariantCulture);
    }
}
