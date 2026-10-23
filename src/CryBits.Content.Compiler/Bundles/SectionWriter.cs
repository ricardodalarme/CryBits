using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using CryBits.Core.Hashing;

namespace CryBits.Content.Compiler.Bundles;

/// <summary>
/// A little-endian binary writer used by every compiler-owned section payload.
/// </summary>
/// <remarks>
/// <para>
/// All integers are little-endian, identities are written in canonical RFC 9562 byte order (most
/// significant byte first, matching their textual form), strings are length-prefixed UTF-8, and no
/// alignment padding is inserted. Writing the same values twice therefore produces the same bytes on
/// every platform.
/// </para>
/// <para>
/// The writer is a compile-time helper and is not thread-safe.
/// </para>
/// </remarks>
internal sealed class SectionWriter
{
    private readonly ArrayBufferWriter<byte> _buffer;

    /// <summary>Creates an empty writer.</summary>
    /// <param name="initialCapacity">The initial capacity hint.</param>
    internal SectionWriter(int initialCapacity = 256) =>
        _buffer = new ArrayBufferWriter<byte>(initialCapacity);

    /// <summary>The number of bytes written so far.</summary>
    internal int Length => _buffer.WrittenCount;

    /// <summary>Returns the written bytes as a new array.</summary>
    internal byte[] ToArray() => _buffer.WrittenSpan.ToArray();

    /// <summary>Writes one byte.</summary>
    internal void WriteByte(byte value)
    {
        _buffer.GetSpan(1)[0] = value;
        _buffer.Advance(1);
    }

    /// <summary>Writes one boolean as a byte.</summary>
    internal void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    /// <summary>Writes an unsigned 16-bit integer.</summary>
    internal void WriteUInt16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.GetSpan(sizeof(ushort)), value);
        _buffer.Advance(sizeof(ushort));
    }

    /// <summary>Writes a signed 32-bit integer.</summary>
    internal void WriteInt32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.GetSpan(sizeof(int)), value);
        _buffer.Advance(sizeof(int));
    }

    /// <summary>Writes an unsigned 32-bit integer.</summary>
    internal void WriteUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.GetSpan(sizeof(uint)), value);
        _buffer.Advance(sizeof(uint));
    }

    /// <summary>Writes an unsigned 64-bit integer.</summary>
    internal void WriteUInt64(ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(_buffer.GetSpan(sizeof(ulong)), value);
        _buffer.Advance(sizeof(ulong));
    }

    /// <summary>Writes a UUID in canonical big-endian byte order.</summary>
    internal void WriteGuid(Guid value)
    {
        var span = _buffer.GetSpan(16);
        value.TryWriteBytes(span, bigEndian: true, out _);
        _buffer.Advance(16);
    }

    /// <summary>Writes a 32-byte content hash in digest order.</summary>
    internal void WriteHash(ContentHash hash)
    {
        var span = _buffer.GetSpan(ContentHash.Size);
        hash.WriteTo(span);
        _buffer.Advance(ContentHash.Size);
    }

    /// <summary>Writes a UTF-8 string with a 16-bit byte length prefix.</summary>
    internal void WriteString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var count = Encoding.UTF8.GetByteCount(value);
        if (count > ushort.MaxValue)
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The string is {count} bytes, above the 16-bit length prefix."));
        }

        WriteUInt16(checked((ushort)count));
        var span = _buffer.GetSpan(count);
        Encoding.UTF8.GetBytes(value, span);
        _buffer.Advance(count);
    }

    /// <summary>Writes raw bytes with no prefix.</summary>
    internal void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        var span = _buffer.GetSpan(bytes.Length);
        bytes.CopyTo(span);
        _buffer.Advance(bytes.Length);
    }
}

