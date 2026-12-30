using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The damage formula box: what is typed, whether it works, and which names can be inserted.</summary>
public sealed class DamageFormulaViewModel : ViewModelBase
{
    private readonly Func<string?, bool> _stage;
    private IReadOnlyList<VariableDefinition> _variables = [];
    private string? _stored;
    private string _input = string.Empty;

    internal DamageFormulaViewModel(Func<string?, bool> stage)
    {
        _stage = stage;
        ApplyCommand = new RelayCommand(Commit, () => !HasError);
        Completions = Chips();
    }

    /// <summary>Raised when the text or what it can read changed.</summary>
    internal event EventHandler? Changed;

    /// <summary>The text in the box; empty uses the numbers. Nothing is staged until <see cref="Commit"/>.</summary>
    public string Input
    {
        get => _input;
        set
        {
            if (SetProperty(ref _input, value ?? string.Empty))
            {
                Refresh();
            }
        }
    }

    /// <summary>Why the text does not work, or empty.</summary>
    public string ErrorMessage
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasError));
                ApplyCommand.RaiseCanExecuteChanged();
            }
        }
    } = string.Empty;

    /// <summary>Whether the text does not work.</summary>
    public bool HasError => ErrorMessage.Length > 0;

    /// <summary>The names offered for the word being typed.</summary>
    public IReadOnlyList<FormulaChip> Completions
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Counts insertions, so the view puts the caret back in the box after each.</summary>
    public int Insertions
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Stages the typed formula.</summary>
    public RelayCommand ApplyCommand { get; }

    /// <summary>Stages the typed formula when it works and differs from the stored one.</summary>
    public void Commit()
    {
        var text = string.IsNullOrWhiteSpace(_input) ? null : _input.Trim();
        if (!HasError && text != _stored && _stage(text))
        {
            _stored = text;
        }
    }

    /// <summary>Replaces the word being typed with a name.</summary>
    public void Insert(string name)
    {
        Input = FormulaCompletionProvider.Insert(_input, name);
        Insertions++;
    }

    // Another project: nothing typed here belongs to it.
    internal void Reset()
    {
        _stored = null;
        _input = string.Empty;
        ErrorMessage = string.Empty;
    }

    internal void Load(GameRules rules, IReadOnlyList<VariableDefinition> variables)
    {
        _variables = variables;
        // A formula that does not work was never staged, so another edit must not erase it.
        if (rules.Combat.DamageFormula != _stored || !HasError)
        {
            _stored = rules.Combat.DamageFormula;
            _input = _stored ?? string.Empty;
            OnPropertyChanged(nameof(Input));
        }

        Refresh();
    }

    private FormulaChip[] Chips() =>
        [
            .. FormulaCompletionProvider
                .For(_input, _variables)
                .Select(completion =>
                {
                    var name = completion.Name;
                    return new FormulaChip(name, completion.Description, new RelayCommand(() => Insert(name)));
                }),
        ];

    private void Refresh()
    {
        ErrorMessage = FormulaCheck.Of(_input).Error;
        Completions = Chips();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
