using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Formulas;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;

namespace CryBits.Editor.Panels.Rules;

/// <summary>Edits the numbers in <c>rules.json</c>: movement, combat, levels, loot and shops.</summary>
public sealed class RulesEditorViewModel : EditorModuleViewModel
{
    private static readonly FormulaCompletion BaseCompletion = new(
        "base",
        FormulaCompletionKind.Variable,
        "Base damage from the combat rules."
    );

    private IProjectSession? _session;
    private GameRules _rules = GameRules.Default;
    private IReadOnlyList<VariableDefinition> _variables = [];
    private string _damageFormulaInput = string.Empty;
    private ulong _hitSeed = 1;

    /// <summary>Creates the module.</summary>
    public RulesEditorViewModel()
        : base("rules", "Rules", "The numbers of your game. A thousand per mille is 100%.")
    {
        Fields =
        [
            Movement(
                "Walk speed (world units per tick)",
                m => m.WalkUnitsPerTick,
                (m, v) => new(v, m.RunUnitsPerTick, m.DiagonalCostNumerator, m.DiagonalCostDenominator)
            ),
            Movement(
                "Run speed (world units per tick)",
                m => m.RunUnitsPerTick,
                (m, v) => new(m.WalkUnitsPerTick, v, m.DiagonalCostNumerator, m.DiagonalCostDenominator)
            ),
            Combat("Base damage", c => c.BaseDamage, (c, v) => c with { BaseDamage = v }),
            Combat("Defense scale", c => c.DefenseScale, (c, v) => c with { DefenseScale = v }),
            Combat("Smallest damage of a hit", c => c.MinimumDamage, (c, v) => c with { MinimumDamage = v }),
            Combat(
                "Defence ignored by every hit (per mille)",
                c => c.ArmorPenetrationPerMille,
                (c, v) => c with { ArmorPenetrationPerMille = v }
            ),
            Combat(
                "Random damage spread (per mille, 100 = 10% up or down)",
                c => c.RandomSpreadPerMille,
                (c, v) => c with { RandomSpreadPerMille = v }
            ),
            Combat(
                "Critical chance (per mille, 0 = off)",
                c => c.CriticalChancePerMille,
                (c, v) => c with { CriticalChancePerMille = v }
            ),
            Combat(
                "Critical damage (per mille)",
                c => c.CriticalMultiplierPerMille,
                (c, v) => c with { CriticalMultiplierPerMille = v }
            ),
            Combat(
                "Bonus for hitting from behind (per mille, 0 = off)",
                c => c.BackAttackBonusPerMille,
                (c, v) => c with { BackAttackBonusPerMille = v }
            ),
            Combat(
                "Damage change per level of difference (per mille, 0 = off)",
                c => c.LevelDifferenceScalePerMille,
                (c, v) => c with { LevelDifferenceScalePerMille = v }
            ),
            Combat(
                "Attacks can miss (1 yes, 0 no)",
                c => c.EnableAccuracy ? 1 : 0,
                (c, v) => c with { EnableAccuracy = Flag(v) }
            ),
            Combat(
                "Chance to hit (per mille)",
                c => c.BaseHitChancePerMille,
                (c, v) => c with { BaseHitChancePerMille = v }
            ),
            Combat(
                "Targets can dodge (1 yes, 0 no)",
                c => c.EnableDodge ? 1 : 0,
                (c, v) => c with { EnableDodge = Flag(v) }
            ),
            Combat(
                "Dodge chance per point of agility (per mille)",
                c => c.DodgePerAgilityPerMille,
                (c, v) => c with { DodgePerAgilityPerMille = v }
            ),
            Combat(
                "Targets can block (1 yes, 0 no)",
                c => c.EnableBlock ? 1 : 0,
                (c, v) => c with { EnableBlock = Flag(v) }
            ),
            Combat(
                "Block chance (per mille)",
                c => c.BlockChancePerMille,
                (c, v) => c with { BlockChancePerMille = v }
            ),
            Combat(
                "Damage a block removes (per mille)",
                c => c.BlockReductionPerMille,
                (c, v) => c with { BlockReductionPerMille = v }
            ),
            Combat("Attack wind-up (ticks)", c => c.AttackWindUpTicks, (c, v) => c with { AttackWindUpTicks = v }),
            Combat("Attack hit (ticks)", c => c.AttackHitTicks, (c, v) => c with { AttackHitTicks = v }),
            Combat("Attack recovery (ticks)", c => c.AttackRecoveryTicks, (c, v) => c with { AttackRecoveryTicks = v }),
            Combat(
                "Attack shape (0 arc, 1 line, 2 circle, 4 target)",
                c => (int)c.AttackShape,
                (c, v) => c with { AttackShape = Shape(v) }
            ),
            Combat("Attack range (tiles)", c => c.AttackRangeTiles, (c, v) => c with { AttackRangeTiles = v }),
            Vitals(
                "Ticks between regeneration",
                r => r.RegenIntervalTicks,
                (r, v) => new(v, r.HpPerRegen, r.MpPerRegen)
            ),
            Vitals("HP regenerated", r => r.HpPerRegen, (r, v) => new(r.RegenIntervalTicks, v, r.MpPerRegen)),
            Vitals("MP regenerated", r => r.MpPerRegen, (r, v) => new(r.RegenIntervalTicks, r.HpPerRegen, v)),
            Levels(
                "Base experience (level 2 needs it plus one growth)",
                p => p.BaseExperience,
                (p, v) => Progression(p, baseExperience: v)
            ),
            Levels(
                "Experience growth (per mille)",
                p => p.ExperienceGrowthPerMille,
                (p, v) => Progression(p, growth: v)
            ),
            Levels("Highest level", p => p.MaxLevel, (p, v) => Progression(p, maxLevel: v)),
            Levels("Stat points per level", p => p.StatPointsPerLevel, (p, v) => Progression(p, statPoints: v)),
            Levels("Party share (percent)", p => p.PartySharePercent, (p, v) => Progression(p, partyShare: v)),
            Levels(
                "Experience per level of difference (percent, 0 = off)",
                p => p.LevelDifferenceScalePercent,
                (p, v) => p with { LevelDifferenceScalePercent = v }
            ),
            Levels(
                "Experience bonus (per mille, 1000 = double)",
                p => p.ExperienceBonusPerMille,
                (p, v) => p with { ExperienceBonusPerMille = v }
            ),
            Levels(
                "Party bonus per extra member (per mille)",
                p => p.PartyBonusPerMemberPerMille,
                (p, v) => p with { PartyBonusPerMemberPerMille = v }
            ),
            Field(
                "Minimap and map",
                "Mark nearby monsters (1 yes, 0 no)",
                r => r.Map.ShowEnemies ? 1 : 0,
                (r, v) => r with { Map = new MapRules(Flag(v)) }
            ),
            Fair(
                "Players can fight (1 yes, 0 no)",
                f => f.PlayersCanFight ? 1 : 0,
                (f, v) => f with { PlayersCanFight = Flag(v) }
            ),
            Fair(
                "Party members can hurt each other (1 yes, 0 no)",
                f => f.PartyCanHurt ? 1 : 0,
                (f, v) => f with { PartyCanHurt = Flag(v) }
            ),
            Fair(
                "No player combat below level (0 = off)",
                f => f.ProtectedBelowLevel,
                (f, v) => f with { ProtectedBelowLevel = v }
            ),
            Fair(
                "Protection after respawn or map change (seconds)",
                f => f.ProtectionSeconds,
                (f, v) => f with { ProtectionSeconds = v }
            ),
            Fair(
                "In combat with monsters for (seconds, 0 = off)",
                f => f.CombatSeconds,
                (f, v) => f with { CombatSeconds = v }
            ),
            Fair(
                "Monster loot belongs to the killer (seconds, 0 = free)",
                f => f.LootOwnerSeconds,
                (f, v) => f with { LootOwnerSeconds = v }
            ),
            Fair(
                "Dropped items stay yours (seconds, 0 = free)",
                f => f.DropOwnerSeconds,
                (f, v) => f with { DropOwnerSeconds = v }
            ),
            Fair(
                "Items disappear from the ground after (seconds)",
                f => f.GroundSeconds,
                (f, v) => f with { GroundSeconds = v }
            ),
            Fair(
                "Most item stacks on the ground per zone",
                f => f.MaxGroundItems,
                (f, v) => f with { MaxGroundItems = v }
            ),
            Fair(
                "In combat with players for (seconds, 0 = off)",
                f => f.PlayerCombatSeconds,
                (f, v) => f with { PlayerCombatSeconds = v }
            ),
            Fair(
                "A character in combat stays in the world (1 yes, 0 no)",
                f => f.LingerInCombat ? 1 : 0,
                (f, v) => f with { LingerInCombat = Flag(v) }
            ),
            Fair(
                "Trade while in combat (1 yes, 0 no)",
                f => f.TradeInCombat ? 1 : 0,
                (f, v) => f with { TradeInCombat = Flag(v) }
            ),
            Fair(
                "Change equipment while in combat (1 yes, 0 no)",
                f => f.EquipInCombat ? 1 : 0,
                (f, v) => f with { EquipInCombat = Flag(v) }
            ),
            Fair(
                "Use items while in combat (1 yes, 0 no)",
                f => f.UseItemsInCombat ? 1 : 0,
                (f, v) => f with { UseItemsInCombat = Flag(v) }
            ),
            Fair(
                "Use teleport items while in combat (1 yes, 0 no)",
                f => f.TeleportInCombat ? 1 : 0,
                (f, v) => f with { TeleportInCombat = Flag(v) }
            ),
            Fair(
                "Regenerate while in combat (1 yes, 0 no)",
                f => f.RegenInCombat ? 1 : 0,
                (f, v) => f with { RegenInCombat = Flag(v) }
            ),
            Fair(
                "Largest level gap for player combat (0 = any)",
                f => f.MaxLevelDifference,
                (f, v) => f with { MaxLevelDifference = v }
            ),
            Fair(
                "Damage between players (percent)",
                f => f.PlayerDamagePercent,
                (f, v) => f with { PlayerDamagePercent = v }
            ),
            Fair(
                "Protect players who are talking or shopping (1 yes, 0 no)",
                f => f.ProtectWhileBusy ? 1 : 0,
                (f, v) => f with { ProtectWhileBusy = Flag(v) }
            ),
            Size("Bag slots", s => s.BagSlots, (s, v) => s with { BagSlots = v }),
            Size("Hotbar slots", s => s.HotbarSlots, (s, v) => s with { HotbarSlots = v }),
            Size("Quest log slots", s => s.QuestSlots, (s, v) => s with { QuestSlots = v }),
            Field("Screen", "Tile size (pixels)", r => r.TileSize, (r, v) => r with { TileSize = v }),
            Clock(
                "Day length (real minutes, 0 = no clock)",
                c => c.DayMinutes,
                (c, v) => c with { DayMinutes = Within(v, ClockRules.MaxDayMinutes) }
            ),
            Clock("Start hour", c => c.StartHour, (c, v) => c with { StartHour = Within(v, 23) }),
            Clock("Night ends at (hour)", c => c.DawnHour, (c, v) => c with { DawnHour = Within(v, 23) }),
            Clock("Night begins at (hour)", c => c.DuskHour, (c, v) => c with { DuskHour = Within(v, 23) }),
            Clock(
                "Night darkness (0 to 100)",
                c => c.NightDarkness,
                (c, v) => c with { NightDarkness = Within(v, 100) }
            ),
            Death(
                "Experience lost, % of the level",
                d => d.ExperiencePercent,
                (d, v) => d with { ExperiencePercent = v }
            ),
            Death("Seconds before coming back", d => d.RespawnSeconds, (d, v) => d with { RespawnSeconds = v }),
            Death(
                "Nothing lost below level (0 = off)",
                d => d.ProtectedBelowLevel,
                (d, v) => d with { ProtectedBelowLevel = v }
            ),
            Field(
                "Loot and shops",
                "Drop chance (per mille)",
                r => r.Loot.GlobalChanceMultiplierPerMille,
                (r, v) => r with { Loot = new LootRules(v) }
            ),
            Field(
                "Loot and shops",
                "Buy price (per mille)",
                r => r.Shops.BuyMultiplierPerMille,
                (r, v) => r with { Shops = new ShopRules(v, r.Shops.SellMultiplierPerMille) }
            ),
            Field(
                "Loot and shops",
                "Sell price (per mille)",
                r => r.Shops.SellMultiplierPerMille,
                (r, v) => r with { Shops = new ShopRules(r.Shops.BuyMultiplierPerMille, v) }
            ),
        ];

        RefreshFormulaTools();
    }

