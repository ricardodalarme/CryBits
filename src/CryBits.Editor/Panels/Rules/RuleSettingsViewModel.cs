using CryBits.Content.Rules;
using CryBits.Editor.Panels.Rules.Catalog;

namespace CryBits.Editor.Panels.Rules;

/// <summary>Every number of the rules, by group, with a filter.</summary>
public sealed class RuleSettingsViewModel : ViewModelBase
{
    internal RuleSettingsViewModel(RuleWriter writer)
    {
        Groups = RuleCatalog.Create(writer);
        Shown = Groups;
        Fields = [.. Groups.SelectMany(static group => group.Fields)];
        Selected = Groups[0];
    }

    /// <summary>The groups of the game.</summary>
    public IReadOnlyList<RuleGroup> Groups { get; }

    /// <summary>Every editable number.</summary>
    public IReadOnlyList<RuleField> Fields { get; }

    /// <summary>The groups with a rule that matches the filter.</summary>
    public IReadOnlyList<RuleGroup> Shown
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Narrows the settings by name.</summary>
    public string Filter
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                foreach (var group in Groups)
                {
                    group.Filter(field.Trim());
                }

                Shown = [.. Groups.Where(static group => group.HasShown)];
            }
        }
    } = string.Empty;

    /// <summary>The group picked in the list.</summary>
    public RuleGroup? Selected
    {
        get;
        set
        {
            var old = field;
            if (value is not null && SetProperty(ref field, value))
            {
                old?.IsSelected = false;
                value.IsSelected = true;
            }
        }
    }

    internal void Load(GameRules rules)
    {
        foreach (var field in Fields)
        {
            field.Load(rules);
        }
    }
}
