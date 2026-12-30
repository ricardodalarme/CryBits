using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// The dialogue editor: nodes with localized text, conditions and choices, staged as workspace edits.
/// </summary>
/// <remarks>
/// A dialogue has no name or description in the authored schema, so its list label is the first node's
/// text. Every edit is staged as an <see cref="UpdateDefinitionEdit{T}"/> (or
/// <see cref="AddDefinitionEdit{T}"/> for a new dialogue) together with the localization edits the typed
/// text produced, so undo and save work the same as every other definition form.
/// </remarks>
public sealed partial class DialogueEditorForm : ViewModelBase
{
    private readonly ObservableCollection<DialogueNodeRow> _nodes = [];
    private IProjectSession _session;
    private ContentSnapshot? _draft;
    private LocalizationSet _localization = LocalizationSet.Empty;
    private DialogueDefinition? _baseRecord;
    private bool _loading;
    private static readonly ImmutableArray<QuestState> States = [.. Enum.GetValues<QuestState>()];

    /// <summary>Creates the dialogue form.</summary>
    public DialogueEditorForm(IProjectSession session, Func<IEditorDialogs?>? dialogs = null)
    {
        _session = session;
        _rules = new DefinitionForm(typeof(ItemDefinition), session);
        _vocabulary = session.Vocabulary;
        _session.StateChanged += OnSessionStateChanged;
        Dialogs = dialogs ?? (static () => null);
        AddNodeCommand = new RelayCommand(AddNode, () => _draft is not null);
    }

    internal Func<IEditorDialogs?> Dialogs { get; }

    /// <summary>Raised after the form staged a workspace edit.</summary>
    public event EventHandler? EditStaged;

    /// <summary>The dialogue nodes in order.</summary>
    public IReadOnlyList<DialogueNodeRow> Nodes => _nodes;

    /// <summary>The identity of the edited dialogue.</summary>
    public Guid Id { get; private set; } = Guid.Empty;

    /// <summary>Whether the dialogue does not exist in the draft yet.</summary>
    public bool IsNew { get; private set; } = true;

    /// <summary>Whether a dialogue is loaded.</summary>
    public bool HasDefinition => _baseRecord is not null || IsNew;

    /// <summary>Whether the form is staging its own edit.</summary>
    public bool IsApplying { get; private set; }

    /// <summary>Follows the session the form stages edits into, such as one read again from the folder.</summary>
    public void AttachSession(IProjectSession session)
    {
        if (!ReferenceEquals(_session, session))
        {
            DetachSession();
            _session = session;
            _rules.AttachSession(session);
            _vocabulary = session.Vocabulary;
            _session.StateChanged += OnSessionStateChanged;
            _draft = null;
            _localization = LocalizationSet.Empty;
        }

        UpdateDraftFromSession();
    }

    /// <summary>Stops following the session.</summary>
    public void DetachSession()
    {
        _session.StateChanged -= OnSessionStateChanged;
        _rules.DetachSession();
    }

    /// <summary>Loads an existing dialogue into the editable rows.</summary>
    public void LoadExisting(DialogueDefinition dialogue, ContentSnapshot draft)
    {
        _loading = true;
        try
        {
            UpdateDraft(draft);
            Id = dialogue.Id.Value;
            IsNew = false;
            _baseRecord = dialogue;
            BuildQuestChoices(dialogue);
            _nodes.Clear();
            foreach (var node in dialogue.Nodes)
            {
                _nodes.Add(CreateNodeRow(node));
            }

            RefreshNextChoices();
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(HasDefinition));
        OnPropertyChanged(nameof(QuestChoices));
        RefreshIssues();
    }

    /// <summary>Starts a new dialogue with one starting node.</summary>
    public void StartNew(ContentSnapshot draft)
    {
        _loading = true;
        try
        {
            UpdateDraft(draft);
            Id = Guid.CreateVersion7();
            IsNew = true;
            _baseRecord = null;
            BuildQuestChoices(null);
            _nodes.Clear();
            var row = new DialogueNodeRow(this) { Key = "start", ConditionQuest = ReferenceChoice.None };
            _nodes.Add(row);
            RefreshNextChoices();
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(HasDefinition));
        OnPropertyChanged(nameof(QuestChoices));
        RefreshIssues();
    }

    /// <summary>Clears the form.</summary>
    public void Clear()
    {
        _loading = true;
        try
        {
            _nodes.Clear();
            _baseRecord = null;
            Id = Guid.Empty;
            IsNew = true;
            QuestChoices = [];
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(HasDefinition));
        OnPropertyChanged(nameof(QuestChoices));
        RefreshIssues();
    }

    /// <summary>Updates the form after undo, redo, or an external edit.</summary>
    public void Sync(ContentSnapshot? draft, DialogueDefinition? draftValue, bool force)
    {
        if (IsApplying || _loading)
        {
            return;
        }

        var previousLocalization = _localization;
        UpdateDraft(draft);
        if (draftValue is null)
        {
            if (!IsNew)
            {
                Clear();
            }

            return;
        }

        if (force || !ReferenceEquals(draftValue, _baseRecord))
        {
            LoadExisting(draftValue, _draft!);
            return;
        }

        RefreshLocalizedTexts(previousLocalization);
    }

    /// <summary>The current commit error message, or empty.</summary>
    public string Status { get; private set; } = string.Empty;

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        if (IsApplying)
        {
            UpdateDraftFromSession();
        }
    }

    private void UpdateDraft(ContentSnapshot? draft)
    {
        _draft = draft;
        _localization = draft?.Localization ?? LocalizationSet.Empty;
        _rules.Sync(draft, null, sameId: true);
        ConditionColumns = ConditionList.NestedColumns.Select(_rules.GridColumn).ToArray();
        EffectColumns = EffectList.NestedColumns.Select(_rules.GridColumn).ToArray();
    }

    private void UpdateDraftFromSession()
    {
        if (_session.TryGetDraftSnapshot(out var snapshot))
        {
            UpdateDraft(snapshot);
        }
    }
}
