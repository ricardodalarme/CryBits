using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    /// <summary>What starts a page.</summary>
    public IReadOnlyList<string> Triggers { get; } =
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

    /// <summary>Where the picture is drawn.</summary>
    public IReadOnlyList<string> Layers { get; } = ["Same as characters", "Below characters", "Above characters"];

    /// <summary>The page titles; the last page whose conditions hold is the one that runs.</summary>
    public IReadOnlyList<string> Pages =>
        Definition is null
            ? []
            : [.. Definition.Pages.Select(static (_, index) => FormattableString.Invariant($"Page {index + 1}"))];

    /// <summary>The page being edited.</summary>
    public int PageIndex
    {
        get => Definition is null ? -1 : _page;
        set
        {
            if (Definition is not null && !_loading && value != _page && (uint)value < (uint)Definition.Pages.Length)
            {
                _page = value;
                _line = -1;
                Show();
            }
        }
    }

    private EventPage? Page => Definition?.Pages[_page];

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
        get => Page is { } page ? _pictures.IndexOf(page.Picture) + 1 : 0;
        set
        {
            if (value >= 0 && value <= _pictures.Length)
            {
                ChangePage(page => page with { Picture = value == 0 ? AssetId.Empty : _pictures[value - 1] });
            }
        }
    }

    /// <summary>When the page applies.</summary>
    public PropertyGridListValue PageConditions
    {
        get => ConditionValue(Page is { } page ? page.Conditions : []);
        set => ChangePage(page => page with { Conditions = ConditionsOf(value) });
    }

    private void ChangePage(Func<EventPage, EventPage> change)
    {
        if (!_loading && Definition is not null && Page is { } page)
        {
            Stage(Definition with { Pages = Definition.Pages.SetItem(_page, change(page)) }, []);
        }
    }

    private void ChangePages(
        Func<ImmutableArray<EventPage>, ImmutableArray<EventPage>> change,
        Func<ImmutableArray<EventPage>, int> select
    )
    {
        if (Definition is null)
        {
            return;
        }

        var pages = change(Definition.Pages);
        if (pages.Length is 0 or > EventDefinition.MaxPages)
        {
            return;
        }

        _page = select(pages);
        _line = -1;
        Stage(Definition with { Pages = pages }, []);
    }

    private void MovePage(int by)
    {
        var target = _page + by;
        if (Definition is not null && (uint)target < (uint)Definition.Pages.Length)
        {
            ChangePages(pages => pages.SetItem(_page, pages[target]).SetItem(target, pages[_page]), _ => target);
        }
    }
}
