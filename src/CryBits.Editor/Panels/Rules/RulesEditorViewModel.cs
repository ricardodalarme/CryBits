using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>Edits <c>rules.json</c>: its numbers and the damage formula, with tools to try them.</summary>
public sealed class RulesEditorViewModel : EditorModuleViewModel
{
    private IProjectSession? _session;
    private GameRules _rules = GameRules.Default;
    private IReadOnlyList<VariableDefinition> _variables = [];

    /// <summary>Creates the module.</summary>
    public RulesEditorViewModel()
        : base("rules", "Rules", "Settings and the damage formula. A thousand ‰ is 100%.")
    {
        Settings = new RuleSettingsViewModel(Write);
        Formula = new DamageFormulaViewModel(StageFormula);
        Tester = new FormulaTesterViewModel();
        Hit = new HitPreviewViewModel(Tester);
        Experience = new ExperienceCurveViewModel();
        Formula.Changed += (_, _) => Preview();
        Tester.Changed += (_, _) => Hit.Refresh();
        Experience.Load(_rules);
        Preview();
    }

    /// <summary>The numbers.</summary>
    public RuleSettingsViewModel Settings { get; }

    /// <summary>The damage formula.</summary>
    public DamageFormulaViewModel Formula { get; }

    /// <summary>The numbers the formula is tried with.</summary>
    public FormulaTesterViewModel Tester { get; }

    /// <summary>One previewed hit.</summary>
    public HitPreviewViewModel Hit { get; }

    /// <summary>The experience curve.</summary>
    public ExperienceCurveViewModel Experience { get; }

    /// <summary>Every editable number.</summary>
    public IReadOnlyList<RuleField> Fields => Settings.Fields;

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
        Formula.Reset();
        Load();
    }

    private void OnStateChanged(object? sender, EventArgs e) => Load();

    private void Load()
    {
        if (_session?.TryGetDraftSnapshot(out var snapshot) == true)
        {
            _rules = snapshot.Rules;
            _variables = snapshot.Definitions.Get<VariableDefinition>().Items;
            Settings.Load(_rules);
            Experience.Load(_rules);
            Formula.Load(_rules, _variables);
        }
    }

    private void Preview()
    {
        Tester.Update(_rules, _variables, Formula.Input);
        Hit.Update(_rules, Formula.Input);
    }

    private bool StageFormula(string? text)
    {
        if (_session is null)
        {
            return false;
        }

        _session.Apply(new SetRuleEdit(_rules with { Combat = _rules.Combat with { DamageFormula = text } }));
        Status = "Edit staged.";
        RaiseEditStaged();
        return true;
    }

    private void Write(RuleField field, Func<GameRules, int, GameRules> write, int value)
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
            // The message of a range exception goes on to name the parameter and print the value.
            var reason = exception.Message.Split(" (Parameter", 2)[0].Split('\n', 2)[0].Trim();
            Status = $"{field.Label}: {reason}";
            field.Load(_rules);
        }
    }
}
