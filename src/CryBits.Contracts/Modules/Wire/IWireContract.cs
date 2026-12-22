using System.Buffers;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Modules.Wire;

/// <summary>
/// A type that travels between programs. Do not implement it by hand: put <c>[Command]</c>, <c>[Event]</c>,
/// <c>[Message]</c> or <c>[Component]</c> on a <c>partial</c> struct and reference the CryBits generator.
/// </summary>
public interface IWireContract<TSelf>
    where TSelf : struct, IWireContract<TSelf>
{
    /// <summary>Appends a value.</summary>
    static abstract void Write(ref WireWriter writer, in TSelf value);

    /// <summary>
    /// Reads a value. Bad bytes mark the reader as failed. Only a constructor that checks its arguments can
    /// throw, so read bytes from outside with <see cref="WireContract.TryRead{T}(ReadOnlySpan{byte}, out T)"/>.
    /// </summary>
    static abstract TSelf Read(ref WireReader reader);
}

/// <summary>Turns contracts into bytes and back.</summary>
public static class WireContract
{
    /// <summary>The bytes of one value.</summary>
    /// <exception cref="InvalidOperationException">A string or list is longer than the wire allows.</exception>
    public static byte[] ToBytes<T>(in T value)
        where T : struct, IWireContract<T> => ToBytes(in value, null);

    /// <summary>The bytes of one value, translating the entities into what the receiver knows.</summary>
    public static byte[] ToBytes<T>(in T value, Func<EntityHandle, EntityHandle>? entities)
        where T : struct, IWireContract<T>
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new WireWriter(buffer) { Entities = entities };
        T.Write(ref writer, in value);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Reads exactly one value from bytes that may come from anyone.</summary>
    /// <returns>False when the bytes are cut short, too long or hold an impossible value.</returns>
    public static bool TryRead<T>(ReadOnlySpan<byte> bytes, out T value)
        where T : struct, IWireContract<T> => TryRead(bytes, null, out value);

    /// <summary><see cref="TryRead{T}(ReadOnlySpan{byte}, out T)"/>, translating the entities the sender named.</summary>
    /// <remarks>
    /// The delegate must be pure and total: it is called as entities are read, before later bytes and values
    /// are checked, and it must not throw.
    /// </remarks>
    /// <returns>False when the bytes are cut short, too long or hold an impossible value.</returns>
    public static bool TryRead<T>(ReadOnlySpan<byte> bytes, Func<EntityHandle, EntityHandle>? entities, out T value)
        where T : struct, IWireContract<T>
    {
        var reader = new WireReader(bytes) { Entities = entities };
        T read;
        try
        {
            read = T.Read(ref reader);
        }
        catch (Exception)
        {
            // A constructor of the game refused the values. Whoever sent the bytes chose them.
            value = default;
            return false;
        }

        var ok = !reader.Failed && reader.Remaining == 0;
        value = ok ? read : default;
        return ok;
    }
}
