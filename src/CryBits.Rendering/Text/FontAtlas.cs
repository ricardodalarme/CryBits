using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Core.Ids;

namespace CryBits.Rendering.Text;

/// <summary>
/// The baked glyphs of one font at one pixel size.
/// </summary>
/// <remarks>
/// <para>
/// A font atlas is produced by the content compiler and consumed by both backends. It is immutable and
/// integer-only: glyph metrics are whole pixels, so text lays out identically on MonoGame and Skia and
/// never depends on a platform text shaper at draw time.
/// </para>
/// <para>
/// A missing codepoint falls back to <c>?</c> when the atlas has one; otherwise the glyph is skipped
/// and contributes no advance. A host that wants a visible replacement character must include one in
/// the atlas.
/// </para>
/// </remarks>
public sealed class FontAtlas
{
    private readonly Dictionary<int, RenderFontGlyph> _byCodepoint;
    private readonly Dictionary<long, int> _kerning;

    /// <summary>Creates a font atlas.</summary>
    /// <param name="font">The font asset identity.</param>
    /// <param name="lineHeight">The line height in pixels; must be positive.</param>
    /// <param name="ascent">The ascent in pixels, measured from the line top to the baseline.</param>
    /// <param name="descent">The descent in pixels, measured from the baseline down.</param>
    /// <param name="glyphs">The glyphs; duplicate codepoints are rejected.</param>
    /// <param name="kerning">The kerning pairs, or <see langword="null"/> for none.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lineHeight"/> is not positive.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="glyphs"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Two glyphs share a codepoint, or a glyph is invalid.</exception>
    /// <remarks>
    /// Glyphs are stored in ascending codepoint order, so iteration is deterministic and a golden draw
    /// list can compare two builds of the same atlas.
    /// </remarks>
    public FontAtlas(
        AssetId font,
        int lineHeight,
        int ascent,
        int descent,
        IEnumerable<RenderFontGlyph> glyphs,
        IEnumerable<RenderFontKerning>? kerning = null
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lineHeight);
        ArgumentNullException.ThrowIfNull(glyphs);

        Font = font;
        LineHeight = lineHeight;
        Ascent = ascent;
        Descent = descent;

        var buffer = new List<RenderFontGlyph>(glyphs);
        buffer.Sort(static (left, right) => left.Codepoint.CompareTo(right.Codepoint));

        _byCodepoint = [with(buffer.Count)];
        foreach (var glyph in buffer)
        {
            if (glyph.Codepoint < 0)
            {
                throw new ArgumentException("A glyph codepoint cannot be negative.", nameof(glyphs));
            }

            if (!_byCodepoint.TryAdd(glyph.Codepoint, glyph))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The atlas repeats codepoint {glyph.Codepoint}."),
                    nameof(glyphs)
                );
            }
        }

        Glyphs = [.. buffer];

        _kerning = [];
        if (kerning is not null)
        {
            foreach (var pair in kerning)
            {
                _kerning[Key(pair.Left, pair.Right)] = pair.Adjustment;
            }
        }
    }

    /// <summary>The font asset identity the atlas was compiled from.</summary>
    public AssetId Font { get; }

    /// <summary>The line height in pixels.</summary>
    public int LineHeight { get; }

    /// <summary>The ascent in pixels, from the line top to the baseline.</summary>
    public int Ascent { get; }

    /// <summary>The descent in pixels, from the baseline down.</summary>
    public int Descent { get; }

    /// <summary>The glyphs in ascending codepoint order.</summary>
    public ImmutableArray<RenderFontGlyph> Glyphs { get; }

    /// <summary>An atlas with no glyphs, used when text cannot be resolved.</summary>
    public static FontAtlas Empty { get; } = new(AssetId.Empty, 1, 0, 0, []);

    /// <summary>Gets the glyph for a codepoint, with <c>?</c> as the fallback.</summary>
    /// <param name="codepoint">The Unicode codepoint.</param>
    /// <param name="glyph">The glyph, when the atlas can draw the codepoint.</param>
    /// <returns><see langword="true"/> when a glyph was found.</returns>
    public bool TryGetGlyph(int codepoint, [MaybeNullWhen(false)] out RenderFontGlyph glyph)
    {
        if (_byCodepoint.TryGetValue(codepoint, out glyph))
        {
            return true;
        }

        return _byCodepoint.TryGetValue('?', out glyph);
    }

    /// <summary>Gets the kerning adjustment between two adjacent codepoints.</summary>
    /// <param name="left">The left codepoint.</param>
    /// <param name="right">The right codepoint.</param>
    /// <returns>The signed adjustment in pixels, or zero when the pair is not kerned.</returns>
    public int GetKerning(int left, int right) =>
        _kerning.TryGetValue(Key(left, right), out var adjustment) ? adjustment : 0;

    /// <summary>Measures the advance width of one line.</summary>
    /// <param name="text">The line to measure.</param>
    /// <returns>The width in whole pixels.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public int Measure(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var width = 0;
        var previous = -1;
        foreach (var rune in text.EnumerateRunes())
        {
            if (!TryGetGlyph(rune.Value, out var glyph))
            {
                continue;
            }

            if (previous >= 0)
            {
                width += GetKerning(previous, rune.Value);
            }

            width += glyph.Advance;
            previous = rune.Value;
        }

        return width;
    }

    /// <summary>Builds the dictionary key of a kerning pair.</summary>
    /// <param name="left">The left codepoint.</param>
    /// <param name="right">The right codepoint.</param>
    /// <returns>The packed key.</returns>
    private static long Key(int left, int right) => ((long)left << 32) | (uint)right;
}
