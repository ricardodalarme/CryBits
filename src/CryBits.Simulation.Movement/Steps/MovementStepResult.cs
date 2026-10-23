using CryBits.Content.Maps;
using CryBits.Simulation.Contracts.Components;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Simulation.Movement.Steps;

/// <summary>
/// The outcome of advancing one in-flight tile step by a single simulation tick.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Position"/> always carries the world position for this tick. <see cref="Arrived"/> is
/// only <see langword="true"/> on the tick the actor reaches the target exactly; the tile and facing
/// are then committed to the destination.
/// </para>
/// <para>
/// <see cref="Warp"/> and <see cref="WarpTarget"/> are only populated when the caller supplied map
/// collision to the warp-aware <see cref="MovementKernel"/>.<c>Advance</c> overload and the actor
/// arrived on a tile that has a warp. The kernel never teleports: it reports the fact and the zone
/// commits the map transfer.
/// </para>
/// </remarks>
/// <param name="Arrived">Whether the step completed on this tick.</param>
/// <param name="Warp">Whether the arrival tile has a warp.</param>
/// <param name="Moving">Whether a step is still in progress after this tick.</param>
/// <param name="Position">The position after the tick.</param>
/// <param name="Movement">The movement after the tick.</param>
/// <param name="WarpTarget">The warp target when <paramref name="Warp"/> is <see langword="true"/>.</param>
public readonly record struct MovementStepResult(
    bool Arrived,
    bool Warp,
    bool Moving,
    Position Position,
    MovementComponent Movement,
    WarpTarget? WarpTarget);
