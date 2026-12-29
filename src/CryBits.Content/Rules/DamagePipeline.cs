using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Definitions.Combat;

namespace CryBits.Content.Rules;

/// <summary>Inputs to one deterministic integer damage resolution.</summary>
public readonly record struct DamageInput
{
    /// <summary>Base damage before defence and multipliers (or formula result when <see cref="UsePrecomputedBase"/> is true).</summary>
    public int BaseAmount { get; init; }

    /// <summary>Attacker's offensive stat (Strength for physical, Intelligence for magical).</summary>
    public int AttackStat { get; init; }

    /// <summary>Target's defensive stat (Endurance for physical, Will for magical).</summary>
    public int DefenseStat { get; init; }

    /// <summary>Target's agility used when dodge is enabled.</summary>
    public int TargetAgility { get; init; }

    /// <summary>Attacker's level, or zero for something without levels, which skips the level step.</summary>
    public int AttackerLevel { get; init; }

    /// <summary>Target's level, or zero for something without levels, which skips the level step.</summary>
    public int TargetLevel { get; init; }

    /// <summary>Whether the attack comes from behind the target's facing direction.</summary>
    public bool IsBackAttack { get; init; }

    /// <summary>Whether the target is actively holding block (or has a block bonus).</summary>
    public bool TargetHoldingBlock { get; init; }

    /// <summary>Whether the target is invulnerable.</summary>
    public bool TargetInvulnerable { get; init; }

    /// <summary>Damage category (Physical, Magical, or Pure).</summary>
    public DamageCategory Category { get; init; }

    /// <summary>Target's resistance in per mille for the hit's damage type (0 neutral, 1000 immune, -1000 double, &lt;-1000 heal).</summary>
    public int ResistancePerMille { get; init; }

    /// <summary>Target's available shield hit points before this hit.</summary>
    public int ShieldAvailable { get; init; }

    /// <summary>Fair Play damage percentage (100 = full, e.g. 50 for PvP scaling).</summary>
    public int FairPlayPercent { get; init; }

    /// <summary>When true, <see cref="BaseAmount"/> already includes attack/defence (e.g. from custom damage formula or fixed effect).</summary>
    public bool UsePrecomputedBase { get; init; }

    /// <summary>When true, accuracy/dodge/block/crit rolls are skipped (e.g. periodic DoT or reflected damage).</summary>
    public bool BypassAvoidance { get; init; }

    /// <summary>Optional extra armor penetration in per mille (0..1000).</summary>
    public int ExtraArmorPenetrationPerMille { get; init; }

    /// <summary>Creates a default input with neutral FairPlayPercent (100) and level 1.</summary>
    public DamageInput()
    {
        AttackerLevel = 1;
        TargetLevel = 1;
        FairPlayPercent = 100;
    }
}

/// <summary>One step in the damage calculation log, used by the Editor's combat preview and diagnostics.</summary>
/// <param name="Step">Short step name (e.g. "Dodge", "Critical", "Resistance").</param>
/// <param name="Summary">Human-readable explanation of what happened at this step.</param>
/// <param name="Value">The running integer damage value after this step.</param>
public readonly record struct DamageStep(string Step, string Summary, int Value);

/// <summary>The complete deterministic result of one damage resolution.</summary>
/// <param name="Outcome">Visible outcome (Normal, Critical, Miss, Dodge, Block, Immune, Absorbed, Heal).</param>
/// <param name="FinalDamage">HP damage dealt to the target after shield absorption.</param>
/// <param name="Healing">HP healed when negative resistance absorbs the hit.</param>
/// <param name="ShieldAbsorbed">Amount of damage absorbed by shields.</param>
/// <param name="Steps">Step-by-step breakdown when requested, or empty.</param>
public readonly record struct DamageResult(
    HitOutcome Outcome,
    int FinalDamage,
    int Healing,
    int ShieldAbsorbed,
    ImmutableArray<DamageStep> Steps
)
{
    /// <summary>Whether the hit was a critical strike.</summary>
    public bool IsCritical => Outcome == HitOutcome.Critical;
}

