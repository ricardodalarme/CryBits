using CryBits.Core.Hashing;
using System.Buffers;
using System.Text;

namespace CryBits.Core.Collections;

/// <summary>
/// A bounded UTF-8 string of at most 64 bytes, stored inline.
/// </summary>
/// <remarks>
/// <para>
/// The value owns a <see cref="Capacity"/>-byte buffer and a byte length, so it has no managed
/// references and can live inside unmanaged components. The type is immutable once created.
/// </para>
/// <para>
/// <see cref="From"/> truncates text that does not fit and never splits a UTF-8 multi-byte sequence,
/// so the stored bytes are always valid UTF-8. This is the canonical type for player and NPC names.
/// </para>
/// </remarks>
public readonly struct FixedString64 : IEquatable<FixedString64>
{
    /// <summary>The maximum number of UTF-8 bytes the value can hold.</summary>
    public const int Capacity = 64;

    private readonly Utf8Buffer64 _buffer;
    private readonly byte _length;

    private FixedString64(Utf8Buffer64 buffer, int length)
    {
        _buffer = buffer;
        _length = (byte)length;
    }

    /// <summary>The number of UTF-8 bytes stored.</summary>
    public int Length => _length;

    /// <summary>Returns <see langword="true"/> when the value holds no bytes.</summary>
    public bool IsEmpty => _length == 0;

    /// <summary>Creates a value from a string, truncating it to fit.</summary>
    /// <param name="value">The text to store. Must not be <see langword="null"/>.</param>
    /// <returns>The encoded value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <remarks>Truncation stops before a multi-byte sequence rather than splitting it.</remarks>
    public static FixedString64 From(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var buffer = default(Utf8Buffer64);
        var length = FixedStringText.Encode(value, buffer.GetSpan());
        return new FixedString64(buffer, length);
    }

    /// <summary>Joins two values with a separator, truncating the right side to fit without allocating.</summary>
    /// <param name="first">The value that appears first.</param>
    /// <param name="second">The value that follows the separator.</param>
    /// <param name="separator">The ASCII separator byte, or zero for none.</param>
    /// <returns>The joined value, at most <see cref="Capacity"/> UTF-8 bytes.</returns>
    /// <remarks>Truncation keeps whole UTF-8 sequences and never splits a rune.</remarks>
    public static FixedString64 Join(FixedString64 first, FixedString64 second, byte separator = (byte)' ')
    {
        var buffer = default(Utf8Buffer64);
        Span<byte> destination = buffer.GetSpan();
        ReadOnlySpan<byte> left = first.AsSpan();
        left.CopyTo(destination);
        var length = left.Length;
        if (separator != 0 && length < Capacity)
        {
            destination[length++] = separator;
        }

        ReadOnlySpan<byte> right = second.AsSpan();
        var offset = 0;
        while (offset < right.Length)
        {
            ReadOnlySpan<byte> remaining = right[offset..];
            if (Rune.DecodeFromUtf8(remaining, out _, out var consumed) != OperationStatus.Done
                || length + consumed > Capacity)
            {
                break;
            }

            remaining[..consumed].CopyTo(destination[length..]);
            length += consumed;
            offset += consumed;
        }

        return new FixedString64(buffer, length);
    }

    /// <summary>Gets the stored UTF-8 bytes.</summary>
    /// <returns>A span over the stored bytes.</returns>
    /// <remarks>
    /// The span points at this value's storage. Copy the value into a local before taking a span from a
    /// temporary or a property result, and never keep the span beyond the value's lifetime.
    /// </remarks>
    public ReadOnlySpan<byte> AsSpan() => _buffer.GetReadOnlySpan()[.._length];

    /// <summary>Copies the stored UTF-8 bytes into a destination span.</summary>
    /// <param name="destination">The destination. Must be at least <see cref="Length"/> bytes long.</param>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than <see cref="Length"/>.</exception>
    /// <remarks>
    /// Prefer this over keeping a span from <see cref="AsSpan"/> when the source is a by-value property:
    /// the copy owns no reference to this value's inline storage.
    /// </remarks>
    public void CopyTo(Span<byte> destination)
    {
        if (!TryCopyTo(destination))
        {
            throw new ArgumentException(
                $"The destination must be at least {_length} bytes long.",
                nameof(destination));
        }
    }

    /// <summary>Tries to copy the stored UTF-8 bytes into a destination span.</summary>
    /// <param name="destination">The destination span.</param>
    /// <returns>
    /// <see langword="true"/> when the bytes fit; otherwise <see langword="false"/> and the destination
    /// is left unchanged.
    /// </returns>
    public bool TryCopyTo(Span<byte> destination) => AsSpan().TryCopyTo(destination);

    /// <summary>Decodes the stored bytes into a string.</summary>
    /// <returns>The stored text.</returns>
    public override string ToString() => FixedStringText.Decode(AsSpan());

    /// <inheritdoc />
    public bool Equals(FixedString64 other) => AsSpan().SequenceEqual(other.AsSpan());

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FixedString64 other && Equals(other);

    /// <summary>Returns a stable hash code of the stored bytes.</summary>
    /// <returns>A hash code that is identical in every process and on every platform.</returns>
    public override int GetHashCode() => unchecked((int)XxHash64.Hash(AsSpan()));

    /// <summary>Compares two values for equality.</summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when the stored bytes are identical.</returns>
    public static bool operator ==(FixedString64 left, FixedString64 right) => left.Equals(right);

    /// <summary>Compares two values for inequality.</summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when the stored bytes differ.</returns>
    public static bool operator !=(FixedString64 left, FixedString64 right) => !left.Equals(right);
}
