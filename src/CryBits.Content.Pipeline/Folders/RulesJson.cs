using CryBits.Content.Rules;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>The groups of <c>rules.json</c>.</summary>
internal static class RulesJson
{
    internal static JsonObject Write(GameRules rules)
    {
        var json = WriteNumbers(rules);
        if (rules.Map != default)
        {
            json["map"] = new JsonObject { ["showEnemies"] = rules.Map.ShowEnemies };
        }

        if (rules.Sizes != SizeRules.Default)
        {
            json["sizes"] = new JsonObject
            {
                ["bagSlots"] = rules.Sizes.BagSlots,
                ["hotbarSlots"] = rules.Sizes.HotbarSlots,
                ["questSlots"] = rules.Sizes.QuestSlots,
            };
        }

        if (rules.Death != DeathRules.Default)
        {
            json["death"] = new JsonObject
            {
                ["experiencePercent"] = rules.Death.ExperiencePercent,
                ["respawnSeconds"] = rules.Death.RespawnSeconds,
                ["protectedBelowLevel"] = rules.Death.ProtectedBelowLevel,
            };
        }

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
            ["levelDifferenceScalePercent"] = rules.Progression.LevelDifferenceScalePercent,
            ["experienceBonusPerMille"] = rules.Progression.ExperienceBonusPerMille,
            ["partyBonusPerMemberPerMille"] = rules.Progression.PartyBonusPerMemberPerMille,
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

        if (combat.EnableAccuracy)
        {
            json["enableAccuracy"] = true;
        }

        if (combat.BaseHitChancePerMille != 950)
        {
            json["baseHitChancePerMille"] = combat.BaseHitChancePerMille;
        }

        if (combat.EnableDodge)
        {
            json["enableDodge"] = true;
        }

        if (combat.DodgePerAgilityPerMille != 10)
        {
            json["dodgePerAgilityPerMille"] = combat.DodgePerAgilityPerMille;
        }

        if (combat.EnableBlock)
        {
            json["enableBlock"] = true;
        }

        if (combat.BlockChancePerMille != 100)
        {
            json["blockChancePerMille"] = combat.BlockChancePerMille;
        }

        if (combat.BlockReductionPerMille != 500)
        {
            json["blockReductionPerMille"] = combat.BlockReductionPerMille;
        }

        if (combat.RandomSpreadPerMille != 0)
        {
            json["randomSpreadPerMille"] = combat.RandomSpreadPerMille;
        }

        if (combat.BackAttackBonusPerMille != 0)
        {
            json["backAttackBonusPerMille"] = combat.BackAttackBonusPerMille;
        }

        if (combat.LevelDifferenceScalePerMille != 0)
        {
            json["levelDifferenceScalePerMille"] = combat.LevelDifferenceScalePerMille;
        }

        if (combat.MinimumDamage != 1)
        {
            json["minimumDamage"] = combat.MinimumDamage;
        }

        if (combat.ArmorPenetrationPerMille != 0)
        {
            json["armorPenetrationPerMille"] = combat.ArmorPenetrationPerMille;
        }

        return json;
    }
}
