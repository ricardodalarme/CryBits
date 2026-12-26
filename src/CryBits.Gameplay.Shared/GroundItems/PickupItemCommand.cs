using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.GroundItems;

/// <summary>
/// A request to pick up a ground item.
/// </summary>
/// <remarks>
/// The ground-item system validates that the item still exists, that it is within pickup range, and
/// that the inventory has room. The constructor only rejects the absent handle.
/// </remarks>
public readonly record struct PickupItemCommand
{
    /// <summary>Creates a pickup request.</summary>
    /// <param name="actor">The entity that picks the item up.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="groundItem">The ground-item entity to pick up; must be a concrete handle.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or
    /// <paramref name="groundItem"/> is <see cref="EntityHandle.None"/>.
    /// </exception>
    public PickupItemCommand(EntityHandle actor, uint sequence, EntityHandle groundItem)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(groundItem, nameof(groundItem));

        Actor = actor;
        Sequence = sequence;
        GroundItem = groundItem;
    }

    /// <summary>Gets the entity that picks the item up.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the ground-item entity to pick up.</summary>
    public EntityHandle GroundItem { get; }
}
