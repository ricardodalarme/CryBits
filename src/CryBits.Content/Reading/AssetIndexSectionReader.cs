using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Core.Ids;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the asset index of the compiler's assets section into an <see cref="AssetCatalog"/>.
/// </summary>
/// <remarks>
/// <para>
/// The runtime needs the asset descriptors — identity, kind, digest, dimensions, pivot, atlas page, and
/// animation frames — not the atlas pixels or the font glyph tables. The reader therefore parses the
/// complete section structure for bounds and canonical order but materializes descriptors only.
/// </para>
/// <para>
/// Skipping the payload region is safe because the bundle reader has already verified the section
/// digest, and the region is bounds-checked as a whole: every audio and atlas-page range must lie
/// inside it. Font glyph and kerning tables are walked so a truncated table is still detected.
/// </para>
/// </remarks>
internal static class AssetIndexSectionReader
{
    private const uint AssetsMagic = 0x53534143; // "CASS"
    private const int HeaderSize = 24;
    private const int AssetEntryMinimumSize = 88;
    private const int PageEntrySize = 52;
    private const int FontEntryMinimumSize = 20;
    private const int GlyphSize = 36;
    private const int KerningSize = 12;
    private const ushort FlagHasRect = 1;
    private const ushort FlagHasAudio = 2;
    private const ushort FlagHasSheet = 4;

    /// <summary>Decodes the asset index of the assets section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The decoded asset catalog.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical assets section.</exception>
    internal static AssetCatalog Read(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < HeaderSize)
        {
            throw new SectionDecodeException("The assets section is shorter than its header.", 0);
        }

        var reader = new SectionPayloadReader(payload);
        if (reader.ReadUInt32() != AssetsMagic)
        {
            throw new SectionDecodeException("The assets section magic is not recognized.", 0);
        }

