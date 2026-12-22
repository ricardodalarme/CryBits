using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Presentation.Views;

/// <summary>
/// The presentation view of one inventory slot.
/// </summary>
/// <param name="Item">The item definition the slot holds, or <see cref="ContentId{T}.Empty"/>.</param>
/// <param name="Amount">The number of items in the stack; zero for an empty slot.</param>
public readonly record struct InventorySlotView(ContentId<ItemDefinition> Item, int Amount)
{
    /// <summary>The empty slot.</summary>
    public static readonly InventorySlotView Empty = new(ContentId<ItemDefinition>.Empty, 0);

    /// <summary>Returns whether the slot holds a stack.</summary>
    public bool IsEmpty => Item.IsEmpty || Amount <= 0;
}

/// <summary>
/// The presentation view of an entity's inventory slots.
/// </summary>
/// <remarks>
/// <para>
/// The view is an immutable, slot-ordered snapshot of what the client knows. It is optional on a
/// replica entity: only the local player and entities the server chooses to replicate an inventory
/// for carry one.
/// </para>
/// <para>
/// The slots are stored in an <see cref="ImmutableArray{T}"/> so a view handed to a renderer can
/// never be mutated by a later snapshot.
/// </para>
/// </remarks>
public sealed class InventoryView
{
    private readonly ImmutableArray<InventorySlotView> _slots;

    /// <summary>Creates an inventory view.</summary>
    /// <param name="slots">The slots in slot order.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="slots"/> is the default (uninitialized) array.
    /// </exception>
    public InventoryView(ImmutableArray<InventorySlotView> slots)
    {
        if (slots.IsDefault)
        {
            throw new ArgumentException("The slot collection must be initialized.", nameof(slots));
        }

        _slots = slots;
    }

    /// <summary>The slots in slot order.</summary>
    public ImmutableArray<InventorySlotView> Slots => _slots;

    /// <summary>The number of slots that hold a stack.</summary>
    public int UsedSlotCount
    {
        get
        {
            var count = 0;
            for (var index = 0; index < _slots.Length; index++)
            {
                if (!_slots[index].IsEmpty)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Gets one slot.</summary>
    /// <param name="index">The zero-based slot index.</param>
    /// <returns>The slot view.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the view.</exception>
    public InventorySlotView this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _slots.Length);
            return _slots[index];
        }
    }

    /// <summary>Creates an empty view with <paramref name="capacity"/> empty slots.</summary>
    /// <param name="capacity">The number of slots; must not be negative.</param>
    /// <returns>An inventory view whose slots are all empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is negative.</exception>
    public static InventoryView CreateEmpty(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        var builder = ImmutableArray.CreateBuilder<InventorySlotView>(capacity);
        for (var index = 0; index < capacity; index++)
        {
            builder.Add(InventorySlotView.Empty);
        }

        return new InventoryView(builder.MoveToImmutable());
    }
}
