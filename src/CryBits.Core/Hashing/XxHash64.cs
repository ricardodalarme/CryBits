using System.Buffers.Binary;
using System.Numerics;

namespace CryBits.Core.Hashing;

/// <summary>
/// The reference xxHash64 non-cryptographic hash.
/// </summary>
/// <remarks>
/// <para>
/// The implementation follows the published xxHash specification exactly, so digests match other
/// xxHash64 implementations for the same input and seed. It is used for fast, stable fingerprints
/// (state hashing, dictionary distribution) and never for integrity or security decisions; use
/// <see cref="ContentHash"/> for content identity.
/// </para>
/// <para>
/// All reads are little-endian and independent of host endianness, so digests are identical on every
/// platform.
/// </para>
/// </remarks>
public static class XxHash64
{
    private const ulong Prime1 = 0x9E3779B185EBCA87UL;
    private const ulong Prime2 = 0xC2B2AE3D27D4EB4FUL;
    private const ulong Prime3 = 0x165667B19E3779F9UL;
    private const ulong Prime4 = 0x85EBCA77C2B2AE63UL;
    private const ulong Prime5 = 0x27D4EB2F165667C5UL;

    /// <summary>Computes the xxHash64 digest of a byte sequence.</summary>
    /// <param name="data">The bytes to hash. May be empty.</param>
    /// <param name="seed">The hash seed. Zero is the conventional default.</param>
    /// <returns>The 64-bit digest.</returns>
    public static ulong Hash(ReadOnlySpan<byte> data, ulong seed = 0)
    {
        unchecked
        {
            var length = data.Length;
            var offset = 0;
            ulong accumulator;

            if (length >= 32)
            {
                var v1 = seed + Prime1 + Prime2;
                var v2 = seed + Prime2;
                var v3 = seed;
                var v4 = seed - Prime1;

                while (offset <= length - 32)
                {
                    v1 = Round(v1, BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]));
                    v2 = Round(v2, BinaryPrimitives.ReadUInt64LittleEndian(data[(offset + 8)..]));
                    v3 = Round(v3, BinaryPrimitives.ReadUInt64LittleEndian(data[(offset + 16)..]));
                    v4 = Round(v4, BinaryPrimitives.ReadUInt64LittleEndian(data[(offset + 24)..]));
                    offset += 32;
                }

                accumulator =
                    BitOperations.RotateLeft(v1, 1)
                    + BitOperations.RotateLeft(v2, 7)
                    + BitOperations.RotateLeft(v3, 12)
                    + BitOperations.RotateLeft(v4, 18);

                accumulator = MergeRound(accumulator, v1);
                accumulator = MergeRound(accumulator, v2);
                accumulator = MergeRound(accumulator, v3);
                accumulator = MergeRound(accumulator, v4);
            }
            else
            {
                accumulator = seed + Prime5;
            }

            accumulator += (ulong)length;

            // The tail loops compare `length - offset` instead of `offset + 8` / `offset + 4`.
            // `offset` is an int, so on a span longer than 2 GiB a wrapped `offset + 8` could turn
            // negative and either skip a stripe that is present or read past the end. The subtraction
            // form cannot overflow, because `0 <= offset <= length` holds throughout the loop.
            while (length - offset >= 8)
            {
                accumulator ^= Round(0, BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]));
                accumulator = (BitOperations.RotateLeft(accumulator, 27) * Prime1) + Prime4;
                offset += 8;
            }

            if (length - offset >= 4)
            {
                accumulator ^= BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]) * Prime1;
                accumulator = (BitOperations.RotateLeft(accumulator, 23) * Prime2) + Prime3;
                offset += 4;
            }

            while (offset < length)
            {
                accumulator ^= data[offset] * Prime5;
                accumulator = BitOperations.RotateLeft(accumulator, 11) * Prime1;
                offset++;
            }

            return Avalanche(accumulator);
        }
    }

    /// <summary>Computes the xxHash64 digest of a single 64-bit value.</summary>
    /// <param name="value">The value, hashed as its eight little-endian bytes.</param>
    /// <returns>The 64-bit digest with a zero seed.</returns>
    public static ulong Hash(ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return Hash(bytes);
    }

    /// <summary>Consumes one 64-bit stripe into an accumulator.</summary>
    private static ulong Round(ulong accumulator, ulong input)
    {
        unchecked
        {
            accumulator += input * Prime2;
            accumulator = BitOperations.RotateLeft(accumulator, 31);
            return accumulator * Prime1;
        }
    }

    /// <summary>Merges one stripe accumulator into the running hash.</summary>
    private static ulong MergeRound(ulong accumulator, ulong value)
    {
        unchecked
        {
            accumulator ^= Round(0, value);
            return (accumulator * Prime1) + Prime4;
        }
    }

    /// <summary>Applies the final xxHash64 avalanche.</summary>
    private static ulong Avalanche(ulong hash)
    {
        unchecked
        {
            hash ^= hash >> 33;
            hash *= Prime2;
            hash ^= hash >> 29;
            hash *= Prime3;
            hash ^= hash >> 32;
            return hash;
        }
    }
}
