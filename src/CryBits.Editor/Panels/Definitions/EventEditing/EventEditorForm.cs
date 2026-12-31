using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The event editor: pages, when each runs, how it looks, and its commands.</summary>
public sealed class EventEditorForm : ViewModelBase
{
    private readonly EventDocument _document;

    /// <summary>Creates the form.</summary>
    public EventEditorForm(
        IProjectSession session,
        Func<AssetId, string?>? assetName = null,
        Func<IEditorDialogs?>? dialogs = null
    )
    {
        var choose = dialogs ?? (static () => null);
        _document = new EventDocument(session, assetName);
        // The parts follow the document in this order.
        PageBar = new EventPageBarViewModel(_document);
        PageSettings = new EventPageSettingsViewModel(_document);
        PageConditions = new EventPageConditionsViewModel(_document, choose);
        CommandList = new EventCommandListViewModel(_document);
        Command = new EventCommandViewModel(_document, choose);
        _document.Shown += (_, _) => OnPropertyChanged(string.Empty);
        _document.EditStaged += (_, e) => EditStaged?.Invoke(this, e);
    }

    /// <summary>Raised after a change was staged.</summary>
    public event EventHandler? EditStaged;

    public EventPageBarViewModel PageBar { get; }

    public EventPageSettingsViewModel PageSettings { get; }

    public EventPageConditionsViewModel PageConditions { get; }

    public EventCommandListViewModel CommandList { get; }

    public EventCommandViewModel Command { get; }

    /// <summary>The identity of the edited event.</summary>
    public Guid Id => _document.Id;

    /// <summary>Whether the event is not in the project yet.</summary>
    public bool IsNew => _document.IsNew;

    /// <summary>Whether an event is shown.</summary>
    public bool HasDefinition => Definition is not null;

    /// <summary>The event as the form has it.</summary>
    public EventDefinition? Definition => _document.Definition;

    /// <summary>Follows the session the form stages edits into, such as one read again from the folder.</summary>
    public void AttachSession(IProjectSession session)
    {
        _document.AttachSession(session);
        CommandList.RefreshKinds();
        _document.ReadSession();
    }

    /// <summary>Stops following the session.</summary>
    public void DetachSession() => _document.Rules.DetachSession();

    public void Load(EventDefinition definition, ContentSnapshot draft) => _document.Load(definition, draft);

    public void StartNew(ContentSnapshot draft) => _document.StartNew(draft);

    public bool Commit() => _document.Commit();

    public void Clear() => _document.Clear();

    public void Sync(ContentSnapshot? draft, EventDefinition? definition) => _document.Sync(draft, definition);

    /// <summary>Selects the page and the command line a validation path leads through.</summary>
    internal void Reveal(ValidationPath path)
    {
        if (path.Steps is not [{ Name: "pages", Index: { } page }, ..])
        {
            return;
        }

        PageBar.PageIndex = page;
        if (_document.Page is not { } current || PageBar.PageIndex != page)
        {
            return;
        }

        var block = ImmutableArray<EventBlockStep>.Empty;
        EventLine? place = null;
        var steps = path.Steps;
        // commands[j], then into then[k], else[k] or choices[c].commands[k].
        for (var at = 1; at < steps.Length && steps[at] is { Name: "commands" or "then" or "else", Index: { } index }; )
        {
            place = new EventLine(block, index, 0, new EndCommand());
            at++;
            if (at >= steps.Length)
            {
                break;
            }

            if (steps[at] is { Name: "then" or "else" } side)
            {
                block = block.Add(new EventBlockStep(index, side.Name == "then" ? 0 : 1));
            }
            else if (steps[at] is { Name: "choices", Index: { } choice })
            {
                block = block.Add(new EventBlockStep(index, choice));
                place = new EventLine(block, -1, 0, new EndCommand());
                at++;
                if (at >= steps.Length || steps[at].Name != "commands")
                {
                    break;
                }
            }
        }

        if (place is null)
        {
            return;
        }

        var lines = EventCommandTree.Lines(current.Commands);
        for (var line = 0; line < lines.Length; line++)
        {
            if (lines[line].SamePlace(place))
            {
                CommandList.LineIndex = line;
            }
        }
    }
}
