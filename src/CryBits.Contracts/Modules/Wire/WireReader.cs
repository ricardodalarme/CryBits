using System.Buffers.Binary;
using System.Text;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Modules.Wire;

/// <summary>
/// Reads contract fields from bytes nobody has checked. After the first problem every read returns a default
/// and <see cref="Failed"/> stays true. Used by generated code.
/// </summary>
public ref struct WireReader(ReadOnlySpan<byte> input)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private ReadOnlySpan<byte> _input = input;

    /// <summary>Whether the bytes were cut short or held an impossible value.</summary>
    public bool Failed { get; private set; }

    /// <summary>The bytes not read yet.</summary>
    public readonly int Remaining => _input.Length;

    /// <summary>
    /// Translates entities the sender named into local ones. Unchanged when null. The delegate must be pure
    /// and total: it runs while bytes are still being checked, so it can be called for a value that is later
    /// discarded, and it must not throw.
    /// </summary>
    public Func<EntityHandle, EntityHandle>? Entities { get; set; }

    /// <summary>Reads an entity.</summary>
    public EntityHandle Entity()
    {
        if (Failed)
        {
            return default;
        }

        var index = UInt32();
        if (Failed)
        {
            return default;
        }

        var generation = UInt32();
        if (Failed)
        {
            return default;
        }

        var read = new EntityHandle(index, generation);
        return Entities?.Invoke(read) ?? read;
    }

    /// <summary>Marks the input as bad.</summary>
    public void Fail()
    {
        Failed = true;
        _input = default;
    }

    /// <summary>Reads a boolean; a byte other than 0 or 1 fails.</summary>
    public bool Bool()
    {
        var value = Byte();
        if (value > 1)
        {
            Fail();
        }

        return value == 1;
    }

    /// <summary>Reads one byte.</summary>
    public byte Byte()
    {
        var bytes = Take(1);
        return bytes.IsEmpty ? (byte)0 : bytes[0];
    }

    /// <summary>Reads a signed byte.</summary>
    public sbyte SByte() => unchecked((sbyte)Byte());

    /// <summary>Reads a 16-bit integer.</summary>
    public short Int16()
    {
        var bytes = Take(2);
        return bytes.IsEmpty ? (short)0 : BinaryPrimitives.ReadInt16LittleEndian(bytes);
    }

    /// <summary>Reads an unsigned 16-bit integer.</summary>
    public ushort UInt16() => unchecked((ushort)Int16());

    /// <summary>Reads a UTF-16 code unit.</summary>
    public char Char() => (char)UInt16();

    /// <summary>Reads a 32-bit integer.</summary>
    public int Int32()
    {
        var bytes = Take(4);
        return bytes.IsEmpty ? 0 : BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    /// <summary>Reads an unsigned 32-bit integer.</summary>
    public uint UInt32() => unchecked((uint)Int32());

    /// <summary>Reads a 64-bit integer.</summary>
    public long Int64()
    {
        var bytes = Take(8);
        return bytes.IsEmpty ? 0 : BinaryPrimitives.ReadInt64LittleEndian(bytes);
    }

    /// <summary>Reads an unsigned 64-bit integer.</summary>
    public ulong UInt64() => unchecked((ulong)Int64());

    /// <summary>Reads the 16 bytes of an id.</summary>
    public Guid Guid()
    {
        var bytes = Take(16);
        return bytes.IsEmpty ? default : new Guid(bytes);
    }

    /// <summary>Reads a content hash.</summary>
    public ContentHash Hash()
    {
        var bytes = Take(ContentHash.Size);
        return bytes.IsEmpty ? default : ContentHash.FromBytes(bytes);
    }

    /// <summary>Reads a block of bytes; a length the input cannot back fails before anything is allocated.</summary>
    public ReadOnlyMemory<byte> Bytes()
    {
        var length = UInt32();
        if (length > WireWriter.MaxBlockBytes || length > Remaining)
        {
            Fail();
            return default;
        }

        return Take((int)length).ToArray();
    }

    /// <summary>Reads a string; too long or not UTF-8 fails.</summary>
    public string String()
    {
        var length = UInt16();
        if (length > WireWriter.MaxStringBytes)
        {
            Fail();
        }

        var bytes = Take(length);
        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            Fail();
            return "";
        }
    }

    /// <summary>
    /// Reads the number of entries of a list. A number the remaining bytes cannot back fails, so a few bytes
    /// cannot make the reader allocate a large list.
    /// </summary>
    public int Count()
    {
        var count = UInt16();
        if (count > WireWriter.MaxEntries || count > Remaining)
        {
            Fail();
            return 0;
        }

        return count;
    }

    private ReadOnlySpan<byte> Take(int length)
    {
        if (length > _input.Length)
        {
            Fail();
        }

        if (Failed)
        {
            return default;
        }

        var bytes = _input[..length];
        _input = _input[length..];
        return bytes;
    }
}
