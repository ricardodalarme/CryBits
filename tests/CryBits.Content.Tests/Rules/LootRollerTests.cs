using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Rules;

public sealed class LootRollerTests
{
    private static readonly ContentId<ItemDefinition> Gold = new(Guid.Parse("00000000-0000-4000-8000-000000000001"));
    private static readonly ContentId<ItemDefinition> Gem = new(Guid.Parse("00000000-0000-4000-8000-000000000002"));
    private static readonly ContentId<LootTableDefinition> Rare = new(
        Guid.Parse("00000000-0000-4000-8000-000000000003")
    );

    private static readonly DefinitionCatalog<LootTableDefinition> Tables = new([
        new LootTableDefinition
        {
            Id = Rare,
            Name = new LocalizationKey("loot.rare"),
            Entries = [new LootTableEntry { Item = Gem, Weight = 1 }],
        },
    ]);

    [Fact]
    public void Always_entries_drop_and_weights_share_the_pick_including_tables_inside_tables()
    {
        var tallies = Run(
            Table(
                new LootTableEntry
                {
                    Item = Gold,
                    MinAmount = 2,
                    MaxAmount = 2,
                },
                new LootTableEntry { Weight = 90 },
                new LootTableEntry { Table = Rare, Weight = 10 }
            )
        );

        Assert.Equal(new LootTally(Gold, 10_000, 20_000), tallies[0]);
        Assert.InRange(tallies[1].Uses, 850, 1150);
        Assert.Equal(Gem, tallies[1].Item);
    }

    [Fact]
    public void A_table_without_repeats_picks_each_weighted_entry_once()
    {
        var table = Table(
            new LootTableEntry { Item = Gold, Weight = 1 },
            new LootTableEntry { Item = Gem, Weight = 99 }
        ) with
        {
            Rolls = 5,
            NoRepeats = true,
        };

        Assert.All(Run(table), tally => Assert.Equal((10_000, 10_000L), (tally.Uses, tally.Amount)));
    }

    [Fact]
    public void Conditions_and_the_game_multiplier_apply()
    {
        var table = Table(new LootTableEntry { Item = Gold, Conditions = [new LevelCondition(5)] });
        var random = DeterministicRandom.Create(1);
        var results = new List<LootResult>();

        LootRoller.Roll(table, Tables, ref random, 1000, static _ => false, results);
        LootRoller.Roll(table, Tables, ref random, 0, null, results);

        Assert.Empty(results);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    public void One_use_is_bounded_however_the_tables_are_chained(int links)
    {
        var chain = Enumerable
            .Range(0, links)
            .Select(index =>
                Link(
                    index,
                    index == links - 1
                        ? new LootTableEntry { Item = Gold, Weight = 1 }
                        : new LootTableEntry { Table = LinkId(index + 1), Weight = 1 }
                )
            )
            .ToArray();
        var self = Link(0, [.. Enumerable.Repeat(new LootTableEntry { Table = LinkId(0), Weight = 1 }, 6)]);
        var results = new List<LootResult>();
        var random = DeterministicRandom.Create(1);

        LootRoller.Roll(chain[0], new DefinitionCatalog<LootTableDefinition>(chain), ref random, 1000, null, results);
        Assert.InRange(results.Count, 1, LootRoller.MaxStacks);

        results.Clear();
        LootRoller.Roll(self, new DefinitionCatalog<LootTableDefinition>([self]), ref random, 1000, null, results);
        Assert.InRange(results.Count, 0, LootRoller.MaxStacks);
    }

    private static ContentId<LootTableDefinition> LinkId(int index) =>
        new(new Guid(index + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 9]));

    private static LootTableDefinition Link(int index, params LootTableEntry[] entries) =>
        Table(entries) with
        {
            Id = LinkId(index),
            Rolls = LootTableDefinition.MaxRolls,
        };

    private static LootTableDefinition Table(params LootTableEntry[] entries) =>
        new()
        {
            Id = new ContentId<LootTableDefinition>(Guid.Parse("00000000-0000-4000-8000-000000000004")),
            Name = new LocalizationKey("loot.test"),
            Entries = [.. entries],
        };

    private static IReadOnlyList<LootTally> Run(LootTableDefinition table) =>
        LootTest.Run(10_000, 1, (ref random, results) =>
            LootRoller.Roll(table, Tables, ref random, 1000, null, results)
        );
}
