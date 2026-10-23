using System.Buffers.Binary;
using System.Text;

namespace CryBits.Core.Hashing;

/// <summary>
/// Incremental canonical state hasher used to fingerprint simulation state.
/// </summary>
/// <remarks>
/// <para>
/// The hasher consumes an ordered byte stream. Appending the same bytes always produces the same
/// <see cref="Value"/>, regardless of how the appends are grouped: appending two bytes in one call is
/// identical to appending them one at a time. Changing the order of the appends, or any appended
/// value, changes the result.
/// </para>
/// <para>
/// Integers are appended little-endian, so a state hash is comparable across platforms with
/// different endianness. Values are mixed with 64-bit unsigned arithmetic only.
/// </para>
/// <para>
/// The hasher is a raw byte stream with no field boundaries. <see cref="Append(string)"/> appends the
/// UTF-8 bytes alone, so concatenation is ambiguous: appending <c>"ab"</c> then <c>"c"</c> produces the
/// same value as appending <c>"a"</c> then <c>"bc"</c>. A caller that hashes variable-length strings
/// next to other fields must frame them; use <see cref="AppendLengthPrefixed"/> for state fields, or
/// <see cref="AppendTag"/> where a fixed discriminator is enough. The raw overload is kept unchanged so
/// existing digests stay valid.
/// </para>
/// <para>
/// This is a fingerprint for desync detection, not a cryptographic digest. Use
/// <see cref="ContentHash"/> when identity must be collision-resistant.
/// </para>
/// </remarks>
public struct StateHasher
{
    private const ulong MixA = 0xBF58476D1CE4E5B9UL;
    private const ulong MixB = 0x94D049BB133111EBUL;
    private const ulong Golden = 0x9E3779B97F4A7C15UL;
    private const int WordSize = 8;

    private ulong _hash;
    private ulong _pending;
    private int _pendingCount;

    /// <summary>The current fingerprint of every byte appended so far.</summary>
    /// <remarks>
    /// Reading the value does not consume or clear the hasher; further appends continue the same
    /// stream. A hasher that has consumed no bytes has a stable, non-zero value.
    /// </remarks>
    public readonly ulong Value
    {
        get
        {
            var mixed = Mix(Golden ^ _hash ^ _pending);
            return Mix(mixed ^ (ulong)_pendingCount);
        }
    }

    /// <summary>Appends a byte sequence.</summary>
    /// <param name="data">The bytes to append in order. May be empty.</param>
    public void Append(ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            Append(value);
        }
    }

    /// <summary>Appends one byte.</summary>
    /// <param name="value">The byte to append.</param>
    /// <remarks>
    /// An untyped integer literal such as <c>Append(1)</c> binds to <see cref="Append(int)"/> and
    /// appends four bytes. Cast to <see cref="byte"/> when a single byte is intended.
    /// </remarks>
    public void Append(byte value)
    {
        unchecked
        {
            _pending |= (ulong)value << (_pendingCount * 8);
            _pendingCount++;

            if (_pendingCount == WordSize)
            {
                MixWord(_pending);
                _pending = 0;
                _pendingCount = 0;
            }
        }
    }

    /// <summary>Appends a 16-bit unsigned value in little-endian order.</summary>
    /// <param name="value">The value to append.</param>
    public void Append(ushort value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        Append(buffer);
    }

    /// <summary>Appends a 32-bit signed value in little-endian order.</summary>
    /// <param name="value">The value to append.</param>
    public void Append(int value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        Append(buffer);
    }

    /// <summary>Appends a 32-bit unsigned value in little-endian order.</summary>
    /// <param name="value">The value to append.</param>
    public void Append(uint value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        Append(buffer);
    }

    /// <summary>Appends a 64-bit signed value in little-endian order.</summary>
    /// <param name="value">The value to append.</param>
    public void Append(long value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
        Append(buffer);
    }

    /// <summary>Appends a 64-bit unsigned value in little-endian order.</summary>
    /// <param name="value">The value to append.</param>
    public void Append(ulong value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);
        Append(buffer);
    }

    /// <summary>Appends the UTF-8 encoding of a string.</summary>
    /// <param name="value">The string to append. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <remarks>Invalid UTF-16 is replaced with U+FFFD exactly as <see cref="Encoding.UTF8"/> does.</remarks>
    public void Append(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length == 0)
        {
            return;
        }

        if (value.Length <= 256)
        {
            Span<byte> buffer = stackalloc byte[1024];
            var written = Encoding.UTF8.GetBytes(value, buffer);
            Append(buffer[..written]);
            return;
        }

        Append(Encoding.UTF8.GetBytes(value));
    }

    /// <summary>Appends the UTF-8 encoding of a string framed by its byte length.</summary>
    /// <param name="value">The string to append. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// <para>
    /// The byte length is appended first as a little-endian <see cref="uint"/>, then the UTF-8 bytes,
    /// so two adjacent length-prefixed strings can always be told apart. Use this overload for
    /// variable-length state fields such as names, chat text, and asset paths.
    /// </para>
    /// <para>
    /// An empty string appends a single zero length word and never appends nothing. A
    /// <see langword="null"/> string is rejected rather than silently encoded as empty, so callers
    /// cannot mistake one for the other. Invalid UTF-16 is replaced with U+FFFD exactly as
    /// <see cref="Encoding.UTF8"/> does.
    /// </para>
    /// </remarks>
    public void AppendLengthPrefixed(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length == 0)
        {
            Append(0u);
            return;
        }

        if (value.Length <= 256)
        {
            Span<byte> buffer = stackalloc byte[1024];
            var written = Encoding.UTF8.GetBytes(value, buffer);
            Append((uint)written);
            Append(buffer[..written]);
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        Append((uint)bytes.Length);
        Append(bytes);
    }

    /// <summary>Appends a 32-bit domain tag in little-endian order.</summary>
    /// <param name="tag">The tag, typically a stream id or a field discriminator.</param>
    /// <remarks>
    /// A tag keeps two otherwise identical field sequences apart, for example the same entity state
    /// hashed for a different <see cref="CryBits.Core.Determinism.RandomStream"/>. It appends exactly
    /// the four little-endian bytes of <see cref="Append(uint)"/>; the separate name records the intent
    /// at the call site so unframed field sequences are easy to spot in review.
    /// </remarks>
    public void AppendTag(uint tag) => Append(tag);

    /// <summary>Resets the hasher to its initial state.</summary>
    public void Reset()
    {
        _hash = 0;
        _pending = 0;
        _pendingCount = 0;
    }

    /// <summary>Mixes one complete little-endian word into the running hash.</summary>
    private void MixWord(ulong word)
    {
        unchecked
        {
            var z = (_hash ^ word) + Golden;
            z = (z ^ (z >> 30)) * MixA;
            z = (z ^ (z >> 27)) * MixB;
            _hash = z ^ (z >> 31);
        }
    }

    /// <summary>Applies the SplitMix64 finalizer to a value.</summary>
    private static ulong Mix(ulong value)
    {
        unchecked
        {
            var z = value;
            z = (z ^ (z >> 30)) * MixA;
            z = (z ^ (z >> 27)) * MixB;
            return z ^ (z >> 31);
        }
    }
}
