using CryBits.Content.Definitions;
using CryBits.Core.Determinism;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;

namespace CryBits.Gameplay.Server.Tests.Conditions;

/// <summary>Every chance in one check rolls for itself.</summary>
public sealed class ConditionChanceTests
{
    [Fact]
    public void Two_chances_in_one_check_roll_independently()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        System.Collections.Immutable.ImmutableArray<Condition> conditions =
        [
            new ChanceCondition(50),
            new NoneCondition([new ChanceCondition(50)]),
        ];
        var passed = 0;
        for (ulong seed = 0; seed < 200; seed++)
        {
            var context = new ConditionContext(
                zone.World,
                zone.Content,
                player,
                random: DeterministicRandom.Create(seed)
            );
            passed += ConditionEvaluator.EvaluateAll(in context, conditions).Passed ? 1 : 0;
        }

        Assert.InRange(passed, 25, 75);
    }
}
