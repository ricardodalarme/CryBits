using CryBits.Content.Rules;
using CryBits.Core.Determinism;

namespace CryBits.Editor.Panels.Rules;

/// <summary>One hit through the same pipeline as the server, keeping every step.</summary>
public sealed class HitPreviewViewModel : ViewModelBase
{
    private readonly FormulaTesterViewModel _tester;
    private GameRules _rules = GameRules.Default;
    private string _formula = string.Empty;
    private ulong _seed = 1;

    internal HitPreviewViewModel(FormulaTesterViewModel tester)
    {
        _tester = tester;
        RollCommand = new RelayCommand(Roll);
    }

    /// <summary>The target's resistance, in per mille (1000 is immune).</summary>
    public int Resistance
    {
        get;
        set => Set(ref field, Math.Clamp(value, -2000, 1000));
    }

    /// <summary>The target's shield points.</summary>
    public int Shield
    {
        get;
        set => Set(ref field, Math.Clamp(value, 0, 999_999));
    }

    /// <summary>Whether the hit comes from behind.</summary>
    public bool FromBehind
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>One line for each step of the combat rules.</summary>
    public IReadOnlyList<string> Steps
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>Rolls the hit again with new dice.</summary>
    public RelayCommand RollCommand { get; }

    /// <summary>Rolls the hit again with new dice.</summary>
    public void Roll()
    {
        _seed++;
        Refresh();
    }

    internal void Update(GameRules rules, string formula)
    {
        (_rules, _formula) = (rules, formula);
        Refresh();
    }

    internal void Refresh()
    {
        var combat = _rules.Combat;
        var check = FormulaCheck.Of(_formula);
        if (!check.IsValid && !check.UnknownName)
        {
            Steps = ["Fix the damage formula to preview a hit."];
            return;
        }

        var input = new DamageInput
        {
            BaseAmount = combat.BaseDamage,
            AttackStat = _tester.Strength,
            DefenseStat = _tester.TargetEndurance,
            TargetAgility = _tester.TargetAgility,
            AttackerLevel = _tester.Level,
            TargetLevel = _tester.TargetLevel,
            IsBackAttack = FromBehind,
            ResistancePerMille = Resistance,
            ShieldAvailable = Shield,
        };
        if (check.Formula is { } formula)
        {
            var context = DamagePreview.Of(formula, _rules, _tester.Values).Context(_tester.Level, _tester.Strength);
            input = input with
            {
                UsePrecomputedBase = true,
                BaseAmount = (int)Math.Clamp(formula.Evaluate(in context).Value, 0, int.MaxValue),
            };
        }

        var random = DeterministicRandom.Create(_seed);
        var result = DamagePipeline.Resolve(
            in input,
            in combat,
            chance => random.NextBool(chance, DamagePipeline.PerMille),
            spread => (int)random.NextInt64(-spread, spread + 1L),
            recordSteps: true
        );
        Steps = [.. result.Steps.Select(step => $"{step.Step}: {step.Summary}")];
    }

    private void Set(ref int field, int value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (SetProperty(ref field, value, name))
        {
            Refresh();
        }
    }
}
