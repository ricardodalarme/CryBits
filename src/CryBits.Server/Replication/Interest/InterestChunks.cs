using CryBits.Core.Math;

namespace CryBits.Server.Replication.Interest;

/// <summary>
/// Integer chunk-square math used to derive an observer's area of interest.
/// </summary>
/// <remarks>
/// <para>
/// Every set is produced in the same deterministic order: ascending <c>Y</c>, then ascending
/// <c>X</c>. Inserts and removals therefore never change the order, and two observers with the same
/// centre and radius always receive the same sequence.
/// </para>
/// <para>
/// The helpers are allocation-free and never consult a global grid: a chunk coordinate has no
/// meaning without its zone, so each zone owns its own spatial index.
/// </para>
/// </remarks>
internal static class InterestChunks
{
    /// <summary>Returns the number of chunks in a square of the given radius.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="radiusChunks"/> is negative.</exception>
    /// <exception cref="OverflowException">The square does not fit in <see cref="int"/>.</exception>
    internal static int Count(int radiusChunks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radiusChunks);

        var edge = checked((radiusChunks * 2) + 1);
        return checked(edge * edge);
    }

    /// <summary>Fills a square of chunks around a centre, ascending on <c>Y</c> then <c>X</c>.</summary>
    /// <param name="center">The centre chunk, included in the square.</param>
    /// <param name="radiusChunks">The Chebyshev radius, in chunks.</param>
    /// <param name="destination">The buffer that receives the chunks.</param>
    /// <returns>The number of chunks written.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="destination"/> is smaller than <see cref="Count"/>.
    /// </exception>
    /// <exception cref="OverflowException">A coordinate does not fit in <see cref="int"/>.</exception>
    internal static int Fill(ChunkCoord center, int radiusChunks, Span<ChunkCoord> destination)
    {
        var count = Count(radiusChunks);
        if (destination.Length < count)
        {
            throw new ArgumentException(
                $"The destination holds {destination.Length} chunks but {count} are required.",
                nameof(destination)
            );
        }

        var minX = checked(center.X - radiusChunks);
        var minY = checked(center.Y - radiusChunks);
        var edge = checked((radiusChunks * 2) + 1);

        var write = 0;
        for (var y = 0; y < edge; y++)
        {
            for (var x = 0; x < edge; x++)
            {
                destination[write++] = new ChunkCoord(minX + x, minY + y);
            }
        }

        return write;
    }

    /// <summary>Returns the number of chunks in a ring between two square radii.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A radius is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="innerRadius"/> exceeds <paramref name="outerRadius"/>.</exception>
    internal static int RingCount(int innerRadius, int outerRadius)
    {
        if (innerRadius > outerRadius)
        {
            throw new ArgumentException(
                $"The inner radius {innerRadius} exceeds the outer radius {outerRadius}.",
                nameof(innerRadius)
            );
        }

        return checked(Count(outerRadius) - Count(innerRadius));
    }

    /// <summary>Fills the chunks outside an inner square and inside an outer square.</summary>
    /// <param name="center">The centre chunk of both squares.</param>
    /// <param name="innerRadius">The base radius; its square is excluded.</param>
    /// <param name="outerRadius">The extended radius; its square is the outer bound.</param>
    /// <param name="destination">The buffer that receives the ring, ascending on <c>Y</c> then <c>X</c>.</param>
    /// <returns>The number of chunks written.</returns>
    internal static int FillRing(ChunkCoord center, int innerRadius, int outerRadius, Span<ChunkCoord> destination)
    {
        var count = RingCount(innerRadius, outerRadius);
        if (destination.Length < count)
        {
            throw new ArgumentException(
                $"The destination holds {destination.Length} chunks but {count} are required.",
                nameof(destination)
            );
        }

        var outerEdge = checked((outerRadius * 2) + 1);
        var minX = checked(center.X - outerRadius);
        var minY = checked(center.Y - outerRadius);
        var inner = innerRadius;

        var write = 0;
        for (var y = 0; y < outerEdge; y++)
        {
            for (var x = 0; x < outerEdge; x++)
            {
                var dx = x - outerRadius;
                var dy = y - outerRadius;
                if (dx >= -inner && dx <= inner && dy >= -inner && dy <= inner)
                {
                    continue;
                }

                destination[write++] = new ChunkCoord(checked(minX + x), checked(minY + y));
            }
        }

        return write;
    }

    /// <summary>Returns the Chebyshev distance between two chunks.</summary>
    /// <remarks>Coordinates use <see cref="long"/> internally so an extreme coordinate cannot overflow.</remarks>
    internal static int Distance(ChunkCoord left, ChunkCoord right)
    {
        var dx = Math.Abs((long)left.X - right.X);
        var dy = Math.Abs((long)left.Y - right.Y);
        var distance = Math.Max(dx, dy);
        return distance > int.MaxValue ? int.MaxValue : (int)distance;
    }
}
