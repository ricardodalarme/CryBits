using System.Runtime.InteropServices;

namespace CryBits.Contracts.Modules;

/// <summary>
/// How a component a client sees travels: the bytes of the struct, trailing zeros left out. The server and the
/// client run the same type, which the contract hash checks, so no component needs a codec of its own.
/// </summary>
public static class ComponentBytes
{
    /// <summary>The bytes to send. The span reads the value it was given, so it lives no longer than it.</summary>
    public static ReadOnlySpan<byte> Of<T>(ref readonly T value)
        where T : unmanaged =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)).TrimEnd((byte)0);

    /// <summary>Rebuilds a component.</summary>
    /// <returns>False when there are more bytes than the component holds.</returns>
    public static bool TryRead<T>(ReadOnlySpan<byte> bytes, out T value)
        where T : unmanaged
    {
        value = default;
        var target = MemoryMarshal.AsBytes(new Span<T>(ref value));
        return bytes.TryCopyTo(target);
    }
}