/// <summary>
/// Shared, deterministic, integer-only damage pipeline used by melee combat, effects, statuses,
/// spells, and the Editor's step-by-step combat preview.
/// </summary>
public static class DamagePipeline
{
    /// <summary>Per-mille denominator (1000 = 100%).</summary>
    public const int PerMille = 1000;

    /// <summary>Maximum dodge chance in per mille (50%).</summary>
    public const int MaxDodgePerMille = 500;

    /// <summary>Maximum level-difference bonus or penalty in per mille (+/- 30%).</summary>
    public const int MaxLevelDiffPerMille = 300;

    /// <summary>
    /// Resolves one hit step by step using integer-only math.
    /// </summary>
    /// <param name="input">Attacker, target, and hit parameters.</param>
    /// <param name="rules">The game's combat rules.</param>
    /// <param name="rollPerMille">Returns true with probability <c>chance / 1000</c>.</param>
    /// <param name="rollSpread">Returns a deterministic integer in <c>[-spread, +spread]</c>.</param>
    /// <param name="recordSteps">When true, populates <see cref="DamageResult.Steps"/> for the Editor combat log.</param>
    public static DamageResult Resolve(
        in DamageInput input,
        in CombatRules rules,
        Func<int, bool> rollPerMille,
        Func<int, int> rollSpread,
        bool recordSteps = false
    )
    {
        var steps = recordSteps ? ImmutableArray.CreateBuilder<DamageStep>(12) : null;

        // 0. Invulnerable
        if (input.TargetInvulnerable)
        {
            steps?.Add(new DamageStep("Invulnerable", "Target is invulnerable (0 damage).", 0));
            return new DamageResult(HitOutcome.Immune, 0, 0, 0, steps?.ToImmutable() ?? []);
        }

        // 1. Accuracy (Hit or Miss)
        if (!input.BypassAvoidance && rules.EnableAccuracy)
        {
            var hitChance = Math.Clamp(rules.BaseHitChancePerMille, 0, PerMille);
            if (!rollPerMille(hitChance))
            {
                steps?.Add(
                    new DamageStep(
                        "Accuracy",
                        string.Create(CultureInfo.InvariantCulture, $"Missed ({hitChance / 10}% hit chance)."),
                        0
                    )
                );
                return new DamageResult(HitOutcome.Miss, 0, 0, 0, steps?.ToImmutable() ?? []);
            }

            steps?.Add(
                new DamageStep(
                    "Accuracy",
                    string.Create(CultureInfo.InvariantCulture, $"Hit ({hitChance / 10}% hit chance)."),
                    0
                )
            );
        }
        else if (recordSteps)
        {
            steps!.Add(new DamageStep("Accuracy", "Turned off (always hits).", 0));
        }

        // 2. Dodge
        if (!input.BypassAvoidance && rules.EnableDodge)
        {
            var dodgeChance = (int)
                Math.Clamp((long)Math.Max(0, input.TargetAgility) * rules.DodgePerAgilityPerMille, 0, MaxDodgePerMille);
            if (dodgeChance > 0 && rollPerMille(dodgeChance))
            {
                steps?.Add(
                    new DamageStep(
                        "Dodge",
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Dodged ({dodgeChance / 10}% from {input.TargetAgility} agility)."
                        ),
                        0
                    )
                );
                return new DamageResult(HitOutcome.Dodge, 0, 0, 0, steps?.ToImmutable() ?? []);
            }

            steps?.Add(
                new DamageStep(
                    "Dodge",
                    string.Create(CultureInfo.InvariantCulture, $"Not dodged ({dodgeChance / 10}% chance)."),
                    0
                )
            );
        }
        else if (recordSteps)
        {
            steps!.Add(new DamageStep("Dodge", "Turned off.", 0));
        }

