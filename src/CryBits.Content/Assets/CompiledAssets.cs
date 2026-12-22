using CryBits.Content.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Compiler.Assets;

/// <summary>The pixel format of a compiled atlas page.</summary>
public enum AtlasPageFormat : byte
{
    /// <summary>Opaque or transparent RGBA, one byte per channel, unpremultiplied.</summary>
    Rgba8888 = 1,

    /// <summary>Grayscale coverage used by font glyph atlases, one byte per pixel.</summary>
    Alpha8 = 2,
}

/// <summary>A rectangle inside an atlas page, in pixels.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct TextureRect(int X, int Y, int Width, int Height)
{
    /// <summary>Returns <see langword="true"/> when two rectangles share at least one pixel.</summary>
    /// <param name="other">The rectangle to test against.</param>
    /// <returns><see langword="true"/> when the rectangles overlap.</returns>
    public bool Intersects(TextureRect other) =>
        X < other.X + other.Width
        && other.X < X + Width
        && Y < other.Y + other.Height
        && other.Y < Y + Height;
}

/// <summary>One packed atlas page.</summary>
/// <param name="Index">The page index, unique across every atlas in the bundle.</param>
/// <param name="Width">The page width in pixels.</param>
/// <param name="Height">The page height in pixels.</param>
/// <param name="Format">The pixel format of <paramref name="Pixels"/>.</param>
/// <param name="Hash">The SHA-256 digest of <paramref name="Pixels"/>.</param>
/// <param name="Pixels">The row-major pixel bytes.</param>
public sealed record AtlasPage(
    int Index,
    int Width,
    int Height,
    AtlasPageFormat Format,
    ContentHash Hash,
    ImmutableArray<byte> Pixels);

/// <summary>Normalized audio metadata.</summary>
/// <param name="SampleRate">The sample rate in hertz.</param>
/// <param name="Channels">The channel count, 1 or 2.</param>
/// <param name="BitsPerSample">The bit depth of the stored payload.</param>
/// <param name="FrameCount">The number of PCM frames per channel.</param>
/// <param name="DurationMs">The duration in whole milliseconds.</param>
/// <param name="LoopStart">The loop start frame, inclusive.</param>
/// <param name="LoopEnd">The loop end frame, exclusive.</param>
public readonly record struct AudioMetadata(
    int SampleRate,
    int Channels,
    int BitsPerSample,
    int FrameCount,
    long DurationMs,
    long LoopStart,
    long LoopEnd);

/// <summary>One glyph inside a font atlas.</summary>
/// <param name="Codepoint">The Unicode codepoint the glyph draws.</param>
/// <param name="GlyphId">The glyph index inside the source font.</param>
/// <param name="Page">The atlas page index.</param>
/// <param name="X">The left pixel coordinate inside the page.</param>
/// <param name="Y">The top pixel coordinate inside the page.</param>
/// <param name="Width">The bitmap width in pixels, or zero for a blank glyph.</param>
/// <param name="Height">The bitmap height in pixels, or zero for a blank glyph.</param>
/// <param name="Advance">The horizontal advance in whole pixels.</param>
/// <param name="BearingX">The horizontal offset from the pen origin to the bitmap's left edge.</param>
/// <param name="BearingY">The vertical offset from the baseline to the bitmap's top edge.</param>
public readonly record struct FontGlyph(
    int Codepoint,
    int GlyphId,
    int Page,
    int X,
    int Y,
    int Width,
    int Height,
    int Advance,
    int BearingX,
    int BearingY);

/// <summary>One kerning pair adjustment in whole pixels.</summary>
/// <param name="LeftCodepoint">The left codepoint.</param>
/// <param name="RightCodepoint">The right codepoint.</param>
/// <param name="Adjustment">The signed advance adjustment applied between the pair.</param>
public readonly record struct FontKerning(int LeftCodepoint, int RightCodepoint, int Adjustment);

