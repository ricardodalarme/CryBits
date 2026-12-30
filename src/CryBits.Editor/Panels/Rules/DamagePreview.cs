using CryBits.Content.Formulas;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>What the formula, or without one the numbers, does to a target.</summary>
internal readonly record struct DamagePreview(
    Formula? Formula,
    GameRules Rules,
    Func<int, int, FormulaTestValues> Values
)
{
    public static DamagePreview Of(Formula? formula, GameRules rules, Func<int, int, FormulaTestValues> values) =>
        new(formula, rules, values);

    public string Result(int level, int strength)
    {
        if (Formula is null)
        {
            return $"{Default(strength, Values(level, strength).TargetEndurance)} (default numbers)";
        }

        var context = Context(level, strength);
        var result = Formula.Evaluate(in context);
        var clamped = Math.Max(1L, result.Value);
        return result.DividedByZero ? $"{clamped} (raw {result.Value}, divide by zero -> 0)"
            : clamped == result.Value ? $"{clamped}"
            : $"{clamped} (raw {result.Value}, min 1)";
    }

    /// <summary>The damage at every level, the attacker growing its strength as it levels.</summary>
    public IReadOnlyList<FormulaSamplePoint> Curve(int strength)
    {
        var maxLevel = Math.Clamp(Rules.Progression.MaxLevel, 1, 200);
        var gain = Math.Max(1, Rules.Progression.StatPointsPerLevel);
        var points = new FormulaSamplePoint[maxLevel];
        for (var level = 1; level <= maxLevel; level++)
        {
            var grown = strength + ((level - 1) * gain);
            long value;
            var dividedByZero = false;
            if (Formula is null)
            {
                value = Default(grown, Values(level, grown).TargetEndurance);
            }
            else
            {
                var context = Context(level, grown);
                var result = Formula.Evaluate(in context);
                (value, dividedByZero) = (Math.Max(1L, result.Value), result.DividedByZero);
            }

            points[level - 1] = new FormulaSamplePoint(level, value, dividedByZero);
        }

        return points;
    }

    /// <summary>The formula read with these numbers; a random number is the middle of its range.</summary>
    public FormulaContext Context(int level, int strength) =>
        new(Values(level, strength).Resolve, static (min, max) => min + ((max - min) / 2));

    private long Default(int strength, int targetEndurance)
    {
        var combat = Rules.Combat;
        return Math.Max(1L, combat.BaseDamage + (long)strength - ((long)targetEndurance * combat.DefenseScale / 1000L));
    }
}