        // 3. Block
        var blocked = false;
        if (!input.BypassAvoidance && (rules.EnableBlock || input.TargetHoldingBlock))
        {
            var blockChance = input.TargetHoldingBlock ? PerMille : Math.Clamp(rules.BlockChancePerMille, 0, PerMille);
            if (blockChance > 0 && rollPerMille(blockChance))
            {
                blocked = true;
                steps?.Add(
                    new DamageStep(
                        "Block",
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Blocked (-{rules.BlockReductionPerMille / 10}% damage)."
                        ),
                        0
                    )
                );
            }
            else if (recordSteps)
            {
                steps!.Add(
                    new DamageStep(
                        "Block",
                        string.Create(CultureInfo.InvariantCulture, $"Not blocked ({blockChance / 10}% chance)."),
                        0
                    )
                );
            }
        }
        else if (recordSteps)
        {
            steps!.Add(new DamageStep("Block", "Turned off.", 0));
        }

        // 4. Base, Attack & Defence (respecting Pure damage & Armor Penetration)
        long damage;
        if (input.UsePrecomputedBase)
        {
            damage = Math.Max(rules.MinimumDamage, input.BaseAmount);
            steps?.Add(
                new DamageStep(
                    "Base",
                    string.Create(CultureInfo.InvariantCulture, $"Precomputed base = {damage}."),
                    ClampInt(damage)
                )
            );
        }
        else
        {
            var raw = (long)input.BaseAmount + input.AttackStat;
            long defense = 0;
            if (input.Category != DamageCategory.Pure)
            {
                var totalPen = Math.Clamp(
                    rules.ArmorPenetrationPerMille + input.ExtraArmorPenetrationPerMille,
                    0,
                    PerMille
                );
                var rawDef = (long)input.DefenseStat * rules.DefenseScale / PerMille;
                defense = rawDef * (PerMille - totalPen) / PerMille;
            }

            damage = Math.Max(rules.MinimumDamage, raw - defense);
            steps?.Add(
                new DamageStep(
                    "Attack & Defence",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{input.Category}: {input.BaseAmount} base + {input.AttackStat} atk - {defense} def = {damage}."
                    ),
                    ClampInt(damage)
                )
            );
        }

        // 5. Random spread
        if (rules.RandomSpreadPerMille > 0 && !input.BypassAvoidance)
        {
            var delta = rollSpread(rules.RandomSpreadPerMille);
            damage = Math.Max(rules.MinimumDamage, damage * (PerMille + delta) / PerMille);
            steps?.Add(
                new DamageStep(
                    "Spread",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{(delta >= 0 ? "+" : "")}{delta / 10}% spread -> {damage}."
                    ),
                    ClampInt(damage)
                )
            );
        }

        // 6. Back attack bonus
        if (input.IsBackAttack && rules.BackAttackBonusPerMille > 0)
        {
            damage = damage * (PerMille + rules.BackAttackBonusPerMille) / PerMille;
            steps?.Add(
                new DamageStep(
                    "Back attack",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"+{rules.BackAttackBonusPerMille / 10}% from behind -> {damage}."
                    ),
                    ClampInt(damage)
                )
            );
        }

        // 7. Level difference
        if (
            rules.LevelDifferenceScalePerMille > 0
            && input.AttackerLevel > 0
            && input.TargetLevel > 0
            && input.AttackerLevel != input.TargetLevel
        )
        {
            var diff = Math.Clamp(
                (input.AttackerLevel - input.TargetLevel) * rules.LevelDifferenceScalePerMille,
                -MaxLevelDiffPerMille,
                MaxLevelDiffPerMille
            );
            damage = Math.Max(rules.MinimumDamage, damage * (PerMille + diff) / PerMille);
            steps?.Add(
                new DamageStep(
                    "Level diff",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Lv {input.AttackerLevel} vs {input.TargetLevel} ({(diff >= 0 ? "+" : "")}{diff / 10}%) -> {damage}."
                    ),
                    ClampInt(damage)
                )
            );
        }

        // 8. Critical hit
        var critical =
            !input.BypassAvoidance
            && !blocked
            && rules.CriticalChancePerMille > 0
            && rollPerMille(rules.CriticalChancePerMille);
        if (critical)
        {
            damage = Math.Min(damage, int.MaxValue) * rules.CriticalMultiplierPerMille / PerMille;
            steps?.Add(
                new DamageStep(
                    "Critical",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Critical x{rules.CriticalMultiplierPerMille / 1000}.{rules.CriticalMultiplierPerMille % 1000 / 100} -> {damage}."
                    ),
                    ClampInt(damage)
                )
            );
        }
        else if (recordSteps)
        {
            steps!.Add(
                new DamageStep(
                    "Critical",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Normal ({rules.CriticalChancePerMille / 10}% crit chance)."
                    ),
                    ClampInt(damage)
                )
            );
        }

        // 9. Block mitigation
        if (blocked)
        {
            damage = Math.Max(rules.MinimumDamage, damage * (PerMille - rules.BlockReductionPerMille) / PerMille);
            steps?.Add(
                new DamageStep(
                    "Block mitigation",
                    string.Create(CultureInfo.InvariantCulture, $"Reduced to {damage}."),
                    ClampInt(damage)
                )
            );
        }

        // 10. Damage type & resistance
        var clamped = ClampInt(damage);
        DamageMath.Apply(clamped, input.ResistancePerMille, out var afterResist, out var healing);
        if (healing > 0)
        {
            steps?.Add(
                new DamageStep(
                    "Resistance",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Absorbed as +{healing} heal (resist {input.ResistancePerMille}‰)."
                    ),
                    healing
                )
            );
            return new DamageResult(HitOutcome.Heal, 0, healing, 0, steps?.ToImmutable() ?? []);
        }

        if (afterResist == 0 && input.ResistancePerMille >= DamageMath.ImmunePerMille)
        {
            steps?.Add(new DamageStep("Resistance", "Immune (1000‰ resistance -> 0 damage).", 0));
            return new DamageResult(HitOutcome.Immune, 0, 0, 0, steps?.ToImmutable() ?? []);
        }

        if (input.ResistancePerMille != 0)
        {
            steps?.Add(
                new DamageStep(
                    "Resistance",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Resist {input.ResistancePerMille}‰ -> {afterResist}."
                    ),
                    afterResist
                )
            );
        }

        // 11. Fair Play scaling
        var afterFairPlay =
            input.FairPlayPercent == 100 ? afterResist : ClampInt((long)afterResist * input.FairPlayPercent / 100);
        if (input.FairPlayPercent != 100)
        {
            steps?.Add(
                new DamageStep(
                    "Fair Play",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"PvP scale {input.FairPlayPercent}% -> {afterFairPlay}."
                    ),
                    afterFairPlay
                )
            );
        }

        // 12. Shield absorption
        var shieldAbsorbed = Math.Min(afterFairPlay, Math.Max(0, input.ShieldAvailable));
        var finalDamage = afterFairPlay - shieldAbsorbed;
        if (shieldAbsorbed > 0)
        {
            steps?.Add(
                new DamageStep(
                    "Shield",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Shield absorbed {shieldAbsorbed}, remaining {finalDamage}."
                    ),
                    finalDamage
                )
            );
        }

        var outcome =
            finalDamage == 0 && shieldAbsorbed > 0 ? HitOutcome.Absorbed
            : critical ? HitOutcome.Critical
            : blocked ? HitOutcome.Block
            : HitOutcome.Normal;

        steps?.Add(
            new DamageStep(
                "Final",
                string.Create(CultureInfo.InvariantCulture, $"{outcome}: {finalDamage} HP damage."),
                finalDamage
            )
        );
        return new DamageResult(outcome, finalDamage, 0, shieldAbsorbed, steps?.ToImmutable() ?? []);
    }

    private static int ClampInt(long value) =>
        value > int.MaxValue ? int.MaxValue
        : value < 0 ? 0
        : (int)value;
}
