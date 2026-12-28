using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Modules.Wire;

/// <summary>Writes contract fields, little endian. Used by generated code.</summary>
public readonly ref struct WireWriter(IBufferWriter<byte> output)
{
    /// <summary>The most bytes one string may take.</summary>
    public const int MaxStringBytes = 4096;

    /// <summary>The most bytes one block of bytes may take.</summary>
    public const int MaxBlockBytes = 1024 * 1024;

    /// <summary>The most entries one list may hold.</summary>
    public const int MaxEntries = 1024;

    private readonly IBufferWriter<byte> _output = output;

    /// <summary>Translates entities into what the receiver knows. Unchanged when null.</summary>
    /// <remarks>The delegate must be pure and total; it must not throw.</remarks>
    public Func<EntityHandle, EntityHandle>? Entities { get; init; }

    /// <summary>Writes an entity.</summary>
    public void Entity(EntityHandle value)
    {
        var sent = Entities?.Invoke(value) ?? value;
        UInt32(sent.Index);
        UInt32(sent.Generation);
    }

    /// <summary>Writes a boolean as 0 or 1.</summary>
    public void Bool(bool value) => Byte(value ? (byte)1 : (byte)0);

    /// <summary>Writes one byte.</summary>
    public void Byte(byte value)
    {
        _output.GetSpan(1)[0] = value;
        _output.Advance(1);
    }

    /// <summary>Writes a signed byte.</summary>
    public void SByte(sbyte value) => Byte(unchecked((byte)value));

    /// <summary>Writes a 16-bit integer.</summary>
    public void Int16(short value)
    {
        BinaryPrimitives.WriteInt16LittleEndian(_output.GetSpan(2), value);
        _output.Advance(2);
    }

    /// <summary>Writes an unsigned 16-bit integer.</summary>
    public void UInt16(ushort value) => Int16(unchecked((short)value));

    /// <summary>Writes a UTF-16 code unit.</summary>
    public void Char(char value) => UInt16(value);

    /// <summary>Writes a 32-bit integer.</summary>
    public void Int32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_output.GetSpan(4), value);
        _output.Advance(4);
    }

    /// <summary>Writes an unsigned 32-bit integer.</summary>
    public void UInt32(uint value) => Int32(unchecked((int)value));

    /// <summary>Writes a 64-bit integer.</summary>
    public void Int64(long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(_output.GetSpan(8), value);
        _output.Advance(8);
    }

    /// <summary>Writes an unsigned 64-bit integer.</summary>
    public void UInt64(ulong value) => Int64(unchecked((long)value));

    /// <summary>Writes the 16 bytes of an id.</summary>
    public void Guid(Guid value)
    {
        _ = value.TryWriteBytes(_output.GetSpan(16));
        _output.Advance(16);
    }

    /// <summary>Writes the 32 bytes of a content hash.</summary>
    public void Hash(ContentHash value)
    {
        value.WriteTo(_output.GetSpan(ContentHash.Size));
        _output.Advance(ContentHash.Size);
    }

    /// <summary>Writes a block of bytes behind its length.</summary>
    /// <exception cref="InvalidOperationException">The block is longer than <see cref="MaxBlockBytes"/>.</exception>
    public void Bytes(ReadOnlyMemory<byte> value)
    {
        if (value.Length > MaxBlockBytes)
        {
            throw new InvalidOperationException(
                $"A block of {value.Length} bytes is over the limit of {MaxBlockBytes}."
            );
        }

        Int32(value.Length);
        _output.Write(value.Span);
    }

    /// <summary>Writes UTF-8 behind its length. A null string is written as an empty one.</summary>
    /// <exception cref="InvalidOperationException">The text is longer than <see cref="MaxStringBytes"/>.</exception>
    public void String(string? value)
    {
        var text = value ?? "";
        var length = Encoding.UTF8.GetByteCount(text);
        if (length > MaxStringBytes)
        {
            throw new InvalidOperationException($"A string of {length} bytes is over the limit of {MaxStringBytes}.");
        }

        UInt16((ushort)length);
        _ = Encoding.UTF8.GetBytes(text, _output.GetSpan(length));
        _output.Advance(length);
    }

    /// <summary>Writes the number of entries of a list.</summary>
    /// <exception cref="InvalidOperationException">The list is longer than <see cref="MaxEntries"/>.</exception>
    public void Count(int value)
    {
        if (value > MaxEntries)
        {
            throw new InvalidOperationException($"A list of {value} entries is over the limit of {MaxEntries}.");
        }

        UInt16((ushort)value);
    }
}
