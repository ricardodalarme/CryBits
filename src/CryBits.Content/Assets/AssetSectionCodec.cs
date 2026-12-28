using System.Collections.Immutable;
using CryBits.Content.Serialization;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Assets;

/// <summary>
/// Encodes and decodes the canonical assets section of a content bundle.
/// </summary>
/// <remarks>
/// <para>
/// The section is a compiler-owned binary container: a fixed header, one entry per asset in identity
/// order, the atlas page table, the font glyph and kerning tables, and a payload region that holds the
/// audio blobs followed by the page pixels. Every integer is little-endian, identities use canonical
/// RFC 9562 byte order, and strings are length-prefixed UTF-8. No source path, timestamp, or
/// culture-specific value is stored.
/// </para>
/// <para>
/// Atlas pages carry raw pixels rather than an encoded image format, because image encoders may embed
/// metadata or change across versions. Raw pixels make the page bytes a pure function of the
/// rasterization, which is what the determinism contract requires.
/// </para>
/// <para>
/// Reading is bounds-checked: a truncated or malformed section returns a failure from
/// <see cref="TryRead"/> rather than throwing.
/// </para>
/// <para>
/// Version 2 adds the optional sprite sheet animation block marked by
/// <see cref="AssetFlagsHasSheet"/>. The bundle container format stays version 1 because its
/// envelope did not change, while the content model shape changed and carries schema version 2;
/// older readers reject the new schema identity and the section version instead of guessing at the
/// added block.
/// </para>
/// </remarks>
public static class AssetSectionCodec
{
    /// <summary>The assets section format version this implementation writes.</summary>
    /// <remarks>
    /// Version 2 adds the optional sprite sheet definition block. Version 1 readers reject it as an
    /// unsupported section version rather than reading the flag as an unknown entry flag.
    /// </remarks>
    public const ushort CurrentVersion = 2;

    /// <summary>The fixed width of a texture atlas page in pixels.</summary>
    public const int TexturePageWidth = 1024;

    /// <summary>The fixed height of a texture atlas page in pixels.</summary>
    public const int TexturePageHeight = 1024;

    /// <summary>The fixed width of a font glyph atlas page in pixels.</summary>
    public const int FontPageWidth = 512;

    /// <summary>The fixed height of a font glyph atlas page in pixels.</summary>
    public const int FontPageHeight = 512;

    private const uint Magic = 0x53534143; // "CASS" on disk, little-endian.
    private const int HeaderSize = 24;
    private const int AssetFlagsHasRect = 1;
    private const int AssetFlagsHasAudio = 2;
    private const int AssetFlagsHasSheet = 4;

