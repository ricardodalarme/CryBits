using CryBits.Content.Formulas;
using CryBits.Content.Rules;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Rules;

/// <summary>Edits the numbers in <c>rules.json</c>: movement, combat, levels, loot and shops.</summary>
public sealed class RulesEditorViewModel : EditorModuleViewModel
{
    private IEditorWorkspaceSession? _session;
    private GameRules _rules = GameRules.Default;

    /// <summary>Creates the module.</summary>
    public RulesEditorViewModel()
        : base("rules", "Rules", "The numbers of your game. A thousand per mille is 100%.")
    {
        Fields =
        [
            Movement("Walk speed (world units per tick)", m => m.WalkUnitsPerTick, (m, v) => new(v, m.RunUnitsPerTick, m.DiagonalCostNumerator, m.DiagonalCostDenominator)),
            Movement("Run speed (world units per tick)", m => m.RunUnitsPerTick, (m, v) => new(m.WalkUnitsPerTick, v, m.DiagonalCostNumerator, m.DiagonalCostDenominator)),
            Combat("Base damage", c => c.BaseDamage, (c, v) => new(v, c.DefenseScale, c.CriticalChancePerMille, c.CriticalMultiplierPerMille, c.AttackCooldownTicks, c.AttackRangeTiles)),
            Combat("Defense scale", c => c.DefenseScale, (c, v) => new(c.BaseDamage, v, c.CriticalChancePerMille, c.CriticalMultiplierPerMille, c.AttackCooldownTicks, c.AttackRangeTiles)),
            Combat("Critical chance (per mille)", c => c.CriticalChancePerMille, (c, v) => new(c.BaseDamage, c.DefenseScale, v, c.CriticalMultiplierPerMille, c.AttackCooldownTicks, c.AttackRangeTiles)),
            Combat("Critical damage (per mille)", c => c.CriticalMultiplierPerMille, (c, v) => new(c.BaseDamage, c.DefenseScale, c.CriticalChancePerMille, v, c.AttackCooldownTicks, c.AttackRangeTiles)),
            Combat("Ticks between attacks", c => c.AttackCooldownTicks, (c, v) => new(c.BaseDamage, c.DefenseScale, c.CriticalChancePerMille, c.CriticalMultiplierPerMille, v, c.AttackRangeTiles)),
            Combat("Attack range (tiles)", c => c.AttackRangeTiles, (c, v) => new(c.BaseDamage, c.DefenseScale, c.CriticalChancePerMille, c.CriticalMultiplierPerMille, c.AttackCooldownTicks, v)),
            Vitals("Ticks between regeneration", r => r.RegenIntervalTicks, (r, v) => new(v, r.HpPerRegen, r.MpPerRegen)),
            Vitals("HP regenerated", r => r.HpPerRegen, (r, v) => new(r.RegenIntervalTicks, v, r.MpPerRegen)),
            Vitals("MP regenerated", r => r.MpPerRegen, (r, v) => new(r.RegenIntervalTicks, r.HpPerRegen, v)),
            Levels("Experience for level 2", p => p.BaseExperience, (p, v) => new(v, p.ExperienceGrowthPerMille, p.MaxLevel, p.StatPointsPerLevel, p.PartySharePercent)),
            Levels("Experience growth (per mille)", p => p.ExperienceGrowthPerMille, (p, v) => new(p.BaseExperience, v, p.MaxLevel, p.StatPointsPerLevel, p.PartySharePercent)),
            Levels("Highest level", p => p.MaxLevel, (p, v) => new(p.BaseExperience, p.ExperienceGrowthPerMille, v, p.StatPointsPerLevel, p.PartySharePercent)),
            Levels("Stat points per level", p => p.StatPointsPerLevel, (p, v) => new(p.BaseExperience, p.ExperienceGrowthPerMille, p.MaxLevel, v, p.PartySharePercent)),
            Levels("Party share (percent)", p => p.PartySharePercent, (p, v) => new(p.BaseExperience, p.ExperienceGrowthPerMille, p.MaxLevel, p.StatPointsPerLevel, v)),
            Fair("Players can fight (1 yes, 0 no)", f => f.PlayersCanFight ? 1 : 0, (f, v) => f with { PlayersCanFight = Flag(v) }),
            Fair("Party members can hurt each other (1 yes, 0 no)", f => f.PartyCanHurt ? 1 : 0, (f, v) => f with { PartyCanHurt = Flag(v) }),
            Fair("No player combat below level (0 = off)", f => f.ProtectedBelowLevel, (f, v) => f with { ProtectedBelowLevel = v }),
            Fair("Protection after respawn or map change (seconds)", f => f.ProtectionSeconds, (f, v) => f with { ProtectionSeconds = v }),
            Fair("In combat with monsters for (seconds, 0 = off)", f => f.CombatSeconds, (f, v) => f with { CombatSeconds = v }),
            Fair("Monster loot belongs to the killer (seconds, 0 = free)", f => f.LootOwnerSeconds, (f, v) => f with { LootOwnerSeconds = v }),
            Fair("Dropped items stay yours (seconds, 0 = free)", f => f.DropOwnerSeconds, (f, v) => f with { DropOwnerSeconds = v }),
            Fair("Items disappear from the ground after (seconds)", f => f.GroundSeconds, (f, v) => f with { GroundSeconds = v }),
            Fair("Most item stacks on the ground per zone", f => f.MaxGroundItems, (f, v) => f with { MaxGroundItems = v }),
            Fair("In combat with players for (seconds, 0 = off)", f => f.PlayerCombatSeconds, (f, v) => f with { PlayerCombatSeconds = v }),
            Fair("A character in combat stays in the world (1 yes, 0 no)", f => f.LingerInCombat ? 1 : 0, (f, v) => f with { LingerInCombat = Flag(v) }),
            Fair("Trade while in combat (1 yes, 0 no)", f => f.TradeInCombat ? 1 : 0, (f, v) => f with { TradeInCombat = Flag(v) }),
            Fair("Change equipment while in combat (1 yes, 0 no)", f => f.EquipInCombat ? 1 : 0, (f, v) => f with { EquipInCombat = Flag(v) }),
            Fair("Use items while in combat (1 yes, 0 no)", f => f.UseItemsInCombat ? 1 : 0, (f, v) => f with { UseItemsInCombat = Flag(v) }),
            Fair("Use teleport items while in combat (1 yes, 0 no)", f => f.TeleportInCombat ? 1 : 0, (f, v) => f with { TeleportInCombat = Flag(v) }),
            Fair("Regenerate while in combat (1 yes, 0 no)", f => f.RegenInCombat ? 1 : 0, (f, v) => f with { RegenInCombat = Flag(v) }),
            Fair("Largest level gap for player combat (0 = any)", f => f.MaxLevelDifference, (f, v) => f with { MaxLevelDifference = v }),
            Fair("Damage between players (percent)", f => f.PlayerDamagePercent, (f, v) => f with { PlayerDamagePercent = v }),
            Fair("Protect players who are talking or shopping (1 yes, 0 no)", f => f.ProtectWhileBusy ? 1 : 0, (f, v) => f with { ProtectWhileBusy = Flag(v) }),
            Field("Screen", "Tile size (pixels)", r => r.TileSize, (r, v) => r with { TileSize = v }),
            Clock("Day length (real minutes, 0 = no clock)", c => c.DayMinutes, (c, v) => c with { DayMinutes = Within(v, ClockRules.MaxDayMinutes) }),
            Clock("Start hour", c => c.StartHour, (c, v) => c with { StartHour = Within(v, 23) }),
            Clock("Night ends at (hour)", c => c.DawnHour, (c, v) => c with { DawnHour = Within(v, 23) }),
            Clock("Night begins at (hour)", c => c.DuskHour, (c, v) => c with { DuskHour = Within(v, 23) }),
            Clock("Night darkness (0 to 100)", c => c.NightDarkness, (c, v) => c with { NightDarkness = Within(v, 100) }),
            Field("Loot and shops", "Drop chance (per mille)", r => r.Loot.GlobalChanceMultiplierPerMille, (r, v) => r with { Loot = new LootRules(v) }),
            Field("Loot and shops", "Buy price (per mille)", r => r.Shops.BuyMultiplierPerMille, (r, v) => r with { Shops = new ShopRules(v, r.Shops.SellMultiplierPerMille) }),
            Field("Loot and shops", "Sell price (per mille)", r => r.Shops.SellMultiplierPerMille, (r, v) => r with { Shops = new ShopRules(r.Shops.BuyMultiplierPerMille, v) }),
        ];
    }

