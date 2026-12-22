using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Simulation.Contracts.Snapshots;

/// <summary>
/// The replicated step an entity is currently taking.
/// </summary>
/// <remarks>
/// <see cref="Moving"/> is <see langword="false"/> while the entity is idle, and the remaining fields
/// then describe the last completed step. A client interpolates toward <see cref="Target"/> and must not
/// extrapolate past it.
/// </remarks>
/// <param name="Target">The world position the entity is moving toward.</param>
/// <param name="Direction">The direction of the step.</param>
/// <param name="Mode">The pace of the step.</param>
/// <param name="Moving">Whether a step is in progress.</param>
public readonly record struct MovementSnapshot(
    WorldPosition Target,
    Direction Direction,
    MovementMode Mode,
    bool Moving);
