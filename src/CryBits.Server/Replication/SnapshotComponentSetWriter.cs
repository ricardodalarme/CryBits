using CryBits.Core.Collections;
using System.Buffers;
using System.Buffers.Binary;

namespace CryBits.Server.Replication;

/// <summary>
/// Composes one snapshot component set: <c>u16 id, u16 length, body</c> entries in ascending id order.
/// </summary>
/// <remarks>
/// The writer owns reusable buffers, so encoding a spawn or an update allocates only the exact-size copy
/// <see cref="ToMemory"/> returns.
/// </remarks>
public sealed class SnapshotComponentSetWriter
{
    private const int EntryHeaderSize = 4;

    private readonly ArrayBufferWriter<byte> _buffer = new(256);
    private readonly ArrayBufferWriter<byte> _body = new(256);

    private BitSet256 _written;

    /// <summary>The component numbers of the entries written so far.</summary>
    public BitSet256 Written => _written;

    /// <summary>The number of entries written so far.</summary>
    public int Count { get; private set; }

    /// <summary>The encoded length of the whole set, including entry headers.</summary>
    public int Length => _buffer.WrittenCount;

    /// <summary>Clears the set so the writer can be reused for the next entity.</summary>
    public void Reset()
    {
        _buffer.ResetWrittenCount();
        _written.ClearAll();
        Count = 0;
    }

    /// <summary>Starts one entry and returns where its body goes.</summary>
    public IBufferWriter<byte> BeginBody()
    {
        _body.ResetWrittenCount();
        return _body;
    }

    /// <summary>Closes the entry started by <see cref="BeginBody"/>.</summary>
    /// <param name="componentId">The component number of the body.</param>
    public void EndBody(ushort componentId)
    {
        Span<byte> header = _buffer.GetSpan(EntryHeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(header, componentId);
        BinaryPrimitives.WriteUInt16LittleEndian(header[sizeof(ushort)..], checked((ushort)_body.WrittenCount));
        _buffer.Advance(EntryHeaderSize);
        _buffer.Write(_body.WrittenSpan);

        _written.Set(componentId);
        Count++;
    }

    /// <summary>Returns an exact-size copy of the encoded set.</summary>
    /// <returns>The component set bytes, or an empty memory when no entry was written.</returns>
    public ReadOnlyMemory<byte> ToMemory() =>
        _buffer.WrittenCount == 0
            ? ReadOnlyMemory<byte>.Empty
            : _buffer.WrittenSpan.ToArray();
}
