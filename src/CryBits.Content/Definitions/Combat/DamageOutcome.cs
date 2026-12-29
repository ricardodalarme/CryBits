namespace CryBits.Content.Definitions.Combat;

/// <summary>The broad damage class determining how defence applies.</summary>
public enum DamageCategory : byte
{
    /// <summary>Physical damage mitigated by endurance/physical defence.</summary>
    Physical = 0,

    /// <summary>Magical damage mitigated by will/magical defence.</summary>
    Magical = 1,

    /// <summary>Pure damage that ignores defence and armor penetration.</summary>
    Pure = 2,
}

/// <summary>What did the damage or healing, so only a weapon shows its wielder attacking.</summary>
/// <remarks>Wire-stable values; append only, never renumber.</remarks>
public enum DamageSource : byte
{
    /// <summary>A weapon or bare hand that reaches the target: the blow lands with the attack pose.</summary>
    Swing = 0,

    /// <summary>A weapon's projectile arriving.</summary>
    Shot = 1,

    /// <summary>A spell, an item, a status or anything else that is not an attack.</summary>
    Effect = 2,
}

/// <summary>The visible outcome of one hit or damage attempt.</summary>
/// <remarks>Wire-stable values; append only, never renumber.</remarks>
public enum HitOutcome : byte
{
    /// <summary>A normal damaging hit.</summary>
    Normal = 0,

    /// <summary>A critical hit.</summary>
    Critical = 1,

    /// <summary>The attack missed due to accuracy.</summary>
    Miss = 2,

    /// <summary>The target dodged the attack.</summary>
    Dodge = 3,

    /// <summary>The target blocked part of the hit.</summary>
    Block = 4,

    /// <summary>The target was immune or invulnerable to the hit.</summary>
    Immune = 5,

    /// <summary>The hit was fully absorbed by a shield.</summary>
    Absorbed = 6,

    /// <summary>Negative resistance absorbed the hit as healing.</summary>
    Heal = 7,
}
