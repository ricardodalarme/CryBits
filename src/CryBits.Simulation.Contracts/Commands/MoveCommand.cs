using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to step the acting entity one tile in a cardinal direction.
/// </summary>
/// <remarks>
/// <para>
/// The command is a request, not a fact. The movement system checks collision, speed, and entity state
/// and answers with <c>EntityMovedEvent</c> or a <c>CommandRejectedEvent</c>. The constructor only
/// rejects values that no client is ever allowed to send.
/// </para>
/// <para>
/// Moves are keyed by <see cref="Sequence"/>, not sent as free-standing nudges: the server applies the
/// commands of a client in sequence order and echoes the last one it processed in
/// <see cref="CryBits.Simulation.Contracts.Snapshots.SnapshotHeader.AckInputSequence"/>. The client
/// replays only the commands the server has not acknowledged, which is why the sequence must be
/// monotonic and non-zero for the life of the session.
/// </para>
/// </remarks>
public readonly record struct MoveCommand
{
    /// <summary>Creates a move request.</summary>
    /// <param name="actor">The entity that should move.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="direction">The cardinal direction to step in.</param>
    /// <param name="mode">The pace of the step.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is
    /// <see cref="EntityHandle.None"/>, <paramref name="direction"/> is not a cardinal direction, or
    /// <paramref name="mode"/> is not a defined <see cref="MovementMode"/>.
    /// </exception>
    public MoveCommand(EntityHandle actor, uint sequence, Direction direction, MovementMode mode)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.CardinalDirection(direction, nameof(direction));
        CommandGuard.Defined(mode, nameof(mode));

        Actor = actor;
        Sequence = sequence;
        Direction = direction;
        Mode = mode;
    }

    /// <summary>Gets the entity that should move.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the cardinal direction to step in.</summary>
    public Direction Direction { get; }

    /// <summary>Gets the pace of the step.</summary>
    public MovementMode Mode { get; }
}
