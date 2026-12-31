using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>One part of the event editor, bound to its own view.</summary>
public abstract class EventPartViewModel : ViewModelBase
{
    protected EventPartViewModel(EventDocument document)
    {
        Document = document;
        document.Shown += (_, _) => OnShown();
    }

    /// <summary>The event being edited.</summary>
    protected EventDocument Document { get; }

    protected EventCatalogs Catalogs => Document.Catalogs;

    protected EventDefinition? Definition => Document.Definition;

    protected EventPage? Page => Document.Page;

    protected EventLine? Line => Document.Line;

    protected EventChoice? Choice => Document.Choice;

    /// <summary>Whether an event is shown.</summary>
    public bool HasDefinition => Document.Definition is not null;

    protected string Read(LocalizationKey key) => Document.Read(key);

    private protected LocalizationKey Write(
        LocalizationKey current,
        string value,
        string suffix,
        List<WorkspaceEdit> edits
    ) => Document.Write(current, value, suffix, edits);

    private protected bool Stage(EventDefinition next, List<WorkspaceEdit> edits) => Document.Stage(next, edits);

    private protected void Replace(
        ImmutableArray<EventBlockStep> block,
        int index,
        EventCommand command,
        List<WorkspaceEdit> edits
    ) => Document.Replace(block, index, command, edits);

    /// <summary>Follows a change of the event.</summary>
    protected virtual void OnShown() => OnPropertyChanged(string.Empty);
}
