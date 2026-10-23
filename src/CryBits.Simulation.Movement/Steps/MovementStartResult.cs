using CryBits.Simulation.Contracts.Components;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Simulation.Movement.Steps;

/// <summary>
/// The outcome of asking the movement kernel to begin a tile step.
/// </summary>
/// <remarks>
/// A rejected request always carries the input state unchanged, so callers can assign the returned
/// <see cref="Position"/> and <see cref="CryBits.Simulation.Contracts.Components.Movement"/> unconditionally. An accepted request carries the
/// state that must be written back: the in-flight step for a fresh start, or the untouched in-flight
/// step when the same direction is buffered while moving.
/// </remarks>
/// <param name="Started">Whether the step was accepted.</param>
/// <param name="Reason">The rejection reason, or <see cref="MovementStartFailure.None"/>.</param>
/// <param name="Position">The position to commit.</param>
/// <param name="Movement">The movement to commit.</param>
public readonly record struct MovementStartResult(
    bool Started,
    MovementStartFailure Reason,
    Position Position,
    MovementComponent Movement)
{
    /// <summary>Creates a rejected result that leaves the input state unchanged.</summary>
    /// <param name="reason">The rejection reason. Must not be <see cref="MovementStartFailure.None"/>.</param>
    /// <param name="position">The unchanged position.</param>
    /// <param name="movement">The unchanged movement.</param>
    /// <returns>A rejected result carrying the input state.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="reason"/> is <see cref="MovementStartFailure.None"/>.
    /// </exception>
    public static MovementStartResult Rejected(
        MovementStartFailure reason,
        in Position position,
        in MovementComponent movement)
    {
        if (reason == MovementStartFailure.None)
        {
            throw new ArgumentOutOfRangeException(
                nameof(reason),
                reason,
                "A rejected movement start requires a failure reason.");
        }

        return new MovementStartResult(false, reason, position, movement);
    }
}
