using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to move units between two inventory slots: the whole stack moves, merges, or swaps; part of a
/// stack splits off.
/// </summary>
public readonly record struct MoveItemCommand
{
    /// <summary>Creates the request.</summary>
    /// <param name="actor">The entity that asks.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="from">The slot to take from.</param>
    /// <param name="to">The slot to put into.</param>
    /// <param name="amount">How many units; the stack size or more means the whole stack.</param>
    /// <exception cref="CommandValidationException">The sequence, actor, a slot, or the amount is not valid.</exception>
    public MoveItemCommand(EntityHandle actor, uint sequence, int from, int to, int amount)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Slot(from, InventoryState.Capacity, nameof(from));
        CommandGuard.Slot(to, InventoryState.Capacity, nameof(to));
        CommandGuard.Amount(amount, nameof(amount));

        Actor = actor;
        Sequence = sequence;
        From = from;
        To = to;
        Amount = amount;
    }

    /// <summary>Gets the entity that asks.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the slot to take from.</summary>
    public int From { get; }

    /// <summary>Gets the slot to put into.</summary>
    public int To { get; }

    /// <summary>Gets how many units move.</summary>
    public int Amount { get; }
}
