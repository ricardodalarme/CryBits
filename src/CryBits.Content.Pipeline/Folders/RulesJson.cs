using CryBits.Content.Rules;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>The groups of <c>rules.json</c>.</summary>
internal static class RulesJson
{
    internal static JsonObject Write(GameRules rules) => new()
    {
        ["tileSize"] = rules.TileSize,
        ["movement"] = new JsonObject
        {
            ["walkUnitsPerTick"] = rules.Movement.WalkUnitsPerTick,
            ["runUnitsPerTick"] = rules.Movement.RunUnitsPerTick,
            ["diagonalCostNumerator"] = rules.Movement.DiagonalCostNumerator,
            ["diagonalCostDenominator"] = rules.Movement.DiagonalCostDenominator,
        },
        ["combat"] = new JsonObject
        {
            ["baseDamage"] = rules.Combat.BaseDamage,
            ["defenseScale"] = rules.Combat.DefenseScale,
            ["criticalChancePerMille"] = rules.Combat.CriticalChancePerMille,
            ["criticalMultiplierPerMille"] = rules.Combat.CriticalMultiplierPerMille,
            ["attackCooldownTicks"] = rules.Combat.AttackCooldownTicks,
            ["attackRangeTiles"] = rules.Combat.AttackRangeTiles,
        },
        ["vitals"] = new JsonObject
        {
            ["regenIntervalTicks"] = rules.Vitals.RegenIntervalTicks,
            ["hpPerRegen"] = rules.Vitals.HpPerRegen,
            ["mpPerRegen"] = rules.Vitals.MpPerRegen,
        },
        ["progression"] = new JsonObject
        {
            ["baseExperience"] = rules.Progression.BaseExperience,
            ["experienceGrowthPerMille"] = rules.Progression.ExperienceGrowthPerMille,
            ["maxLevel"] = rules.Progression.MaxLevel,
            ["statPointsPerLevel"] = rules.Progression.StatPointsPerLevel,
            ["partySharePercent"] = rules.Progression.PartySharePercent,
        },
        ["loot"] = new JsonObject
        {
            ["globalChanceMultiplierPerMille"] = rules.Loot.GlobalChanceMultiplierPerMille,
        },
        ["shops"] = new JsonObject
        {
            ["buyMultiplierPerMille"] = rules.Shops.BuyMultiplierPerMille,
            ["sellMultiplierPerMille"] = rules.Shops.SellMultiplierPerMille,
        },
    };
}
