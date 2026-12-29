using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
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

    [Fact]
    public void Self_validated_condition_effect_and_event_command_report_problems()
    {
        var vocabulary = ContentVocabulary
            .BuiltIn.Register<ValidatedCondition>("test.condition")
            .Register<ValidatedEffect>("test.effect")
            .Register<ValidatedEventCommand>("test.command");
        var item = ValidationTestData.CreateItem() with
        {
            UseConditions = [new ValidatedCondition()],
            Effects = [new ValidatedEffect()],
        };
        var ev = new EventDefinition
        {
            Id = new ContentId<EventDefinition>(new Guid("3a000000-0000-4000-8000-000000000001")),
            Name = new LocalizationKey("event.validated"),
            Pages = [new EventPage { Commands = [new ValidatedEventCommand()] }],
        };
        var snapshot = ValidationTestData.CreateSnapshot(items: [item]);
        snapshot = snapshot.WithDefinitions(
            snapshot.Definitions with
            {
                Events = new DefinitionCatalog<EventDefinition>([ev]),
            }
        );

        var report = ContentValidator.Validate(snapshot, vocabulary);

        Assert.Contains(report.Diagnostics, static d =>
            d.Code == ValidationCodes.InvalidCondition && d.Message.Contains("bad condition")
        );
        Assert.Contains(report.Diagnostics, static d =>
            d.Code == ValidationCodes.InvalidEffect && d.Message.Contains("bad effect")
        );
        Assert.Contains(report.Diagnostics, static d =>
            d.Code == ValidationCodes.InvalidEvent && d.Message.Contains("bad command")
        );
    }

    [Fact]
    public void Custom_condition_Describe_with_content_dispatches_polymorphically()
    {
        var item = ValidationTestData.CreateItem();
        var snapshot = ValidationTestData.CreateSnapshot(items: [item]);
        Condition custom = new CustomLookupCondition(item.Id);

        Assert.Equal($"Needs {snapshot.Localization.Get(item.Name)}", custom.Describe(snapshot));
    }

    private sealed record CustomLookupCondition(ContentId<ItemDefinition> Item) : Condition
    {
        public override string Type => "test.custom_lookup";

        public override string Describe() => $"Needs {Item.Value}";

        public override string Describe(IContentLookup content) =>
            content.TryGetDefinition(Item, out var item) ? $"Needs {content.Localization.Get(item.Name)}" : Describe();
    }

    private sealed record ValidatedCondition : Condition, IValidatedDefinition
    {
        public override string Type => "test.condition";

        public override string Describe() => "test";

        public IEnumerable<string> Validate() => ["has a bad condition."];
    }

    private sealed record ValidatedEffect : Effect, IValidatedDefinition
    {
        public override string Type => "test.effect";

        public IEnumerable<string> Validate() => ["has a bad effect."];
    }

    private sealed record ValidatedEventCommand : EventCommand, IValidatedDefinition
    {
        public IEnumerable<string> Validate() => ["has a bad command."];
    }
}
