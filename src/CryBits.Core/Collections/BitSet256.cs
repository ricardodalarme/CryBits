using System.Numerics;

namespace CryBits.Core.Collections;

/// <summary>
/// A fixed-capacity set of 256 component or flag bits.
/// </summary>
/// <remarks>
/// <para>
/// The set owns four 64-bit words and is a value type, so it can be stored inside unmanaged
/// components and entity signatures. The default value is the empty set.
/// </para>
/// <para>
/// Bit indices run from 0 to 255 inclusive. Every indexing operation validates its argument, because
/// an out-of-range index would otherwise silently corrupt a neighbouring word.
/// </para>
/// </remarks>
public struct BitSet256 : IEquatable<BitSet256>
{
    /// <summary>The number of bits the set can hold.</summary>
    public const int Capacity = 256;

    private const int WordBits = 64;
    private const int WordCount = Capacity / WordBits;

    private ulong _w0;
    private ulong _w1;
    private ulong _w2;
    private ulong _w3;

    /// <summary>The number of set bits.</summary>
    public readonly int Count =>
        BitOperations.PopCount(_w0)
        + BitOperations.PopCount(_w1)
        + BitOperations.PopCount(_w2)
        + BitOperations.PopCount(_w3);

    /// <summary>Returns <see langword="true"/> when the set contains no bits.</summary>
    public readonly bool IsEmpty => (_w0 | _w1 | _w2 | _w3) == 0;

    /// <summary>Sets a bit.</summary>
    /// <param name="index">The bit index, from 0 to 255 inclusive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside <c>[0, 256)</c>.</exception>
    public void Set(int index)
    {
        ValidateIndex(index);
        var mask = 1UL << (index & (WordBits - 1));

        switch (index >> 6)
        {
            case 0:
                _w0 |= mask;
                break;
            case 1:
                _w1 |= mask;
                break;
            case 2:
                _w2 |= mask;
                break;
            default:
                _w3 |= mask;
                break;
        }
    }

    /// <summary>Clears a bit.</summary>
    /// <param name="index">The bit index, from 0 to 255 inclusive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside <c>[0, 256)</c>.</exception>
    public void Clear(int index)
    {
        ValidateIndex(index);
        var mask = ~(1UL << (index & (WordBits - 1)));

        switch (index >> 6)
        {
            case 0:
                _w0 &= mask;
                break;
            case 1:
                _w1 &= mask;
                break;
            case 2:
                _w2 &= mask;
                break;
            default:
                _w3 &= mask;
                break;
        }
    }

    /// <summary>Tests a bit.</summary>
    /// <param name="index">The bit index, from 0 to 255 inclusive.</param>
    /// <returns><see langword="true"/> when the bit is set.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside <c>[0, 256)</c>.</exception>
    public readonly bool Has(int index)
    {
        ValidateIndex(index);
        var mask = 1UL << (index & (WordBits - 1));

        return (index >> 6) switch
        {
            0 => (_w0 & mask) != 0,
            1 => (_w1 & mask) != 0,
            2 => (_w2 & mask) != 0,
            _ => (_w3 & mask) != 0,
        };
    }

    /// <summary>Clears every bit.</summary>
    public void ClearAll()
    {
        _w0 = 0;
        _w1 = 0;
        _w2 = 0;
        _w3 = 0;
    }

    /// <summary>Adds every bit of another set to this set.</summary>
    /// <param name="other">The set whose bits are added.</param>
    public void UnionWith(in BitSet256 other)
    {
        _w0 |= other._w0;
        _w1 |= other._w1;
        _w2 |= other._w2;
        _w3 |= other._w3;
    }

    /// <summary>Removes every bit that is not also in another set.</summary>
    /// <param name="other">The set to intersect with.</param>
    public void IntersectWith(in BitSet256 other)
    {
        _w0 &= other._w0;
        _w1 &= other._w1;
        _w2 &= other._w2;
        _w3 &= other._w3;
    }

