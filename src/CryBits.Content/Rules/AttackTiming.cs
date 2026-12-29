using CryBits.Content.Definitions.Combat;

namespace CryBits.Content.Rules;

/// <summary>
/// The three parts of one attack in ticks: wind-up before the blow, the hit, and recovery after it.
/// </summary>
/// <param name="WindUpTicks">The ticks from the attack starting until the blow lands.</param>
/// <param name="HitTicks">The ticks the hit phase lasts; the blow lands on its first tick.</param>
/// <param name="RecoveryTicks">The ticks after the hit phase before another attack may start.</param>
public readonly record struct AttackTiming(int WindUpTicks, int HitTicks, int RecoveryTicks)
{
    /// <summary>The ticks from one attack starting to the next: wind-up, hit and recovery together.</summary>
    public int CycleTicks => (int)Math.Min(int.MaxValue, (long)WindUpTicks + HitTicks + RecoveryTicks);

    /// <summary>
    /// The timing of an attack: the weapon's own values, each falling back to the game's rule when the
    /// weapon leaves that part at zero, or the game's rule alone for bare hands or a plain weapon.
    /// </summary>
    /// <param name="weapon">The weapon's attack profile, or <see langword="null"/> for bare hands.</param>
    /// <param name="rules">The game's combat rules.</param>
    /// <returns>The timing of one attack.</returns>
    public static AttackTiming For(WeaponProfile? weapon, in CombatRules rules) =>
        weapon is null
            ? new AttackTiming(rules.AttackWindUpTicks, rules.AttackHitTicks, rules.AttackRecoveryTicks)
            : new AttackTiming(
                weapon.WindUpTicks > 0 ? weapon.WindUpTicks : rules.AttackWindUpTicks,
                weapon.HitTicks > 0 ? weapon.HitTicks : rules.AttackHitTicks,
                weapon.RecoveryTicks > 0 ? weapon.RecoveryTicks : rules.AttackRecoveryTicks
            );
}