    /// <summary>The damage formula in the draft; empty uses the numbers. Setting it stages an edit.</summary>
    public string DamageFormula
    {
        get => _rules.Combat.DamageFormula ?? string.Empty;
        set
        {
            var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (_session is null || text == _rules.Combat.DamageFormula)
            {
                return;
            }

            if (text is not null && !Formula.TryParse(text, out _, out var error))
            {
                Status = $"Damage formula, character {error!.Value.Position + 1}: {error.Value.Message}";
                OnPropertyChanged(nameof(DamageFormula));
                return;
            }

            _session.Apply(new SetRuleEdit(_rules with { Combat = _rules.Combat with { DamageFormula = text } }));
            Status = "Edit staged.";
        }
    }

    /// <summary>Every editable number.</summary>
    public IReadOnlyList<RuleField> Fields { get; }

    /// <summary>Reads the rules of a workspace and edits them through it.</summary>
    public void AttachSession(IEditorWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_session is not null)
        {
            _session.StateChanged -= OnStateChanged;
        }

        _session = session;
        _session.StateChanged += OnStateChanged;
        Status = string.Empty;
        Load();
    }

    private void OnStateChanged(object? sender, EventArgs e) => Load();

    private void Load()
    {
        if (_session?.TryGetDraftSnapshot(out var snapshot) == true)
        {
            _rules = snapshot.Rules;
            foreach (var field in Fields)
            {
                field.Load(_rules);
            }

            OnPropertyChanged(nameof(DamageFormula));
        }
    }

    private void Apply(RuleField field, Func<GameRules, int, GameRules> write, int value)
    {
        if (_session is null)
        {
            return;
        }

        try
        {
            _session.Apply(new SetRuleEdit(write(_rules, value)));
            Status = "Edit staged.";
        }
        catch (ArgumentException exception)
        {
            Status = $"{field.Label}: {exception.Message}";
            field.Load(_rules);
        }
    }

    private RuleField Field(string group, string label, Func<GameRules, int> read, Func<GameRules, int, GameRules> write) =>
        new(group, label, read, write, Apply);

    private RuleField Fair(string label, Func<FairPlayRules, int> read, Func<FairPlayRules, int, FairPlayRules> write) =>
        Field("Fair play", label, r => read(r.FairPlay), (r, v) => r with { FairPlay = write(r.FairPlay, v) });

    private static bool Flag(int value) => value switch
    {
        0 => false,
        1 => true,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Type 1 for yes or 0 for no."),
    };

    private RuleField Clock(string label, Func<ClockRules, int> read, Func<ClockRules, int, ClockRules> write) =>
        Field("Day and night", label, r => read(r.Clock), (r, v) => r with { Clock = write(r.Clock, v) });

    private static int Within(int value, int most) =>
        value >= 0 && value <= most
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), FormattableString.Invariant($"Type a number from 0 to {most}."));

    private RuleField Movement(string label, Func<MovementRules, int> read, Func<MovementRules, int, MovementRules> write) =>
        Field("Movement", label, r => read(r.Movement), (r, v) => r with { Movement = write(r.Movement, v) });

    private RuleField Combat(string label, Func<CombatRules, int> read, Func<CombatRules, int, CombatRules> write) =>
        Field(
            "Combat",
            label,
            r => read(r.Combat),
            (r, v) => r with { Combat = write(r.Combat, v) with { DamageFormula = r.Combat.DamageFormula } });

    private RuleField Vitals(string label, Func<VitalsRules, int> read, Func<VitalsRules, int, VitalsRules> write) =>
        Field("Health and mana", label, r => read(r.Vitals), (r, v) => r with { Vitals = write(r.Vitals, v) });

    private RuleField Levels(string label, Func<ProgressionRules, int> read, Func<ProgressionRules, int, ProgressionRules> write) =>
        Field("Levels", label, r => read(r.Progression), (r, v) => r with { Progression = write(r.Progression, v) });
}
