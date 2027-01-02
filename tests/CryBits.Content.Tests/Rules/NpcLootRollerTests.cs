using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Rules;
using CryBits.Content.Tests.Definitions;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Rules;

public sealed class NpcLootRollerTests
{
    private static readonly ContentId<ItemDefinition> Sword = new(Guid.Parse("00000000-0000-4000-8000-000000000001"));
    private static readonly ContentId<ItemDefinition> Shield = new(Guid.Parse("00000000-0000-4000-8000-000000000002"));

    [Fact]
    public void A_list_gives_one_of_its_choices_by_weight_and_may_give_nothing()
    {
        var tallies = Run(
            new LootEntry(null, 500, 1, 1)
            {
                OneOf =
                [
                    new LootChoice(Sword, 3, 1, 1),
                    new LootChoice(Shield, 1, 2, 2),
                    new LootChoice(null, 4, 1, 1),
                ],
            }
        );

        var sword = tallies.Single(tally => tally.Item == Sword);
        var shield = tallies.Single(tally => tally.Item == Shield);
        Assert.InRange(sword.Uses, 1700, 2050);
        Assert.InRange(shield.Uses, 520, 730);
        Assert.Equal(shield.Uses * 2, shield.Amount);
    }

    [Fact]
    public void Picks_without_repeats_give_each_choice_once()
    {
        var tallies = Run(
            new LootEntry(null, 1000, 1, 1)
            {
                Picks = 5,
                NoRepeats = true,
                OneOf = [new LootChoice(Sword, 1, 1, 1), new LootChoice(Shield, 99, 1, 1)],
            }
        );

        Assert.All(tallies, tally => Assert.Equal((10_000, 10_000L), (tally.Uses, tally.Amount)));
    }

    [Fact]
    public void Conditions_and_the_game_multiplier_apply()
    {
        var npc = Npc(
            new LootEntry(Sword, 1000, 1, 1) { Conditions = [new LevelCondition(5)] },
            new LootEntry(null, 1000, 1, 1)
            {
                OneOf = [new LootChoice(Shield, 1, 1, 1) { Conditions = [new LevelCondition(5)] }],
            }
        );
        var random = DeterministicRandom.Create(1);
        var results = new List<LootResult>();

        LootRoller.Roll(npc, ref random, 1000, static _ => false, results);
        LootRoller.Roll(npc, ref random, 0, null, results);

        Assert.Empty(results);
    }

    private static NpcDefinition Npc(params LootEntry[] drops) =>
        DefinitionTestData.CreateNpc() with
        {
            Drops = [.. drops],
        };

    private static IReadOnlyList<LootTally> Run(params LootEntry[] drops) =>
        LootTest.Run(10_000, 1, (ref random, results) => LootRoller.Roll(Npc(drops), ref random, 1000, null, results));
}
