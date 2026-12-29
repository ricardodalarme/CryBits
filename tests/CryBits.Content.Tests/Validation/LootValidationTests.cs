using CryBits.Content.Definitions.Items;
using CryBits.Content.Validation;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>Loot tables that could give too much are refused.</summary>
public sealed class LootValidationTests
{
    [Fact]
    public void A_chain_that_multiplies_past_one_uses_budget_is_an_error()
    {
        var messages = Messages(Chain(3, rolls: 20));

        Assert.Contains(messages, static message => message.Contains("8000 stacks", StringComparison.Ordinal));
    }

    [Fact]
    public void A_deep_chain_is_reported_as_deep_and_not_as_containing_itself()
    {
        var messages = Messages(Chain(12, rolls: 1));

        Assert.Contains(messages, static message => message.Contains("nested more than", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, static message =>
            message.Contains("contains itself", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A_table_that_reaches_itself_is_reported()
    {
        LootTableDefinition[] tables = [Link(0, 1, rolls: 1), Link(1, 0, rolls: 1)];

        Assert.Contains(Messages(tables), static message =>
            message.Contains("contains itself", StringComparison.Ordinal)
        );
    }

    private static string[] Messages(LootTableDefinition[] tables) =>
        [
            .. ContentValidator
                .Validate(ValidationTestData.CreateSnapshot(lootTables: tables))
                .Diagnostics.Select(static diagnostic => diagnostic.Message),
        ];

    private static LootTableDefinition[] Chain(int links, int rolls) =>
        [.. Enumerable.Range(0, links).Select(index => Link(index, index == links - 1 ? null : index + 1, rolls))];

    private static ContentId<LootTableDefinition> Id(int index) =>
        new(new Guid(index + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 9]));

    private static LootTableDefinition Link(int index, int? next, int rolls) =>
        new()
        {
            Id = Id(index),
            Name = ValidationTestData.FirstMapNameKey,
            Rolls = rolls,
            Entries =
            [
                next is { } nested
                    ? new LootTableEntry { Table = Id(nested), Weight = 1 }
                    : new LootTableEntry { Item = ValidationTestData.ItemId, Weight = 1 },
            ],
        };
}
