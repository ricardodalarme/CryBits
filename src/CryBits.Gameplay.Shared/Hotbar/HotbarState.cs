using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Components;

namespace CryBits.Gameplay.Shared.Hotbar;

/// <summary>
/// The quick-access bindings of a player.
/// </summary>
/// <remarks>
/// The bindings are stored inline, so the component stays unmanaged. Every mutation copies the buffer
/// and returns a new value, and equality compares every binding.
/// </remarks>
[Component("rpg.hotbar", Saved = true, Version = 1, SeenBy = Audience.Owner)]
public readonly struct HotbarState : IEquatable<HotbarState>
{
    /// <summary>The most bindings a hotbar can have. A game chooses its own size in its rules.</summary>
    public const int Capacity = Content.Rules.SizeRules.MaxHotbarSlots;

    [JsonInclude]
    [JsonPropertyName("slots")]
    private readonly HotbarBuffer _slots;

    private HotbarState(HotbarBuffer slots)
    {
        _slots = slots;
    }

    /// <summary>Gets the empty hotbar, in which every binding is empty.</summary>
    public static HotbarState Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> bindings, in slot order.</summary>
    /// <remarks>
    /// The span aliases this value's own inline storage; it does not own or copy the bindings. Never
    /// store the span past the lifetime of the value it was taken from, and never use one span after a
    /// different value has been assigned to the same variable. Use <see cref="CopySlotsTo"/> to retain
    /// an independent copy.
    /// </remarks>
    [JsonIgnore]
    public ReadOnlySpan<HotbarSlot> Slots => _slots.AsReadOnlySpan();

    /// <summary>Gets the number of bindings that hold a non-empty slot.</summary>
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
        slots[index] = slot.IsEmpty ? HotbarSlot.Empty : slot;
        return new HotbarState(slots);
    }

    /// <summary>Copies every binding into an independent destination buffer.</summary>
    /// <param name="destination">
    /// The buffer to fill; it must hold at least <see cref="Capacity"/> bindings. Bindings beyond
    /// <see cref="Capacity"/> are left untouched.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="destination"/> holds fewer than <see cref="Capacity"/> bindings.
    /// </exception>
    /// <remarks>
    /// Use this to retain a snapshot that outlives the <see cref="HotbarState"/> value, because the
    /// <see cref="Slots"/> span aliases this value's inline storage.
    /// </remarks>
    public void CopySlotsTo(Span<HotbarSlot> destination)
    {
        if (destination.Length < Capacity)
        {
            throw new ArgumentException(
                $"The destination must hold at least {Capacity} bindings, but it holds {destination.Length}.",
                nameof(destination)
            );
        }

        Slots.CopyTo(destination);
    }

    /// <summary>Compares two hotbars binding by binding.</summary>
    /// <param name="other">The hotbar to compare with.</param>
    /// <returns><see langword="true"/> when every binding is the same.</returns>
    public bool Equals(HotbarState other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is HotbarState other && Equals(other);

    /// <inheritdoc />
    /// <remarks>
    /// The hash is a process-stable <c>XxHash64</c> over every binding, so it is safe to persist or
    /// compare across processes.
    /// </remarks>
    public override int GetHashCode() => ComponentValueHash.HashHotbarSlots(Slots);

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
                $"A hotbar binding index must be smaller than {Capacity}."
            );
        }
    }
}

/// <summary>The inline binding storage behind <see cref="HotbarState"/>.</summary>
[InlineArray(HotbarState.Capacity)]
internal struct HotbarBuffer
{
    private HotbarSlot _element0;

    /// <summary>Gets a read-only span over every binding.</summary>
    /// <returns>A span of <see cref="HotbarState.Capacity"/> bindings.</returns>
    public readonly ReadOnlySpan<HotbarSlot> AsReadOnlySpan() =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), HotbarState.Capacity);
}