    /// <summary>Removes every bit that is present in another set.</summary>
    /// <param name="other">The set whose bits are removed.</param>
    public void ExceptWith(in BitSet256 other)
    {
        _w0 &= ~other._w0;
        _w1 &= ~other._w1;
        _w2 &= ~other._w2;
        _w3 &= ~other._w3;
    }

    /// <summary>Creates an enumerator over the set bits.</summary>
    /// <returns>An enumerator that yields set indices in ascending order.</returns>
    public readonly Enumerator Enumerate() => new(this);

    /// <summary>Creates an enumerator over the set bits, enabling <c>foreach</c>.</summary>
    /// <returns>An enumerator that yields set indices in ascending order.</returns>
    public readonly Enumerator GetEnumerator() => new(this);

    /// <summary>Returns the word that holds a bit index.</summary>
    private readonly ulong WordAt(int wordIndex) => wordIndex switch
    {
        0 => _w0,
        1 => _w1,
        2 => _w2,
        _ => _w3,
    };

    /// <inheritdoc />
    public readonly bool Equals(BitSet256 other) =>
        _w0 == other._w0 && _w1 == other._w1 && _w2 == other._w2 && _w3 == other._w3;

    /// <inheritdoc />
    public readonly override bool Equals(object? obj) => obj is BitSet256 other && Equals(other);

    /// <summary>Returns a stable hash code for the four words.</summary>
    /// <returns>A hash code that is identical in every process and on every platform.</returns>
    public readonly override int GetHashCode()
    {
        unchecked
        {
            var hash = _w0;
            hash = (hash ^ _w1) * 0x9E3779B97F4A7C15UL;
            hash = (hash ^ _w2) * 0xC2B2AE3D27D4EB4FUL;
            hash = (hash ^ _w3) * 0x85EBCA77C2B2AE63UL;
            return (int)(hash ^ (hash >> 32));
        }
    }

    /// <summary>Compares two sets for equality.</summary>
    /// <param name="left">The first set.</param>
    /// <param name="right">The second set.</param>
    /// <returns><see langword="true"/> when every bit matches.</returns>
    public static bool operator ==(BitSet256 left, BitSet256 right) => left.Equals(right);

    /// <summary>Compares two sets for inequality.</summary>
    /// <param name="left">The first set.</param>
    /// <param name="right">The second set.</param>
    /// <returns><see langword="true"/> when any bit differs.</returns>
    public static bool operator !=(BitSet256 left, BitSet256 right) => !left.Equals(right);

    /// <summary>Rejects bit indices outside the set.</summary>
    private static void ValidateIndex(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"The bit index must be between 0 and {Capacity - 1}.");
        }
    }

    /// <summary>
    /// Enumerates set bits in ascending index order.
    /// </summary>
    /// <remarks>
    /// The enumerator captures a snapshot of the set; mutating the set while enumerating therefore does
    /// not affect the enumeration.
    /// </remarks>
    public struct Enumerator
    {
        private readonly BitSet256 _set;
        private int _next;

        internal Enumerator(BitSet256 set)
        {
            _set = set;
            _next = 0;
            Current = -1;
        }

        /// <summary>The current set bit, or -1 before the first and after the last step.</summary>
        public int Current { get; private set; }

        /// <summary>Advances to the next set bit.</summary>
        /// <returns><see langword="true"/> when another bit was found.</returns>
        public bool MoveNext()
        {
            while (_next < Capacity)
            {
                var wordIndex = _next >> 6;
                var word = _set.WordAt(wordIndex) >> (_next & (WordBits - 1));

                if (word == 0)
                {
                    _next = (wordIndex + 1) * WordBits;
                    continue;
                }

                Current = _next + BitOperations.TrailingZeroCount(word);
                _next = Current + 1;
                return true;
            }

            Current = -1;
            return false;
        }
    }
}
