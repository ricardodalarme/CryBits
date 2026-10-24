using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Client.Runtime.Prediction;

/// <summary>
/// The locally simulated state of the player character.
/// </summary>
/// <remarks>
/// The state is what the client believes the server will confirm: a position and the movement step the
/// last command started. It is produced by replaying <c>MovementKernel</c> only, so it is bit-identical
/// to the authoritative result for the same command sequence.
/// </remarks>
/// <param name="Position">The predicted placement.</param>
/// <param name="Movement">The predicted in-flight movement; idle after a completed step.</param>
public readonly record struct PredictedPlayerState(Position Position, MovementComponent Movement)
{
    /// <summary>Creates a state resting on an authoritative position.</summary>
    /// <param name="authoritative">The authoritative placement to rest on.</param>
    /// <returns>An idle predicted state at <paramref name="authoritative"/>.</returns>
    public static PredictedPlayerState At(in Position authoritative)
    {
        return new PredictedPlayerState(
            authoritative,
            new MovementComponent(
                authoritative.World,
                authoritative.Tile,
                authoritative.Facing,
                MovementMode.Walk,
                SpeedUnitsPerTick: 0,
                Moving: false));
    }
}

/// <summary>
/// A purely visual correction from a rendered position to the new predicted position.
/// </summary>
/// <remarks>
/// <para>
/// Reconciliation can snap the predicted position by up to the latency of the connection. Drawing that
/// snap directly reads as a teleport, so the correction interpolates the rendered position over a short
/// duration while the predicted state stays exact. The correction never feeds back into prediction or
/// into any command.
/// </para>
/// <para>
/// Time is caller-supplied milliseconds, so the smoothing is deterministic in a test and independent of
/// the frame rate: the host advances it with the frame delta it already measures.
/// </para>
/// </remarks>
public sealed class PredictionCorrection
{
    /// <summary>Creates a correction.</summary>
    /// <param name="from">The world position currently drawn.</param>
    /// <param name="to">The new predicted world position.</param>
    /// <param name="durationMilliseconds">How long the correction takes; zero completes immediately.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="durationMilliseconds"/> is negative.</exception>
    public PredictionCorrection(WorldPosition from, WorldPosition to, int durationMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMilliseconds);

        From = from;
        To = to;
        DurationMilliseconds = durationMilliseconds;
    }

    /// <summary>The world position the correction started from.</summary>
    public WorldPosition From { get; }

    /// <summary>The new predicted world position.</summary>
    public WorldPosition To { get; }

    /// <summary>The duration of the correction in milliseconds.</summary>
    public int DurationMilliseconds { get; }

    /// <summary>The elapsed portion of the correction in milliseconds.</summary>
    public int ElapsedMilliseconds { get; private set; }

    /// <summary>Returns whether the correction has finished.</summary>
    public bool IsComplete => ElapsedMilliseconds >= DurationMilliseconds;

    /// <summary>Resolves the world position to draw.</summary>
    /// <returns>The interpolated position, or <see cref="To"/> when complete.</returns>
    public WorldPosition Resolve()
    {
        if (DurationMilliseconds <= 0 || ElapsedMilliseconds >= DurationMilliseconds)
        {
            return To;
        }

        if (ElapsedMilliseconds <= 0)
        {
            return From;
        }

        return WorldPosition.Lerp(From, To, ElapsedMilliseconds, DurationMilliseconds);
    }

    /// <summary>Advances the correction by the elapsed frame time.</summary>
    /// <param name="elapsedMilliseconds">The frame delta in milliseconds; must not be negative.</param>
    /// <returns><see langword="true"/> when the correction is complete after this call.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="elapsedMilliseconds"/> is negative.</exception>
    public bool Advance(int elapsedMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedMilliseconds);

        ElapsedMilliseconds = (int)Math.Min(
            (long)DurationMilliseconds,
            (long)ElapsedMilliseconds + elapsedMilliseconds);

        return IsComplete;
    }
}

/// <summary>
/// The outcome of reconciling the prediction with an authoritative snapshot.
/// </summary>
/// <param name="DroppedCommands">Commands retired by the acknowledgement.</param>
/// <param name="ReplayedCommands">Unacknowledged commands replayed through the kernel.</param>
/// <param name="CorrectionStarted">Whether a visual correction was started.</param>
/// <param name="DeltaUnits">
/// The squared world-unit distance between the drawn position and the new prediction, so no square root
/// is needed on the frame path.
/// </param>
public readonly record struct PredictionReconcileResult(
    int DroppedCommands,
    int ReplayedCommands,
    bool CorrectionStarted,
    long DeltaUnits);
