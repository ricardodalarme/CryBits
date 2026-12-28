using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CryBits.Core.Hashing;

/// <summary>
/// The SHA-256 identity of a piece of content.
/// </summary>
/// <remarks>
/// <para>
/// The 32 digest bytes are stored as four little-endian <see cref="ulong"/> words, so the value is a
/// blittable, allocation-free struct that can live inside components and descriptors.
/// </para>
/// <para>
/// The default value of the struct is all zero and is the explicit <see cref="Empty"/> identity used
/// for "no content yet". Every value produced by <see cref="From(ReadOnlySpan{byte})"/> is a real
/// SHA-256 digest, so it is never <see cref="Empty"/>.
/// </para>
/// <para>
/// Hex text is the conventional SHA-256 form: lowercase, two characters per digest byte, in digest
/// order.
/// </para>
/// </remarks>
public readonly struct ContentHash : IEquatable<ContentHash>
{
    /// <summary>The number of bytes in a content hash.</summary>
    public const int Size = 32;

    private const int HexLength = Size * 2;
    private const string HexDigits = "0123456789abcdef";

    private readonly ulong _w0;
    private readonly ulong _w1;
    private readonly ulong _w2;
    private readonly ulong _w3;

    private ContentHash(ulong w0, ulong w1, ulong w2, ulong w3)
    {
        _w0 = w0;
        _w1 = w1;
        _w2 = w2;
        _w3 = w3;
    }

    /// <summary>The empty content identity. Equal to the default value of the struct.</summary>
    public static readonly ContentHash Empty = default;

    /// <summary>Computes the SHA-256 identity of a byte sequence.</summary>
    /// <param name="data">The content bytes. May be empty.</param>
    /// <returns>The <paramref name="data"/> digest.</returns>
    public static ContentHash From(ReadOnlySpan<byte> data)
    {
        Span<byte> digest = stackalloc byte[Size];
        SHA256.HashData(data, digest);
        return FromDigest(digest);
    }

    /// <summary>Rebuilds a hash from the <see cref="Size"/> bytes <see cref="WriteTo"/> wrote.</summary>
    public static ContentHash FromBytes(ReadOnlySpan<byte> digest) =>
        digest.Length == Size
            ? FromDigest(digest)
            : throw new ArgumentException($"A content hash is {Size} bytes long.", nameof(digest));

    /// <summary>Computes the SHA-256 identity of the UTF-8 encoding of a string.</summary>
    /// <param name="value">The text to hash. Must not be <see langword="null"/>.</param>
    /// <returns>The digest of the UTF-8 bytes of <paramref name="value"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public static ContentHash FromUtf8(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return From(Encoding.UTF8.GetBytes(value));
    }

    /// <summary>Parses a 64-character lowercase or uppercase hexadecimal digest.</summary>
    /// <param name="hex">The hexadecimal text to parse.</param>
    /// <returns>The parsed identity.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="hex"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="hex"/> is not exactly 64 hexadecimal characters.</exception>
    public static ContentHash Parse(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);

        if (hex.Length != HexLength)
        {
            throw new FormatException($"A content hash must be exactly {HexLength} hexadecimal characters.");
        }

        Span<byte> digest = stackalloc byte[Size];
        for (var i = 0; i < Size; i++)
        {
            var high = HexValue(hex[i * 2]);
            var low = HexValue(hex[(i * 2) + 1]);
            if (high < 0 || low < 0)
            {
                throw new FormatException("A content hash must contain only hexadecimal characters.");
            }

            digest[i] = (byte)((high << 4) | low);
        }

        return FromDigest(digest);
    }

    /// <summary>Writes the 32 digest bytes in digest order.</summary>
    /// <param name="destination">The destination span. Must be at least <see cref="Size"/> bytes long.</param>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than <see cref="Size"/>.</exception>
    public readonly void WriteTo(Span<byte> destination)
    {
        if (destination.Length < Size)
        {
            throw new ArgumentException($"The destination must be at least {Size} bytes long.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt64LittleEndian(destination, _w0);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..], _w1);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..], _w2);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[24..], _w3);
    }

    /// <summary>Formats the identity as 64 lowercase hexadecimal characters.</summary>
    /// <returns>The canonical SHA-256 hex text of this identity.</returns>
    public readonly string ToHex()
    {
        Span<byte> digest = stackalloc byte[Size];
        WriteTo(digest);

        Span<char> text = stackalloc char[HexLength];
        for (var i = 0; i < Size; i++)
        {
            text[i * 2] = HexDigits[digest[i] >> 4];
            text[(i * 2) + 1] = HexDigits[digest[i] & 0x0F];
        }

        return new string(text);
    }

    /// <summary>Combines two identities into one independent identity.</summary>
    /// <param name="left">The first identity.</param>
    /// <param name="right">The second identity.</param>
    /// <returns>The SHA-256 digest of the 64 concatenated digest bytes, left first.</returns>
    /// <remarks>The combination is order-sensitive.</remarks>
    public static ContentHash Combine(ContentHash left, ContentHash right)
    {
        Span<byte> pair = stackalloc byte[Size * 2];
        left.WriteTo(pair);
        right.WriteTo(pair[Size..]);
        return From(pair);
    }

    /// <inheritdoc />
    public readonly bool Equals(ContentHash other) =>
        _w0 == other._w0 && _w1 == other._w1 && _w2 == other._w2 && _w3 == other._w3;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is ContentHash other && Equals(other);

    /// <summary>Returns a stable hash code derived from the digest bytes.</summary>
    /// <returns>A hash code that is identical in every process and on every platform.</returns>
    public override readonly int GetHashCode()
    {
        Span<byte> digest = stackalloc byte[Size];
        WriteTo(digest);
        return unchecked((int)XxHash64.Hash(digest));
    }

    /// <summary>Compares two identities for equality.</summary>
    /// <param name="left">The first identity.</param>
    /// <param name="right">The second identity.</param>
    /// <returns><see langword="true"/> when the digests are identical.</returns>
    public static bool operator ==(ContentHash left, ContentHash right) => left.Equals(right);

    /// <summary>Compares two identities for inequality.</summary>
    /// <param name="left">The first identity.</param>
    /// <param name="right">The second identity.</param>
    /// <returns><see langword="true"/> when the digests differ.</returns>
    public static bool operator !=(ContentHash left, ContentHash right) => !left.Equals(right);

    /// <summary>Reads the four words from a 32-byte digest.</summary>
    private static ContentHash FromDigest(ReadOnlySpan<byte> digest) =>
        new(
            BinaryPrimitives.ReadUInt64LittleEndian(digest),
            BinaryPrimitives.ReadUInt64LittleEndian(digest[8..]),
            BinaryPrimitives.ReadUInt64LittleEndian(digest[16..]),
            BinaryPrimitives.ReadUInt64LittleEndian(digest[24..])
        );

    /// <summary>Decodes one hexadecimal character, or returns -1 when it is not a hex digit.</summary>
    private static int HexValue(char value) =>
        value switch
        {
            >= '0' and <= '9' => value - '0',
            >= 'a' and <= 'f' => value - 'a' + 10,
            >= 'A' and <= 'F' => value - 'A' + 10,
            _ => -1,
        };
}