    /// <summary>Serializes an assets section.</summary>
    /// <param name="section">The section to serialize.</param>
    /// <returns>The canonical payload.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="section"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The section repeats an identity or page index, or an asset and its audio metadata disagree.
    /// </exception>
    public static byte[] Write(AssetSection section)
    {
        ArgumentNullException.ThrowIfNull(section);

        var assets = section.Assets;
        var pages = section.Pages;
        var fonts = section.Fonts;

        var audioOffsets = new int[assets.Length];
        var audioLength = 0;
        for (var i = 0; i < assets.Length; i++)
        {
            var asset = assets[i];
            if (i > 0 && assets[i - 1].Id.CompareTo(asset.Id) >= 0)
            {
                throw new InvalidOperationException("The assets section must be sorted by ascending identity.");
            }

            if (asset.Audio is { } metadata)
            {
                if (asset.Blob.IsDefaultOrEmpty)
                {
                    throw new InvalidOperationException(
                        FormattableString.Invariant($"The audio asset '{asset.Id.Value:D}' has no payload.")
                    );
                }

                audioOffsets[i] = audioLength;
                audioLength += asset.Blob.Length;
                _ = metadata;
            }
            else if (!asset.Blob.IsDefaultOrEmpty)
            {
                throw new InvalidOperationException(
                    FormattableString.Invariant($"The non-audio asset '{asset.Id.Value:D}' carries a payload.")
                );
            }
        }

        var pageOffsets = new int[pages.Length];
        var pixelLength = audioLength;
        for (var i = 0; i < pages.Length; i++)
        {
            if (i > 0 && pages[i - 1].Index >= pages[i].Index)
            {
                throw new InvalidOperationException("The atlas pages must be sorted by ascending index.");
            }

            pageOffsets[i] = pixelLength;
            pixelLength += pages[i].Pixels.Length;
        }

        for (var i = 0; i < fonts.Length; i++)
        {
            if (i > 0 && fonts[i - 1].Font.CompareTo(fonts[i].Font) >= 0)
            {
                throw new InvalidOperationException("The fonts must be sorted by ascending identity.");
            }
        }

        var writer = new SectionWriter(HeaderSize + (assets.Length * 128) + (pages.Length * 64) + pixelLength);
        writer.WriteUInt32(Magic);
        writer.WriteUInt16(CurrentVersion);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)assets.Length));
        writer.WriteUInt32(checked((uint)pages.Length));
        writer.WriteUInt32(checked((uint)fonts.Length));
        writer.WriteUInt32(0);

        for (var i = 0; i < assets.Length; i++)
        {
            var asset = assets[i];
            var descriptor = asset.Descriptor;
            var flags =
                (asset.Rect is not null ? AssetFlagsHasRect : 0)
                | (asset.Audio is not null ? AssetFlagsHasAudio : 0)
                | (descriptor.SpriteSheet is not null ? AssetFlagsHasSheet : 0);

            writer.WriteGuid(asset.Id.Value);
            writer.WriteUInt16((ushort)descriptor.Kind);
            writer.WriteUInt16(checked((ushort)flags));
            writer.WriteInt32(descriptor.Width);
            writer.WriteInt32(descriptor.Height);
            writer.WriteInt32(descriptor.PivotX);
            writer.WriteInt32(descriptor.PivotY);
            writer.WriteInt32(descriptor.AtlasPage);
            var rect = asset.Rect ?? default;
            writer.WriteInt32(rect.X);
            writer.WriteInt32(rect.Y);
            writer.WriteInt32(rect.Width);
            writer.WriteInt32(rect.Height);
            writer.WriteHash(descriptor.ContentHash);

            writer.WriteUInt16(checked((ushort)descriptor.Frames.Length));
            foreach (var frame in descriptor.Frames)
            {
                writer.WriteInt32(frame.X);
                writer.WriteInt32(frame.Y);
                writer.WriteInt32(frame.Width);
                writer.WriteInt32(frame.Height);
                writer.WriteInt32(frame.DurationTicks);
                writer.WriteByte(frame.Mirrored ? (byte)1 : (byte)0);
            }

            if (descriptor.SpriteSheet is { } sheet)
            {
                writer.WriteByte((byte)sheet.Directions);
                writer.WriteByte(0);
                writer.WriteUInt16(checked((ushort)sheet.Animations.Length));
                foreach (var animation in sheet.Animations)
                {
                    writer.WriteString(animation.Name);
                    writer.WriteBool(animation.Loop);
                    writer.WriteInt32(animation.FrameTicks ?? 0);
                    writer.WriteUInt16(checked((ushort)animation.FrameIndices.Length));
                    foreach (var index in animation.FrameIndices)
                    {
                        writer.WriteInt32(index);
                    }

                    writer.WriteString(animation.Next ?? string.Empty);
                    writer.WriteUInt16(checked((ushort)animation.Marks.Length));
                    foreach (var mark in animation.Marks)
                    {
                        writer.WriteInt32(mark.Step);
                        writer.WriteByte((byte)mark.Kind);
                        writer.WriteGuid(mark.Reference);
                    }
                }

                writer.WriteUInt16(checked((ushort)sheet.Anchors.Length));
                foreach (var anchor in sheet.Anchors)
                {
                    writer.WriteInt32(anchor.PictureX);
                    writer.WriteInt32(anchor.PictureY);
                    writer.WriteBool(anchor.Mirrored);
                    writer.WriteByte((byte)anchor.Point);
                    writer.WriteInt32(anchor.X);
                    writer.WriteInt32(anchor.Y);
                }
            }

            if (asset.Audio is { } audio)
            {
                writer.WriteUInt32(checked((uint)audio.SampleRate));
                writer.WriteUInt16(checked((ushort)audio.Channels));
                writer.WriteUInt16(checked((ushort)audio.BitsPerSample));
                writer.WriteUInt32(checked((uint)audio.FrameCount));
                writer.WriteUInt32(checked((uint)audio.DurationMs));
                writer.WriteUInt32(checked((uint)audio.LoopStart));
                writer.WriteUInt32(checked((uint)audio.LoopEnd));
                writer.WriteUInt32(checked((uint)audioOffsets[i]));
                writer.WriteUInt32(checked((uint)asset.Blob.Length));
            }
        }

        for (var i = 0; i < pages.Length; i++)
        {
            var page = pages[i];
            writer.WriteUInt16(checked((ushort)page.Index));
            writer.WriteByte((byte)page.Format);
            writer.WriteByte(0);
            writer.WriteUInt32(checked((uint)page.Width));
            writer.WriteUInt32(checked((uint)page.Height));
            writer.WriteHash(page.Hash);
            writer.WriteUInt32(checked((uint)pageOffsets[i]));
            writer.WriteUInt32(checked((uint)page.Pixels.Length));
        }

        foreach (var font in fonts)
        {
            writer.WriteGuid(font.Font.Value);
            writer.WriteString(font.Family);
            writer.WriteUInt16(checked((ushort)font.Sizes.Length));
            foreach (var size in font.Sizes)
            {
                writer.WriteUInt16(checked((ushort)size.Size));
                writer.WriteInt32(size.UnitsPerEm);
                writer.WriteInt32(size.Ascent);
                writer.WriteInt32(size.Descent);
                writer.WriteInt32(size.LineHeight);
                writer.WriteUInt32(checked((uint)size.Glyphs.Length));
                writer.WriteUInt32(checked((uint)size.Kerning.Length));
            }

            foreach (var size in font.Sizes)
            {
                foreach (var glyph in size.Glyphs)
                {
                    writer.WriteUInt32(checked((uint)glyph.Codepoint));
                    writer.WriteUInt16(checked((ushort)glyph.GlyphId));
                    writer.WriteUInt16(checked((ushort)glyph.Page));
                    writer.WriteInt32(glyph.X);
                    writer.WriteInt32(glyph.Y);
                    writer.WriteInt32(glyph.Width);
                    writer.WriteInt32(glyph.Height);
                    writer.WriteInt32(glyph.Advance);
                    writer.WriteInt32(glyph.BearingX);
                    writer.WriteInt32(glyph.BearingY);
                }

                foreach (var pair in size.Kerning)
                {
                    writer.WriteUInt32(checked((uint)pair.LeftCodepoint));
                    writer.WriteUInt32(checked((uint)pair.RightCodepoint));
                    writer.WriteInt32(pair.Adjustment);
                }
            }
        }

        for (var i = 0; i < assets.Length; i++)
        {
            if (!assets[i].Blob.IsDefaultOrEmpty)
            {
                writer.WriteBytes(assets[i].Blob.AsSpan());
            }
        }

        foreach (var page in pages)
        {
            writer.WriteBytes(page.Pixels.AsSpan());
        }

        return writer.ToArray();
    }

    /// <summary>Deserializes an assets section.</summary>
    /// <param name="payload">The section payload.</param>
    /// <returns>The decoded section.</returns>
    /// <exception cref="InvalidDataException">The payload is not a supported canonical assets section.</exception>
    public static AssetSection Read(ReadOnlySpan<byte> payload)
    {
        if (!TryRead(payload, out var section, out var error))
        {
            throw new InvalidDataException(error);
        }

        return section;
    }

    /// <summary>Attempts to deserialize an assets section.</summary>
    /// <param name="payload">The section payload.</param>
    /// <param name="section">The decoded section when successful.</param>
    /// <param name="error">The failure description when unsuccessful.</param>
    /// <returns><see langword="true"/> when the payload decoded.</returns>
    public static bool TryRead(ReadOnlySpan<byte> payload, out AssetSection section, out string? error)
    {
        try
        {
            section = ReadCore(payload);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            section = AssetSection.Empty;
            error = exception.Message;
            return false;
        }
    }

    private static AssetSection ReadCore(ReadOnlySpan<byte> payload)
    {
        var reader = new SectionReader(payload);
        if (payload.Length < HeaderSize)
        {
            throw new InvalidDataException("The assets section is shorter than its header.");
        }

        if (reader.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("The assets section magic is not CASS.");
        }

        var version = reader.ReadUInt16();
        if (version != CurrentVersion)
        {
            throw new InvalidDataException(
                FormattableString.Invariant($"The assets section version {version} is not supported.")
            );
        }

        _ = reader.ReadUInt16();
        var assetCount = checked((int)reader.ReadUInt32());
        var pageCount = checked((int)reader.ReadUInt32());
        var fontCount = checked((int)reader.ReadUInt32());
        _ = reader.ReadUInt32();

        var assets = new AssetRecord[assetCount];
        for (var i = 0; i < assetCount; i++)
        {
            var id = new AssetId(reader.ReadGuid());
            var kind = (AssetKind)reader.ReadUInt16();
            var flags = reader.ReadUInt16();
            var width = reader.ReadInt32();
            var height = reader.ReadInt32();
            var pivotX = reader.ReadInt32();
            var pivotY = reader.ReadInt32();
            var atlasPage = reader.ReadInt32();
            var rect = new TextureRect(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            var hash = reader.ReadHash();
            var frameCount = reader.ReadUInt16();
            var frames = new AnimationFrame[frameCount];
            for (var frame = 0; frame < frameCount; frame++)
            {
                frames[frame] = new AnimationFrame(
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadByte() != 0
                );
            }

            if (!Enum.IsDefined(kind))
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"The asset kind value {(ushort)kind} is not defined.")
                );
            }

            if ((flags & AssetFlagsHasSheet) != 0 && kind != AssetKind.SpriteSheet)
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"The asset kind '{kind}' cannot carry a sprite sheet definition.")
                );
            }

            SpriteSheetDefinition? sheet = null;
            if ((flags & AssetFlagsHasSheet) != 0)
            {
                var directions = (SpriteSheetDirections)reader.ReadByte();
                _ = reader.ReadByte();
                if (!Enum.IsDefined(directions))
                {
                    throw new InvalidDataException(
                        FormattableString.Invariant($"The sprite sheet direction count '{directions}' is not defined.")
                    );
                }

                var animationCount = reader.ReadUInt16();
                var animations = ImmutableArray.CreateBuilder<SpriteSheetAnimation>(animationCount);
                for (var animation = 0; animation < animationCount; animation++)
                {
                    var name = reader.ReadString();
                    var loop = reader.ReadBool();
                    var frameTicksValue = reader.ReadInt32();
                    int? frameTicks = frameTicksValue switch
                    {
                        0 => null,
                        < 0 => throw new InvalidDataException("An animation frame duration is negative."),
                        _ => frameTicksValue,
                    };
                    var sheetFrameCount = reader.ReadUInt16();
                    var indices = new int[sheetFrameCount];
                    for (var index = 0; index < sheetFrameCount; index++)
                    {
                        indices[index] = reader.ReadInt32();
                    }

                    var next = reader.ReadString();
                    var marks = new AnimationMark[reader.ReadUInt16()];
                    for (var mark = 0; mark < marks.Length; mark++)
                    {
                        marks[mark] = new AnimationMark(
                            reader.ReadInt32(),
                            (AnimationMarkKind)reader.ReadByte(),
                            reader.ReadGuid()
                        );
                    }

                    animations.Add(new SpriteSheetAnimation(name, [.. indices], loop, frameTicks, next, [.. marks]));
                }

                var anchors = new SheetAnchor[reader.ReadUInt16()];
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

            AudioMetadata? audio = null;
            int? audioOffset = null;
            int? audioLength = null;
            if ((flags & AssetFlagsHasAudio) != 0)
            {
                audio = new AudioMetadata(
                    checked((int)reader.ReadUInt32()),
                    reader.ReadUInt16(),
                    reader.ReadUInt16(),
                    checked((int)reader.ReadUInt32()),
                    reader.ReadUInt32(),
                    reader.ReadUInt32(),
                    reader.ReadUInt32()
                );
                audioOffset = checked((int)reader.ReadUInt32());
                audioLength = checked((int)reader.ReadUInt32());
            }

            if ((flags & ~(AssetFlagsHasRect | AssetFlagsHasAudio | AssetFlagsHasSheet)) != 0)
            {
                throw new InvalidDataException("An asset entry carries an unknown flag.");
            }

            assets[i] = new AssetRecord(
                id,
                kind,
                hash,
                width,
                height,
                pivotX,
                pivotY,
                atlasPage,
                (flags & AssetFlagsHasRect) != 0 ? rect : null,
                frames,
                audio,
                sheet
            )
            {
                AudioBlobOffset = audioOffset,
                AudioBlobLength = audioLength,
            };
        }

        var pages = new PageRecord[pageCount];
        for (var i = 0; i < pageCount; i++)
        {
            var index = reader.ReadUInt16();
            var format = (AtlasPageFormat)reader.ReadByte();
            _ = reader.ReadByte();
            var width = checked((int)reader.ReadUInt32());
            var height = checked((int)reader.ReadUInt32());
            var hash = reader.ReadHash();
            var dataOffset = checked((int)reader.ReadUInt32());
            var dataLength = checked((int)reader.ReadUInt32());
            pages[i] = new PageRecord(index, format, width, height, hash, dataOffset, dataLength);
        }

        var fonts = new FontRecord[fontCount];
        for (var i = 0; i < fontCount; i++)
        {
            var id = new AssetId(reader.ReadGuid());
            var family = reader.ReadString();
            var sizeCount = reader.ReadUInt16();
            var sizes = new FontSizeRecord[sizeCount];
            for (var size = 0; size < sizeCount; size++)
            {
                sizes[size] = new FontSizeRecord(
                    reader.ReadUInt16(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    reader.ReadInt32(),
                    checked((int)reader.ReadUInt32()),
                    checked((int)reader.ReadUInt32())
                );
            }

            for (var size = 0; size < sizes.Length; size++)
            {
                var record = sizes[size];
                var glyphs = new FontGlyph[record.GlyphCount];
                for (var glyph = 0; glyph < glyphs.Length; glyph++)
                {
                    glyphs[glyph] = new FontGlyph(
                        checked((int)reader.ReadUInt32()),
                        reader.ReadUInt16(),
                        reader.ReadUInt16(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32()
                    );
                }

                var kerning = new FontKerning[record.KerningCount];
                for (var pair = 0; pair < kerning.Length; pair++)
                {
                    kerning[pair] = new FontKerning(
                        checked((int)reader.ReadUInt32()),
                        checked((int)reader.ReadUInt32()),
                        reader.ReadInt32()
                    );
                }

                sizes[size] = record with
                {
                    Glyphs = ImmutableArray.Create(glyphs),
                    Kerning = ImmutableArray.Create(kerning),
                };
            }

            fonts[i] = new FontRecord(id, family, sizes);
        }

        var payloadStart = reader.Offset;
        var payloadRegion = payload[payloadStart..];

        var decodedAssets = ImmutableArray.CreateBuilder<CompiledAsset>(assetCount);
        for (var i = 0; i < assetCount; i++)
        {
            var record = assets[i];
            if (i > 0 && assets[i - 1].Id.CompareTo(record.Id) >= 0)
            {
                throw new InvalidDataException("The assets section is not sorted by ascending identity.");
            }

            var descriptor = new AssetDescriptor(
                record.Id,
                record.Kind,
                record.Hash,
                record.Width,
                record.Height,
                record.PivotX,
                record.PivotY,
                record.AtlasPage,
                ImmutableArray.Create(record.Frames),
                record.SpriteSheet
            );

            ImmutableArray<byte> blob = [];
            if (record.Audio is not null)
            {
                if (record.AudioBlobOffset is not { } offset || record.AudioBlobLength is not { } length)
                {
                    throw new InvalidDataException("An audio asset has no payload range.");
                }

                if ((long)offset + length > payloadRegion.Length)
                {
                    throw new InvalidDataException("An audio payload range is outside the assets section.");
                }

                blob = ImmutableArray.Create(payloadRegion.Slice(offset, length).ToArray());
            }

            decodedAssets.Add(new CompiledAsset(record.Id, descriptor, record.Rect, record.Audio, blob));
        }

        var decodedPages = ImmutableArray.CreateBuilder<AtlasPage>(pageCount);
        for (var i = 0; i < pageCount; i++)
        {
            var page = pages[i];
            if (i > 0 && pages[i - 1].Index >= page.Index)
            {
                throw new InvalidDataException("The atlas pages are not sorted by ascending index.");
            }

            if (
                page.DataOffset < 0
                || page.DataLength < 0
                || (long)page.DataOffset + page.DataLength > payloadRegion.Length
            )
            {
                throw new InvalidDataException("An atlas page payload range is outside the assets section.");
            }

            var pixels = ImmutableArray.Create(payloadRegion.Slice(page.DataOffset, page.DataLength).ToArray());
            var computed = ContentHash.From(pixels.AsSpan());
            if (computed != page.Hash)
            {
                throw new InvalidDataException("An atlas page hash does not match its pixels.");
            }

            var expected = (long)page.Width * page.Height;
            var bytesPerPixel = page.Format == AtlasPageFormat.Rgba8888 ? 4 : 1;
            if (expected * bytesPerPixel != pixels.Length)
            {
                throw new InvalidDataException("An atlas page pixel length does not match its dimensions.");
            }

            decodedPages.Add(new AtlasPage(page.Index, page.Width, page.Height, page.Format, page.Hash, pixels));
        }

        var decodedFonts = ImmutableArray.CreateBuilder<CompiledFont>(fontCount);
        for (var i = 0; i < fontCount; i++)
        {
            var font = fonts[i];
            if (i > 0 && fonts[i - 1].Id.CompareTo(font.Id) >= 0)
            {
                throw new InvalidDataException("The fonts are not sorted by ascending identity.");
            }

            var sizes = ImmutableArray.CreateBuilder<FontSize>(font.Sizes.Length);
            foreach (var size in font.Sizes)
            {
                sizes.Add(
                    new FontSize(
                        size.Size,
                        size.UnitsPerEm,
                        size.Ascent,
                        size.Descent,
                        size.LineHeight,
                        size.Glyphs,
                        size.Kerning
                    )
                );
            }

            decodedFonts.Add(new CompiledFont(font.Id, font.Family, sizes.ToImmutable()));
        }

        return new AssetSection(decodedAssets.ToImmutable(), decodedPages.ToImmutable(), decodedFonts.ToImmutable());
    }

    private sealed record AssetRecord(
        AssetId Id,
        AssetKind Kind,
        ContentHash Hash,
        int Width,
        int Height,
        int PivotX,
        int PivotY,
        int AtlasPage,
        TextureRect? Rect,
        AnimationFrame[] Frames,
        AudioMetadata? Audio,
        SpriteSheetDefinition? SpriteSheet
    )
    {
        internal int? AudioBlobOffset { get; init; }

        internal int? AudioBlobLength { get; init; }
    }

    private readonly record struct PageRecord(
        int Index,
        AtlasPageFormat Format,
        int Width,
        int Height,
        ContentHash Hash,
        int DataOffset,
        int DataLength
    );

    private readonly record struct FontSizeRecord(
        int Size,
        int UnitsPerEm,
        int Ascent,
        int Descent,
        int LineHeight,
        int GlyphCount,
        int KerningCount
    )
    {
        internal ImmutableArray<FontGlyph> Glyphs { get; init; }

        internal ImmutableArray<FontKerning> Kerning { get; init; }
    }

    private readonly record struct FontRecord(AssetId Id, string Family, FontSizeRecord[] Sizes);
}
