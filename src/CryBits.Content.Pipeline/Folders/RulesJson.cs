using CryBits.Content.Rules;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>The groups of <c>rules.json</c>.</summary>
internal static class RulesJson
{
    internal static JsonObject Write(GameRules rules)
    {
        var json = WriteNumbers(rules);
        if (rules.Clock.Runs)
        {
            json["clock"] = new JsonObject
            {
                ["dayMinutes"] = rules.Clock.DayMinutes,
                ["startHour"] = rules.Clock.StartHour,
                ["dawnHour"] = rules.Clock.DawnHour,
                ["duskHour"] = rules.Clock.DuskHour,
                ["nightDarkness"] = rules.Clock.NightDarkness,
            };
        }

        return json;
    }

    private static JsonObject WriteNumbers(GameRules rules) => new()
    {
        ["tileSize"] = rules.TileSize,
        ["movement"] = new JsonObject
        {
            ["walkUnitsPerTick"] = rules.Movement.WalkUnitsPerTick,
            ["runUnitsPerTick"] = rules.Movement.RunUnitsPerTick,
            ["diagonalCostNumerator"] = rules.Movement.DiagonalCostNumerator,
            ["diagonalCostDenominator"] = rules.Movement.DiagonalCostDenominator,
        },
        ["combat"] = Combat(rules.Combat),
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
        ["fairPlay"] = new JsonObject
        {
            ["playersCanFight"] = rules.FairPlay.PlayersCanFight,
            ["partyCanHurt"] = rules.FairPlay.PartyCanHurt,
            ["protectedBelowLevel"] = rules.FairPlay.ProtectedBelowLevel,
            ["protectionSeconds"] = rules.FairPlay.ProtectionSeconds,
            ["combatSeconds"] = rules.FairPlay.CombatSeconds,
            ["lootOwnerSeconds"] = rules.FairPlay.LootOwnerSeconds,
            ["dropOwnerSeconds"] = rules.FairPlay.DropOwnerSeconds,
            ["groundSeconds"] = rules.FairPlay.GroundSeconds,
            ["maxGroundItems"] = rules.FairPlay.MaxGroundItems,
            ["playerCombatSeconds"] = rules.FairPlay.PlayerCombatSeconds,
            ["lingerInCombat"] = rules.FairPlay.LingerInCombat,
            ["tradeInCombat"] = rules.FairPlay.TradeInCombat,
            ["equipInCombat"] = rules.FairPlay.EquipInCombat,
            ["useItemsInCombat"] = rules.FairPlay.UseItemsInCombat,
            ["teleportInCombat"] = rules.FairPlay.TeleportInCombat,
            ["regenInCombat"] = rules.FairPlay.RegenInCombat,
            ["maxLevelDifference"] = rules.FairPlay.MaxLevelDifference,
            ["playerDamagePercent"] = rules.FairPlay.PlayerDamagePercent,
            ["protectWhileBusy"] = rules.FairPlay.ProtectWhileBusy,
        },
        ["shops"] = new JsonObject
        {
            ["buyMultiplierPerMille"] = rules.Shops.BuyMultiplierPerMille,
            ["sellMultiplierPerMille"] = rules.Shops.SellMultiplierPerMille,
        },
    };

    private static JsonObject Combat(CombatRules combat)
    {
        var json = new JsonObject
        {
            ["baseDamage"] = combat.BaseDamage,
            ["defenseScale"] = combat.DefenseScale,
            ["criticalChancePerMille"] = combat.CriticalChancePerMille,
            ["criticalMultiplierPerMille"] = combat.CriticalMultiplierPerMille,
            ["attackCooldownTicks"] = combat.AttackCooldownTicks,
            ["attackRangeTiles"] = combat.AttackRangeTiles,
        };
        if (combat.DamageFormula is { } formula)
        {
            json["damageFormula"] = formula;
        }

        return json;
    }
}
