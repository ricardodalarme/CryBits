using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The quick-access bindings of a player.
/// </summary>
/// <remarks>
/// The bindings are stored inline, so the component stays unmanaged. Every mutation copies the buffer
/// and returns a new value, and equality compares every binding.
/// </remarks>
public readonly struct HotbarState : IEquatable<HotbarState>
{
    /// <summary>The number of hotbar bindings a player has.</summary>
    public const int Capacity = 10;

    private readonly HotbarBuffer _slots;

    private HotbarState(HotbarBuffer slots) => _slots = slots;

    /// <summary>Gets the empty hotbar, in which every binding is empty.</summary>
    public static HotbarState Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> bindings, in slot order.</summary>
    /// <remarks>
    /// The span points at this value's own storage. Copy the component into a local before taking the
    /// span, and never keep the span beyond the value's lifetime.
    /// </remarks>
    public ReadOnlySpan<HotbarSlot> Slots => _slots.AsReadOnlySpan();

    /// <summary>Gets one binding.</summary>
    /// <param name="index">The zero-based binding index.</param>
    /// <returns>The binding, or <see cref="HotbarSlot.Empty"/> when the slot is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public HotbarSlot Get(int index)
    {
        ValidateIndex(index);
        return _slots[index];
    }

    /// <summary>Returns a new hotbar with one binding replaced.</summary>
    /// <param name="index">The zero-based binding index.</param>
    /// <param name="slot">The binding to store, or <see cref="HotbarSlot.Empty"/> to clear it.</param>
    /// <returns>A new hotbar; this value is unchanged.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative or not smaller than <see cref="Capacity"/>.
    /// </exception>
    public HotbarState With(int index, HotbarSlot slot)
    {
        ValidateIndex(index);

        var slots = _slots;
        slots[index] = slot;
        return new HotbarState(slots);
    }

    /// <summary>Compares two hotbars binding by binding.</summary>
    /// <param name="other">The hotbar to compare with.</param>
    /// <returns><see langword="true"/> when every binding is the same.</returns>
    public bool Equals(HotbarState other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is HotbarState other && Equals(other);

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

    /// <summary>Compares two hotbars for equality.</summary>
    /// <param name="left">The first hotbar.</param>
    /// <param name="right">The second hotbar.</param>
    /// <returns><see langword="true"/> when every binding is the same.</returns>
    public static bool operator ==(HotbarState left, HotbarState right) => left.Equals(right);

    /// <summary>Compares two hotbars for inequality.</summary>
    /// <param name="left">The first hotbar.</param>
    /// <param name="right">The second hotbar.</param>
    /// <returns><see langword="true"/> when at least one binding differs.</returns>
    public static bool operator !=(HotbarState left, HotbarState right) => !left.Equals(right);

    private static void ValidateIndex(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"A hotbar binding index must be smaller than {Capacity}.");
        }
    }
}

/// <summary>The inline ten-binding storage behind <see cref="HotbarState"/>.</summary>
[InlineArray(HotbarState.Capacity)]
internal struct HotbarBuffer
{
    private HotbarSlot _element0;

    /// <summary>Gets a read-only span over every binding.</summary>
    /// <returns>A span of <see cref="HotbarState.Capacity"/> bindings.</returns>
    public readonly ReadOnlySpan<HotbarSlot> AsReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), HotbarState.Capacity);
}