/// <summary>
/// A little-endian binary reader for compiler-owned section payloads.
/// </summary>
/// <remarks>
/// Every read is bounds-checked and throws <see cref="InvalidDataException"/> with an invariant message,
/// so a malformed section becomes a decode failure instead of reading outside the payload.
/// </remarks>
internal ref struct SectionReader
{
    private readonly ReadOnlySpan<byte> _payload;
    private int _offset;

    /// <summary>Creates a reader over a payload.</summary>
    /// <param name="payload">The payload to read.</param>
    internal SectionReader(ReadOnlySpan<byte> payload)
    {
        _payload = payload;
        _offset = 0;
    }

    /// <summary>The current read offset.</summary>
    internal readonly int Offset => _offset;

    /// <summary>The number of bytes that have not been read.</summary>
    internal readonly int Remaining => _payload.Length - _offset;

    /// <summary>Reads one byte.</summary>
    internal byte ReadByte()
    {
        Ensure(sizeof(byte));
        var value = _payload[_offset];
        _offset += sizeof(byte);
        return value;
    }

    /// <summary>Reads one boolean.</summary>
    internal bool ReadBool() => ReadByte() != 0;

    /// <summary>Reads an unsigned 16-bit integer.</summary>
    internal ushort ReadUInt16()
    {
        Ensure(sizeof(ushort));
        var value = BinaryPrimitives.ReadUInt16LittleEndian(_payload[_offset..]);
        _offset += sizeof(ushort);
        return value;
    }

    /// <summary>Reads a signed 32-bit integer.</summary>
    internal int ReadInt32()
    {
        Ensure(sizeof(int));
        var value = BinaryPrimitives.ReadInt32LittleEndian(_payload[_offset..]);
        _offset += sizeof(int);
        return value;
    }

    /// <summary>Reads an unsigned 32-bit integer.</summary>
    internal uint ReadUInt32()
    {
        Ensure(sizeof(uint));
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_payload[_offset..]);
        _offset += sizeof(uint);
        return value;
    }

    /// <summary>Reads an unsigned 64-bit integer.</summary>
    internal ulong ReadUInt64()
    {
        Ensure(sizeof(ulong));
        var value = BinaryPrimitives.ReadUInt64LittleEndian(_payload[_offset..]);
        _offset += sizeof(ulong);
        return value;
    }

    /// <summary>Reads a UUID in canonical big-endian byte order.</summary>
    internal Guid ReadGuid()
    {
        Ensure(16);
        var value = new Guid(_payload.Slice(_offset, 16), bigEndian: true);
        _offset += 16;
        return value;
    }

    /// <summary>Reads a 32-byte content hash in digest order.</summary>
    /// <remarks>
    /// The bytes are a digest, not content: recomputing a hash over them would hash the hash. They are
    /// rendered to canonical lowercase hex and parsed back into a hash value instead.
    /// </remarks>
    internal ContentHash ReadHash()
    {
        Ensure(ContentHash.Size);
        const string Digits = "0123456789abcdef";
        Span<char> text = stackalloc char[ContentHash.Size * 2];
        for (var i = 0; i < ContentHash.Size; i++)
        {
            var value = _payload[_offset + i];
            text[i * 2] = Digits[value >> 4];
            text[(i * 2) + 1] = Digits[value & 0x0F];
        }

        _offset += ContentHash.Size;
        return ContentHash.Parse(new string(text));
    }

    /// <summary>Reads a UTF-8 string with a 16-bit byte length prefix.</summary>
    internal string ReadString()
    {
        var length = ReadUInt16();
        Ensure(length);
        var value = Encoding.UTF8.GetString(_payload.Slice(_offset, length));
        _offset += length;
        return value;
    }

    /// <summary>Reads a 32-bit length-prefixed byte sequence.</summary>
    internal byte[] ReadBlob()
    {
        var length = ReadUInt32();
        Ensure(checked((int)length));
        var value = _payload.Slice(_offset, checked((int)length)).ToArray();
        _offset += checked((int)length);
        return value;
    }

    /// <summary>Reads a 32-bit length-prefixed byte sequence and returns a view of the payload.</summary>
    internal ReadOnlySpan<byte> ReadBlobView()
    {
        var length = checked((int)ReadUInt32());
        Ensure(length);
        var value = _payload.Slice(_offset, length);
        _offset += length;
        return value;
    }

    /// <summary>Returns a view of the unread payload bytes.</summary>
    internal readonly ReadOnlySpan<byte> RemainingSpan => _payload[_offset..];

    /// <summary>Moves the offset forward by a number of bytes.</summary>
    /// <param name="count">The number of bytes to skip.</param>
    internal void Skip(int count)
    {
        Ensure(count);
        _offset += count;
    }

    /// <summary>Ensures that a read stays inside the payload.</summary>
    private readonly void Ensure(int count)
    {
        if (count < 0 || _offset < 0 || (long)_offset + count > _payload.Length)
        {
            throw new InvalidDataException("The section payload ends before a declared field.");
        }
    }
}
