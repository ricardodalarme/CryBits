using CryBits.Content.Rules;

namespace CryBits.Content.Pipeline.Workspace.Serialization;

/// <summary>The serializable form of the game rule tunables.</summary>
/// <remarks>
/// The content model uses readonly positional structs whose computed properties make System.Text.Json
/// choose the wrong constructor, so the edit log persists this mutable shape and converts explicitly.
/// The conversion is total: every tunable has a field here.
/// </remarks>
public sealed class GameRulesPayload
{
    /// <summary>The movement tunables.</summary>
    public MovementRulesPayload? Movement { get; set; }

    /// <summary>The combat tunables.</summary>
    public CombatRulesPayload? Combat { get; set; }

    /// <summary>The vital regeneration tunables.</summary>
    public VitalsRulesPayload? Vitals { get; set; }

    /// <summary>The progression tunables.</summary>
    public ProgressionRulesPayload? Progression { get; set; }

    /// <summary>The loot tunables.</summary>
    public LootRulesPayload? Loot { get; set; }

    /// <summary>The shop tunables.</summary>
    public ShopRulesPayload? Shops { get; set; }

    /// <summary>The tile size in pixels, or zero for the default.</summary>
    public int TileSize { get; set; }

    /// <summary>Creates the payload from a rule set.</summary>
    /// <param name="rules">The rules to persist.</param>
    /// <returns>The mutable payload.</returns>
    public static GameRulesPayload From(GameRules rules) =>
        new()
        {
            TileSize = rules.TileSize,
            Movement = new MovementRulesPayload
            {
                WalkUnitsPerTick = rules.Movement.WalkUnitsPerTick,
                RunUnitsPerTick = rules.Movement.RunUnitsPerTick,
                DiagonalCostNumerator = rules.Movement.DiagonalCostNumerator,
                DiagonalCostDenominator = rules.Movement.DiagonalCostDenominator,
            },
            Combat = new CombatRulesPayload
            {
                BaseDamage = rules.Combat.BaseDamage,
                DefenseScale = rules.Combat.DefenseScale,
                CriticalChancePerMille = rules.Combat.CriticalChancePerMille,
                CriticalMultiplierPerMille = rules.Combat.CriticalMultiplierPerMille,
                AttackCooldownTicks = rules.Combat.AttackCooldownTicks,
                AttackRangeTiles = rules.Combat.AttackRangeTiles,
            },
            Vitals = new VitalsRulesPayload
            {
                RegenIntervalTicks = rules.Vitals.RegenIntervalTicks,
                HpPerRegen = rules.Vitals.HpPerRegen,
                MpPerRegen = rules.Vitals.MpPerRegen,
            },
            Progression = new ProgressionRulesPayload
            {
                BaseExperience = rules.Progression.BaseExperience,
                ExperienceGrowthPerMille = rules.Progression.ExperienceGrowthPerMille,
                MaxLevel = rules.Progression.MaxLevel,
                StatPointsPerLevel = rules.Progression.StatPointsPerLevel,
                PartySharePercent = rules.Progression.PartySharePercent,
            },
            Loot = new LootRulesPayload
            {
                GlobalChanceMultiplierPerMille = rules.Loot.GlobalChanceMultiplierPerMille,
            },
            Shops = new ShopRulesPayload
            {
                BuyMultiplierPerMille = rules.Shops.BuyMultiplierPerMille,
                SellMultiplierPerMille = rules.Shops.SellMultiplierPerMille,
            },
        };

