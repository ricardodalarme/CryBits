using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace CryBits.Core.Collections;

/// <summary>
/// UTF-8 encoding and decoding shared by the fixed string types.
/// </summary>
internal static class FixedStringText
{
    /// <summary>Encodes as much of a string as fits, never splitting a multi-byte sequence.</summary>
    /// <param name="value">The text to encode. Must not be <see langword="null"/>.</param>
    /// <param name="destination">The bounded destination buffer.</param>
    /// <returns>The number of bytes written, which is at most <c>destination.Length</c>.</returns>
    public static int Encode(string value, Span<byte> destination)
    {
        if (value.Length == 0 || destination.Length == 0)
        {
            return 0;
        }

        if (Encoding.UTF8.GetByteCount(value) <= destination.Length)
        {
            return Encoding.UTF8.GetBytes(value.AsSpan(), destination);
        }

        // Find the longest character prefix that fits. UTF-8 byte counts grow monotonically with the
        // number of characters, so a binary search is exact.
        var low = 0;
        var high = value.Length;
        while (low < high)
        {
            var middle = low + ((high - low + 1) / 2);
            if (Encoding.UTF8.GetByteCount(value.AsSpan(0, middle)) <= destination.Length)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        // A prefix may end on the high half of a surrogate pair, which would be encoded as a
        // replacement character instead of the intended UTF-8 sequence.
        if (low > 0 && char.IsHighSurrogate(value[low - 1]))
        {
            low--;
        }

        return low == 0 ? 0 : Encoding.UTF8.GetBytes(value.AsSpan(0, low), destination);
    }

    /// <summary>Decodes UTF-8 bytes into a string.</summary>
    /// <param name="value">The bytes to decode.</param>
    /// <returns>The decoded text.</returns>
    public static string Decode(ReadOnlySpan<byte> value) => Encoding.UTF8.GetString(value);
}

/// <summary>The 32-byte inline buffer behind <see cref="FixedString32"/>.</summary>
[InlineArray(FixedString32.Capacity)]
internal struct Utf8Buffer32
{
    private byte _element;

    /// <summary>Gets a writable span over the whole buffer.</summary>
    /// <returns>A span of <see cref="FixedString32.Capacity"/> bytes.</returns>
    public Span<byte> GetSpan() => MemoryMarshal.CreateSpan(ref _element, FixedString32.Capacity);

    /// <summary>Gets a read-only span over the whole buffer.</summary>
    /// <returns>A span of <see cref="FixedString32.Capacity"/> bytes.</returns>
    public readonly ReadOnlySpan<byte> GetReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element), FixedString32.Capacity);
}

/// <summary>The 64-byte inline buffer behind <see cref="FixedString64"/>.</summary>
[InlineArray(FixedString64.Capacity)]
internal struct Utf8Buffer64
{
    private byte _element;

    /// <summary>Gets a writable span over the whole buffer.</summary>
    /// <returns>A span of <see cref="FixedString64.Capacity"/> bytes.</returns>
    public Span<byte> GetSpan() => MemoryMarshal.CreateSpan(ref _element, FixedString64.Capacity);

    /// <summary>Gets a read-only span over the whole buffer.</summary>
    /// <returns>A span of <see cref="FixedString64.Capacity"/> bytes.</returns>
    public readonly ReadOnlySpan<byte> GetReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element), FixedString64.Capacity);
}

/// <summary>The 256-byte inline buffer behind <see cref="FixedString256"/>.</summary>
[InlineArray(FixedString256.Capacity)]
internal struct Utf8Buffer256
{
    private byte _element;

    /// <summary>Gets a writable span over the whole buffer.</summary>
    /// <returns>A span of <see cref="FixedString256.Capacity"/> bytes.</returns>
    public Span<byte> GetSpan() => MemoryMarshal.CreateSpan(ref _element, FixedString256.Capacity);

    /// <summary>Gets a read-only span over the whole buffer.</summary>
    /// <returns>A span of <see cref="FixedString256.Capacity"/> bytes.</returns>
    public readonly ReadOnlySpan<byte> GetReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element), FixedString256.Capacity);
}
