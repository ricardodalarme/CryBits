using CryBits.Gameplay.Shared.Components;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CryBits.Gameplay.Shared.Inventory;

/// <summary>
/// The fixed slot storage of an inventory, carried inline so the component stays unmanaged.
/// </summary>
/// <remarks>
/// Every mutation copies the buffer and returns a new <see cref="InventoryState"/>, so a component read
/// never observes a change made through another reference. Equality compares every slot, because an
/// inline-array field has no usable built-in equality.
/// </remarks>
public readonly struct InventoryState : IEquatable<InventoryState>
{
    /// <summary>The most slots a bag can have. A game chooses its own size in its rules.</summary>
    public const int Capacity = CryBits.Content.Rules.SizeRules.MaxBagSlots;

    private readonly ItemStackBuffer _slots;

    private InventoryState(ItemStackBuffer slots) => _slots = slots;

    /// <summary>Gets the empty inventory, in which every slot is empty.</summary>
    public static InventoryState Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> slots, in slot order.</summary>
    /// <remarks>
    /// The span aliases this value's own inline storage; it does not own or copy the slots. Never store
    /// the span past the lifetime of the value it was taken from, and never use one span after a
    /// different value has been assigned to the same variable. Use <see cref="CopySlotsTo"/> to retain
    /// an independent copy.
    /// </remarks>
    public ReadOnlySpan<ItemStack> Slots => _slots.AsReadOnlySpan();

    /// <summary>Gets the number of slots that hold a non-empty stack.</summary>
    public int UsedSlotCount
    {
        get
        {
            var count = 0;
            var slots = Slots;

            for (var index = 0; index < slots.Length; index++)
            {
                if (!slots[index].IsEmpty)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Gets the stack in one slot.</summary>
    /// <param name="index">The zero-based slot index.</param>
    /// <returns>The stack in the slot, or <see cref="ItemStack.Empty"/> when the slot is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public ItemStack GetSlot(int index)
    {
        ValidateIndex(index);
        return _slots[index];
    }

    /// <summary>Returns a new inventory with one slot replaced.</summary>
    /// <param name="index">The zero-based slot index.</param>
    /// <param name="slot">The stack to store, or <see cref="ItemStack.Empty"/> to clear the slot.</param>
    /// <returns>A new inventory; this value is unchanged.</returns>
    /// <remarks>
    /// A stack without an item or without a positive amount is stored as <see cref="ItemStack.Empty"/>,
    /// so an inventory can never hold a non-canonical empty slot. A negative amount is rejected by the
    /// <see cref="ItemStack"/> constructor before it reaches the slot.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public InventoryState WithSlot(int index, ItemStack slot)
    {
        ValidateIndex(index);

        var slots = _slots;
        slots[index] = slot.IsEmpty ? ItemStack.Empty : slot;
        return new InventoryState(slots);
    }

    /// <summary>Returns a new inventory with the amount of one slot replaced.</summary>
    /// <param name="index">The zero-based slot index.</param>
    /// <param name="amount">
    /// The new amount. Zero on a filled slot clears the slot; a positive amount is only valid on a filled
    /// slot.
    /// </param>
    /// <returns>A new inventory; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>, or
    /// <paramref name="amount"/> is negative.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="amount"/> is positive but the slot is empty, because an amount without an item is
    /// not a meaningful stack.
    /// </exception>
    public InventoryState WithAmount(int index, int amount)
    {
        ValidateIndex(index);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        var current = _slots[index];

        if (current.IsEmpty)
        {
            if (amount > 0)
            {
                throw new InvalidOperationException(
                    $"Inventory slot {index} is empty, so it cannot be given an amount of {amount}.");
            }

            return this;
        }

        return WithSlot(index, new ItemStack(current.Item, amount));
    }

    /// <summary>Returns a new inventory with one slot cleared.</summary>
    /// <param name="index">The zero-based slot index.</param>
    /// <returns>A new inventory; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public InventoryState ClearSlot(int index) => WithSlot(index, ItemStack.Empty);

    /// <summary>Copies every slot into an independent destination buffer.</summary>
    /// <param name="destination">
    /// The buffer to fill; it must hold at least <see cref="Capacity"/> slots. Slots beyond
    /// <see cref="Capacity"/> are left untouched.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="destination"/> holds fewer than <see cref="Capacity"/> slots.
    /// </exception>
    /// <remarks>
    /// Use this to retain a snapshot that outlives the <see cref="InventoryState"/> value, because the
    /// <see cref="Slots"/> span aliases this value's inline storage.
    /// </remarks>
    public void CopySlotsTo(Span<ItemStack> destination)
    {
        if (destination.Length < Capacity)
        {
            throw new ArgumentException(
                $"The destination must hold at least {Capacity} slots, but it holds {destination.Length}.",
                nameof(destination));
        }

        Slots.CopyTo(destination);
    }

    /// <summary>Compares two inventories slot by slot.</summary>
    /// <param name="other">The inventory to compare with.</param>
    /// <returns><see langword="true"/> when every slot holds the same stack.</returns>
    public bool Equals(InventoryState other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is InventoryState other && Equals(other);

    /// <inheritdoc />
    /// <remarks>
    /// The hash is a process-stable <c>XxHash64</c> over every slot, so it is safe to persist or compare
    /// across processes.
    /// </remarks>
    public override int GetHashCode() => ComponentValueHash.HashItems(Slots);

    /// <summary>Compares two inventories for equality.</summary>
    /// <param name="left">The first inventory.</param>
    /// <param name="right">The second inventory.</param>
    /// <returns><see langword="true"/> when every slot holds the same stack.</returns>
    public static bool operator ==(InventoryState left, InventoryState right) => left.Equals(right);

    /// <summary>Compares two inventories for inequality.</summary>
    /// <param name="left">The first inventory.</param>
    /// <param name="right">The second inventory.</param>
    /// <returns><see langword="true"/> when at least one slot differs.</returns>
    public static bool operator !=(InventoryState left, InventoryState right) => !left.Equals(right);

    private static void ValidateIndex(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"An inventory slot index must be smaller than {Capacity}.");
        }
    }
}

/// <summary>The inline slot storage behind <see cref="InventoryState"/>.</summary>
[InlineArray(InventoryState.Capacity)]
internal struct ItemStackBuffer
{
    private ItemStack _element0;

    /// <summary>Gets a read-only span over every slot.</summary>
    /// <returns>A span of <see cref="InventoryState.Capacity"/> slots.</returns>
    public readonly ReadOnlySpan<ItemStack> AsReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), InventoryState.Capacity);
}
