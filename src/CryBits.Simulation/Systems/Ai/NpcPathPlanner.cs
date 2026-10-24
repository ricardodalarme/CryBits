using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Paths;

namespace CryBits.Simulation.Systems.Ai;

/// <summary>
/// Plans a bounded, deterministic NPC path into a caller-owned buffer.
/// </summary>
/// <remarks>
/// <para>
/// The planner is a thin, package-owned policy around <see cref="Pathfinder"/>: it caps every path at
/// <see cref="PathFollow.Capacity"/> cardinal steps, rejects an empty destination buffer, and never
/// returns a partial route. A planned path longer than the cap is truncated to the first
/// <see cref="PathFollow.Capacity"/> steps; the brain replans when the truncated path completes.
/// </para>
/// <para>
/// The search itself is the W3-D deterministic A* and is bounded by
/// <see cref="Pathfinder.DefaultMaxNodes"/>. Planning is therefore bounded by the map neighbourhood, never
/// by the whole world, and the result is a pure function of the collision view and the inputs.
/// </para>
/// <para>
/// The type is stateless and allocation only happens inside the W3-D search (the returned steps are
/// copied into the caller's span). A system keeps the destination span in a <c>stackalloc</c> buffer.
/// </para>
/// </remarks>
public static class NpcPathPlanner
{
    /// <summary>The maximum number of steps a planned path may contain.</summary>
    public const int Capacity = PathFollow.Capacity;

    /// <summary>Plans a bounded cardinal path.</summary>
    /// <param name="collision">The collision view of the zone.</param>
    /// <param name="map">The map the path runs on.</param>
    /// <param name="start">The tile the NPC occupies.</param>
    /// <param name="goal">The tile the NPC wants to reach.</param>
    /// <param name="ignore">The NPC itself, so its own occupancy does not block the search.</param>
    /// <param name="steps">The destination buffer; it must hold at least one direction.</param>
    /// <param name="length">The number of steps written to <paramref name="steps"/>; zero on failure.</param>
    /// <param name="reason">
    /// <see cref="PathFailureReason.None"/> on success, otherwise why the search produced no route.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when a route was found, including the successful empty route from a tile to
    /// itself; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="collision"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="steps"/> is empty.</exception>
    public static bool TryPlan(
        IMapCollision collision,
        MapId map,
        TilePosition start,
        TilePosition goal,
        EntityHandle ignore,
        Span<Direction> steps,
        out int length,
        out PathFailureReason reason)
    {
        ArgumentNullException.ThrowIfNull(collision);

        if (steps.IsEmpty)
        {
            throw new ArgumentException("The destination path buffer must not be empty.", nameof(steps));
        }

        var result = Pathfinder.FindPath(collision, map, start, goal, ignore);
        if (!result.Success)
        {
            length = 0;
            reason = result.Reason;
            return false;
        }

        var count = result.Steps.Length;
        if (count > steps.Length)
        {
            count = steps.Length;
        }

        for (var index = 0; index < count; index++)
        {
            steps[index] = result.Steps[index];
        }

        length = count;
        reason = PathFailureReason.None;
        return true;
    }
}
