using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// One quick-access binding on the hotbar.
/// </summary>
/// <remarks>
/// A binding names an item and the kind of slot it resolves against. A default value holds no item and
/// resolves against the inventory, which is a safe empty binding.
/// </remarks>
/// <param name="Item">The bound item, or <see cref="ContentId{T}.Empty"/> when the binding is empty.</param>
/// <param name="Type">The slot kind the binding resolves against.</param>
public readonly record struct HotbarSlot(ContentId<ItemDefinition> Item, SlotType Type)
{
    /// <summary>The empty binding, which holds no item.</summary>
    public static HotbarSlot Empty => default;

    /// <summary>Gets a value indicating whether this binding holds no item.</summary>
    public bool IsEmpty => Item.IsEmpty;
}
