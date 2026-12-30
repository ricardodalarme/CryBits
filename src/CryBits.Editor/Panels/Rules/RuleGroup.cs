namespace CryBits.Editor.Panels.Rules;

/// <summary>The rules of one part of the game.</summary>
public sealed class RuleGroup : ViewModelBase
{
    internal RuleGroup(string name, IReadOnlyList<RuleField> fields)
    {
        Name = name;
        Fields = fields;
        Shown = fields;
    }

    /// <summary>The part of the game.</summary>
    public string Name { get; }

    /// <summary>Every rule of the group.</summary>
    public IReadOnlyList<RuleField> Fields { get; }

    /// <summary>The rules that match the filter.</summary>
    public IReadOnlyList<RuleField> Shown
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasShown));
            }
        }
    }

    /// <summary>Whether any rule of the group matches the filter.</summary>
    public bool HasShown => Shown.Count > 0;

    /// <summary>Whether the group is the one picked in the list, so the view scrolls to it.</summary>
    public bool IsSelected
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <inheritdoc />
    public override string ToString() => Name;

    internal void Filter(string text) =>
        Shown =
            text.Length == 0 || Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                ? Fields
                : [.. Fields.Where(field => field.Label.Contains(text, StringComparison.OrdinalIgnoreCase))];
}
