using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>
/// The event being edited and what is selected in it. Every change is staged at once as one undo step;
/// showing an event stages nothing.
/// </summary>
public sealed class EventDocument
{
    public EventDocument(IProjectSession session, Func<AssetId, string?>? assetName)
    {
        Session = session;
        Catalogs = new EventCatalogs(assetName);
        Rules = new EventRuleValues(session);
    }

    /// <summary>Raised after a change was staged.</summary>
    public event EventHandler? EditStaged;

    /// <summary>Raised when the event shown, or anything in it, changed.</summary>
    public event EventHandler? Shown;

    /// <summary>Raised when another line was selected.</summary>
    public event EventHandler? LineSelected;

    public IProjectSession Session { get; private set; }

    public ContentVocabulary Vocabulary => Session.Vocabulary;

    public ContentSnapshot? Draft { get; private set; }

    public EventCatalogs Catalogs { get; }

    internal EventRuleValues Rules { get; }

    /// <summary>Whether the views are being filled, so what they write back is ignored.</summary>
    public bool Loading { get; private set; }

    public int PageIndex { get; private set; }

    public int LineIndex { get; private set; } = -1;

    public ImmutableArray<EventLine> Lines { get; private set; } = [];

    public EventPage? Page => Definition?.Pages[PageIndex];

    public EventLine? Line => (uint)LineIndex < (uint)Lines.Length ? Lines[LineIndex] : null;

    public EventChoice? Choice =>
        Line is { IsHeader: true, Command: ChoicesCommand question } line
            ? question.Choices[line.Block[^1].Branch]
            : null;

    /// <summary>The identity of the edited event.</summary>
    public Guid Id => Definition?.Id.Value ?? Guid.Empty;

    /// <summary>Whether the event is not in the project yet.</summary>
    public bool IsNew { get; private set; }

    /// <summary>The event as the form has it.</summary>
    public EventDefinition? Definition { get; private set; }

    public void AttachSession(IProjectSession session)
    {
        Session = session;
        Rules.AttachSession(session);
    }

    /// <summary>Takes the draft the session has now, if it can give one.</summary>
    public void ReadSession()
    {
        if (Session.TryGetDraftSnapshot(out var snapshot))
        {
            UpdateDraft(snapshot);
        }
        else
        {
            Draft = null;
        }
    }

    public void SelectPage(int page)
    {
        PageIndex = page;
        LineIndex = -1;
    }

    public void SelectLine(int line)
    {
        LineIndex = line;
        Loading = true;
        try
        {
            LineSelected?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            Loading = false;
        }
    }

    /// <summary>Shows an event of the project.</summary>
    public void Load(EventDefinition definition, ContentSnapshot draft)
    {
        UpdateDraft(draft);
        if (Definition?.Id != definition.Id)
        {
            PageIndex = 0;
            LineIndex = -1;
        }

        Definition = definition;
        IsNew = false;
        Show();
    }

    /// <summary>Starts an event with one empty page. It joins the project with its first change.</summary>
    public void StartNew(ContentSnapshot draft)
    {
        UpdateDraft(draft);
        Definition = new EventDefinition
        {
            Id = new ContentId<EventDefinition>(Guid.CreateVersion7()),
            Name = LocalizationKey.Empty,
            Pages = [new EventPage()],
        };
        IsNew = true;
        PageIndex = 0;
        LineIndex = -1;
        Show();
    }

    /// <summary>Stages a new event that was not changed yet.</summary>
    public bool Commit()
    {
        if (!IsNew || Definition is null)
        {
            return false;
        }

        var edits = new List<WorkspaceEdit>();
        var named = Definition.Name.IsEmpty
            ? Definition with
            {
                Name = Write(Definition.Name, "New event", "name", edits),
            }
            : Definition;
        return Stage(named, edits);
    }

    /// <summary>Shows nothing.</summary>
    public void Clear()
    {
        Definition = null;
        IsNew = false;
        LineIndex = -1;
        Show();
    }

    /// <summary>Follows undo, redo and changes made elsewhere.</summary>
    public void Sync(ContentSnapshot? draft, EventDefinition? definition)
    {
        if (Loading)
        {
            return;
        }

        UpdateDraft(draft);
        if (definition is not null)
        {
            Load(definition, draft!);
        }
        else if (!IsNew && Definition is not null)
        {
            Clear();
        }
    }

    private void UpdateDraft(ContentSnapshot? draft)
    {
        Draft = draft;
        Rules.Sync(draft);
        Catalogs.Read(draft, Read);
    }

