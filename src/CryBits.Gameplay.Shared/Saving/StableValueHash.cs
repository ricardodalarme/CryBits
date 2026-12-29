using System.Buffers.Binary;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Saving;

/// <summary>
/// Primitive process-stable hashing helpers used by gameplay component value types.
/// </summary>
/// <remarks>
/// <para>
/// Component hashes are persisted and compared across processes, so they must not depend on
/// <see cref="HashCode"/> or on randomized string hashing. Every value is written field by field, in
/// a fixed little-endian layout, and hashed with <see cref="XxHash64"/>.
/// </para>
/// <para>
/// Fields are hashed individually instead of hashing raw struct bytes: padding bytes are
/// indeterminate and would make an otherwise equal value hash differently.
/// </para>
/// </remarks>
internal static class StableValueHash
{
    public const int GuidSize = 16;
    public const int Int32Size = 4;

    /// <summary>Returns a process-stable 32-bit hash of an ordered sequence of integers.</summary>
    /// <param name="values">The integers to hash, in order.</param>
    /// <returns>A process-stable 32-bit hash.</returns>
    public static int HashInts(ReadOnlySpan<int> values)
    {
        Span<byte> buffer = stackalloc byte[values.Length * Int32Size];
        for (var index = 0; index < values.Length; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer[(index * Int32Size)..], values[index]);
        }

        return ToHash(buffer);
    }

    public static void WriteHandle(Span<byte> destination, EntityHandle handle)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination, handle.Index);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..], handle.Generation);
    }

    public static int ToHash(ReadOnlySpan<byte> buffer) => unchecked((int)XxHash64.Hash(buffer));
}
