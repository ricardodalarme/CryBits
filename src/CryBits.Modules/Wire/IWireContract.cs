using System.Buffers;

namespace CryBits.Modules.Wire;

/// <summary>
/// A type that travels between programs. Do not implement it by hand: put <c>[Command]</c>, <c>[Event]</c>,
/// <c>[Message]</c> or <c>[Component]</c> on a <c>partial</c> struct and reference the CryBits generator.
/// </summary>
public interface IWireContract<TSelf>
    where TSelf : struct, IWireContract<TSelf>
{
    /// <summary>Appends a value.</summary>
    static abstract void Write(ref WireWriter writer, in TSelf value);

    /// <summary>Reads a value. Bad bytes mark the reader as failed; they never throw.</summary>
    static abstract TSelf Read(ref WireReader reader);
}

/// <summary>Turns contracts into bytes and back.</summary>
public static class WireContract
{
    /// <summary>The bytes of one value.</summary>
    /// <exception cref="InvalidOperationException">A string or list is longer than the wire allows.</exception>
    public static byte[] ToBytes<T>(in T value)
        where T : struct, IWireContract<T>
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new WireWriter(buffer);
        T.Write(ref writer, in value);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Reads exactly one value from bytes that may come from anyone.</summary>
    /// <returns>False when the bytes are cut short, too long or hold an impossible value.</returns>
    public static bool TryRead<T>(ReadOnlySpan<byte> bytes, out T value)
        where T : struct, IWireContract<T>
    {
        var reader = new WireReader(bytes);
        var read = T.Read(ref reader);
        var ok = !reader.Failed && reader.Remaining == 0;
        value = ok ? read : default;
        return ok;
    }
}
