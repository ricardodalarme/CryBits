using CryBits.Core.Math;

namespace CryBits.Presentation.Views;

/// <summary>
/// The pace an entity is moving at, as the presentation layer sees it.
/// </summary>
/// <remarks>
/// This mirrors the simulation movement mode numerically and exists for the same layering reason as
/// <see cref="EntityKind"/>: the presentation package does not reference the simulation contracts.
/// The values are wire-adjacent and must be appended to, never renumbered.
/// </remarks>
public enum MovementPace : byte
{
    /// <summary>The entity moves at the walking speed.</summary>
    Walk = 0,

    /// <summary>The entity moves at the running speed.</summary>
    Run = 1,
}

/// <summary>
/// The presentation view of an entity's in-flight movement.
/// </summary>
/// <remarks>
/// <para>
/// The view carries the target and the pace. The destination tile is derived from the tile and the
/// direction, and the speed comes from the movement rules, exactly as the client runtime does when it
/// seeds prediction from a snapshot (ADR-040).
/// </para>
/// <para>
/// <see cref="Moving"/> is <see langword="false"/> while the entity is idle; the remaining fields then
/// describe the last completed step, which is what a renderer needs to keep the facing.
/// </para>
/// </remarks>
/// <param name="Target">The world position the entity is moving toward.</param>
/// <param name="Direction">The direction of the step, or <see cref="Direction.None"/> when unknown.</param>
/// <param name="Pace">The pace of the step.</param>
/// <param name="Moving">Whether a step is in progress.</param>
public readonly record struct MovementView(
    WorldPosition Target,
    Direction Direction,
    MovementPace Pace,
    bool Moving)
{
    /// <summary>An idle movement view with no committed step.</summary>
    public static readonly MovementView Idle =
        new(WorldPosition.Zero, Direction.None, MovementPace.Walk, false);
}
