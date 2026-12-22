using System.Buffers;

namespace CryBits.Networking.Framing;

/// <summary>
/// CRC-32C (Castagnoli) over payload bytes, computed with a 256-entry lookup
/// table so the framing layer needs no external package.
/// </summary>
/// <remarks>
/// The polynomial is the reflected form of <c>0x1EDC6F41</c>. The checksum is
/// over the payload only; the header is protected by TLS.
/// </remarks>
public static class Crc32C
{
    private const uint Polynomial = 0x82F63B78u;
    private const uint Initial = 0xFFFFFFFFu;

    private static readonly uint[] Table = CreateTable();

    /// <summary>Computes the CRC-32C of a contiguous byte span.</summary>
    /// <param name="data">Bytes to checksum.</param>
    /// <returns>The CRC-32C of <paramref name="data"/>.</returns>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        return ~Append(Initial, data);
    }

    /// <summary>Computes the CRC-32C of a segmented byte sequence.</summary>
    /// <param name="data">Bytes to checksum, in order across every segment.</param>
    /// <returns>The CRC-32C of <paramref name="data"/>.</returns>
    public static uint Compute(ReadOnlySequence<byte> data)
    {
        uint crc = Initial;
        foreach (ReadOnlyMemory<byte> segment in data)
        {
            crc = Append(crc, segment.Span);
        }

        return ~crc;
    }

    /// <summary>Advances a running, non-inverted CRC over more bytes.</summary>
    private static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        uint[] table = Table;
        for (int i = 0; i < data.Length; i++)
        {
            crc = table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint crc = index;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ Polynomial : crc >> 1;
            }

            table[index] = crc;
        }

        return table;
    }
}
