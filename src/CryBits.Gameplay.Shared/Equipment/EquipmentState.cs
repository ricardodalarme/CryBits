using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Components;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Equipment;

/// <summary>
/// The item worn in each <see cref="EquipmentSlot"/>.
/// </summary>
/// <remarks>
/// The six slots are stored inline and indexed by <see cref="EquipmentSlot"/>, so the component stays
/// unmanaged. Every mutation copies the buffer and returns a new value, and equality compares every
/// slot.
/// </remarks>
[Component("rpg.equipment", SeenBy = Audience.Everyone)]
public readonly struct EquipmentState : IEquatable<EquipmentState>
{
    /// <summary>The number of equipment slots: six built-in slots and room for content-defined ones.</summary>
    public const int Capacity = EquipmentSlotCatalog.MaxTotalSlots;

    private readonly EquipmentBuffer _slots;

    private EquipmentState(EquipmentBuffer slots)
    {
        _slots = slots;
    }

    /// <summary>Gets the empty equipment, in which every slot is empty.</summary>
    public static EquipmentState Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> slots, in slot order.</summary>
    /// <remarks>
    /// The span aliases this value's own inline storage; it does not own or copy the slots. Never store
    /// the span past the lifetime of the value it was taken from, and never use one span after a
    /// different value has been assigned to the same variable. Use <see cref="CopySlotsTo"/> to retain
    /// an independent copy.
    /// </remarks>
    public ReadOnlySpan<ItemStack> Slots => _slots.AsReadOnlySpan();

    /// <summary>Gets the number of equipment slots that hold a non-empty stack.</summary>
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

    /// <summary>Gets the stack worn in one slot.</summary>
    /// <param name="slot">The equipment slot.</param>
    /// <returns>The worn stack, or <see cref="ItemStack.Empty"/> when the slot is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is not a defined slot.</exception>
    public ItemStack Get(EquipmentSlot slot)
    {
        ValidateSlot(slot);
        return _slots[(int)slot];
    }

    /// <summary>Gets the stack worn in one absolute slot index.</summary>
    /// <param name="index">The zero-based slot index, from 0 to <see cref="Capacity"/> - 1.</param>
    /// <returns>The worn stack, or <see cref="ItemStack.Empty"/> when the slot is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the capacity.</exception>
    public ItemStack Get(int index)
    {
        ValidateIndex(index);
        return _slots[index];
    }

    /// <summary>Returns new equipment with one slot replaced.</summary>
    /// <param name="slot">The equipment slot.</param>
    /// <param name="stack">The stack to wear, or <see cref="ItemStack.Empty"/> to clear the slot.</param>
    /// <returns>New equipment; this value is unchanged.</returns>
    /// <remarks>
    /// A stack without an item or without a positive amount is stored as <see cref="ItemStack.Empty"/>,
    /// so equipment can never hold a non-canonical empty slot.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is not a defined slot.</exception>
    public EquipmentState With(EquipmentSlot slot, ItemStack stack)
    {
        ValidateSlot(slot);

        var slots = _slots;
        slots[(int)slot] = stack.IsEmpty ? ItemStack.Empty : stack;
        return new EquipmentState(slots);
    }

    /// <summary>Returns new equipment with one absolute slot index replaced.</summary>
    /// <param name="index">The zero-based slot index, from 0 to <see cref="Capacity"/> - 1.</param>
    /// <param name="stack">The stack to wear, or <see cref="ItemStack.Empty"/> to clear the slot.</param>
    /// <returns>New equipment; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the capacity.</exception>
    public EquipmentState With(int index, ItemStack stack)
    {
        ValidateIndex(index);

        var slots = _slots;
        slots[index] = stack.IsEmpty ? ItemStack.Empty : stack;
        return new EquipmentState(slots);
    }

    /// <summary>Copies every slot into an independent destination buffer.</summary>
    /// <param name="destination">
    /// The buffer to fill; it must hold at least <see cref="Capacity"/> slots. Slots beyond
    /// <see cref="Capacity"/> are left untouched.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="destination"/> holds fewer than <see cref="Capacity"/> slots.
    /// </exception>
    /// <remarks>
    /// Use this to retain a snapshot that outlives the <see cref="EquipmentState"/> value, because the
    /// <see cref="Slots"/> span aliases this value's inline storage.
    /// </remarks>
    public void CopySlotsTo(Span<ItemStack> destination)
    {
        if (destination.Length < Capacity)
        {
            throw new ArgumentException(
                $"The destination must hold at least {Capacity} slots, but it holds {destination.Length}.",
                nameof(destination)
            );
        }

        Slots.CopyTo(destination);
    }

    /// <summary>Compares two equipment states slot by slot.</summary>
    /// <param name="other">The equipment to compare with.</param>
    /// <returns><see langword="true"/> when every slot holds the same stack.</returns>
    public bool Equals(EquipmentState other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EquipmentState other && Equals(other);

    /// <inheritdoc />
    /// <remarks>
    /// The hash is a process-stable <c>XxHash64</c> over every slot, so it is safe to persist or compare
    /// across processes.
    /// </remarks>
    public override int GetHashCode() => ComponentValueHash.HashItems(Slots);

    /// <summary>Compares two equipment states for equality.</summary>
    /// <param name="left">The first equipment state.</param>
    /// <param name="right">The second equipment state.</param>
    /// <returns><see langword="true"/> when every slot holds the same stack.</returns>
    public static bool operator ==(EquipmentState left, EquipmentState right) => left.Equals(right);

    /// <summary>Compares two equipment states for inequality.</summary>
    /// <param name="left">The first equipment state.</param>
    /// <param name="right">The second equipment state.</param>
    /// <returns><see langword="true"/> when at least one slot differs.</returns>
    public static bool operator !=(EquipmentState left, EquipmentState right) => !left.Equals(right);

    private static void ValidateSlot(EquipmentSlot slot)
    {
        if ((uint)slot >= EquipmentSlotCatalog.BuiltInCapacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slot),
                slot,
                $"An equipment slot must be one of the {EquipmentSlotCatalog.BuiltInCapacity} built-in slots."
            );
        }
    }

    private static void ValidateIndex(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"An equipment slot index must be smaller than {Capacity}."
            );
        }
    }
}

/// <summary>The inline six-slot storage behind <see cref="EquipmentState"/>.</summary>
[InlineArray(EquipmentState.Capacity)]
internal struct EquipmentBuffer
{
    private ItemStack _element0;

    /// <summary>Gets a read-only span over every slot.</summary>
    /// <returns>A span of <see cref="EquipmentState.Capacity"/> slots.</returns>
    public readonly ReadOnlySpan<ItemStack> AsReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), EquipmentState.Capacity);
}