    /// <summary>The live text in the damage formula input box (updates completions, errors, test result, and graph).</summary>
    public string DamageFormulaInput
    {
        get => _damageFormulaInput;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_damageFormulaInput, next, StringComparison.Ordinal))
            {
                return;
            }

            _damageFormulaInput = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DamageFormula));
            RefreshFormulaTools();
        }
    }

    /// <summary>The damage formula in the draft; empty uses the numbers. Setting it validates and stages an edit.</summary>
    public string DamageFormula
    {
        get => _damageFormulaInput;
        set
        {
            DamageFormulaInput = value ?? string.Empty;
            CommitDamageFormula();
        }
    }

    /// <summary>Live syntax or unknown-identifier error for the formula currently being typed.</summary>
    public string FormulaErrorMessage
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasFormulaError));
            }
        }
    } = string.Empty;

    /// <summary>Whether the current formula input has an error.</summary>
    public bool HasFormulaError => !string.IsNullOrEmpty(FormulaErrorMessage);

    /// <summary>Completion entries matching the word currently being typed in the damage formula box.</summary>
    public IReadOnlyList<FormulaCompletion> SuggestedCompletions
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>Attacker level used in the formula test box.</summary>
    public int TestLevel
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, 1, Math.Max(1, _rules.Progression.MaxLevel));
            if (SetProperty(ref field, clamped))
            {
                RefreshFormulaTools();
            }
        }
    } = 10;

    /// <summary>Attacker strength used in the formula test box (and as the level-1 baseline for the curve).</summary>
    public int TestStrength
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, 0, 9999);
            if (SetProperty(ref field, clamped))
            {
                RefreshFormulaTools();
            }
        }
    } = 15;

    /// <summary>Target endurance used in the formula test box and level curve.</summary>
    public int TestTargetEndurance
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, 0, 9999);
            if (SetProperty(ref field, clamped))
            {
                RefreshFormulaTools();
            }
        }
    } = 8;

    /// <summary>Party size used in the formula test box and level curve.</summary>
    public int TestPartySize
    {
        get;
        set
        {
            var clamped = Math.Clamp(value, 1, 99);
            if (SetProperty(ref field, clamped))
            {
                RefreshFormulaTools();
            }
        }
    } = 1;

    /// <summary>The target's level in the hit preview.</summary>
    public int TestTargetLevel
    {
        get;
        set => SetHitInput(ref field, Math.Clamp(value, 1, 999), nameof(TestTargetLevel));
    } = 10;

    /// <summary>Target agility used by the dodge step of the hit preview.</summary>
    public int TestTargetAgility
    {
        get;
        set => SetHitInput(ref field, Math.Clamp(value, 0, 9999), nameof(TestTargetAgility));
    } = 10;

    /// <summary>The target's resistance in the hit preview, in per mille (1000 is immune).</summary>
    public int TestResistance
    {
        get;
        set => SetHitInput(ref field, Math.Clamp(value, -2000, 1000), nameof(TestResistance));
    }

    /// <summary>The target's shield points in the hit preview.</summary>
    public int TestShield
    {
        get;
        set => SetHitInput(ref field, Math.Clamp(value, 0, 999_999), nameof(TestShield));
    }

    /// <summary>Whether the previewed hit comes from behind.</summary>
    public bool TestFromBehind
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RefreshHit();
            }
        }
    }

    /// <summary>The previewed hit, one line for each step of the combat rules.</summary>
    public IReadOnlyList<string> HitSteps
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>Rolls the previewed hit again with new dice.</summary>
    public void RollHit()
    {
        _hitSeed++;
        RefreshHit();
    }

    /// <summary>Evaluated damage result shown in the test box.</summary>
    public string TestResultText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Sampled level 1..MaxLevel points rendered by the curve graph.</summary>
    public IReadOnlyList<FormulaSamplePoint> CurvePoints
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>Short readout of the first and last points on the level curve.</summary>
    public string CurveSummary
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Every editable number.</summary>
    public IReadOnlyList<RuleField> Fields { get; }

    /// <summary>Validates <see cref="DamageFormulaInput"/> and stages it onto the workspace when valid and changed.</summary>
    public void CommitDamageFormula()
    {
        var text = string.IsNullOrWhiteSpace(_damageFormulaInput) ? null : _damageFormulaInput.Trim();
        RefreshFormulaTools();

        if (!string.IsNullOrEmpty(FormulaErrorMessage))
        {
            Status = FormulaErrorMessage;
            return;
        }

        if (_session is null || text == _rules.Combat.DamageFormula)
        {
            return;
        }

        _session.Apply(new SetRuleEdit(_rules with { Combat = _rules.Combat with { DamageFormula = text } }));
        Status = "Edit staged.";
        RaiseEditStaged();
    }

    /// <summary>Inserts a completion suggestion at the end of <see cref="DamageFormulaInput"/>, replacing any partial word.</summary>
    public void InsertCompletion(FormulaCompletion completion)
    {
        var current = _damageFormulaInput;
        var tokenStart = FindTrailingTokenStart(current);
        var prefix = current[..tokenStart];
        DamageFormulaInput = prefix + completion.Name;
    }

    /// <inheritdoc />
    public override bool Handles(DocumentPath path) => path.Kind == DocumentKind.Rules;

    /// <summary>Reads the rules of a workspace and edits them through it.</summary>
    /// <param name="session">The session the shell owns.</param>
    public override void AttachSession(IProjectSession session)
    {
        _session?.StateChanged -= OnStateChanged;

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
            _variables = snapshot.Definitions.Get<VariableDefinition>().Items;
            foreach (var field in Fields)
            {
                field.Load(_rules);
            }

            _damageFormulaInput = _rules.Combat.DamageFormula ?? string.Empty;
            OnPropertyChanged(nameof(DamageFormulaInput));
            OnPropertyChanged(nameof(DamageFormula));
            RefreshFormulaTools();
        }
    }

    private void SetHitInput(ref int field, int value, string name)
    {
        if (SetProperty(ref field, value, name))
        {
            RefreshHit();
        }
    }

    /// <summary>Runs the same pipeline as the server, with the same rules, and keeps every step.</summary>
    private void RefreshHit()
    {
        var combat = _rules.Combat;
        var input = new DamageInput
        {
            BaseAmount = combat.BaseDamage,
            AttackStat = TestStrength,
            DefenseStat = TestTargetEndurance,
            TargetAgility = TestTargetAgility,
            AttackerLevel = TestLevel,
            TargetLevel = TestTargetLevel,
            IsBackAttack = TestFromBehind,
            ResistancePerMille = TestResistance,
            ShieldAvailable = TestShield,
        };

        var text = string.IsNullOrWhiteSpace(_damageFormulaInput) ? null : _damageFormulaInput.Trim();
        if (text is not null)
        {
            if (!Formula.TryParse(text, out var formula, out _))
            {
                HitSteps = ["Fix the damage formula to preview a hit."];
                return;
            }

            var context = new FormulaContext(
                MakeResolver(TestLevel, TestStrength, TestTargetEndurance, TestPartySize),
                static (min, max) => min + (max - min) / 2
            );
            input = input with
            {
                UsePrecomputedBase = true,
                BaseAmount = (int)Math.Clamp(formula.Evaluate(in context).Value, 0, int.MaxValue),
            };
        }

        var random = DeterministicRandom.Create(_hitSeed);
        var result = DamagePipeline.Resolve(
            in input,
            in combat,
            chance => random.NextBool(chance, DamagePipeline.PerMille),
            spread => (int)random.NextInt64(-spread, spread + 1L),
            recordSteps: true
        );
        HitSteps = [.. result.Steps.Select(step => $"{step.Step}: {step.Summary}")];
    }

    private void RefreshFormulaTools()
    {
        RefreshHit();
        UpdateCompletions();

        var text = string.IsNullOrWhiteSpace(_damageFormulaInput) ? null : _damageFormulaInput.Trim();
        Formula? compiled = null;
        if (text is not null)
        {
            if (!Formula.TryParse(text, out compiled, out var error))
            {
                var pos = error!.Value.Position;
                var badWord = ExtractWordAt(text, pos);
                FormulaErrorMessage = string.IsNullOrEmpty(badWord)
                    ? $"Character {pos + 1}: {error.Value.Message}"
                    : $"Character {pos + 1} ('{badWord}'): {error.Value.Message}";
                TestResultText = "Invalid formula";
                CurvePoints = [];
                CurveSummary = "Fix the formula to preview the level curve.";
                return;
            }

            var unknown = FormulaNames.UnknownInDamage(compiled).FirstOrDefault();
            if (unknown is not null)
            {
                var pos = text.IndexOf(unknown, StringComparison.Ordinal);
                FormulaErrorMessage =
                    pos >= 0
                        ? $"Character {pos + 1} ('{unknown}'): unknown name. Check the spelling."
                        : $"Unknown name '{unknown}'. Check the spelling.";
                TestResultText = "Unknown name";
                CurvePoints = [];
                CurveSummary = "Fix the unknown name to preview the level curve.";
                return;
            }
        }

        FormulaErrorMessage = string.Empty;

        var maxLevel = Math.Clamp(_rules.Progression.MaxLevel, 1, 200);
        var statGainPerLevel = Math.Max(1, _rules.Progression.StatPointsPerLevel);

        if (compiled is null)
        {
            var single = EvaluateDefaultDamage(TestStrength, TestTargetEndurance);
            TestResultText = $"{single} (default numbers)";
            var points = new FormulaSamplePoint[maxLevel];
            for (var level = 1; level <= maxLevel; level++)
            {
                var str = TestStrength + (level - 1) * statGainPerLevel;
                points[level - 1] = new FormulaSamplePoint(
                    level,
                    EvaluateDefaultDamage(str, TestTargetEndurance),
                    false
                );
            }

            CurvePoints = points;
            CurveSummary = $"Lv 1: {points[0].Value}  ->  Lv {maxLevel}: {points[^1].Value} (default)";
            return;
        }

        var singleContext = new FormulaContext(
            MakeResolver(TestLevel, TestStrength, TestTargetEndurance, TestPartySize),
            static (min, max) => min + (max - min) / 2
        );
        var eval = compiled.Evaluate(in singleContext);
        var clamped = Math.Max(1L, eval.Value);
        TestResultText =
            eval.DividedByZero ? $"{clamped} (raw {eval.Value}, divide by zero -> 0)"
            : clamped == eval.Value ? $"{clamped}"
            : $"{clamped} (raw {eval.Value}, min 1)";

        var curve = compiled.SampleCurve(1, maxLevel, level =>
            MakeResolver(level, TestStrength + (level - 1) * statGainPerLevel, TestTargetEndurance, TestPartySize)
        );
        CurvePoints = curve;
        CurveSummary = $"Lv 1: {Math.Max(1L, curve[0].Value)}  ->  Lv {maxLevel}: {Math.Max(1L, curve[^1].Value)}";
    }

    private long EvaluateDefaultDamage(int strength, int targetEndurance)
    {
        var raw =
            _rules.Combat.BaseDamage + (long)strength - ((long)targetEndurance * _rules.Combat.DefenseScale / 1000L);
        return Math.Max(1L, raw);
    }

    private FormulaValueResolver MakeResolver(int level, int strength, int targetEndurance, int partySize)
    {
        var baseDamage = _rules.Combat.BaseDamage;
        return (name, out value) =>
        {
            if (name.Equals("base", StringComparison.Ordinal))
            {
                value = baseDamage;
                return true;
            }

            if (name.Equals("level", StringComparison.Ordinal))
            {
                value = level;
                return true;
            }

            if (name.Equals("strength", StringComparison.Ordinal) || name.Equals("attack", StringComparison.Ordinal))
            {
                value = strength;
                return true;
            }

            if (name.Equals("endurance", StringComparison.Ordinal) || name.Equals("defense", StringComparison.Ordinal))
            {
                value = TestTargetEndurance;
                return true;
            }

            if (
                name.Equals("intelligence", StringComparison.Ordinal)
                || name.Equals("agility", StringComparison.Ordinal)
                || name.Equals("will", StringComparison.Ordinal)
            )
            {
                value = 10;
                return true;
            }

            if (name.Equals("hp", StringComparison.Ordinal) || name.Equals("max_hp", StringComparison.Ordinal))
            {
                value = 100 + level * 10;
                return true;
            }

            if (name.Equals("mp", StringComparison.Ordinal) || name.Equals("max_mp", StringComparison.Ordinal))
            {
                value = 50 + level * 5;
                return true;
            }

            if (name.Equals("party.size", StringComparison.Ordinal))
            {
                value = partySize;
                return true;
            }

            if (name.Equals("target.level", StringComparison.Ordinal))
            {
                value = level;
                return true;
            }

            if (
                name.Equals("target.endurance", StringComparison.Ordinal)
                || name.Equals("target.defense", StringComparison.Ordinal)
            )
            {
                value = targetEndurance;
                return true;
            }

            if (
                name.Equals("target.strength", StringComparison.Ordinal)
                || name.Equals("target.attack", StringComparison.Ordinal)
            )
            {
                value = 10;
                return true;
            }

            if (
                name.Equals("target.hp", StringComparison.Ordinal)
                || name.Equals("target.max_hp", StringComparison.Ordinal)
            )
            {
                value = 100 + level * 10;
                return true;
            }

            if (
                name.Equals("target.mp", StringComparison.Ordinal)
                || name.Equals("target.max_mp", StringComparison.Ordinal)
            )
            {
                value = 50 + level * 5;
                return true;
            }

            if (name.StartsWith("var.", StringComparison.Ordinal))
            {
                var key = name["var.".Length..].ToString();
                value = DefaultVariableNumber(VariableScope.Character, key);
                return true;
            }

            if (name.StartsWith("world.", StringComparison.Ordinal))
            {
                var key = name["world.".Length..].ToString();
                value = DefaultVariableNumber(VariableScope.World, key);
                return true;
            }

            value = 0;
            return false;
        };
    }

    private long DefaultVariableNumber(VariableScope scope, string key)
    {
        foreach (var v in _variables)
        {
            if (v.Scope == scope && string.Equals(v.Key, key, StringComparison.Ordinal))
            {
                return v.DefaultNumber;
            }
        }

        return 0L;
    }

    private void UpdateCompletions()
    {
        var tokenStart = FindTrailingTokenStart(_damageFormulaInput);
        var token = _damageFormulaInput[tokenStart..];

        var all = new List<FormulaCompletion>(FormulaCompletions.BuiltIn.Length + _variables.Count + 1)
        {
            BaseCompletion,
        };
        all.AddRange(FormulaCompletions.BuiltIn);
        foreach (var v in _variables)
        {
            if (v.Scope == VariableScope.Character)
            {
                all.Add(
                    new FormulaCompletion(
                        $"var.{v.Key}",
                        FormulaCompletionKind.Variable,
                        $"Character variable '{v.Key}'."
                    )
                );
            }
            else if (v.Scope == VariableScope.World)
            {
                all.Add(
                    new FormulaCompletion(
                        $"world.{v.Key}",
                        FormulaCompletionKind.Variable,
                        $"World variable '{v.Key}'."
                    )
                );
            }
        }

        var matches = string.IsNullOrEmpty(token)
            ? all.Take(10).ToList()
            :
            [
                .. all.Where(c => c.Name.StartsWith(token, StringComparison.OrdinalIgnoreCase))
                    .Concat(
                        all.Where(c =>
                            !c.Name.StartsWith(token, StringComparison.OrdinalIgnoreCase)
                            && c.Name.Contains(token, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                    .Take(10),
            ];

        SuggestedCompletions = matches;
    }

    private static int FindTrailingTokenStart(string text)
    {
        var i = text.Length;
        while (i > 0 && IsIdentChar(text[i - 1]))
        {
            i--;
        }

        return i;
    }

    private static string ExtractWordAt(string text, int position)
    {
        if (string.IsNullOrEmpty(text) || position < 0 || position >= text.Length)
        {
            return string.Empty;
        }

        var start = position;
        while (start > 0 && IsIdentChar(text[start - 1]))
        {
            start--;
        }

        var end = position;
        while (end < text.Length && IsIdentChar(text[end]))
        {
            end++;
        }

        return end > start ? text[start..end] : string.Empty;
    }

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';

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
            RaiseEditStaged();
        }
        catch (ArgumentException exception)
        {
            Status = $"{field.Label}: {exception.Message}";
            field.Load(_rules);
        }
    }

    private RuleField Field(
        string group,
        string label,
        Func<GameRules, int> read,
        Func<GameRules, int, GameRules> write
    ) => new(group, label, read, write, Apply);

    private RuleField Fair(
        string label,
        Func<FairPlayRules, int> read,
        Func<FairPlayRules, int, FairPlayRules> write
    ) => Field("Fair play", label, r => read(r.FairPlay), (r, v) => r with { FairPlay = write(r.FairPlay, v) });

    private RuleField Size(string label, Func<SizeRules, int> read, Func<SizeRules, int, SizeRules> write) =>
        Field("Sizes", label, r => read(r.Sizes), (r, v) => r with { Sizes = write(r.Sizes, v) });

    private RuleField Death(string label, Func<DeathRules, int> read, Func<DeathRules, int, DeathRules> write) =>
        Field("Death", label, r => read(r.Death), (r, v) => r with { Death = write(r.Death, v) });

    private static bool Flag(int value) =>
        value switch
        {
            0 => false,
            1 => true,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Type 1 for yes or 0 for no."),
        };

    private static WeaponShape Shape(int value) =>
        value switch
        {
            0 => WeaponShape.Arc,
            1 => WeaponShape.Line,
            2 => WeaponShape.Circle,
            4 => WeaponShape.Target,
            _ => throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Type 0 arc, 1 line, 2 circle or 4 target."
            ),
        };

    private RuleField Clock(string label, Func<ClockRules, int> read, Func<ClockRules, int, ClockRules> write) =>
        Field("Day and night", label, r => read(r.Clock), (r, v) => r with { Clock = write(r.Clock, v) });

    private static int Within(int value, int most) =>
        value >= 0 && value <= most
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(value),
                FormattableString.Invariant($"Type a number from 0 to {most}.")
            );

    private RuleField Movement(
        string label,
        Func<MovementRules, int> read,
        Func<MovementRules, int, MovementRules> write
    ) => Field("Movement", label, r => read(r.Movement), (r, v) => r with { Movement = write(r.Movement, v) });

    private RuleField Combat(string label, Func<CombatRules, int> read, Func<CombatRules, int, CombatRules> write) =>
        Field("Combat", label, r => read(r.Combat), (r, v) => r with { Combat = write(r.Combat, v) });

    private RuleField Vitals(string label, Func<VitalsRules, int> read, Func<VitalsRules, int, VitalsRules> write) =>
        Field("Health and mana", label, r => read(r.Vitals), (r, v) => r with { Vitals = write(r.Vitals, v) });

    // The constructor checks the curve; the values set afterwards must be carried over.
    private static ProgressionRules Progression(
        ProgressionRules rules,
        int? baseExperience = null,
        int? growth = null,
        int? maxLevel = null,
        int? statPoints = null,
        int? partyShare = null
    ) =>
        new(
            baseExperience ?? rules.BaseExperience,
            growth ?? rules.ExperienceGrowthPerMille,
            maxLevel ?? rules.MaxLevel,
            statPoints ?? rules.StatPointsPerLevel,
            partyShare ?? rules.PartySharePercent
        )
        {
            LevelDifferenceScalePercent = rules.LevelDifferenceScalePercent,
            ExperienceBonusPerMille = rules.ExperienceBonusPerMille,
            PartyBonusPerMemberPerMille = rules.PartyBonusPerMemberPerMille,
        };

    private RuleField Levels(
        string label,
        Func<ProgressionRules, int> read,
        Func<ProgressionRules, int, ProgressionRules> write
    ) => Field("Levels", label, r => read(r.Progression), (r, v) => r with { Progression = write(r.Progression, v) });
}
