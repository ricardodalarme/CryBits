using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>
/// The server-side attack state of an entity.
/// </summary>
/// <remarks>
/// <para>
/// The component holds a process-local <see cref="EntityHandle"/>, so it is server-only and never
/// replicated. <see cref="EntityHandle.None"/> is the explicit "no target" sentinel: construct the
/// component with it instead of relying on <c>default</c>.
/// </para>
/// <para>
/// A default handle is <c>(0, 0)</c>, which is a valid entity slot, not <see cref="EntityHandle.None"/>.
/// Always test <see cref="HasTarget"/> instead of comparing <see cref="Target"/> with
/// <c>default</c>; a default-constructed component reports a target even though no system assigned one.
/// </para>
/// </remarks>
/// <param name="Target">The entity under attack, or <see cref="EntityHandle.None"/>.</param>
/// <param name="LastAttackTick">The tick of the last attack on someone, which counts as combat, or zero.</param>
/// <param name="CooldownTicks">The number of ticks that must elapse between two attacks.</param>
/// <param name="LastHitTick">The tick this entity last took damage, or zero when it never did.</param>
/// <param name="FightUntilTick">The tick this entity leaves combat on, or zero when it never fought.</param>
/// <param name="AggressionTick">The tick this entity last attacked a player unprovoked, or zero.</param>
/// <param name="ProtectedUntilTick">Players cannot hurt this entity before this tick.</param>
/// <param name="LastSwingTick">
/// The tick of the last swing or shot, at someone or at nobody, or zero. It paces the next one.
/// </param>
[Component("rpg.combat")]
public readonly record struct AttackState(
    EntityHandle Target,
    long LastAttackTick,
    int CooldownTicks,
    long LastHitTick = 0,
    long FightUntilTick = 0,
    long AggressionTick = 0,
    long ProtectedUntilTick = 0,
    long LastSwingTick = 0) : IPlaceBound<AttackState>
{
    /// <summary>Forgets who was attacked. A fight itself does not end at a door.</summary>
    public static AttackState AtNewPlace(AttackState value) =>
        value with { Target = EntityHandle.None, LastAttackTick = 0, LastHitTick = 0, LastSwingTick = 0 };

    /// <summary>Gets a value indicating whether this entity currently has an attack target.</summary>
    /// <remarks>
    /// This is the only correct "has a target" test: <c>default(EntityHandle)</c> is a valid handle, so a
    /// default-constructed component is not target-free.
    /// </remarks>
    public bool HasTarget => !Target.IsNone;
}
