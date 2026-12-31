using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The name of the event and its pages.</summary>
public sealed class EventPageBarViewModel : EventPartViewModel
{
    internal EventPageBarViewModel(EventDocument document)
        : base(document)
    {
        AddPageCommand = new RelayCommand(() =>
            ChangePages(pages => pages.Add(new EventPage()), pages => pages.Length - 1)
        );
        CopyPageCommand = new RelayCommand(() =>
            ChangePages(pages => pages.Insert(PageIndex + 1, pages[PageIndex]), _ => PageIndex + 1)
        );
        RemovePageCommand = new RelayCommand(
            () => ChangePages(pages => pages.RemoveAt(PageIndex), pages => Math.Min(PageIndex, pages.Length - 1)),
            () => Definition is { Pages.Length: > 1 }
        );
        MovePageUpCommand = new RelayCommand(() => MovePage(-1));
        MovePageDownCommand = new RelayCommand(() => MovePage(1));
    }

    /// <summary>Adds a page after the others.</summary>
    public RelayCommand AddPageCommand { get; }

    /// <summary>Copies the page being edited.</summary>
    public RelayCommand CopyPageCommand { get; }

    /// <summary>Removes the page being edited.</summary>
    public RelayCommand RemovePageCommand { get; }

    /// <summary>Moves the page earlier.</summary>
    public RelayCommand MovePageUpCommand { get; }

    /// <summary>Moves the page later, where it wins over the ones before.</summary>
    public RelayCommand MovePageDownCommand { get; }

    /// <summary>The name a maker sees.</summary>
    public string Name
    {
        get => Definition is null ? string.Empty : Read(Definition.Name);
        set
        {
            if (Definition is null || Document.Loading || string.IsNullOrWhiteSpace(value) || value == Name)
            {
                return;
            }

            var edits = new List<WorkspaceEdit>();
            Stage(Definition with { Name = Write(Definition.Name, value, "name", edits) }, edits);
        }
    }

    /// <summary>The page titles; the last page whose conditions hold is the one that runs.</summary>
    public IReadOnlyList<string> Pages =>
        Definition is null
            ? []
            : [.. Definition.Pages.Select(static (_, index) => FormattableString.Invariant($"Page {index + 1}"))];

    /// <summary>The page being edited.</summary>
    public int PageIndex
    {
        get => Definition is null ? -1 : Document.PageIndex;
        set
        {
            if (
                Definition is not null
                && !Document.Loading
                && value != Document.PageIndex
                && (uint)value < (uint)Definition.Pages.Length
            )
            {
                Document.SelectPage(value);
                Document.Show();
            }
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

        Document.SelectPage(select(pages));
        Stage(Definition with { Pages = pages }, []);
    }

    private void MovePage(int by)
    {
        var target = Document.PageIndex + by;
        if (Definition is not null && (uint)target < (uint)Definition.Pages.Length)
        {
            ChangePages(
                pages => pages.SetItem(Document.PageIndex, pages[target]).SetItem(target, pages[Document.PageIndex]),
                _ => target
            );
        }
    }

    protected override void OnShown()
    {
        base.OnShown();
        RemovePageCommand.RaiseCanExecuteChanged();
    }
}
