using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to trigger one quick-access binding on the hotbar.
/// </summary>
/// <remarks>
/// The hotbar system resolves the binding against the inventory or equipment and rejects an empty or
/// unusable binding. Only the binding range is validated here.
/// </remarks>
public readonly record struct UseHotbarCommand
{
    /// <summary>Creates a use-hotbar request.</summary>
    /// <param name="actor">The entity that triggers the binding.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="hotbarSlot">The zero-based hotbar binding to trigger.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, or <paramref name="hotbarSlot"/> is outside
    /// <see cref="HotbarState.Capacity"/>.
    /// </exception>
    public UseHotbarCommand(EntityHandle actor, uint sequence, int hotbarSlot)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(hotbarSlot, HotbarState.Capacity, nameof(hotbarSlot));

        Actor = actor;
        Sequence = sequence;
        HotbarSlot = hotbarSlot;
    }

    /// <summary>Gets the entity that triggers the binding.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the zero-based hotbar binding to trigger.</summary>
    public int HotbarSlot { get; }
}
