using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Simulation.Movement.Paths;

/// <summary>
/// The outcome of one deterministic path search.
/// </summary>
/// <remarks>
/// <para>
/// On success <see cref="Steps"/> holds the cardinal directions in traversal order, starting with the
/// step out of the start tile and ending on the goal tile. A start that already equals the goal is a
/// successful empty path.
/// </para>
/// <para>
/// On failure <see cref="Steps"/> is empty. The search never returns a partial path, so a caller can
/// pack a successful result straight into a <c>PathFollow</c> component without re-validating.
/// </para>
/// </remarks>
public readonly record struct PathResult
{
    /// <summary>Creates a path result.</summary>
    /// <param name="success">Whether the search succeeded.</param>
    /// <param name="reason">The failure reason, or <see cref="PathFailureReason.None"/>.</param>
    /// <param name="steps">The steps in traversal order. A default value is normalized to empty.</param>
    public PathResult(bool success, PathFailureReason reason, ImmutableArray<Direction> steps)
    {
        Success = success;
        Reason = reason;
        Steps = steps.IsDefault ? ImmutableArray<Direction>.Empty : steps;
    }

    /// <summary>Whether the search produced a path. An empty path to the start tile counts as success.</summary>
    public bool Success { get; }

    /// <summary>The failure reason, or <see cref="PathFailureReason.None"/> on success.</summary>
    public PathFailureReason Reason { get; }

    /// <summary>The steps in traversal order, or an empty array on failure.</summary>
    public ImmutableArray<Direction> Steps { get; }

    /// <summary>Creates a successful result from a non-empty or empty step sequence.</summary>
    /// <param name="steps">The steps in traversal order.</param>
    /// <returns>A successful result.</returns>
    public static PathResult Complete(ImmutableArray<Direction> steps) =>
        new(true, PathFailureReason.None, steps);

    /// <summary>Creates a failed result with no steps.</summary>
    /// <param name="reason">The failure reason. Must not be <see cref="PathFailureReason.None"/>.</param>
    /// <returns>A failed result with an empty step array.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="reason"/> is <see cref="PathFailureReason.None"/>.
    /// </exception>
    public static PathResult Failure(PathFailureReason reason)
    {
        if (reason == PathFailureReason.None)
        {
            throw new ArgumentOutOfRangeException(
                nameof(reason),
                reason,
                "A failed path result requires a failure reason.");
        }

        return new PathResult(false, reason, ImmutableArray<Direction>.Empty);
    }
}