        var version = reader.ReadUInt16();
        if (version != AssetSectionCodec.CurrentVersion)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant(
                    $"The assets section version {version} is not supported; this reader accepts version {AssetSectionCodec.CurrentVersion}."
                ),
                4
            );
        }

        _ = reader.ReadUInt16();
        var assetCount = reader.ReadUInt32();
        var pageCount = reader.ReadUInt32();
        var fontCount = reader.ReadUInt32();
        _ = reader.ReadUInt32();

        reader.EnsureCount(assetCount, AssetEntryMinimumSize);

        var descriptors = ImmutableArray.CreateBuilder<AssetDescriptor>(checked((int)assetCount));
        var audioRanges = new List<(int Offset, int Length)>();
        var previousId = default(AssetId?);

        for (var i = 0; i < assetCount; i++)
        {
            var id = new AssetId(reader.ReadGuid());
            if (id.IsEmpty)
            {
                throw new SectionDecodeException("An asset entry carries an empty identity.", reader.Offset);
            }

            if (previousId is { } prior && id.CompareTo(prior) <= 0)
            {
                throw new SectionDecodeException(
                    "The asset entries are duplicated or not in canonical identity order.",
                    reader.Offset
                );
            }

            previousId = id;

            var kind = (AssetKind)reader.ReadUInt16();
            if (!Enum.IsDefined(kind))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The asset kind value {(ushort)kind} is not defined."),
                    reader.Offset
                );
            }

            var flags = reader.ReadUInt16();
            if ((flags & ~(FlagHasRect | FlagHasAudio | FlagHasSheet)) != 0)
            {
                throw new SectionDecodeException("An asset entry carries an unknown flag.", reader.Offset);
            }

            var width = reader.ReadInt32();
            var height = reader.ReadInt32();
            var pivotX = reader.ReadInt32();
            var pivotY = reader.ReadInt32();
            var atlasPage = reader.ReadInt32();
            _ = reader.ReadInt32(); // entry rect x
            _ = reader.ReadInt32(); // entry rect y
            _ = reader.ReadInt32(); // entry rect width
            _ = reader.ReadInt32(); // entry rect height
            var hash = reader.ReadHash();

            var frameCount = reader.ReadUInt16();
            reader.EnsureCount(frameCount, 21);
            var frames = ImmutableArray.CreateBuilder<AnimationFrame>(frameCount);
            for (var frame = 0; frame < frameCount; frame++)
            {
                frames.Add(
                    new AnimationFrame(
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadByte() != 0
                    )
                );
            }

            if ((flags & FlagHasSheet) != 0 && kind != AssetKind.SpriteSheet)
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The asset kind '{kind}' cannot carry a sprite sheet definition."),
                    reader.Offset
                );
            }

            SpriteSheetDefinition? sheet = null;
            if ((flags & FlagHasSheet) != 0)
            {
                var directions = (SpriteSheetDirections)reader.ReadByte();
                _ = reader.ReadByte();
                if (!Enum.IsDefined(directions))
                {
                    throw new SectionDecodeException(
                        FormattableString.Invariant($"The sprite sheet direction count '{directions}' is not defined."),
                        reader.Offset
                    );
                }

                var animationCount = reader.ReadUInt16();
                reader.EnsureCount(animationCount, 10);
                var animations = ImmutableArray.CreateBuilder<SpriteSheetAnimation>(animationCount);
                for (var animation = 0; animation < animationCount; animation++)
                {
                    var name = reader.ReadString();
                    var loop = reader.ReadBool();
                    var frameTicksValue = reader.ReadInt32();
                    if (frameTicksValue < 0)
                    {
                        throw new SectionDecodeException("An animation frame duration is negative.", reader.Offset);
                    }

                    var sheetFrameCount = reader.ReadUInt16();
                    reader.EnsureCount(sheetFrameCount, 4);
                    var indices = new int[sheetFrameCount];
                    for (var index = 0; index < sheetFrameCount; index++)
                    {
                        indices[index] = reader.ReadInt32();
                    }

                    var next = reader.ReadString();
                    var markCount = reader.ReadUInt16();
                    reader.EnsureCount(markCount, 21);
                    var marks = new AnimationMark[markCount];
                    for (var mark = 0; mark < marks.Length; mark++)
                    {
                        marks[mark] = new AnimationMark(
                            reader.ReadInt32(),
                            (AnimationMarkKind)reader.ReadByte(),
                            reader.ReadGuid()
                        );
                    }

                    animations.Add(
                        new SpriteSheetAnimation(
                            name,
                            [.. indices],
                            loop,
                            frameTicksValue == 0 ? null : frameTicksValue,
                            next,
                            [.. marks]
                        )
                    );
                }

                var anchorCount = reader.ReadUInt16();
                reader.EnsureCount(anchorCount, 18);
                var anchors = new SheetAnchor[anchorCount];
                for (var anchor = 0; anchor < anchors.Length; anchor++)
                {
                    anchors[anchor] = new SheetAnchor(
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadBool(),
                        (AnchorPoint)reader.ReadByte(),
                        reader.ReadInt32(),
                        reader.ReadInt32()
                    );
                }

                sheet = new SpriteSheetDefinition(directions, animations.ToImmutable(), [.. anchors]);
            }

            if ((flags & FlagHasAudio) != 0)
            {
                _ = reader.ReadUInt32(); // sample rate
                _ = reader.ReadUInt16(); // channels
                _ = reader.ReadUInt16(); // bits per sample
                _ = reader.ReadUInt32(); // frame count
                _ = reader.ReadUInt32(); // duration
                _ = reader.ReadUInt32(); // loop start
                _ = reader.ReadUInt32(); // loop end
                var offset = reader.ReadUInt32();
                var length = reader.ReadUInt32();
                audioRanges.Add((checked((int)offset), checked((int)length)));
            }

            descriptors.Add(
                new AssetDescriptor(
                    id,
                    kind,
                    hash,
                    width,
                    height,
                    pivotX,
                    pivotY,
                    atlasPage,
                    frames.MoveToImmutable(),
                    sheet
                )
            );
        }

        reader.EnsureCount(pageCount, PageEntrySize);
        var pageRanges = new List<(int Offset, int Length, int BytesPerPixel)>(checked((int)pageCount));
        var previousPage = -1;
        for (var i = 0; i < pageCount; i++)
        {
            var index = reader.ReadUInt16();
            var format = reader.ReadByte();
            _ = reader.ReadByte();
            var width = reader.ReadUInt32();
            var height = reader.ReadUInt32();
            _ = reader.ReadHash();
            var offset = reader.ReadUInt32();
            var length = reader.ReadUInt32();

            if (index <= previousPage)
            {
                throw new SectionDecodeException(
                    "The atlas pages are duplicated or not in canonical index order.",
                    reader.Offset
                );
            }

            previousPage = index;

            if (format is not (1 or 2))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The atlas page format {format} is not defined."),
                    reader.Offset
                );
            }

            var expected = (long)width * height * (format == 1 ? 4 : 1);
            if (expected != length)
            {
                throw new SectionDecodeException(
                    "An atlas page pixel length does not match its dimensions.",
                    reader.Offset
                );
            }

            pageRanges.Add((checked((int)offset), checked((int)length), format));
        }

        reader.EnsureCount(fontCount, FontEntryMinimumSize);
        var fontSizes = new List<(int Glyphs, int Kerning)>();
        var previousFont = default(AssetId?);
        for (var i = 0; i < fontCount; i++)
        {
            var id = new AssetId(reader.ReadGuid());
            if (i > 0 && previousFont is { } prior && id.CompareTo(prior) <= 0)
            {
                throw new SectionDecodeException(
                    "The font entries are duplicated or not in canonical identity order.",
                    reader.Offset
                );
            }

            previousFont = id;
            var family = reader.ReadString();
            if (family.Length == 0)
            {
                throw new SectionDecodeException("A compiled font carries an empty family name.", reader.Offset);
            }

            var sizeCount = reader.ReadUInt16();
            reader.EnsureCount(sizeCount, 26);
            var sizes = new (int Glyphs, int Kerning)[sizeCount];
            for (var size = 0; size < sizeCount; size++)
            {
                _ = reader.ReadUInt16(); // pixel size
                _ = reader.ReadInt32(); // units per em
                _ = reader.ReadInt32(); // ascent
                _ = reader.ReadInt32(); // descent
                _ = reader.ReadInt32(); // line height
                var glyphCount = reader.ReadUInt32();
                var kerningCount = reader.ReadUInt32();
                sizes[size] = (checked((int)glyphCount), checked((int)kerningCount));
            }

            fontSizes.AddRange(sizes);
        }

        foreach (var (glyphs, kerning) in fontSizes)
        {
            reader.EnsureCount(glyphs, GlyphSize);
            reader.Skip(glyphs * GlyphSize);
            reader.EnsureCount(kerning, KerningSize);
            reader.Skip(kerning * KerningSize);
        }

        var payloadRegionLength = reader.Remaining;
        foreach (var (offset, length) in audioRanges)
        {
            EnsureRange(offset, length, payloadRegionLength, "audio");
        }

        foreach (var (offset, length, _) in pageRanges)
        {
            EnsureRange(offset, length, payloadRegionLength, "atlas page");
        }

        try
        {
            return new AssetCatalog(descriptors.MoveToImmutable());
        }
        catch (ArgumentException exception)
        {
            throw new SectionDecodeException(exception.Message, payload.Length);
        }
    }

    private static void EnsureRange(int offset, int length, int regionLength, string name)
    {
        if (offset < 0 || length < 0 || (long)offset + length > regionLength)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"An {name} payload range is outside the assets section."),
                0
            );
        }
    }
}
