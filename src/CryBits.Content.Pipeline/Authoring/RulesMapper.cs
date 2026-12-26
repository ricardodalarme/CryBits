using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Rules;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Maps the authoring rules document to the immutable game rules.
/// </summary>
/// <remarks>
/// A missing or invalid rule group falls back to the corresponding
/// <see cref="GameRules.Default"/> group and reports an error, so a compile can still describe every
/// other problem. The fallback locale is authoring metadata for localization, not a rule tunable.
/// </remarks>
internal static class RulesMapper
{
    /// <summary>The rules and localization fallback produced by one document.</summary>
    /// <param name="Rules">The mapped rule set.</param>
    /// <param name="FallbackLocale">The fallback locale code.</param>
    internal readonly record struct MappedRules(GameRules Rules, string FallbackLocale);

    /// <summary>Maps the rules document.</summary>
    /// <param name="relativePath">The root-relative document path.</param>
    /// <param name="document">The parsed document.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The mapped rules.</returns>
    internal static MappedRules Map(
        string relativePath,
        RulesDocumentDto document,
        CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var source = CompileSources.Document(relativePath);
        var fallback = AuthoringValues.OptionalText(document.FallbackLocale) ?? "en";

        var rules = new GameRules(
            MapGroup(diagnostics, "movement", source, document.Movement, MapMovement, GameRules.Default.Movement),
            MapGroup(diagnostics, "combat", source, document.Combat, MapCombat, GameRules.Default.Combat),
            MapGroup(diagnostics, "vitals", source, document.Vitals, MapVitals, GameRules.Default.Vitals),
            MapGroup(diagnostics, "progression", source, document.Progression, MapProgression, GameRules.Default.Progression),
            MapGroup(diagnostics, "loot", source, document.Loot, MapLoot, GameRules.Default.Loot),
            MapGroup(diagnostics, "shops", source, document.Shops, MapShops, GameRules.Default.Shops));

        if (document.TileSize is { } tileSize)
        {
            if (tileSize is >= GameRules.MinTileSize and <= GameRules.MaxTileSize)
            {
                rules = rules with { TileSize = tileSize };
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"The tile size {tileSize} is out of range."),
                    CompileSources.Entry(source, "tileSize"),
                    FormattableString.Invariant($"Use a size from {GameRules.MinTileSize} to {GameRules.MaxTileSize} pixels."));
            }
        }

        // The group is optional: a game without it plays with the safe defaults.
        if (document.FairPlay is { } fair)
        {
            var defaults = FairPlayRules.Default;
            var mapped = new FairPlayRules
            {
                PlayersCanFight = fair.PlayersCanFight ?? defaults.PlayersCanFight,
                PartyCanHurt = fair.PartyCanHurt ?? defaults.PartyCanHurt,
                ProtectedBelowLevel = fair.ProtectedBelowLevel ?? defaults.ProtectedBelowLevel,
                ProtectionSeconds = fair.ProtectionSeconds ?? defaults.ProtectionSeconds,
                CombatSeconds = fair.CombatSeconds ?? defaults.CombatSeconds,
                LootOwnerSeconds = fair.LootOwnerSeconds ?? defaults.LootOwnerSeconds,
                DropOwnerSeconds = fair.DropOwnerSeconds ?? defaults.DropOwnerSeconds,
                GroundSeconds = fair.GroundSeconds ?? defaults.GroundSeconds,
                MaxGroundItems = fair.MaxGroundItems ?? defaults.MaxGroundItems,
                PlayerCombatSeconds = fair.PlayerCombatSeconds ?? defaults.PlayerCombatSeconds,
                LingerInCombat = fair.LingerInCombat ?? defaults.LingerInCombat,
                TradeInCombat = fair.TradeInCombat ?? defaults.TradeInCombat,
                EquipInCombat = fair.EquipInCombat ?? defaults.EquipInCombat,
                UseItemsInCombat = fair.UseItemsInCombat ?? defaults.UseItemsInCombat,
                TeleportInCombat = fair.TeleportInCombat ?? defaults.TeleportInCombat,
                RegenInCombat = fair.RegenInCombat ?? defaults.RegenInCombat,
                MaxLevelDifference = fair.MaxLevelDifference ?? defaults.MaxLevelDifference,
                PlayerDamagePercent = fair.PlayerDamagePercent ?? defaults.PlayerDamagePercent,
                ProtectWhileBusy = fair.ProtectWhileBusy ?? defaults.ProtectWhileBusy,
            };

            if (mapped.IsValid)
            {
                rules = rules with { FairPlay = mapped };
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    "The 'fairPlay' group has a value out of range.",
                    CompileSources.Entry(source, "fairPlay"),
                    "Times are 0 to 86400 seconds (ground items at least 10), combat at most 3600, damage 0 to 1000 percent, and 1 to 10000 ground items.");
            }
        }

        if (document.Map?.ShowEnemies is { } showEnemies)
        {
            rules = rules with { Map = new MapRules(showEnemies) };
        }

        if (document.Clock is { } clock)
        {
            rules = rules with { Clock = MapClock(clock, source, diagnostics) };
        }

        if (document.Death is { } death)
        {
            var mapped = new DeathRules
            {
                ExperiencePercent = death.ExperiencePercent ?? DeathRules.Default.ExperiencePercent,
                RespawnSeconds = death.RespawnSeconds ?? DeathRules.Default.RespawnSeconds,
                ProtectedBelowLevel = death.ProtectedBelowLevel ?? DeathRules.Default.ProtectedBelowLevel,
            };
            if (mapped.IsValid)
            {
                rules = rules with { Death = mapped };
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    "The 'death' group has a value out of range.",
                    CompileSources.Entry(source, "death"),
                    "Experience lost is 0 to 100 percent, the wait 0 to 3600 seconds, the protected level 0 or more.");
            }
        }

        if (document.Sizes is { } sizes)
        {
            var mapped = new SizeRules
            {
                BagSlots = sizes.BagSlots ?? SizeRules.Default.BagSlots,
                HotbarSlots = sizes.HotbarSlots ?? SizeRules.Default.HotbarSlots,
                QuestSlots = sizes.QuestSlots ?? SizeRules.Default.QuestSlots,
            };
            if (mapped.IsValid)
            {
                rules = rules with { Sizes = mapped };
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    "The 'sizes' group has a value out of range.",
                    CompileSources.Entry(source, "sizes"),
                    FormattableString.Invariant($"The bag holds 1 to {SizeRules.MaxBagSlots} slots, the hotbar 1 to {SizeRules.MaxHotbarSlots}, the quest log 1 to {SizeRules.MaxQuestSlots}."));
            }
        }

        return new MappedRules(rules, fallback);
    }

    /// <summary>Maps one rule group or reports why it could not be mapped.</summary>
    private static T MapGroup<TDto, T>(
        CompileDiagnosticBag diagnostics,
        string group,
        string source,
        TDto? dto,
        Func<TDto, string, CompileDiagnosticBag, T> map,
        T fallback)
        where TDto : class
    {
        var groupSource = CompileSources.Entry(source, group);
        if (dto is null)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The rules document has no '{group}' group."),
                groupSource,
                FormattableString.Invariant($"Add the '{group}' group with every tunable."));
            return fallback;
        }

        try
        {
            return map(dto, groupSource, diagnostics);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The '{group}' group is invalid."),
                groupSource,
                "Correct the tunable named in the message and recompile.");
            return fallback;
        }
    }

    private static MovementRules MapMovement(
        MovementRulesDto dto,
        string source,
        CompileDiagnosticBag diagnostics) =>
        new(
            AuthoringValues.Int(diagnostics, dto.WalkUnitsPerTick, source, "walkUnitsPerTick"),
            AuthoringValues.Int(diagnostics, dto.RunUnitsPerTick, source, "runUnitsPerTick"),
            AuthoringValues.Int(diagnostics, dto.DiagonalCostNumerator, source, "diagonalCostNumerator"),
            AuthoringValues.Int(diagnostics, dto.DiagonalCostDenominator, source, "diagonalCostDenominator"));

    private static CombatRules MapCombat(
        CombatRulesDto dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        var rules = new CombatRules(
            AuthoringValues.Int(diagnostics, dto.BaseDamage, source, "baseDamage"),
            AuthoringValues.Int(diagnostics, dto.DefenseScale, source, "defenseScale"),
            AuthoringValues.Int(diagnostics, dto.CriticalChancePerMille, source, "criticalChancePerMille"),
            AuthoringValues.Int(diagnostics, dto.CriticalMultiplierPerMille, source, "criticalMultiplierPerMille"),
            AuthoringValues.Int(diagnostics, dto.AttackCooldownTicks, source, "attackCooldownTicks"),
            AuthoringValues.Int(diagnostics, dto.AttackRangeTiles, source, "attackRangeTiles"));
        return rules with
        {
            DamageFormula = string.IsNullOrWhiteSpace(dto.DamageFormula) ? null : dto.DamageFormula,
            EnableAccuracy = dto.EnableAccuracy ?? false,
            BaseHitChancePerMille = dto.BaseHitChancePerMille ?? 950,
            EnableDodge = dto.EnableDodge ?? false,
            DodgePerAgilityPerMille = dto.DodgePerAgilityPerMille ?? 10,
            EnableBlock = dto.EnableBlock ?? false,
            BlockChancePerMille = dto.BlockChancePerMille ?? 100,
            BlockReductionPerMille = dto.BlockReductionPerMille ?? 500,
            RandomSpreadPerMille = dto.RandomSpreadPerMille ?? 0,
            BackAttackBonusPerMille = dto.BackAttackBonusPerMille ?? 0,
            LevelDifferenceScalePerMille = dto.LevelDifferenceScalePerMille ?? 0,
            MinimumDamage = dto.MinimumDamage ?? 1,
            ArmorPenetrationPerMille = dto.ArmorPenetrationPerMille ?? 0,
        };
    }

    private static VitalsRules MapVitals(
        VitalsRulesDto dto,
        string source,
        CompileDiagnosticBag diagnostics) =>
        new(
            AuthoringValues.Int(diagnostics, dto.RegenIntervalTicks, source, "regenIntervalTicks"),
            AuthoringValues.Int(diagnostics, dto.HpPerRegen, source, "hpPerRegen"),
            AuthoringValues.Int(diagnostics, dto.MpPerRegen, source, "mpPerRegen"));

    private static ProgressionRules MapProgression(
        ProgressionRulesDto dto,
        string source,
        CompileDiagnosticBag diagnostics) =>
        new(
            AuthoringValues.Int(diagnostics, dto.BaseExperience, source, "baseExperience"),
            AuthoringValues.Int(diagnostics, dto.ExperienceGrowthPerMille, source, "experienceGrowthPerMille"),
            AuthoringValues.Int(diagnostics, dto.MaxLevel, source, "maxLevel"),
            AuthoringValues.Int(diagnostics, dto.StatPointsPerLevel, source, "statPointsPerLevel"),
            AuthoringValues.Int(diagnostics, dto.PartySharePercent, source, "partySharePercent"))
        {
            LevelDifferenceScalePercent = dto.LevelDifferenceScalePercent ?? 0,
            ExperienceBonusPerMille = dto.ExperienceBonusPerMille ?? 0,
            PartyBonusPerMemberPerMille = dto.PartyBonusPerMemberPerMille ?? 0,
        };

    private static ClockRules MapClock(ClockDto dto, string source, CompileDiagnosticBag diagnostics)
    {
        int Value(int? value, int fallback, int most, string field)
        {
            var chosen = value ?? fallback;
            if (chosen >= 0 && chosen <= most)
            {
                return chosen;
            }

            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The clock value {field} is out of range."),
                CompileSources.Entry(source, "clock"),
                FormattableString.Invariant($"Use a value from 0 to {most}."));
            return fallback;
        }

        var dayMinutes = Value(dto.DayMinutes, 0, ClockRules.MaxDayMinutes, "dayMinutes");
        var startHour = Value(dto.StartHour, 8, 23, "startHour");
        var dawnHour = Value(dto.DawnHour, 6, 23, "dawnHour");
        var duskHour = Value(dto.DuskHour, 19, 23, "duskHour");
        var nightDarkness = Value(dto.NightDarkness, 75, 100, "nightDarkness");
        if (dawnHour >= duskHour)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The clock dawnHour must be earlier than duskHour.",
                CompileSources.Entry(source, "clock"),
                "Choose a dawn hour smaller than the dusk hour, such as 6 and 19.");
        }

        return new ClockRules
        {
            DayMinutes = dayMinutes,
            StartHour = startHour,
            DawnHour = dawnHour,
            DuskHour = duskHour,
            NightDarkness = nightDarkness,
        };
    }

    private static LootRules MapLoot(
        LootRulesDto dto,
        string source,
        CompileDiagnosticBag diagnostics) =>
        new(AuthoringValues.Int(diagnostics, dto.GlobalChanceMultiplierPerMille, source, "globalChanceMultiplierPerMille"));

    private static ShopRules MapShops(
        ShopRulesDto dto,
        string source,
        CompileDiagnosticBag diagnostics) =>
        new(
            AuthoringValues.Int(diagnostics, dto.BuyMultiplierPerMille, source, "buyMultiplierPerMille"),
            AuthoringValues.Int(diagnostics, dto.SellMultiplierPerMille, source, "sellMultiplierPerMille"));
}
