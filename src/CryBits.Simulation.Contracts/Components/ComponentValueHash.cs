using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using System.Buffers.Binary;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The process-stable hashing used by the component value types.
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
internal static class ComponentValueHash
{
    private const int GuidSize = 16;
    private const int Int32Size = 4;
    private const int EntrySize = GuidSize + Int32Size;

    /// <summary>Hashes one item stack.</summary>
    /// <param name="stack">The stack to hash.</param>
    /// <returns>A process-stable 32-bit hash of the item identity and amount.</returns>
    public static int HashItem(ItemStack stack)
    {
        Span<byte> buffer = stackalloc byte[EntrySize];
        WriteItem(buffer, stack);
        return ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of item stacks.</summary>
    /// <param name="slots">The stacks to hash, in slot order.</param>
    /// <returns>A process-stable 32-bit hash of every slot.</returns>
    public static int HashItems(ReadOnlySpan<ItemStack> slots)
    {
        Span<byte> buffer = stackalloc byte[slots.Length * EntrySize];

        for (var index = 0; index < slots.Length; index++)
        {
            WriteItem(buffer[(index * EntrySize)..], slots[index]);
        }

        return ToHash(buffer);
    }

    /// <summary>Hashes one hotbar binding.</summary>
    /// <param name="slot">The binding to hash.</param>
    /// <returns>A process-stable 32-bit hash of the item identity and slot kind.</returns>
    public static int HashHotbarSlot(HotbarSlot slot)
    {
        Span<byte> buffer = stackalloc byte[EntrySize];
        WriteHotbarSlot(buffer, slot);
        return ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of hotbar bindings.</summary>
    /// <param name="slots">The bindings to hash, in slot order.</param>
    /// <returns>A process-stable 32-bit hash of every binding.</returns>
    public static int HashHotbarSlots(ReadOnlySpan<HotbarSlot> slots)
    {
        Span<byte> buffer = stackalloc byte[slots.Length * EntrySize];

        for (var index = 0; index < slots.Length; index++)
        {
            WriteHotbarSlot(buffer[(index * EntrySize)..], slots[index]);
        }

        return ToHash(buffer);
    }

    private static void WriteItem(Span<byte> destination, ItemStack stack)
    {
        stack.Item.Value.TryWriteBytes(destination);
        BinaryPrimitives.WriteInt32LittleEndian(destination[GuidSize..], stack.Amount);
    }

    private static void WriteHotbarSlot(Span<byte> destination, HotbarSlot slot)
    {
        slot.Item.Value.TryWriteBytes(destination);
        BinaryPrimitives.WriteInt32LittleEndian(destination[GuidSize..], (int)slot.Type);
    }

    private static int ToHash(ReadOnlySpan<byte> buffer) => unchecked((int)XxHash64.Hash(buffer));
}
