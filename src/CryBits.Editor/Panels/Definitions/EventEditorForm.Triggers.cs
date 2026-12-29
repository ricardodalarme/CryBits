using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Definitions;

// What a page that needs no place on a map waits for.
public sealed partial class EventEditorForm
{
    private ImmutableArray<string> _about = [];

    /// <summary>Whether the trigger can be about one thing in particular.</summary>
    public bool HasAbout =>
        Page
            is {
                Trigger: EventTrigger.Kill
                    or EventTrigger.Equipment
                    or EventTrigger.ItemGained
                    or EventTrigger.QuestFinished
                    or EventTrigger.VariableChanged
            };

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

    /// <summary>Whether the page is a chat command.</summary>
    public bool IsCommand => Page?.Trigger == EventTrigger.ChatCommand;

    /// <summary>What a player types after <c>/</c>.</summary>
    public string CommandName
    {
        get => IsCommand ? Page!.About : string.Empty;
        set
        {
            if (IsCommand && value is not null)
            {
                var name = value.Trim().TrimStart('/').ToLowerInvariant();
                if (name != Page!.About)
                {
                    ChangePage(page => page with { About = name });
                }
            }
        }
    }

    /// <summary>What <c>/help</c> says about the command; empty keeps it off the list.</summary>
    public string CommandHelp
    {
        get => Page is { Help.IsEmpty: false } page ? Read(page.Help) : string.Empty;
        set
        {
            if (
                _loading
                || !IsCommand
                || Definition is null
                || Page is not { } page
                || value is null
                || value == CommandHelp
            )
            {
                return;
            }

            var edits = new List<WorkspaceEdit>();
            var key = string.IsNullOrWhiteSpace(value) ? default : Write(page.Help, value, "help", edits);
            Stage(Definition with { Pages = Definition.Pages.SetItem(_page, page with { Help = key }) }, edits);
        }
    }

    /// <summary>The names of what is typed after the command, parted by spaces.</summary>
    public string CommandValues
    {
        get => IsCommand ? string.Join(' ', Page!.Values) : string.Empty;
        set
        {
            if (IsCommand && value is not null && value != CommandValues)
            {
                var names = value.ToLowerInvariant().Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
                ChangePage(page => page with { Values = [.. names] });
            }
        }
    }

    /// <summary>Seconds a player waits before using the command again.</summary>
    public decimal Cooldown
    {
        get => Page?.CooldownSeconds ?? 0;
        set
        {
            if (IsCommand && value != Cooldown)
            {
                ChangePage(page =>
                    page with
                    {
                        CooldownSeconds = (int)Math.Clamp(value, 0, EventDefinition.MaxCooldownSeconds),
                    }
                );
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
        trigger == EventTrigger.ChatCommand ? "command"
        : trigger == EventTrigger.VariableChanged && AboutOf(trigger) is [var first, ..] ? first.About
        : string.Empty;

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
            EventTrigger.Equipment or EventTrigger.ItemGained => definitions.Items.Items.Select(one =>
                (one.Id.Value.ToString("D"), Read(one.Name))
            ),
            EventTrigger.QuestFinished => definitions.Quests.Items.Select(one =>
                (one.Id.Value.ToString("D"), Read(one.Name))
            ),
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
