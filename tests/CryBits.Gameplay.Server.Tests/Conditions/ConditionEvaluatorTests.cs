using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Serialization;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Tests.Inventory;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Server.Tests.Conditions;

public sealed class ConditionEvaluatorTests
{
    [Fact]
    public void Condition_json_round_trips_nested_groups_and_describes_plain_english()
    {
        var keyId = new ContentId<ItemDefinition>(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
        var group = new AllCondition([
            new LevelCondition(10, ComparisonOperator.GreaterOrEqual),
            new HasItemCondition(keyId, 1),
            new VariableCondition("is_night", VariableScope.World, ComparisonOperator.Equal, 1),
            new AnyCondition([new FormulaCondition("strength * 2 >= 20"), new ChanceCondition(75)]),
        ])
        {
            FailureMessage = "Requires level 10, the key, and night.",
        };

        var json = JsonSerializer.Serialize<Condition[]>([group], ContentJson.Options());
        var parsed = JsonSerializer.Deserialize<Condition[]>(json, ContentJson.Options())!;
        Assert.Single(parsed);
        var restored = Assert.IsType<AllCondition>(parsed[0]);
        Assert.Equal("Requires level 10, the key, and night.", restored.FailureMessage);
        Assert.Equal(4, restored.Conditions.Length);
        Assert.Contains("Level is at least 10", restored.Describe());
        Assert.Contains("world.is_night", restored.Describe());
    }

    [Fact]
    public void Composite_conditions_and_variable_comparisons_evaluate_and_report_reasons()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var variables = new VariableStore();
        var playerKey = zone.World.Entities.Key(player);

        variables.SetSwitch(VariableScope.World, Guid.Empty, "is_night", true);
        variables.SetNumber(VariableScope.Character, playerKey.Value, "tokens", 5);
        variables.SetNumber(VariableScope.World, Guid.Empty, "required_tokens", 10);

        var nightAndKey = new AllCondition([
            new VariableCondition("is_night", VariableScope.World, ComparisonOperator.Equal, 1),
            new HasItemCondition(InventoryTestKit.Gold, 1) { FailureMessage = "You need a potion key." },
            new VariableCondition(
                "tokens",
                VariableScope.Character,
                ComparisonOperator.GreaterOrEqual,
                OtherKey: "required_tokens",
                OtherScope: VariableScope.World
            ),
        ]);

        var ctx = new ConditionContext(zone.World, zone.Content, player, variables: variables);
        var fail1 = ConditionEvaluator.Evaluate(in ctx, nightAndKey);
        Assert.False(fail1.Passed);
        Assert.Equal("You need a potion key.", fail1.FailureReason);

        using (var write = zone.World.Write<InventoryState>(player))
        {
            write.Value = write.Value.WithSlot(0, new ItemStack(InventoryTestKit.Gold, 1));
        }

        variables.SetNumber(VariableScope.Character, playerKey.Value, "tokens", 10);

        var pass = ConditionEvaluator.Evaluate(in ctx, nightAndKey);
        Assert.True(pass.Passed);
        Assert.Null(pass.FailureReason);
    }

    [Fact]
    public void Hidden_condition_hides_failure_reason()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var hidden = new LevelCondition(99) { Hidden = true, FailureMessage = "Secret" };

        var ctx = new ConditionContext(zone.World, zone.Content, player);
        var result = ConditionEvaluator.Evaluate(in ctx, hidden);
        Assert.False(result.Passed);
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public void Chance_condition_is_deterministic_with_fixed_seed()
    {
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var chance = new ChanceCondition(50);

        bool Run(ulong seed)
        {
            var ctx = new ConditionContext(zone.World, zone.Content, player, random: DeterministicRandom.Create(seed));
            return ConditionEvaluator.Evaluate(in ctx, chance).Passed;
        }

        Assert.Equal(Run(12345), Run(12345));
    }

    [Fact]
    public void Module_can_register_custom_condition_and_handler()
    {
        var contentRegistry = ContentVocabulary.BuiltIn.Register<CustomFlagCondition>("mygame.custom_flag");
        Assert.True(contentRegistry.TryGetName(typeof(CustomFlagCondition), out _));

        var handlers = ConditionHandlerRegistry.BuiltIn.Register(new CustomFlagHandler());
        var zone = InventoryTestKit.NewZone(InventoryTestKit.NewContent());
        var player = zone.AddPlayer(1, new TilePosition(1, 1));
        var ctx = new ConditionContext(zone.World, zone.Content, player);

        Assert.True(ConditionEvaluator.Evaluate(in ctx, new CustomFlagCondition(true), handlers).Passed);
        Assert.False(ConditionEvaluator.Evaluate(in ctx, new CustomFlagCondition(false), handlers).Passed);
    }

    private sealed record CustomFlagCondition(bool Allowed) : Condition
    {
        public override string Type => "mygame.custom_flag";

        public override string Describe() => Allowed ? "Allowed" : "Denied";
    }

    private sealed class CustomFlagHandler : IConditionHandler<CustomFlagCondition>
    {
        public bool Evaluate(in ConditionContext context, CustomFlagCondition condition) => condition.Allowed;
    }
}
