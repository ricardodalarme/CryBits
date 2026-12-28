using System.Buffers.Binary;
using System.Text;

namespace CryBits.Content.Reading;

/// <summary>
/// A bounds-checked little-endian reader for compiler-owned section payloads.
/// </summary>
/// <remarks>
/// <para>
/// The layout mirrors the compiler's <c>SectionWriter</c>: little-endian integers, UUIDs in canonical
/// RFC 9562 byte order, 16-bit length-prefixed UTF-8 strings, and no padding. Every read is bounded by
/// the remaining payload, and every declared collection count is checked against the bytes left before
/// a single element is allocated.
/// </para>
/// <para>
/// A malformed payload raises <see cref="SectionDecodeException"/>, which the public decode entry
/// point converts into a structured result. The exception is a control-flow signal at a trust boundary,
/// not an error a caller is expected to catch.
/// </para>
/// </remarks>
internal ref struct SectionPayloadReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    private readonly ReadOnlySpan<byte> _payload;

    /// <summary>Creates a reader over one section payload.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    internal SectionPayloadReader(ReadOnlySpan<byte> payload)
    {
        _payload = payload;
        Offset = 0;
    }

    /// <summary>The current read offset inside the payload.</summary>
    internal int Offset { get; private set; }

    /// <summary>The number of bytes that have not been read.</summary>
    internal readonly int Remaining => _payload.Length - Offset;

    /// <summary>Reads one byte.</summary>
    /// <returns>The byte value.</returns>
    internal byte ReadByte()
    {
        Ensure(sizeof(byte));
        var value = _payload[Offset];
        Offset += sizeof(byte);
        return value;
    }

    /// <summary>Reads one boolean encoded as a byte.</summary>
    /// <returns>The boolean value.</returns>
    internal bool ReadBool() => ReadByte() != 0;

    /// <summary>Reads an unsigned 16-bit integer.</summary>
    /// <returns>The value.</returns>
    internal ushort ReadUInt16()
    {
        Ensure(sizeof(ushort));
        var value = BinaryPrimitives.ReadUInt16LittleEndian(_payload[Offset..]);
        Offset += sizeof(ushort);
        return value;
    }

    /// <summary>Reads a signed 32-bit integer.</summary>
    /// <returns>The value.</returns>
    internal int ReadInt32()
    {
        Ensure(sizeof(int));
        var value = BinaryPrimitives.ReadInt32LittleEndian(_payload[Offset..]);
        Offset += sizeof(int);
        return value;
    }

    /// <summary>Reads an unsigned 32-bit integer.</summary>
    /// <returns>The value.</returns>
    internal uint ReadUInt32()
    {
        Ensure(sizeof(uint));
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_payload[Offset..]);
        Offset += sizeof(uint);
        return value;
    }

    /// <summary>Reads an unsigned 64-bit integer.</summary>
    /// <returns>The value.</returns>
    internal ulong ReadUInt64()
    {
        Ensure(sizeof(ulong));
        var value = BinaryPrimitives.ReadUInt64LittleEndian(_payload[Offset..]);
        Offset += sizeof(ulong);
        return value;
    }

    /// <summary>Reads one UUID in canonical big-endian byte order.</summary>
    /// <returns>The UUID.</returns>
    internal Guid ReadGuid()
    {
        Ensure(16);
        var value = new Guid(_payload.Slice(Offset, 16), bigEndian: true);
        Offset += 16;
        return value;
    }

    /// <summary>Reads a 32-byte content hash in digest order.</summary>
    /// <returns>The content hash.</returns>
    /// <remarks>
    /// The bytes are a digest, not content: recomputing a hash over them would hash the hash. They are
    /// rendered to canonical lowercase hex and parsed back into a hash value instead.
    /// </remarks>
    internal Core.Hashing.ContentHash ReadHash()
    {
        const string Digits = "0123456789abcdef";
        Ensure(Core.Hashing.ContentHash.Size);
        Span<char> text = stackalloc char[Core.Hashing.ContentHash.Size * 2];
        for (var i = 0; i < Core.Hashing.ContentHash.Size; i++)
        {
            var value = _payload[Offset + i];
            text[i * 2] = Digits[value >> 4];
            text[(i * 2) + 1] = Digits[value & 0x0F];
        }

        Offset += Core.Hashing.ContentHash.Size;
        return Core.Hashing.ContentHash.Parse(new string(text));
    }

    /// <summary>Reads a UTF-8 string with a 16-bit byte-length prefix.</summary>
    /// <returns>The decoded string.</returns>
    internal string ReadString()
    {
        var length = ReadUInt16();
        Ensure(length);
        string value;
        try
        {
            value = StrictUtf8.GetString(_payload.Slice(Offset, length));
        }
        catch (DecoderFallbackException)
        {
            throw new SectionDecodeException("A section string is not valid UTF-8.", Offset);
        }

        Offset += length;
        return value;
    }

    /// <summary>Reads a 32-bit length-prefixed byte sequence.</summary>
    /// <returns>The payload bytes.</returns>
    internal ReadOnlySpan<byte> ReadBlob()
    {
        var length = ReadUInt32();
        Ensure(length);
        var value = _payload.Slice(Offset, checked((int)length));
        Offset += checked((int)length);
        return value;
    }

    /// <summary>Reads a 32-bit length-prefixed byte sequence and copies it.</summary>
    /// <returns>The copied payload bytes.</returns>
    internal byte[] ReadBlobCopy() => ReadBlob().ToArray();

    /// <summary>Returns a view of the unread bytes without consuming them.</summary>
    /// <returns>The remaining payload.</returns>
    internal readonly ReadOnlySpan<byte> RemainingSpan => _payload[Offset..];

    /// <summary>Advances the offset by a number of bytes after bounds checking.</summary>
    /// <param name="count">The number of bytes to skip.</param>
    internal void Skip(int count)
    {
        Ensure(count);
        Offset += count;
    }

    /// <summary>Rejects a payload that carries bytes after its canonical content.</summary>
    /// <exception cref="SectionDecodeException">The payload has trailing bytes.</exception>
    internal readonly void EnsureEnd()
    {
        if (Offset != _payload.Length)
        {
            throw new SectionDecodeException("The section payload has trailing bytes.", Offset);
        }
    }

    /// <summary>
    /// Proves that a declared collection count can fit inside the remaining payload.
    /// </summary>
    /// <param name="count">The declared element count.</param>
    /// <param name="minimumElementSize">The smallest encoded size of one element, in bytes.</param>
    /// <exception cref="SectionDecodeException">
    /// The count cannot fit, is negative, or the multiplication would overflow.
    /// </exception>
    /// <remarks>
    /// The check runs before the collection is allocated, so a corrupted count cannot make the reader
    /// reserve an unbounded array. A minimum size of zero is accepted for collections whose element
    /// can encode to zero bytes, but every caller here passes a real minimum.
    /// </remarks>
    internal readonly void EnsureCount(long count, int minimumElementSize)
    {
        if (count < 0)
        {
            throw new SectionDecodeException("A section declares a negative element count.", Offset);
        }

        if (count * minimumElementSize > Remaining)
        {
            throw new SectionDecodeException("A section declares more elements than the payload can hold.", Offset);
        }
    }

    /// <summary>Reads and validates a section magic and version.</summary>
    /// <param name="magic">The expected section magic.</param>
    /// <param name="sectionName">The section name used in the failure message.</param>
    /// <param name="expectedVersion">The section payload version this reader implements.</param>
    internal void ReadHeader(uint magic, string sectionName, ushort expectedVersion = 1)
    {
        if (ReadUInt32() != magic)
        {
            throw new SectionDecodeException($"The {sectionName} section magic is not recognized.", 0);
        }

        var version = ReadUInt16();
        if (version != expectedVersion)
        {
            throw new SectionDecodeException($"The {sectionName} section version {version} is not supported.", 4);
        }

        _ = ReadUInt16();
    }

    /// <summary>Ensures that a read stays inside the payload.</summary>
    /// <param name="count">The number of bytes the next read needs.</param>
    /// <exception cref="SectionDecodeException">The read would pass the end of the payload.</exception>
    private readonly void Ensure(long count)
    {
        if (count < 0 || Offset + count > _payload.Length)
        {
            throw new SectionDecodeException("The section payload ends before a declared field.", Offset);
        }
    }
}

/// <summary>
/// Signals that one section payload cannot be decoded.
/// </summary>
/// <remarks>
/// The entry point catches it and reports a structured
/// <see cref="ContentSnapshotReadError"/>. It is never surfaced to a caller.
/// </remarks>
internal sealed class SectionDecodeException : Exception
{
    /// <summary>Creates the failure.</summary>
    /// <param name="message">The invariant failure description.</param>
    /// <param name="offset">The payload offset the failure refers to.</param>
    internal SectionDecodeException(string message, int offset)
        : base(message)
    {
        Offset = offset;
    }

    /// <summary>The payload offset the failure refers to.</summary>
    internal int Offset { get; }
}
