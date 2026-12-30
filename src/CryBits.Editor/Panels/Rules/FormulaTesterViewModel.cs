using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The numbers typed to try the damage formula with, and what comes out.</summary>
public sealed class FormulaTesterViewModel : ViewModelBase
{
    private GameRules _rules = GameRules.Default;
    private IReadOnlyList<VariableDefinition> _variables = [];
    private string _formula = string.Empty;

    internal FormulaTesterViewModel() { }

    /// <summary>Raised when an input changed.</summary>
    internal event EventHandler? Changed;

    /// <summary>Attacker level.</summary>
    public int Level
    {
        get;
        set => Set(ref field, Math.Clamp(value, 1, Math.Max(1, _rules.Progression.MaxLevel)));
    } = 10;

    /// <summary>Attacker strength, and the level 1 baseline of the damage curve.</summary>
    public int Strength
    {
        get;
        set => Set(ref field, Math.Clamp(value, 0, 9999));
    } = 15;

    /// <summary>Target level.</summary>
    public int TargetLevel
    {
        get;
        set => Set(ref field, Math.Clamp(value, 1, 999));
    } = 10;

    /// <summary>Target endurance.</summary>
    public int TargetEndurance
    {
        get;
        set => Set(ref field, Math.Clamp(value, 0, 9999));
    } = 8;

    /// <summary>Target agility.</summary>
    public int TargetAgility
    {
        get;
        set => Set(ref field, Math.Clamp(value, 0, 9999));
    } = 10;

    /// <summary>Party size.</summary>
    public int PartySize
    {
        get;
        set => Set(ref field, Math.Clamp(value, 1, 99));
    } = 1;

    /// <summary>The damage of one hit with these numbers.</summary>
    public string ResultText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The damage at every level.</summary>
    public IReadOnlyList<FormulaSamplePoint> CurvePoints
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>The first and last points of the curve.</summary>
    public string CurveSummary
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>What a formula reads with these numbers, as the given attacker.</summary>
    internal FormulaTestValues Values(int level, int strength) =>
        new()
        {
            BaseDamage = _rules.Combat.BaseDamage,
            Level = level,
            Strength = strength,
            TargetLevel = TargetLevel,
            TargetEndurance = TargetEndurance,
            TargetAgility = TargetAgility,
            PartySize = PartySize,
            Variables = _variables,
        };

    internal void Update(GameRules rules, IReadOnlyList<VariableDefinition> variables, string formula)
    {
        (_rules, _variables, _formula) = (rules, variables, formula);
        Refresh();
    }

    private void Set(ref int field, int value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (SetProperty(ref field, value, name))
        {
            Refresh();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Refresh()
    {
        var check = FormulaCheck.Of(_formula);
        if (!check.IsValid)
        {
            ResultText = check.UnknownName ? "Unknown name" : "Invalid formula";
            CurvePoints = [];
            CurveSummary = "Fix the formula to preview the damage curve.";
            return;
        }

        var preview = DamagePreview.Of(check.Formula, _rules, Values);
        ResultText = preview.Result(Level, Strength);
        CurvePoints = preview.Curve(Strength);
        var suffix = check.Formula is null ? " (default)" : string.Empty;
        CurveSummary = $"Lv 1: {CurvePoints[0].Value}  ->  Lv {CurvePoints[^1].Level}: {CurvePoints[^1].Value}{suffix}";
    }
}
