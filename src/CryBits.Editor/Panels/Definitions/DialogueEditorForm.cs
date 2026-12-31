using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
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
public sealed class DialogueEditorForm : ViewModelBase
{
    private readonly ObservableCollection<DialogueNodeRow> _nodes = [];
    private IProjectSession _session;
    private ContentSnapshot? _draft;
    private LocalizationSet _localization = LocalizationSet.Empty;
    private DialogueDefinition? _baseRecord;
    private bool _loading;
    private readonly DialogueRules _rules;
    private static readonly ImmutableArray<QuestState> States = [.. Enum.GetValues<QuestState>()];

    /// <summary>Creates the dialogue form.</summary>
    public DialogueEditorForm(IProjectSession session, Func<IEditorDialogs?>? dialogs = null)
    {
        _session = session;
        _rules = new DialogueRules(session);
        _session.StateChanged += OnSessionStateChanged;
        Dialogs = dialogs ?? (static () => null);
        Edits = new DialogueNodeEdits(this, _nodes);
        AddNodeCommand = new RelayCommand(() => Edits.AddNode(null), () => HasDraft);
    }

    internal Func<IEditorDialogs?> Dialogs { get; }

    /// <summary>Raised after the form staged a workspace edit.</summary>
    /// <summary>Adds and removes nodes and choices.</summary>
    internal DialogueNodeEdits Edits { get; }

    // Rows write back while they are being filled; that is not an edit.
    internal bool AcceptsEdits => !_loading;

    internal bool HasDraft => _draft is not null;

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
                _nodes.Add(DialogueRows.Create(this, _rules, _localization, node));
            }

            DialogueNextChoices.Refresh(_nodes);
        }
        finally
        {
            _loading = false;
        }

        RaiseShown();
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
            DialogueNextChoices.Refresh(_nodes);
        }
        finally
        {
            _loading = false;
        }

        RaiseShown();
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

        RaiseShown();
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
        _rules.Sync(draft);
    }

    private void UpdateDraftFromSession()
    {
        if (_session.TryGetDraftSnapshot(out var snapshot))
        {
            UpdateDraft(snapshot);
        }
    }

    /// <summary>The quest choices offered by condition and quest fields.</summary>
    public IReadOnlyList<ReferenceChoice> QuestChoices { get; private set; } = [];

    /// <summary>The quest states offered by a condition.</summary>
    public IReadOnlyList<QuestState> QuestStates => States;

    /// <summary>Raised when the form's diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>The form warnings and errors.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues { get; private set; } = [];

    /// <summary>The columns of a condition row.</summary>
    public IReadOnlyList<FormColumn> ConditionColumns => _rules.ConditionColumns;

    /// <summary>The columns of an effect row.</summary>
    public IReadOnlyList<FormColumn> EffectColumns => _rules.EffectColumns;

    /// <summary>Adds a node. The new node is committed immediately.</summary>
    public RelayCommand AddNodeCommand { get; }

    internal ReferenceChoice QuestChoiceFor(ContentId<QuestDefinition>? quest)
    {
        if (quest is not { } id)
        {
            return ReferenceChoice.None;
        }

        var key = id.Value.ToString("D");
        return QuestChoices.FirstOrDefault(choice => string.Equals(choice.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? ReferenceChoice.None;
    }

    /// <summary>Stages the row edits as a definition edit plus localization edits.</summary>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Commit()
    {
        if (_loading || IsApplying || _draft is null)
        {
            return false;
        }

        var edits = new List<WorkspaceEdit>();
        LocalizationKey Write(LocalizationKey? current, string text, string suffix) =>
            WriteText(current, text, suffix, edits);

        var nodes = _nodes.Select(node => node.Build(_rules, Write)).ToImmutableArray();

        var next = new DialogueDefinition
        {
            Id = new ContentId<DialogueDefinition>(Id),
            Name = LocalizationKey.Empty,
            Nodes = nodes,
        };

        if (_baseRecord is not null && ContentEquality.AreEqual(_baseRecord, next) && edits.Count == 0)
        {
            RefreshIssues();
            return false;
        }

        WorkspaceEdit definitionEdit = IsNew
            ? new AddDefinitionEdit<DialogueDefinition>(next)
            : new UpdateDefinitionEdit<DialogueDefinition>(new ContentId<DialogueDefinition>(Id), next);
        edits.Add(definitionEdit);

        IsApplying = true;
        try
        {
            _session.ApplyAll(edits);
            _baseRecord = next;
            IsNew = false;
            UpdateDraftFromSession();
            foreach (var (row, node) in _nodes.Zip(next.Nodes))
            {
                row.KeepKeys(node);
            }

            OnPropertyChanged(nameof(IsNew));
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
        finally
        {
            IsApplying = false;
        }

        DialogueNextChoices.Refresh(_nodes);
        RefreshIssues();
        EditStaged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void RefreshLocalizedTexts(LocalizationSet previous)
    {
        foreach (var node in _nodes)
        {
            node.RefreshTexts(previous, _localization);
        }

        BuildQuestChoices(_baseRecord);
        OnPropertyChanged(nameof(QuestChoices));
    }

    /// <summary>Refreshes the quest picker choices and node target choices without discarding edits.</summary>
    public void RefreshChoices()
    {
        if (_draft is not null)
        {
            BuildQuestChoices(_baseRecord);
            OnPropertyChanged(nameof(QuestChoices));
            foreach (var node in _nodes)
            {
                node.NotifyQuestChoices();
                foreach (var choice in node.Choices)
                {
                    choice.NotifyQuestChoices();
                }
            }

            DialogueNextChoices.Refresh(_nodes);
        }

        RefreshIssues();
    }

    private LocalizationKey WriteText(LocalizationKey? current, string text, string suffix, List<WorkspaceEdit> edits)
    {
        var (key, edit) = GameText.Write(_localization, current ?? LocalizationKey.Empty, text, "dialogue", suffix);
        if (edit is not null)
        {
            edits.Add(edit);
        }

        return key;
    }

    private void BuildQuestChoices(DialogueDefinition? dialogue) =>
        QuestChoices = DialogueQuestChoices.Build(_draft, dialogue);

    private void RaiseShown()
    {
        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(HasDefinition));
        OnPropertyChanged(nameof(QuestChoices));
        RefreshIssues();
    }

    private void RefreshIssues()
    {
        Issues = DialogueIssues.Find(_nodes, _draft);
        OnPropertyChanged(nameof(Issues));
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }
}
