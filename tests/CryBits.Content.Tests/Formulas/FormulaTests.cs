using CryBits.Content.Formulas;
using CryBits.Core.Determinism;
using Xunit;

namespace CryBits.Content.Tests.Formulas;

public sealed class FormulaTests
{
    [Fact]
    public void Arithmetic_precedence_parentheses_and_unary_work()
    {
        var formula = Formula.Parse("2 + 3 * (4 - 1) - -5");
        var eval = formula.Evaluate(new FormulaContext(null));

        Assert.False(eval.DividedByZero);
        Assert.Equal(16, eval.Value);
    }

    [Fact]
    public void Division_by_zero_returns_zero_and_flags_warning()
    {
        var formula = Formula.Parse("100 / (5 - 5)");
        var eval = formula.Evaluate(new FormulaContext(null));

        Assert.True(eval.DividedByZero);
        Assert.Equal(0, eval.Value);
    }

    [Fact]
    public void If_evaluates_lazily_and_does_not_trigger_untaken_division_by_zero()
    {
        var formula = Formula.Parse("if(level >= 10, strength * 3, 10 / 0)");
        var values = new Dictionary<string, long> { ["level"] = 12, ["strength"] = 7 };
        var eval = formula.Evaluate(FormulaContext.FromDictionary(values));

        Assert.False(eval.DividedByZero);
        Assert.Equal(21, eval.Value);
    }

    [Fact]
    public void Functions_min_max_clamp_abs_and_comparisons_work()
    {
        var formula = Formula.Parse("clamp(max(strength * 2, 10) - min(target.defense, 5) + abs(-3), 1, 50)");
        var values = new Dictionary<string, long> { ["strength"] = 8, ["target.defense"] = 9 };
        var eval = formula.Evaluate(FormulaContext.FromDictionary(values));

        Assert.Equal(14, eval.Value); // max(16, 10) - min(9, 5) + 3 = 16 - 5 + 3 = 14
        Assert.Equal(["strength", "target.defense"], formula.Identifiers);
    }

    [Fact]
    public void Random_is_deterministic_with_same_seed()
    {
        var formula = Formula.Parse("10 + random(1, 20) + random(1, 20)");

        long Run(ulong seed)
        {
            var rng = DeterministicRandom.Create(seed);
            var ctx = new FormulaContext(null, (min, max) => min + (long)(rng.NextUInt64() % (ulong)(max - min + 1)));
            return formula.Evaluate(in ctx).Value;
        }

        Assert.Equal(Run(42), Run(42));
        Assert.InRange(Run(42), 12, 50);
    }

    [Fact]
    public void Saturating_arithmetic_never_overflows()
    {
        var formula = Formula.Parse("9223372036854775800 + 1000");
        var eval = formula.Evaluate(new FormulaContext(null));
        Assert.Equal(long.MaxValue, eval.Value);
    }

    [Fact]
    public void Parse_errors_point_at_offending_token()
    {
        Assert.False(Formula.TryParse("strength + foo(1, 2)", out _, out var error));
        Assert.NotNull(error);
        Assert.Equal("formula.unknown_function", error.Value.Code);
        Assert.Equal(11, error.Value.Position);
        Assert.Equal(3, error.Value.Length);
    }

    [Fact]
    public void Sample_curve_plots_levels_in_order()
    {
        var formula = Formula.Parse("level * 5 + 10");
        var curve = formula.SampleCurve(1, 5, level =>
            (ReadOnlySpan<char> name, out long value) =>
            {
                if (name.Equals("level", StringComparison.Ordinal))
                {
                    value = level;
                    return true;
                }

                value = 0;
                return false;
            });

        Assert.Equal(5, curve.Length);
        Assert.Equal(15, curve[0].Value);
        Assert.Equal(35, curve[4].Value);
    }

    [Fact]
    public void Dotted_variable_segments_beginning_with_digits_and_world_time_names_are_valid()
    {
        var formula = Formula.Parse("world.e.0123456789abcdef0123456789abcdef.ready > tick && day >= 1 && hertz == 30");

        Assert.Empty(FormulaNames.Unknown(formula));
        var values = new Dictionary<string, long>
        {
            ["world.e.0123456789abcdef0123456789abcdef.ready"] = 100,
            ["tick"] = 50,
            ["day"] = 2,
            ["hertz"] = 30,
        };
        Assert.Equal(1, formula.Evaluate(FormulaContext.FromDictionary(values)).Value);
    }
}
