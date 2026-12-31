using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Rules;
using static CryBits.Editor.Panels.Rules.Catalog.RuleInputs;

namespace CryBits.Editor.Panels.Rules.Catalog;

internal static class CombatFields
{
    private const FormUnit PerMille = FormUnit.PerMille;

    public static IReadOnlyList<RuleField> All() =>
        [
            Number("Base damage", c => c.BaseDamage, (c, v) => c with { BaseDamage = v }),
            Number("Defense scale", c => c.DefenseScale, (c, v) => c with { DefenseScale = v }, PerMille),
            Number("Smallest damage of a hit", c => c.MinimumDamage, (c, v) => c with { MinimumDamage = v }),
            Number(
                "Defence ignored by every hit",
                c => c.ArmorPenetrationPerMille,
                (c, v) => c with { ArmorPenetrationPerMille = v },
                PerMille
            ),
            Number(
                "Random damage spread",
                c => c.RandomSpreadPerMille,
                (c, v) => c with { RandomSpreadPerMille = v },
                PerMille,
                "Up or down from the damage"
            ),
            Number(
                "Critical chance",
                c => c.CriticalChancePerMille,
                (c, v) => c with { CriticalChancePerMille = v },
                PerMille,
                "0 is off"
            ),
            Number(
                "Critical damage",
                c => c.CriticalMultiplierPerMille,
                (c, v) => c with { CriticalMultiplierPerMille = v },
                PerMille
            ),
            Number(
                "Bonus for hitting from behind",
                c => c.BackAttackBonusPerMille,
                (c, v) => c with { BackAttackBonusPerMille = v },
                PerMille,
                "0 is off"
            ),
            Number(
                "Damage change per level of difference",
                c => c.LevelDifferenceScalePerMille,
                (c, v) => c with { LevelDifferenceScalePerMille = v },
                PerMille,
                "0 is off"
            ),
            Toggle("Attacks can miss", c => c.EnableAccuracy, (c, v) => c with { EnableAccuracy = v }),
            Number(
                "Chance to hit",
                c => c.BaseHitChancePerMille,
                (c, v) => c with { BaseHitChancePerMille = v },
                PerMille
            ),
            Toggle("Targets can dodge", c => c.EnableDodge, (c, v) => c with { EnableDodge = v }),
            Number(
                "Dodge chance per point of agility",
                c => c.DodgePerAgilityPerMille,
                (c, v) => c with { DodgePerAgilityPerMille = v },
                PerMille
            ),
            Toggle("Targets can block", c => c.EnableBlock, (c, v) => c with { EnableBlock = v }),
            Number("Block chance", c => c.BlockChancePerMille, (c, v) => c with { BlockChancePerMille = v }, PerMille),
            Number(
                "Damage a block removes",
                c => c.BlockReductionPerMille,
                (c, v) => c with { BlockReductionPerMille = v },
                PerMille
            ),
            Number(
                "Attack wind-up",
                c => c.AttackWindUpTicks,
                (c, v) => c with { AttackWindUpTicks = v },
                FormUnit.Ticks
            ),
            Number("Attack hit", c => c.AttackHitTicks, (c, v) => c with { AttackHitTicks = v }, FormUnit.Ticks),
            Number(
                "Attack recovery",
                c => c.AttackRecoveryTicks,
                (c, v) => c with { AttackRecoveryTicks = v },
                FormUnit.Ticks
            ),
            Shape(),
            Number("Attack range", c => c.AttackRangeTiles, (c, v) => c with { AttackRangeTiles = v }, FormUnit.Tiles),
        ];

    private static ChoiceRuleField Shape() =>
        new(
            Spec(
                "Attack shape",
                c => (int)c.AttackShape,
                (c, v) => c with { AttackShape = (WeaponShape)v },
                FormUnit.None,
                string.Empty
            ),
            [
                new((int)WeaponShape.Arc, "Arc"),
                new((int)WeaponShape.Line, "Line"),
                new((int)WeaponShape.Circle, "Circle"),
                new((int)WeaponShape.Target, "Target"),
            ]
        );

    private static NumberRuleField Number(
        string label,
        Func<CombatRules, int> read,
        Func<CombatRules, int, CombatRules> write,
        FormUnit unit = FormUnit.None,
        string hint = ""
    ) => new(Spec(label, read, write, unit, hint));

    private static FlagRuleField Toggle(
        string label,
        Func<CombatRules, bool> read,
        Func<CombatRules, bool, CombatRules> write
    ) => new(Spec(label, c => read(c) ? 1 : 0, (c, v) => write(c, Flag(v)), FormUnit.None, string.Empty));

    private static RuleSpec Spec(
        string label,
        Func<CombatRules, int> read,
        Func<CombatRules, int, CombatRules> write,
        FormUnit unit,
        string hint
    ) => new(label, r => read(r.Combat), (r, v) => r with { Combat = write(r.Combat, v) }, unit, hint);
}