    /// <summary>Converts the payload back into the immutable rule set.</summary>
    /// <returns>The rule set.</returns>
    /// <exception cref="InvalidOperationException">A section is missing.</exception>
    public GameRules ToRules()
    {
        if (Movement is null || Combat is null || Vitals is null || Progression is null ||
            Loot is null || Shops is null)
        {
            throw new InvalidOperationException("The persisted rule payload is incomplete.");
        }

        return new GameRules(
            new MovementRules(
                Movement.WalkUnitsPerTick,
                Movement.RunUnitsPerTick,
                Movement.DiagonalCostNumerator,
                Movement.DiagonalCostDenominator),
            new CombatRules(
                Combat.BaseDamage,
                Combat.DefenseScale,
                Combat.CriticalChancePerMille,
                Combat.CriticalMultiplierPerMille,
                Combat.AttackCooldownTicks,
                Combat.AttackRangeTiles),
            new VitalsRules(Vitals.RegenIntervalTicks, Vitals.HpPerRegen, Vitals.MpPerRegen),
            new ProgressionRules(
                Progression.BaseExperience,
                Progression.ExperienceGrowthPerMille,
                Progression.MaxLevel,
                Progression.StatPointsPerLevel,
                Progression.PartySharePercent),
            new LootRules(Loot.GlobalChanceMultiplierPerMille),
            new ShopRules(Shops.BuyMultiplierPerMille, Shops.SellMultiplierPerMille))
        {
            TileSize = TileSize == 0 ? GameRules.DefaultTileSize : TileSize,
        };
    }
}

/// <summary>The movement rule section.</summary>
public sealed class MovementRulesPayload
{
    /// <summary>Walk units per tick.</summary>
    public int WalkUnitsPerTick { get; set; }

    /// <summary>Run units per tick.</summary>
    public int RunUnitsPerTick { get; set; }

    /// <summary>Diagonal cost numerator.</summary>
    public int DiagonalCostNumerator { get; set; }

    /// <summary>Diagonal cost denominator.</summary>
    public int DiagonalCostDenominator { get; set; }
}

/// <summary>The combat rule section.</summary>
public sealed class CombatRulesPayload
{
    /// <summary>Base damage.</summary>
    public int BaseDamage { get; set; }

    /// <summary>Defense scale.</summary>
    public int DefenseScale { get; set; }

    /// <summary>Critical chance per mille.</summary>
    public int CriticalChancePerMille { get; set; }

    /// <summary>Critical multiplier per mille.</summary>
    public int CriticalMultiplierPerMille { get; set; }

    /// <summary>Attack cooldown in ticks.</summary>
    public int AttackCooldownTicks { get; set; }

    /// <summary>Attack range in tiles.</summary>
    public int AttackRangeTiles { get; set; }
}

/// <summary>The vital regeneration rule section.</summary>
public sealed class VitalsRulesPayload
{
    /// <summary>Regeneration interval in ticks.</summary>
    public int RegenIntervalTicks { get; set; }

    /// <summary>HP restored per regeneration.</summary>
    public int HpPerRegen { get; set; }

    /// <summary>MP restored per regeneration.</summary>
    public int MpPerRegen { get; set; }
}

/// <summary>The progression rule section.</summary>
public sealed class ProgressionRulesPayload
{
    /// <summary>Base experience.</summary>
    public int BaseExperience { get; set; }

    /// <summary>Experience growth per mille.</summary>
    public int ExperienceGrowthPerMille { get; set; }

    /// <summary>Maximum level.</summary>
    public int MaxLevel { get; set; }

    /// <summary>Stat points per level.</summary>
    public int StatPointsPerLevel { get; set; }

    /// <summary>Party share percent.</summary>
    public int PartySharePercent { get; set; }
}

/// <summary>The loot rule section.</summary>
public sealed class LootRulesPayload
{
    /// <summary>Global chance multiplier per mille.</summary>
    public int GlobalChanceMultiplierPerMille { get; set; }
}

/// <summary>The shop rule section.</summary>
public sealed class ShopRulesPayload
{
    /// <summary>Buy multiplier per mille.</summary>
    public int BuyMultiplierPerMille { get; set; }

    /// <summary>Sell multiplier per mille.</summary>
    public int SellMultiplierPerMille { get; set; }
}
