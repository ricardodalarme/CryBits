using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// One tick of movement input: a heading to move along, or zero to stand.
/// </summary>
/// <remarks>
/// The server applies at most one per tick and reports the last processed sequence in the snapshot, so
/// the client can replay the inputs the server has not confirmed.
/// </remarks>
public readonly record struct MoveCommand
{
    /// <summary>The largest heading value.</summary>
    public const byte MaxHeading = 64;

    /// <summary>Creates a move request.</summary>
    /// <param name="actor">The entity that should move.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="heading">The kernel heading value, 0 to <see cref="MaxHeading"/>.</param>
    /// <param name="mode">Walk or run.</param>
    public MoveCommand(EntityHandle actor, uint sequence, byte heading, MovementMode mode)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(heading, MaxHeading);
        CommandGuard.Defined(mode, nameof(mode));

        Actor = actor;
        Sequence = sequence;
        Heading = heading;
        Mode = mode;
    }

    /// <summary>Gets the entity that should move.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the heading.</summary>
    public byte Heading { get; }

    /// <summary>Gets the pace.</summary>
    public MovementMode Mode { get; }
}
