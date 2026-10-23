using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The server-side attack state of an entity.
/// </summary>
/// <remarks>
/// The component holds a process-local <see cref="EntityHandle"/>, so it is server-only and never
/// replicated. <see cref="EntityHandle.None"/> is the explicit "no target" sentinel: construct the
/// component with it instead of relying on <c>default</c>.
/// </remarks>
/// <param name="Target">The entity under attack, or <see cref="EntityHandle.None"/>.</param>
/// <param name="LastAttackTick">The tick of the last resolved attack, or zero when none was made.</param>
/// <param name="CooldownTicks">The number of ticks that must elapse between two attacks.</param>
public readonly record struct Combat(EntityHandle Target, long LastAttackTick, int CooldownTicks);
