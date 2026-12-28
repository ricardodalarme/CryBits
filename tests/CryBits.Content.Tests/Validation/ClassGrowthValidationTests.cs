using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Content.Validation;

namespace CryBits.Content.Tests.Validation;

/// <summary>Class curves and rewards a game maker can get wrong, and the curve the game reads.</summary>
public sealed class ClassGrowthValidationTests
{
    [Fact]
    public void A_table_that_does_not_grow_is_reported() =>
        AssertGrowthError(ValidationTestData.CreateClass() with { ExperienceTable = [100, 100] });

    [Fact]
    public void A_formula_that_reads_something_else_is_reported() =>
        AssertGrowthError(ValidationTestData.CreateClass() with { ExperienceFormula = "level * gold" });

    [Fact]
    public void Two_rewards_for_one_level_are_reported() =>
        AssertGrowthError(
            ValidationTestData.CreateClass() with
            {
                LevelRewards = [new LevelRewardDefinition { Level = 2 }, new LevelRewardDefinition { Level = 2 }],
            }
        );

    [Fact]
    public void A_game_where_every_class_is_locked_is_reported() =>
        AssertGrowthError(ValidationTestData.CreateClass() with { Locked = true });

    [Fact]
    public void A_table_replaces_the_formula_and_goes_on_by_its_last_step()
    {
        var rules = GameRules.Default.Progression;
        var withTable = ValidationTestData.CreateClass() with
        {
            ExperienceTable = [10, 25],
            ExperienceFormula = "level",
        };

        Assert.Equal(0, ExperienceCurve.ExperienceForLevel(rules, withTable, 1));
        Assert.Equal(25, ExperienceCurve.ExperienceForLevel(rules, withTable, 3));
        Assert.Equal(55, ExperienceCurve.ExperienceForLevel(rules, withTable, 5));
    }

    [Theory]
    [InlineData(5, 5, 100)]
    [InlineData(5, 8, 130)]
    [InlineData(20, 1, 10)]
    public void Experience_scales_with_the_level_of_the_enemy(int player, int enemy, long expected) =>
        Assert.Equal(expected, ExperienceCurve.ScaleForLevelDifference(100, player, enemy, 10));

    [Fact]
    public void Bonuses_add_up() =>
        // 1000 event, plus 100 for each of the two other party members.
        Assert.Equal(220, ExperienceCurve.ApplyBonuses(100, 1000, 3, 100, 0));

    private static void AssertGrowthError(ClassDefinition definition) =>
        ValidationAssertions.AssertContains(
            ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [definition])),
            ValidationCodes.InvalidClassGrowth
        );
}
