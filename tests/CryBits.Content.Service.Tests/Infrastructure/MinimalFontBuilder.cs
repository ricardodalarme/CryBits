using System.Buffers.Binary;
using System.Text;

namespace CryBits.Content.Service.Tests.Infrastructure;

/// <summary>
/// Builds a tiny, fully deterministic TrueType font for the compiler tests.
/// </summary>
/// <remarks>
/// <para>
/// The tests must not depend on a host font: CI machines do not share a font set, and a host font is
/// neither deterministic nor licensed for the repository. This builder writes a minimal but valid
/// TrueType file with a <c>.notdef</c>, <c>A</c>, <c>B</c>, space, and <c>é</c> glyph, so the pipeline
/// can be tested for ASCII and non-ASCII coverage without checking a binary font into the tree.
/// </para>
/// <para>
/// Every table checksum and the <c>head.checkSumAdjustment</c> are computed, so FreeType/Skia accepts
/// the file. The output is a pure function of this code: same table bytes, same file bytes.
/// </para>
/// </remarks>
internal static class MinimalFontBuilder
{
    /// <summary>Creates the font bytes.</summary>
    /// <returns>The complete TrueType file.</returns>
    public static byte[] Create()
    {
        const int unitsPerEm = 1000;

        // Glyph order must match ascending codepoint order: the cmap maps sorted codepoint i to
        // glyph id i + 1.
        var glyphs = new List<(int Codepoint, int Advance, int[] X, int[] Y)>
        {
            (0x20, 300, [], []),
        };

        for (var codepoint = 0x21; codepoint <= 0x7E; codepoint++)
        {
            glyphs.Add((codepoint, 600, [100, 500, 500, 100], [0, 0, 600, 600]));
        }

        glyphs.Add((0xE9, 600, [100, 500, 500, 100], [0, 0, 600, 600]));

        var glyphData = new List<byte>();
        // loca holds numGlyphs + 1 offsets. Both .notdef and the space glyph are empty, so the
        // first two offsets are zero.
        var locations = new List<ushort> { 0, 0 };

        foreach (var glyph in glyphs)
        {
            if (glyph.X.Length == 0)
            {
                locations.Add((ushort)(glyphData.Count / 2));
                continue;
            }

            var start = glyphData.Count;
            WriteInt16(glyphData, 1);
            WriteInt16(glyphData, (short)glyph.X.Min());
            WriteInt16(glyphData, (short)glyph.Y.Min());
            WriteInt16(glyphData, (short)glyph.X.Max());
            WriteInt16(glyphData, (short)glyph.Y.Max());
            WriteUInt16(glyphData, (ushort)(glyph.X.Length - 1));
            WriteUInt16(glyphData, 0);
            foreach (var _ in glyph.X)
            {
                glyphData.Add(0x01);
            }

            var previous = 0;
            foreach (var x in glyph.X)
            {
                WriteInt16(glyphData, (short)(x - previous));
                previous = x;
            }

            previous = 0;
            foreach (var y in glyph.Y)
            {
                WriteInt16(glyphData, (short)(y - previous));
                previous = y;
            }

            if ((glyphData.Count - start) % 2 != 0)
            {
                glyphData.Add(0);
            }

            locations.Add((ushort)(glyphData.Count / 2));
        }

        var loca = new byte[locations.Count * 2];
        for (var i = 0; i < locations.Count; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(i * 2), locations[i]);
        }

        var hmtx = new List<byte>();
        WriteUInt16(hmtx, 600);
        WriteInt16(hmtx, 0);
        foreach (var glyph in glyphs)
        {
            WriteUInt16(hmtx, (ushort)glyph.Advance);
            WriteInt16(hmtx, 0);
        }

        var codepoints = glyphs.Select(static glyph => glyph.Codepoint).Order().ToArray();
        var cmap = BuildCmap(codepoints);
        var kern = BuildKern(codepoints);
        var name = BuildName();

