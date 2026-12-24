using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Rendering.Views;

/// <summary>The kind of slot a hotbar binding resolves against.</summary>
/// <remarks>
/// This mirrors the wire and contract enum numerically; <c>ProtocolParityTests</c> pins the parity.
/// </remarks>
public enum HotbarSlotType : byte
{
    /// <summary>The binding resolves against an inventory slot.</summary>
    Inventory = 0,

    /// <summary>The binding resolves against an equipment slot.</summary>
    Equipment = 1,

    /// <summary>The binding refers to the hotbar itself; never a usable binding.</summary>
    Hotbar = 2,

    /// <summary>The binding names a known spell; its identity is carried where an item identity would be.</summary>
    Spell = 3,
}

/// <summary>The presentation view of one hotbar binding.</summary>
/// <param name="Item">The item definition the binding names, or <see cref="ContentId{T}.Empty"/>.</param>
/// <param name="Type">The slot kind the binding resolves against.</param>
public readonly record struct HotbarSlotView(ContentId<ItemDefinition> Item, HotbarSlotType Type)
{
    /// <summary>The empty binding.</summary>
    public static readonly HotbarSlotView Empty = new(ContentId<ItemDefinition>.Empty, HotbarSlotType.Inventory);

    /// <summary>Returns whether the binding holds no item.</summary>
    public bool IsEmpty => Item.IsEmpty;
}

/// <summary>
/// The presentation view of the replicated hotbar bindings.
/// </summary>
/// <remarks>
/// <para>
/// The view mirrors the replicated <c>Hotbar</c> body: a fixed array of
/// <see cref="Capacity"/> bindings, each naming an item and the kind of slot it resolves against.
/// </para>
/// <para>
/// The bindings are stored in an <see cref="ImmutableArray{T}"/> so a view handed to the interface
/// can never be mutated by a later snapshot.
/// </para>
/// </remarks>
public sealed class HotbarView
{
    /// <summary>The number of hotbar bindings the wire body carries.</summary>
    public const int Capacity = 10;

    private readonly ImmutableArray<HotbarSlotView> _slots;

    /// <summary>Creates a hotbar view.</summary>
    /// <param name="slots">The bindings in slot order.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="slots"/> is the default (uninitialized) array.
    /// </exception>
    public HotbarView(ImmutableArray<HotbarSlotView> slots)
    {
        if (slots.IsDefault)
        {
            throw new ArgumentException("The hotbar binding collection must be initialized.", nameof(slots));
        }

        _slots = slots;
    }

    /// <summary>An empty hotbar: every binding is empty.</summary>
    public static HotbarView Empty { get; } = CreateEmpty();

    /// <summary>The bindings in slot order.</summary>
    public ImmutableArray<HotbarSlotView> Slots => _slots;

    /// <summary>The number of bindings that hold an item.</summary>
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

    /// <summary>Gets one binding.</summary>
    /// <param name="slot">The zero-based slot index.</param>
    /// <returns>The binding stored in the slot.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is outside the view.</exception>
    public HotbarSlotView this[int slot]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(slot);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, _slots.Length);
            return _slots[slot];
        }
    }

    private static HotbarView CreateEmpty()
    {
        var builder = ImmutableArray.CreateBuilder<HotbarSlotView>(Capacity);
        for (var slot = 0; slot < Capacity; slot++)
        {
            builder.Add(HotbarSlotView.Empty);
        }

        return new HotbarView(builder.MoveToImmutable());
    }
}
