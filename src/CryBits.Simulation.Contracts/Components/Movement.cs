using CryBits.Core.Math;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The in-flight movement of an entity between two tiles.
/// </summary>
/// <remarks>
/// The component describes a step that is already committed to: <see cref="Target"/> is the world
/// position the entity is moving toward and <see cref="Destination"/> the tile it will finish on.
/// <see cref="Moving"/> is <see langword="false"/> while the entity is idle, and the remaining fields
/// then describe the last completed step.
/// </remarks>
/// <param name="Target">The world position the entity is moving toward.</param>
/// <param name="Destination">The tile the entity will occupy when the step completes.</param>
/// <param name="Direction">The direction of the step.</param>
/// <param name="Mode">The pace of the step.</param>
/// <param name="SpeedUnitsPerTick">The number of world units travelled per tick at this pace.</param>
/// <param name="Moving">Whether a step is in progress.</param>
public readonly record struct Movement(
    WorldPosition Target,
    TilePosition Destination,
    Direction Direction,
    MovementMode Mode,
    int SpeedUnitsPerTick,
    bool Moving);
