using System.Buffers.Binary;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Inventory;

/// <summary>
/// A bounded stack of one item.
/// </summary>
/// <remarks>
/// <para>
/// The stack is the unit stored in inventory, equipment, and hotbar slots. An empty stack is
/// <see cref="Empty"/>, which holds no item and no amount; the slot collections use it instead of a
/// nullable reference or a sentinel identity.
/// </para>
/// <para>
/// The constructor enforces a canonical empty value: a stack without an item, or with an amount of
/// zero, is stored as <see cref="Empty"/>. A negative amount is a programming error and is rejected
/// instead of being silently normalized, so a caller cannot lose inventory through an arithmetic bug.
/// </para>
/// </remarks>
public readonly struct ItemStack : IEquatable<ItemStack>
{
#pragma warning disable IDE0032 // The fields keep the serialized struct layout.
    private readonly ContentId<ItemDefinition> _item;
    private readonly int _amount;
#pragma warning restore IDE0032

    /// <summary>Creates an item stack.</summary>
    /// <param name="item">The item definition the stack holds, or <see cref="ContentId{T}.Empty"/>.</param>
    /// <param name="amount">The number of items in the stack; zero produces <see cref="Empty"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is negative.</exception>
    public ItemStack(ContentId<ItemDefinition> item, int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        if (item.IsEmpty || amount == 0)
        {
            _item = default;
            _amount = 0;
            return;
        }

        _item = item;
        _amount = amount;
    }

    /// <summary>The empty stack, which holds no item.</summary>
    public static ItemStack Empty => default;

    /// <summary>Gets the item definition the stack holds, or <see cref="ContentId{T}.Empty"/> when empty.</summary>
    public ContentId<ItemDefinition> Item => _item;

    /// <summary>Gets the number of items in the stack; zero when the stack is empty.</summary>
    public int Amount => _amount;

    /// <summary>Gets a value indicating whether this stack holds no item or no positive amount.</summary>
    public bool IsEmpty => _item.IsEmpty || _amount <= 0;

    /// <summary>Compares two stacks by item and amount.</summary>
    /// <param name="other">The stack to compare with.</param>
    /// <returns><see langword="true"/> when both stacks hold the same item and amount.</returns>
    public bool Equals(ItemStack other) => _item.Equals(other._item) && _amount == other._amount;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ItemStack other && Equals(other);

    /// <inheritdoc />
    /// <remarks>
    /// The hash is a process-stable <c>XxHash64</c> over the identity and amount, so it is safe to
    /// persist or compare across processes.
    /// </remarks>
    public override int GetHashCode() => Hash(this);

    /// <summary>Hashes one item stack with a process-stable 32-bit digest.</summary>
    internal static int Hash(ItemStack stack)
    {
        const int EntrySize = StableValueHash.GuidSize + StableValueHash.Int32Size;
        Span<byte> buffer = stackalloc byte[EntrySize];
        Write(buffer, stack);
        return StableValueHash.ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of item stacks with a process-stable 32-bit digest.</summary>
    internal static int HashAll(ReadOnlySpan<ItemStack> slots)
    {
        const int EntrySize = StableValueHash.GuidSize + StableValueHash.Int32Size;
        Span<byte> buffer = stackalloc byte[slots.Length * EntrySize];
        for (var index = 0; index < slots.Length; index++)
        {
            Write(buffer[(index * EntrySize)..], slots[index]);
        }

        return StableValueHash.ToHash(buffer);
    }

    private static void Write(Span<byte> destination, ItemStack stack)
    {
        stack.Item.Value.TryWriteBytes(destination);
        BinaryPrimitives.WriteInt32LittleEndian(destination[StableValueHash.GuidSize..], stack.Amount);
    }

    /// <summary>Compares two stacks for equality.</summary>
    /// <param name="left">The first stack.</param>
    /// <param name="right">The second stack.</param>
    /// <returns><see langword="true"/> when both stacks hold the same item and amount.</returns>
    public static bool operator ==(ItemStack left, ItemStack right) => left.Equals(right);

    /// <summary>Compares two stacks for inequality.</summary>
    /// <param name="left">The first stack.</param>
    /// <param name="right">The second stack.</param>
    /// <returns><see langword="true"/> when the stacks differ.</returns>
    public static bool operator !=(ItemStack left, ItemStack right) => !left.Equals(right);
}
