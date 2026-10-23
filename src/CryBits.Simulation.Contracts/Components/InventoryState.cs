using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CryBits.Simulation.Contracts.Components;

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
    /// <summary>The number of item slots an inventory holds.</summary>
    public const int Capacity = 30;

    private readonly ItemStackBuffer _slots;

    private InventoryState(ItemStackBuffer slots) => _slots = slots;

    /// <summary>Gets the empty inventory, in which every slot is empty.</summary>
    public static InventoryState Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> slots, in slot order.</summary>
    /// <remarks>
    /// The span points at this value's own storage. Copy the component into a local before taking the
    /// span, and never keep the span beyond the value's lifetime.
    /// </remarks>
    public ReadOnlySpan<ItemStack> Slots => _slots.AsReadOnlySpan();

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
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public InventoryState WithSlot(int index, ItemStack slot)
    {
        ValidateIndex(index);

        var slots = _slots;
        slots[index] = slot;
        return new InventoryState(slots);
    }

    /// <summary>Returns a new inventory with the amount of one slot replaced.</summary>
    /// <param name="index">The zero-based slot index.</param>
    /// <param name="amount">The new amount; zero clears the amount but keeps the item.</param>
    /// <returns>A new inventory; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>, or
    /// <paramref name="amount"/> is negative.
    /// </exception>
    public InventoryState WithAmount(int index, int amount)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "An amount cannot be negative.");
        }

        return WithSlot(index, GetSlot(index) with { Amount = amount });
    }

    /// <summary>Returns a new inventory with one slot cleared.</summary>
    /// <param name="index">The zero-based slot index.</param>
    /// <returns>A new inventory; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public InventoryState ClearSlot(int index) => WithSlot(index, ItemStack.Empty);

    /// <summary>Compares two inventories slot by slot.</summary>
    /// <param name="other">The inventory to compare with.</param>
    /// <returns><see langword="true"/> when every slot holds the same stack.</returns>
    public bool Equals(InventoryState other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is InventoryState other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        var slots = Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            hash.Add(slots[index]);
        }

        return hash.ToHashCode();
    }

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

/// <summary>The inline 30-slot storage behind <see cref="InventoryState"/>.</summary>
[InlineArray(InventoryState.Capacity)]
internal struct ItemStackBuffer
{
    private ItemStack _element0;

    /// <summary>Gets a read-only span over every slot.</summary>
    /// <returns>A span of <see cref="InventoryState.Capacity"/> slots.</returns>
    public readonly ReadOnlySpan<ItemStack> AsReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), InventoryState.Capacity);
}
