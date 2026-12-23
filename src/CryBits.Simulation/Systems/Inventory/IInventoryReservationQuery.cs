using CryBits.Core.Ids;

namespace CryBits.Simulation.Systems.Inventory;

/// <summary>
/// The read-only view of trade reservations that the inventory domain consults.
/// </summary>
/// <remarks>
/// <para>
/// Trade offers reserve inventory slots when the offer is made, so a reserved slot cannot be used,
/// dropped, sold, or equipped until the offer is withdrawn or the trade commits. W4-J owns the
/// reservation registry; this interface is the seam that package implements once the trade domain
/// lands. Until then the systems take a <see langword="null"/> query and treat every slot as
/// unreserved.
/// </para>
/// <para>
/// The owner is the stable <see cref="EntityKey"/> rather than the zone-local
/// <see cref="EntityHandle"/>, because a trade session is tracked by the cross-zone coordinator and a
/// handle is only meaningful inside one zone.
/// </para>
/// <para>
/// A query is a pure read: it must not allocate, mutate the registry, or consult the wall clock. It is
/// called from the authoritative tick. The composition root must construct one instance and inject it
/// into the inventory, equipment, and shop systems; a mixed set would let one system mutate a slot
/// another system already reserved. The dependency is optional today because W4-J is not merged, but
/// W4-JKL makes it required and fail-closed.
/// </para>
/// </remarks>
public interface IInventoryReservationQuery
{
    /// <summary>Determines whether one inventory slot is reserved by a pending trade offer.</summary>
    /// <param name="owner">The stable identity of the inventory owner.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to test.</param>
    /// <returns><see langword="true"/> when the slot is reserved and must not be mutated.</returns>
    bool IsSlotReserved(EntityKey owner, int inventorySlot);
}

/// <summary>A reservation seam that can also keep a slot empty until the end of the tick's effects.</summary>
public interface ISlotHolds : IInventoryReservationQuery
{
    /// <summary>Reserves one slot until <see cref="ReleaseHeld"/>.</summary>
    /// <param name="owner">The inventory owner.</param>
    /// <param name="inventorySlot">The slot.</param>
    void Hold(EntityKey owner, int inventorySlot);

    /// <summary>Releases every held slot.</summary>
    void ReleaseHeld();
}
