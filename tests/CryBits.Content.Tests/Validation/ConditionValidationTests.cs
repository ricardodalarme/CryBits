using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>A condition the game could not run is reported, wherever it came from.</summary>
public sealed class ConditionValidationTests
{
    public static TheoryData<Condition> Broken() =>
        [
            new VariableCondition(null!),
            new VariableCondition("Not A Key"),
            new VariableCondition("gold", OtherKey: ""),
            new HasItemCondition(ValidationTestData.ItemId, 0),
            new FreeBagSlotsCondition(0),
            new ChanceCondition(101),
            new AllCondition([
                .. Enumerable.Repeat<Condition>(new ChanceCondition(5), ConditionLimits.MaxConditionsPerList + 1),
            ]),
            Nested(ConditionLimits.MaxDepth + 1),
        ];

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_condition_the_game_cannot_run_is_reported(Condition condition)
    {
        var item = ValidationTestData.CreateItem() with { UseConditions = [condition] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidCondition,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    [Fact]
    public void A_loot_entry_condition_is_checked_too()
    {
        var table = new LootTableDefinition
        {
            Id = new ContentId<LootTableDefinition>(new Guid("2a000000-0000-4000-8000-000000000001")),
            Name = new LocalizationKey("loot.test"),
            Entries = [new LootTableEntry { Conditions = [new ChanceCondition(101)] }],
        };
        var snapshot = ValidationTestData.CreateSnapshot();
        snapshot = snapshot.WithDefinitions(
            snapshot.Definitions with
            {
                LootTables = new DefinitionCatalog<LootTableDefinition>([table]),
            }
        );

        Assert.Contains(ContentValidator.Validate(snapshot).Diagnostics, static diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidCondition
        );
    }

    [Fact]
    public void Conditions_nested_to_the_limit_pass()
    {
        var item = ValidationTestData.CreateItem() with { UseConditions = [Nested(ConditionLimits.MaxDepth)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        Assert.True(
            report.IsValid,
            string.Join("; ", report.Diagnostics.Select(static diagnostic => diagnostic.Message))
        );
    }

    private static Condition Nested(int depth) =>
        depth == 0 ? new ChanceCondition(5) : new AllCondition([Nested(depth - 1)]);
}