    public void Show()
    {
        Loading = true;
        try
        {
            if (Definition is not null)
            {
                PageIndex = Math.Clamp(PageIndex, 0, Definition.Pages.Length - 1);
            }

            Catalogs.ReadShared(Draft, Definition?.Id, Read);
            Lines = Page is { } page ? EventCommandTree.Lines(page.Commands) : [];
            LineIndex = Math.Min(LineIndex, Lines.Length - 1);
            Shown?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            Loading = false;
        }
    }

    internal bool Stage(EventDefinition next, List<WorkspaceEdit> edits)
    {
        if (Definition is null || (!IsNew && edits.Count == 0 && ContentEquality.AreEqual(Definition, next)))
        {
            return false;
        }

        if (next.Name.IsEmpty)
        {
            next = next with { Name = Write(next.Name, "New event", "name", edits) };
        }

        edits.Add(
            IsNew
                ? new AddDefinitionEdit<EventDefinition>(next)
                : new UpdateDefinitionEdit<EventDefinition>(next.Id, next)
        );

        var previous = Definition;
        var wasNew = IsNew;
        Definition = next;
        IsNew = false;
        Loading = true;
        try
        {
            Session.ApplyAll([.. edits]);
            if (Session.TryGetDraftSnapshot(out var snapshot))
            {
                UpdateDraft(snapshot);
            }
        }
        catch (ArgumentException)
        {
            Definition = previous;
            IsNew = wasNew;
            return false;
        }
        finally
        {
            Loading = false;
        }

        Show();
        EditStaged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public string Read(LocalizationKey key) => Draft is null ? key.Value : GameText.Read(Draft.Localization, key);

    // A key used in two places of this event gets its own, or editing one line would change both.
    internal LocalizationKey Write(LocalizationKey current, string value, string suffix, List<WorkspaceEdit> edits)
    {
        var text = Draft?.Localization ?? LocalizationSet.Empty;
        if (!current.IsEmpty && Definition is not null && Uses(current) > 1)
        {
            current = default;
        }

        var (key, edit) = GameText.Write(text, current, value, "event", suffix);
        if (current.IsEmpty)
        {
            // Two lines added in one step must not land on the same new key.
            var taken = edits.OfType<SetLocalizationEdit>().Select(static e => e.Key).ToHashSet();
            var stem = key.Value[..^(suffix.Length + 1)];
            for (var number = 2; taken.Contains(key); number++)
            {
                key = new LocalizationKey(FormattableString.Invariant($"{stem}-{number}.{suffix}"));
                edit = new SetLocalizationEdit(text.FallbackLocale, key, value.Trim());
            }
        }

        if (edit is not null)
        {
            edits.Add(edit);
        }

        return key;
    }

    private int Uses(LocalizationKey key) =>
        Definition!.Pages.Sum(page =>
            EventCommandTree
                .Lines(page.Commands)
                .Sum(line =>
                    line switch
                    {
                        { IsHeader: true, Command: ChoicesCommand question } => question
                            .Choices[line.Block[^1].Branch]
                            .Text == key
                            ? 1
                            : 0,
                        { IsHeader: true } => 0,
                        { Command: SayCommand say } => say.Text == key ? 1 : 0,
                        { Command: NoticeCommand notice } => notice.Text == key ? 1 : 0,
                        { Command: TitleCommand title } => title.Title == key ? 1 : 0,
                        { Command: ChoicesCommand question } => question.Text == key ? 1 : 0,
                        _ => 0,
                    }
                )
        );

    // Stages a page's new commands and leaves the given place selected.
    internal void Commands(
        ImmutableArray<EventCommand> commands,
        ImmutableArray<EventBlockStep> block,
        int index,
        List<WorkspaceEdit> edits
    )
    {
        if (Definition is null || Page is not { } page)
        {
            return;
        }

        var lines = EventCommandTree.Lines(commands);
        var place = new EventLine(block, index, 0, new EndCommand());
        LineIndex = -1;
        for (var at = 0; at < lines.Length; at++)
        {
            if (lines[at].SamePlace(place))
            {
                LineIndex = at;
            }
        }

        if (
            !Stage(
                Definition with
                {
                    Pages = Definition.Pages.SetItem(PageIndex, page with { Commands = commands }),
                },
                edits
            )
        )
        {
            Show();
        }
    }

    internal void Replace(
        ImmutableArray<EventBlockStep> block,
        int index,
        EventCommand command,
        List<WorkspaceEdit> edits
    )
    {
        if (Page is not { } page)
        {
            return;
        }

        var commands = EventCommandTree.Change(page.Commands, block, list => list.SetItem(index, command));
        var selected = Line!;
        Commands(commands, selected.Block, selected.Index, edits);
    }
}
