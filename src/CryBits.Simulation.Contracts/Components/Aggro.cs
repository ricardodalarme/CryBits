using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The server-side threat target of an entity.
/// </summary>
/// <remarks>
/// The component holds a process-local <see cref="EntityHandle"/>, so it is server-only and never
/// replicated. <see cref="EntityHandle.None"/> is the explicit "no target" sentinel: construct the
/// component with it instead of relying on <c>default</c>.
/// </remarks>
/// <param name="Target">The entity with the highest threat, or <see cref="EntityHandle.None"/>.</param>
/// <param name="Threat">The accumulated threat against <paramref name="Target"/>.</param>
/// <param name="LastUpdatedTick">The tick at which the threat was last recalculated.</param>
public readonly record struct Aggro(EntityHandle Target, int Threat, long LastUpdatedTick);
