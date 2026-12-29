using System.Collections.Immutable;
using System.Numerics;

namespace CryBits.Content.Maps.Tiles;

/// <summary>
/// An immutable 1024-bit collision mask for one 32×32-tile chunk.
/// </summary>
/// <remarks>
/// <para>
/// The mask is stored as 16 <see cref="ulong"/> words in ascending local-index order: tile local index
/// <c>i</c> is bit <c>i % 64</c> of word <c>i / 64</c>, counting bits from the least-significant bit,
/// using the same row-major local index as <see cref="TileGeometry.LocalIndex(int, int)"/>. A set bit
/// means the tile blocks movement. The value is an in-memory bit mask, not a byte-order-sensitive wire
/// representation; a serializer that emits the words must fix its own endianness.
/// </para>
/// <para>
/// Instances are immutable. <see cref="WithBlocked"/> returns a new mask and never mutates the
/// current one, so a published map chunk can be shared across threads.
/// </para>
/// </remarks>
public sealed class CollisionMask
{
    /// <summary>The number of tiles covered by one mask.</summary>
    public const int Length = TileGeometry.TilesPerChunk;

    /// <summary>The number of 64-bit words in one mask.</summary>
    public const int WordCount = Length / 64;

    private readonly ImmutableArray<ulong> _words;

    /// <summary>Creates a collision mask from words in ascending local-index order.</summary>
    /// <param name="words">The words to copy. Must contain exactly <see cref="WordCount"/> entries.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="words"/> does not contain exactly <see cref="WordCount"/> entries.
    /// </exception>
    public CollisionMask(ImmutableArray<ulong> words)
    {
        words = ContentArrays.Normalize(words);
        if (words.Length != WordCount)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"A collision mask must contain exactly {WordCount} words, but it contains {words.Length}."
                ),
                nameof(words)
            );
        }

        _words = words;
    }

    /// <summary>The mask in which every tile is walkable.</summary>
    public static CollisionMask Empty { get; } = new(ImmutableArray.Create(new ulong[WordCount]));

    /// <summary>The number of blocked tiles in the mask.</summary>
    public int Count
    {
        get
        {
            var count = 0;
            foreach (var word in _words)
            {
                count += BitOperations.PopCount(word);
            }

            return count;
        }
    }

    /// <summary>Determines whether a chunk-local tile is blocked.</summary>
    /// <param name="localX">The horizontal tile index inside the chunk, from 0 through 31.</param>
    /// <param name="localY">The vertical tile index inside the chunk, from 0 through 31.</param>
    /// <returns><see langword="true"/> when the tile blocks movement.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="localX"/> or <paramref name="localY"/> is outside the chunk.
    /// </exception>
    public bool IsBlocked(int localX, int localY) => IsBlockedAt(TileGeometry.LocalIndex(localX, localY));

    /// <summary>Returns a mask in which one chunk-local tile is blocked or walkable.</summary>
    /// <param name="localX">The horizontal tile index inside the chunk, from 0 through 31.</param>
    /// <param name="localY">The vertical tile index inside the chunk, from 0 through 31.</param>
    /// <param name="blocked"><see langword="true"/> to block the tile; <see langword="false"/> to clear it.</param>
    /// <returns>
    /// This instance when the tile already has the requested state; otherwise a new mask with the
    /// bit changed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="localX"/> or <paramref name="localY"/> is outside the chunk.
    /// </exception>
    public CollisionMask WithBlocked(int localX, int localY, bool blocked)
    {
        var localIndex = TileGeometry.LocalIndex(localX, localY);
        var wordIndex = localIndex / 64;
        var bit = 1UL << (localIndex % 64);
        var current = _words[wordIndex];

        if ((current & bit) != 0 == blocked)
        {
            return this;
        }

        var updated = blocked ? current | bit : current & ~bit;
        return new CollisionMask(_words.SetItem(wordIndex, updated));
    }

    /// <summary>Writes the mask words to a destination span.</summary>
    /// <param name="destination">The destination span. Must be at least <see cref="WordCount"/> entries long.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="destination"/> is shorter than <see cref="WordCount"/> entries.
    /// </exception>
    public void WriteTo(Span<ulong> destination)
    {
        if (destination.Length < WordCount)
        {
            throw new ArgumentException(
                FormattableString.Invariant($"The destination must hold at least {WordCount} words."),
                nameof(destination)
            );
        }

        for (var i = 0; i < WordCount; i++)
        {
            destination[i] = _words[i];
        }
    }

    /// <summary>Determines whether a chunk-local index is blocked.</summary>
    /// <param name="localIndex">The local tile index in the range 0 through 1023.</param>
    /// <returns><see langword="true"/> when the tile blocks movement.</returns>
    private bool IsBlockedAt(int localIndex)
    {
        TileGeometry.ValidateLocalIndex(localIndex);
        return (_words[localIndex / 64] & (1UL << (localIndex % 64))) != 0;
    }
}
