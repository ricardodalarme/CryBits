using CryBits.Content.Definitions;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The item worn in each <see cref="EquipmentSlot"/>.
/// </summary>
/// <remarks>
/// The six slots are stored inline and indexed by <see cref="EquipmentSlot"/>, so the component stays
/// unmanaged. Every mutation copies the buffer and returns a new value, and equality compares every
/// slot.
/// </remarks>
public readonly struct EquipmentState : IEquatable<EquipmentState>
{
    /// <summary>The number of equipment slots, one per <see cref="EquipmentSlot"/> value.</summary>
    public const int Capacity = 6;

    private readonly EquipmentBuffer _slots;

    private EquipmentState(EquipmentBuffer slots) => _slots = slots;

    /// <summary>Gets the empty equipment, in which every slot is empty.</summary>
    public static EquipmentState Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> slots, in slot order.</summary>
    /// <remarks>
    /// The span points at this value's own storage. Copy the component into a local before taking the
    /// span, and never keep the span beyond the value's lifetime.
    /// </remarks>
    public ReadOnlySpan<ItemStack> Slots => _slots.AsReadOnlySpan();

    /// <summary>Gets the stack worn in one slot.</summary>
    /// <param name="slot">The equipment slot.</param>
    /// <returns>The worn stack, or <see cref="ItemStack.Empty"/> when the slot is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is not a defined slot.</exception>
    public ItemStack Get(EquipmentSlot slot)
    {
        ValidateSlot(slot);
        return _slots[(int)slot];
    }

    /// <summary>Returns new equipment with one slot replaced.</summary>
    /// <param name="slot">The equipment slot.</param>
    /// <param name="stack">The stack to wear, or <see cref="ItemStack.Empty"/> to clear the slot.</param>
    /// <returns>New equipment; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is not a defined slot.</exception>
    public EquipmentState With(EquipmentSlot slot, ItemStack stack)
    {
        ValidateSlot(slot);

        var slots = _slots;
        slots[(int)slot] = stack;
        return new EquipmentState(slots);
    }

    /// <summary>Compares two equipment states slot by slot.</summary>
    /// <param name="other">The equipment to compare with.</param>
    /// <returns><see langword="true"/> when every slot holds the same stack.</returns>
    public bool Equals(EquipmentState other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EquipmentState other && Equals(other);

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
        if ((uint)slot >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slot),
                slot,
                $"An equipment slot must be one of the {Capacity} defined slots.");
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