        var head = new byte[54];
        BinaryPrimitives.WriteInt32BigEndian(head, 0x00010000);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(8), 0);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), 0x5F0F3CF5);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(16), 3);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18), unitsPerEm);
        BinaryPrimitives.WriteInt64BigEndian(head.AsSpan(20), 0);
        BinaryPrimitives.WriteInt64BigEndian(head.AsSpan(28), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(36), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(38), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40), 900);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42), 700);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(44), 0);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(46), 8);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(48), 2);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 0);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(52), 0);

        var hhea = new byte[36];
        BinaryPrimitives.WriteInt32BigEndian(hhea, 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4), 800);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6), -200);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(8), 0);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(10), 600);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(12), 0);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(14), 0);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(16), 900);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(18), 1);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(20), 0);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(22), 0);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(24), 0);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)(glyphs.Count + 1));

        var maxp = new byte[32];
        BinaryPrimitives.WriteInt32BigEndian(maxp, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), (ushort)(glyphs.Count + 1));
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(6), 4);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(14), 2);

        var post = new byte[32];
        BinaryPrimitives.WriteInt32BigEndian(post, 0x00030000);
        BinaryPrimitives.WriteInt16BigEndian(post.AsSpan(8), -100);
        BinaryPrimitives.WriteInt16BigEndian(post.AsSpan(10), 50);

        var os2 = new byte[96];
        BinaryPrimitives.WriteUInt16BigEndian(os2, 4);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(2), 600);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(4), 400);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(6), 5);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(10), 650);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(12), 600);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(16), 75);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(18), 650);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(20), 600);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(24), 350);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(26), 50);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(28), 250);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(32), 50);
        Encoding.ASCII.GetBytes("CBTX").CopyTo(os2, 58);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(62), 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(64), 0x20);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(66), 0xE9);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(68), 800);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(70), -200);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(74), 800);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(76), 200);
        BinaryPrimitives.WriteUInt32BigEndian(os2.AsSpan(78), 1);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(86), 500);
        BinaryPrimitives.WriteInt16BigEndian(os2.AsSpan(88), 700);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(92), 32);
        BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(94), 1);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["OS/2"] = os2,
            ["cmap"] = cmap,
            ["glyf"] = [.. glyphData],
            ["head"] = head,
            ["hhea"] = hhea,
            ["hmtx"] = [.. hmtx],
            ["kern"] = kern,
            ["loca"] = loca,
            ["maxp"] = maxp,
            ["name"] = name,
            ["post"] = post,
        };

        return BuildFile(tables);
    }

    /// <summary>Writes the font to a file.</summary>
    /// <param name="path">The destination path.</param>
    public static void Write(string path) => File.WriteAllBytes(path, Create());

    private static byte[] BuildCmap(int[] codepoints)
    {
        var segmentCount = codepoints.Length + 1;
        var length = 16 + (10 * segmentCount);
        var subtable = new byte[length];
        BinaryPrimitives.WriteUInt16BigEndian(subtable, 4);
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(2), (ushort)length);
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(6), (ushort)(segmentCount * 2));

        var power = 1;
        var selector = 0;
        while (power * 2 <= segmentCount)
        {
            power *= 2;
            selector++;
        }

        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(8), (ushort)(power * 2));
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(10), (ushort)selector);
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(12), (ushort)((segmentCount * 2) - (power * 2)));

        var offset = 14;
        foreach (var codepoint in codepoints)
        {
            BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(offset), (ushort)codepoint);
            offset += 2;
        }

        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(offset), 0xFFFF);
        offset += 2;
        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(offset), 0);
        offset += 2;

        foreach (var codepoint in codepoints)
        {
            BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(offset), (ushort)codepoint);
            offset += 2;
        }

        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(offset), 0xFFFF);
        offset += 2;

        for (var i = 0; i < codepoints.Length; i++)
        {
            var glyphId = i + 1;
            BinaryPrimitives.WriteUInt16BigEndian(
                subtable.AsSpan(offset),
                (ushort)(glyphId - codepoints[i]));
            offset += 2;
        }

        BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(offset), 1);
        offset += 2;

        for (var i = 0; i < segmentCount; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(subtable.AsSpan(offset), 0);
            offset += 2;
        }

        var cmap = new List<byte> { 0, 0, 0, 1, 0, 3, 0, 1 };
        var cmapOffset = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(cmapOffset, 12);
        cmap.AddRange(cmapOffset);
        cmap.AddRange(subtable);
        return [.. cmap];
    }

    /// <summary>
    /// Builds a legacy <c>kern</c> table with format 0 pairs, so the pipeline is exercised with real
    /// non-zero kerning adjustments.
    /// </summary>
    /// <param name="codepoints">The ascending codepoints whose glyph ids are index + 1.</param>
    /// <returns>The kern table bytes.</returns>
    private static byte[] BuildKern(int[] codepoints)
    {
        var glyphIds = new Dictionary<int, ushort>(codepoints.Length);
        for (var i = 0; i < codepoints.Length; i++)
        {
            glyphIds[codepoints[i]] = (ushort)(i + 1);
        }

        var pairs = new List<(ushort Left, ushort Right, short Value)>();
        foreach (var (left, right, value) in new (int Left, int Right, short Value)[]
                 {
                     (0x41, 0x56, -40),
                     (0x56, 0x41, -35),
                     (0x54, 0x6F, -25),
                 })
        {
            if (glyphIds.TryGetValue(left, out var leftId) && glyphIds.TryGetValue(right, out var rightId))
            {
                pairs.Add((leftId, rightId, value));
            }
        }

        pairs.Sort(static (first, second) =>
        {
            var result = first.Left.CompareTo(second.Left);
            return result != 0 ? result : first.Right.CompareTo(second.Right);
        });

        var power = 1;
        var selector = 0;
        while (power * 2 <= pairs.Count)
        {
            power *= 2;
            selector++;
        }

        var subtableLength = 14 + (pairs.Count * 6);
        var table = new byte[4 + subtableLength];
        BinaryPrimitives.WriteUInt16BigEndian(table, 0);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(6), (ushort)subtableLength);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(10), (ushort)pairs.Count);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(12), (ushort)(power * 6));
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(14), (ushort)selector);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(16), (ushort)((pairs.Count * 6) - (power * 6)));

        var offset = 18;
        foreach (var pair in pairs)
        {
            BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(offset), pair.Left);
            BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(offset + 2), pair.Right);
            BinaryPrimitives.WriteInt16BigEndian(table.AsSpan(offset + 4), pair.Value);
            offset += 6;
        }

        return table;
    }

    private static byte[] BuildName()
    {
        var strings = new List<byte>();
        var records = new List<(int Id, int Offset, int Length)>();

        void Add(int id, string text)
        {
            var bytes = Encoding.BigEndianUnicode.GetBytes(text);
            records.Add((id, strings.Count, bytes.Length));
            strings.AddRange(bytes);
        }

        Add(1, "CryBits Test");
        Add(2, "Regular");
        Add(4, "CryBits Test Regular");
        Add(6, "CryBitsTest-Regular");

        var name = new List<byte> { 0, 0, 0, 4 };
        var stringOffset = 6 + (12 * records.Count);
        WriteUInt16(name, (ushort)stringOffset);
        foreach (var record in records)
        {
            WriteUInt16(name, 3);
            WriteUInt16(name, 1);
            WriteUInt16(name, 0x0409);
            WriteUInt16(name, (ushort)record.Id);
            WriteUInt16(name, (ushort)record.Length);
            WriteUInt16(name, (ushort)(stringOffset + record.Offset));
        }

        name.AddRange(strings);
        return [.. name];
    }

    private static byte[] BuildFile(SortedDictionary<string, byte[]> tables)
    {
        var count = tables.Count;
        var searchRange = 1;
        var entrySelector = 0;
        while (searchRange * 2 <= count)
        {
            searchRange *= 2;
            entrySelector++;
        }

        searchRange *= 16;

        var total = 12 + (16 * count);
        foreach (var table in tables.Values)
        {
            total += (table.Length + 3) / 4 * 4;
        }

        var file = new byte[total];
        BinaryPrimitives.WriteInt32BigEndian(file, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(4), (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(6), (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(8), (ushort)entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(10), (ushort)((count * 16) - searchRange));

        var offset = 12 + (16 * count);
        var directory = 12;
        var headOffset = 0;
        foreach (var pair in tables)
        {
            var padded = new byte[(pair.Value.Length + 3) / 4 * 4];
            pair.Value.CopyTo(padded, 0);
            Encoding.ASCII.GetBytes(pair.Key).CopyTo(file, directory);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(directory + 4), Checksum(padded));
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(directory + 8), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(directory + 12), (uint)pair.Value.Length);
            if (string.Equals(pair.Key, "head", StringComparison.Ordinal))
            {
                headOffset = offset;
            }

            padded.CopyTo(file, offset);
            offset += padded.Length;
            directory += 16;
        }

        var sum = Checksum(file);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(headOffset + 8), unchecked(0xB1B0AFBA - sum));
        return file;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        var sum = 0u;
        for (var i = 0; i < data.Length; i += 4)
        {
            var value = 0u;
            for (var j = 0; j < 4; j++)
            {
                value = (value << 8) | (i + j < data.Length ? data[i + j] : (byte)0);
            }

            sum = unchecked(sum + value);
        }

        return sum;
    }

    private static void WriteUInt16(List<byte> buffer, ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        buffer.AddRange(bytes);
    }

    private static void WriteInt16(List<byte> buffer, short value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        buffer.AddRange(bytes);
    }
}
