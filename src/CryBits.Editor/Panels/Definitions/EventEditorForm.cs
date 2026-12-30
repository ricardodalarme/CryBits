using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Fields;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// The event editor: pages, when each runs, how it looks, and its commands as an indented list. Every
/// change is staged at once as one undo step; showing an event stages nothing.
/// </summary>
public sealed partial class EventEditorForm : ViewModelBase
{
    /// <summary>Creates the form.</summary>
    public EventEditorForm(
        IProjectSession session,
        Func<AssetId, string?>? assetName = null,
        Func<IEditorDialogs?>? dialogs = null
    )
    {
        _session = session;
        _rules = new DefinitionForm(typeof(ItemDefinition), session);
        _vocabulary = session.Vocabulary;
        _assetName = assetName;
        AddPageCommand = new RelayCommand(() =>
            ChangePages(pages => pages.Add(new EventPage()), pages => pages.Length - 1)
        );
        CopyPageCommand = new RelayCommand(() =>
            ChangePages(pages => pages.Insert(_page + 1, pages[_page]), _ => _page + 1)
        );
        RemovePageCommand = new RelayCommand(
            () => ChangePages(pages => pages.RemoveAt(_page), pages => Math.Min(_page, pages.Length - 1)),
            () => Definition is { Pages.Length: > 1 }
        );
        MovePageUpCommand = new RelayCommand(() => MovePage(-1));
        MovePageDownCommand = new RelayCommand(() => MovePage(1));
        AddLineCommand = new RelayCommand(AddLine);
        RemoveLineCommand = new RelayCommand(RemoveLine);
        MoveLineUpCommand = new RelayCommand(() => MoveLine(-1));
        MoveLineDownCommand = new RelayCommand(() => MoveLine(1));
        AddChoiceCommand = new RelayCommand(AddChoice);
        BuildAddCommandMenu();
        var choose = dialogs ?? (static () => null);
        PageConditionsField = RuleListField.Create(
            "Page condition",
            () => ConditionColumns,
            () => PageConditions,
            v => PageConditions = v,
            choose
        );
        ConditionsField = RuleListField.Create(
            "Condition",
            () => ConditionColumns,
            () => Conditions,
            v => Conditions = v,
            choose
        );
        EffectsField = RuleListField.Create("Effect", () => EffectColumns, () => Effects, v => Effects = v, choose);
    }

    /// <summary>Raised after a change was staged.</summary>
    public event EventHandler? EditStaged;

    /// <summary>The identity of the edited event.</summary>
    public Guid Id => Definition?.Id.Value ?? Guid.Empty;

    /// <summary>Whether the event is not in the project yet.</summary>
    public bool IsNew { get; private set; }

    /// <summary>Whether an event is shown.</summary>
    public bool HasDefinition => Definition is not null;

    /// <summary>The event as the form has it.</summary>
    public EventDefinition? Definition { get; private set; }

    /// <summary>The name a maker sees.</summary>
    public string Name
    {
        get => Definition is null ? string.Empty : Read(Definition.Name);
        set
        {
            if (Definition is null || _loading || string.IsNullOrWhiteSpace(value) || value == Name)
            {
                return;
            }

            var edits = new List<WorkspaceEdit>();
            Stage(Definition with { Name = Write(Definition.Name, value, "name", edits) }, edits);
        }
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

    /// <summary>Adds a command after the selected line, or into the selected block.</summary>
    public RelayCommand AddLineCommand { get; }

    /// <summary>Removes the selected command or answer.</summary>
    public RelayCommand RemoveLineCommand { get; }

    /// <summary>Moves the selected command up in its block.</summary>
    public RelayCommand MoveLineUpCommand { get; }

    /// <summary>Moves the selected command down in its block.</summary>
    public RelayCommand MoveLineDownCommand { get; }

    /// <summary>Adds an answer to the selected question.</summary>
    public RelayCommand AddChoiceCommand { get; }

    /// <summary>Follows the session the form stages edits into, such as one read again from the folder.</summary>
    public void AttachSession(IProjectSession session)
    {
        _session = session;
        _rules.AttachSession(session);
        _vocabulary = session.Vocabulary;
        RefreshCommandKinds();
        if (session.TryGetDraftSnapshot(out var snapshot))
        {
            UpdateDraft(snapshot);
        }
        else
        {
            _draft = null;
        }
    }

    /// <summary>Stops following the session.</summary>
    public void DetachSession() => _rules.DetachSession();

    /// <summary>Shows an event of the project.</summary>
    public void Load(EventDefinition definition, ContentSnapshot draft)
    {
        UpdateDraft(draft);
        if (Definition?.Id != definition.Id)
        {
            _page = 0;
            _line = -1;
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
        _page = 0;
        _line = -1;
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
        _line = -1;
        Show();
    }

    /// <summary>Follows undo, redo and changes made elsewhere.</summary>
    public void Sync(ContentSnapshot? draft, EventDefinition? definition)
    {
        if (_loading)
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
}
