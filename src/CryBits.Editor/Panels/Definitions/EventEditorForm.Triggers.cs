using CryBits.Content.Definitions;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions;

// What a page that needs no place on a map waits for.
public sealed partial class EventEditorForm
{
    private ImmutableArray<string> _about = [];

    /// <summary>Whether the trigger can be about one thing in particular.</summary>
    public bool HasAbout => Page is { Trigger: EventTrigger.Kill or EventTrigger.Equipment or EventTrigger.ItemGained
        or EventTrigger.QuestFinished or EventTrigger.VariableChanged };

    /// <summary>What the trigger can be about: any, or one character, item, quest or variable.</summary>
    public IReadOnlyList<string> AboutChoices { get; private set; } = [];

    /// <summary>What the page waits for.</summary>
    public int AboutIndex
    {
        get => Page is { } page ? _about.IndexOf(page.About) : -1;
        set
        {
            if (HasAbout && (uint)value < (uint)_about.Length && value != AboutIndex)
            {
                ChangePage(page => page with { About = _about[value] });
            }
        }
    }

    private void ReadAboutChoices()
    {
        var choices = AboutOf(Page?.Trigger ?? EventTrigger.Talk);
        _about = [.. choices.Select(static choice => choice.About)];
        AboutChoices = [.. choices.Select(static choice => choice.Name)];
    }

    private string FirstAbout(EventTrigger trigger) =>
        trigger == EventTrigger.VariableChanged && AboutOf(trigger) is [var first, ..] ? first.About : string.Empty;

    private List<(string About, string Name)> AboutOf(EventTrigger trigger)
    {
        var definitions = _draft?.Definitions;
        if (definitions is null)
        {
            return [];
        }

        var found = trigger switch
        {
            EventTrigger.Kill => definitions.Npcs.Items.Select(one => (one.Id.Value.ToString("D"), Read(one.Name))),
            EventTrigger.Equipment or EventTrigger.ItemGained =>
                definitions.Items.Items.Select(one => (one.Id.Value.ToString("D"), Read(one.Name))),
            EventTrigger.QuestFinished => definitions.Quests.Items.Select(one => (one.Id.Value.ToString("D"), Read(one.Name))),
            EventTrigger.VariableChanged => definitions.Variables.Items.Select(static one => (one.Key, one.Key)),
            _ => [],
        };

        var sorted = found.OrderBy(static one => one.Item2, StringComparer.OrdinalIgnoreCase).ToList();
        if (trigger != EventTrigger.VariableChanged)
        {
            sorted.Insert(0, (string.Empty, "Any"));
        }

        return sorted;
    }
}
