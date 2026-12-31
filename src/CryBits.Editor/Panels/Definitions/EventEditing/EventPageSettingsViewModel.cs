using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>What starts the page, what it waits for and how it looks.</summary>
public sealed class EventPageSettingsViewModel : EventPartViewModel
{
    private static readonly string[] TriggerNames =
    [
        "Talk key",
        "Stepping on it",
        "Stepping off it",
        "Arriving at the map",
        "First login",
        "Every login",
        "Level up",
        "Death",
        "Respawn",
        "Defeating a character",
        "Changing equipment",
        "Gaining an item",
        "Finishing a quest",
        "A variable changing",
        "A chat command",
    ];

    internal EventPageSettingsViewModel(EventDocument document)
        : base(document) { }

    /// <summary>What starts a page.</summary>
    public IReadOnlyList<string> Triggers => TriggerNames;

    /// <summary>Where the picture is drawn.</summary>
    public IReadOnlyList<string> Layers { get; } = ["Same as characters", "Below characters", "Above characters"];

    /// <summary>What starts the page.</summary>
    public int TriggerIndex
    {
        get => (int)(Page?.Trigger ?? EventTrigger.Talk);
        set =>
            ChangePage(page =>
                (uint)value < (uint)Triggers.Count && value != (int)page.Trigger
                    ? page with
                    {
                        Trigger = (EventTrigger)value,
                        About = FirstAbout((EventTrigger)value),
                        Help = default,
                        Values = [],
                        CooldownSeconds = 0,
                    }
                    : page
            );
    }

    /// <summary>Whether nobody can walk through.</summary>
    public bool Blocks
    {
        get => Page?.Blocks ?? false;
        set => ChangePage(page => page with { Blocks = value });
    }

    /// <summary>Whether the player stands still while the page runs.</summary>
    public bool HoldsPlayer
    {
        get => Page?.HoldsPlayer ?? false;
        set => ChangePage(page => page with { HoldsPlayer = value });
    }

    /// <summary>Where the picture is drawn.</summary>
    public int LayerIndex
    {
        get => (int)(Page?.Layer ?? EventLayer.Same);
        set => ChangePage(page => (uint)value < (uint)Layers.Count ? page with { Layer = (EventLayer)value } : page);
    }

    /// <summary>The picture of the page.</summary>
    public int PictureIndex
    {
        get => Page is { } page ? Catalogs.Pictures.IndexOf(page.Picture) + 1 : 0;
        set
        {
            if (value >= 0 && value <= Catalogs.Pictures.Length)
            {
                ChangePage(page => page with { Picture = value == 0 ? AssetId.Empty : Catalogs.Pictures[value - 1] });
            }
        }
    }

    private void ChangePage(Func<EventPage, EventPage> change)
    {
        if (!Document.Loading && Definition is not null && Page is { } page)
        {
            Stage(Definition with { Pages = Definition.Pages.SetItem(Document.PageIndex, change(page)) }, []);
        }
    }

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
                Document.Loading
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
            Stage(
                Definition with
                {
                    Pages = Definition.Pages.SetItem(Document.PageIndex, page with { Help = key }),
                },
                edits
            );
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
        var definitions = Document.Draft?.Definitions;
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

    public IReadOnlyList<string> PictureChoices => Catalogs.PictureChoices;

    /// <summary>What a trigger is called, or nothing for one the list does not have.</summary>
    internal static string TriggerName(int trigger) =>
        (uint)trigger < (uint)TriggerNames.Length ? TriggerNames[trigger] : string.Empty;

    protected override void OnShown()
    {
        ReadAboutChoices();
        base.OnShown();
    }
}
