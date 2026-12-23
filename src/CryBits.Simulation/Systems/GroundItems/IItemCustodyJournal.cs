using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Systems.GroundItems;

/// <summary>
/// The durability port for a dropped stack and the player who picks it up.
/// </summary>
/// <remarks>
/// <para>
/// A drop moves a stack out of one character into a transient ground entity, and a pickup moves it into
/// another character. Neither is a trade, but the durable result is the same kind of two-character item
/// move: writing only the dropper removes the item, writing only the picker duplicates it. The server
/// implements this port so a drop is held as custody of its owner until it is picked up or removed, and a
/// pickup by another character is written as one pair transaction covering both inventories.
/// </para>
/// <para>
/// Calls run on the authoritative tick thread inside the zone effect scope. The implementation must not
/// perform database I/O; a refusal cancels the command before the inventory or ground entity is changed.
/// </para>
/// </remarks>
public interface IItemCustodyJournal
{
    /// <summary>Records the inventory a character has after dropping a ground stack.</summary>
    /// <param name="drop">The durable custody record of the drop.</param>
    /// <returns><see langword="true"/> when the drop may proceed.</returns>
    bool TryRecordDrop(in ItemDropCustody drop);

    /// <summary>Records a pickup so the owner removal and picker addition can be stored as one pair.</summary>
    /// <param name="pickup">The durable custody record of the pickup.</param>
    /// <returns><see langword="true"/> when the pickup may proceed.</returns>
    bool TryRecordPickup(in ItemPickupCustody pickup);

    /// <summary>Releases custody of a ground stack that expired or was destroyed without a pickup.</summary>
    /// <param name="zone">The zone that owns the ground entity.</param>
    /// <param name="groundItem">The durable ground-item key.</param>
    void DiscardGround(ZoneId zone, EntityKey groundItem);
}

/// <summary>
/// The durable facts of one drop: who dropped what, from which slot, and the inventory afterwards.
/// </summary>
/// <param name="Zone">The zone that owns the drop.</param>
/// <param name="GroundItem">The durable key of the spawned ground stack.</param>
/// <param name="Owner">The durable identity of the character that dropped the stack.</param>
/// <param name="Slot">The inventory slot the stack came from.</param>
/// <param name="Item">The dropped item.</param>
/// <param name="Amount">The dropped amount.</param>
/// <param name="Tick">The authoritative tick of the drop.</param>
/// <param name="OwnerInventory">The owner's inventory after the removal.</param>
/// <remarks>
/// <see cref="MaxStack"/> must be positive; a zero or negative cap is rejected by the custody journal
/// rather than accepted as an uncapped stack.
/// </remarks>
public readonly record struct ItemDropCustody(
    ZoneId Zone,
    EntityKey GroundItem,
    EntityKey Owner,
    int Slot,
    ContentId<ItemDefinition> Item,
    int Amount,
    Tick Tick,
    InventoryState OwnerInventory)
{
    /// <summary>The owner's equipment at the drop, or <see langword="null"/> when it has none.</summary>
    public EquipmentState? OwnerEquipment { get; init; }

    /// <summary>
    /// The item's positive stack cap at the drop. The durable overlay uses it so a returned or escrowed
    /// stack is never merged past the authored cap; zero or a negative value is refused instead of
    /// treating the stack as uncapped.
    /// </summary>
    public int MaxStack { get; init; }
}

/// <summary>
/// The durable facts of one pickup and, when available, the live state of the original owner.
/// </summary>
/// <param name="Zone">The zone that owns the pickup.</param>
/// <param name="GroundItem">The durable key of the picked-up ground stack.</param>
/// <param name="Actor">The durable identity of the picking character.</param>
/// <param name="Tick">The authoritative tick of the pickup.</param>
/// <param name="ActorInventory">The picker's inventory after the addition.</param>
public readonly record struct ItemPickupCustody(
    ZoneId Zone,
    EntityKey GroundItem,
    EntityKey Actor,
    Tick Tick,
    InventoryState ActorInventory)
{
    /// <summary>The picker's equipment at the pickup, or <see langword="null"/> when it has none.</summary>
    public EquipmentState? ActorEquipment { get; init; }

    /// <summary>The owner's durable identity when the ground stack came from a tracked drop.</summary>
    public EntityKey Owner { get; init; }

    /// <summary>The owner's live inventory at the pickup when it is still in the zone.</summary>
    public InventoryState OwnerInventory { get; init; }

    /// <summary>The owner's live equipment at the pickup, or <see langword="null"/>.</summary>
    public EquipmentState? OwnerEquipment { get; init; }

    /// <summary>Whether <see cref="OwnerInventory"/> carries the owner's live state.</summary>
    public bool HasOwnerState { get; init; }
}
