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
        Page = [Selected];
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

    /// <summary>The groups on screen: the picked one, or every match while a filter is typed.</summary>
    public IReadOnlyList<RuleGroup> Page
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>Whether the damage formula and its tools belong on screen.</summary>
    public bool ShowsCombat => Shows(RuleCatalog.Combat);

    /// <summary>Whether the experience curve belongs on screen.</summary>
    public bool ShowsLevels => Shows(RuleCatalog.Levels);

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
                ShowPage();
                // The list drops its selection when the picked group is filtered out.
                OnPropertyChanged(nameof(Selected));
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
                ShowPage();
            }
        }
    }

    private bool Shows(string group) => string.IsNullOrWhiteSpace(Filter) && Selected?.Name == group;

    private void ShowPage()
    {
        if (Selected is null)
        {
            return;
        }

        Page = string.IsNullOrWhiteSpace(Filter) ? [Selected] : Shown;
        OnPropertyChanged(nameof(ShowsCombat));
        OnPropertyChanged(nameof(ShowsLevels));
    }

    internal void Load(GameRules rules)
    {
        foreach (var field in Fields)
        {
            field.Load(rules);
        }
    }
}