/// <summary>Every glyph of one rasterized font size.</summary>
/// <param name="Size">The pixel size.</param>
/// <param name="UnitsPerEm">The source font units per em.</param>
/// <param name="Ascent">The ascent in whole pixels.</param>
/// <param name="Descent">The descent in whole pixels, positive downward.</param>
/// <param name="LineHeight">The line height in whole pixels.</param>
/// <param name="Glyphs">The glyphs in ascending codepoint order.</param>
/// <param name="Kerning">The kerning pairs in ascending codepoint pair order.</param>
public sealed record FontSize(
    int Size,
    int UnitsPerEm,
    int Ascent,
    int Descent,
    int LineHeight,
    ImmutableArray<FontGlyph> Glyphs,
    ImmutableArray<FontKerning> Kerning);

/// <summary>A font asset and every rasterized size it declares.</summary>
/// <param name="Font">The font asset identity.</param>
/// <param name="Family">The font family name reported by the font file.</param>
/// <param name="Sizes">The rasterized sizes in ascending order.</param>
public sealed record CompiledFont(
    AssetId Font,
    string Family,
    ImmutableArray<FontSize> Sizes);

/// <summary>One compiled asset: its descriptor plus any atlas, audio, or font detail.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Descriptor">The immutable descriptor stored in the content catalog.</param>
/// <param name="Rect">The atlas rectangle of a visual asset, or <see langword="null"/>.</param>
/// <param name="Audio">The normalized audio metadata, or <see langword="null"/>.</param>
/// <param name="Blob">
/// The audio payload bytes, normalized for WAV and passed through unchanged for OGG; empty for every
/// other asset kind.
/// </param>
public sealed record CompiledAsset(
    AssetId Id,
    AssetDescriptor Descriptor,
    TextureRect? Rect,
    AudioMetadata? Audio,
    ImmutableArray<byte> Blob);

/// <summary>The compiled assets section of a bundle.</summary>
/// <remarks>
/// Assets are sorted by identity, pages by index, and fonts by identity, so two compiles of the same
/// input produce the same section bytes. Audio payloads are stored in the asset entry's blob range;
/// page pixels are stored in the page table.
/// </remarks>
public sealed record AssetSection(
    ImmutableArray<CompiledAsset> Assets,
    ImmutableArray<AtlasPage> Pages,
    ImmutableArray<CompiledFont> Fonts)
{
    /// <summary>A section with no assets, pages, or fonts.</summary>
    public static AssetSection Empty { get; } = new([], [], []);

    /// <summary>Gets an asset by identity.</summary>
    /// <param name="id">The asset identity.</param>
    /// <returns>The compiled asset.</returns>
    /// <exception cref="KeyNotFoundException">No asset has the requested identity.</exception>
    public CompiledAsset Get(AssetId id)
    {
        foreach (var asset in Assets)
        {
            if (asset.Id == id)
            {
                return asset;
            }
        }

        throw new KeyNotFoundException(
            FormattableString.Invariant($"No compiled asset with id '{id.Value:D}' exists."));
    }

    /// <summary>Attempts to get an asset by identity.</summary>
    /// <param name="id">The asset identity.</param>
    /// <param name="asset">The compiled asset, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the identity exists.</returns>
    public bool TryGet(AssetId id, out CompiledAsset? asset)
    {
        foreach (var candidate in Assets)
        {
            if (candidate.Id == id)
            {
                asset = candidate;
                return true;
            }
        }

        asset = null;
        return false;
    }

    /// <summary>Gets a font by identity.</summary>
    /// <param name="id">The font asset identity.</param>
    /// <returns>The compiled font.</returns>
    /// <exception cref="KeyNotFoundException">No font has the requested identity.</exception>
    public CompiledFont GetFont(AssetId id)
    {
        foreach (var font in Fonts)
        {
            if (font.Font == id)
            {
                return font;
            }
        }

        throw new KeyNotFoundException(
            FormattableString.Invariant($"No compiled font with id '{id.Value:D}' exists."));
    }
}
