using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;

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
    private IProjectSession? _session;
    private ContentSnapshot? _draft;
    private LocalizationSet _localization = LocalizationSet.Empty;
    private DialogueDefinition? _baseRecord;
    private bool _loading;
    private static readonly ImmutableArray<QuestState> States = [.. Enum.GetValues<QuestState>()];

    // Converts rule rows to grid values the same way the generated forms do.
    private readonly DefinitionForm _rules = new(typeof(ItemDefinition));
    private DefinitionListColumn ConditionList => RuleLists.Conditions("Conditions", "Only when", _vocabulary);
    private DefinitionListColumn EffectList => RuleLists.Effects("Effects", "Then", _vocabulary);
    private ContentVocabulary _vocabulary = ContentVocabulary.BuiltIn;

    /// <summary>The columns of a condition list.</summary>
    public IReadOnlyList<PropertyGridListColumn> ConditionColumns { get; private set; } = [];

    /// <summary>The columns of an effect list.</summary>
    public IReadOnlyList<PropertyGridListColumn> EffectColumns { get; private set; } = [];

    /// <summary>Creates the dialogue form.</summary>
    public DialogueEditorForm()
    {
        AddNodeCommand = new RelayCommand(AddNode, () => _draft is not null);
    }

    /// <summary>Raised after the form staged a workspace edit.</summary>
    public event EventHandler? EditStaged;

    /// <summary>Raised when the form's diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>The dialogue nodes in order.</summary>
    public IReadOnlyList<DialogueNodeRow> Nodes => _nodes;

    /// <summary>The identity of the edited dialogue.</summary>
    public Guid Id { get; private set; } = Guid.Empty;

    /// <summary>Whether the dialogue does not exist in the draft yet.</summary>
    public bool IsNew { get; private set; } = true;

    /// <summary>Whether a dialogue is loaded.</summary>
    public bool HasDefinition => _baseRecord is not null || IsNew;

    /// <summary>The quest choices offered by condition and quest fields.</summary>
    public IReadOnlyList<ReferenceChoice> QuestChoices { get; private set; } = [];

    /// <summary>The quest states offered by a condition.</summary>
    public IReadOnlyList<QuestState> QuestStates => States;

    /// <summary>The form warnings and errors.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues { get; private set; } = [];

    /// <summary>Whether the form is staging its own edit.</summary>
    public bool IsApplying { get; private set; }

    /// <summary>Adds a node. The new node is committed immediately.</summary>
    public RelayCommand AddNodeCommand { get; }

    /// <summary>Attaches or detaches a workspace session.</summary>
    public void AttachSession(IProjectSession? session)
    {
        if (ReferenceEquals(_session, session))
        {
            UpdateDraftFromSession();
            return;
        }

        _session?.StateChanged -= OnSessionStateChanged;

        _session = session;
        _vocabulary = session?.Vocabulary ?? ContentVocabulary.BuiltIn;
        if (_session is not null)
        {
            _session.StateChanged += OnSessionStateChanged;
            UpdateDraftFromSession();
        }
        else
        {
            _draft = null;
            _localization = LocalizationSet.Empty;
        }
    }

    /// <summary>Loads an existing dialogue into the editable rows.</summary>
    public void LoadExisting(DialogueDefinition dialogue, ContentSnapshot draft)
    {
        ArgumentNullException.ThrowIfNull(dialogue);
        ArgumentNullException.ThrowIfNull(draft);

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
        ArgumentNullException.ThrowIfNull(draft);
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

    private void RefreshLocalizedTexts(LocalizationSet previous)
    {
        void Refresh(DialogueNodeRow node)
        {
            if (node.TextKey is { IsEmpty: false } nodeKey)
            {
                var before = GameText.Read(previous, nodeKey);
                var after = GameText.Read(_localization, nodeKey);
                if (
                    !string.Equals(before, after, StringComparison.Ordinal)
                    && string.Equals(node.Text, before, StringComparison.Ordinal)
                )
                {
                    node.Text = after;
                }
            }

            foreach (var choice in node.Choices)
            {
                if (choice.TextKey is not { IsEmpty: false } choiceKey)
                {
                    continue;
                }

                var before = GameText.Read(previous, choiceKey);
                var after = GameText.Read(_localization, choiceKey);
                if (
                    !string.Equals(before, after, StringComparison.Ordinal)
                    && string.Equals(choice.Text, before, StringComparison.Ordinal)
                )
                {
                    choice.Text = after;
                }
            }
        }

        foreach (var node in _nodes)
        {
            Refresh(node);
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

            RefreshNextChoices();
        }

        RefreshIssues();
    }

    /// <summary>Stages the row edits as a definition edit plus localization edits.</summary>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Commit()
    {
        if (_loading || IsApplying || _session is null || _draft is null)
        {
            return false;
        }

        var edits = new List<WorkspaceEdit>();
        var nodes = ImmutableArray.CreateBuilder<DialogueNode>(_nodes.Count);
        foreach (var nodeRow in _nodes)
        {
            var nodeText = WriteText(nodeRow.TextKey, nodeRow.Text, "text", edits);
            var choices = ImmutableArray.CreateBuilder<DialogueChoice>(nodeRow.Choices.Count);
            foreach (var choiceRow in nodeRow.Choices)
            {
                var choiceText = WriteText(choiceRow.TextKey, choiceRow.Text, "choice", edits);
                var lockedText = WriteText(choiceRow.LockedKey, choiceRow.LockedText, "locked", edits);
                choices.Add(
                    new DialogueChoice
                    {
                        Text = choiceText,
                        LockedText = lockedText,
                        When = ConditionOf(
                            choiceRow.ConditionQuest,
                            choiceRow.ConditionState,
                            choiceRow.ConditionMinLevel
                        ),
                        Next = choiceRow.Next.IsNone ? null : choiceRow.Next.Id,
                        OpensShop = choiceRow.OpensShop,
                        StartsQuest = QuestOf(choiceRow.StartsQuest),
                        FinishesQuest = QuestOf(choiceRow.FinishesQuest),
                        Conditions = ConditionsOf(choiceRow.Conditions),
                        Effects = EffectsOf(choiceRow.Effects),
                    }
                );
            }

            nodes.Add(
                new DialogueNode
                {
                    Key = nodeRow.Key ?? string.Empty,
                    Text = nodeText,
                    When = ConditionOf(nodeRow.ConditionQuest, nodeRow.ConditionState, nodeRow.ConditionMinLevel),
                    Conditions = ConditionsOf(nodeRow.Conditions),
                    Choices = choices.ToImmutable(),
                }
            );
        }

        var next = new DialogueDefinition
        {
            Id = new ContentId<DialogueDefinition>(Id),
            Name = LocalizationKey.Empty,
            Nodes = nodes.ToImmutable(),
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
            // Keep the generated localization keys on the rows so a second edit reuses them.
            var nodeIndex = 0;
            foreach (var nodeRow in _nodes)
            {
                var node = next.Nodes[nodeIndex++];
                nodeRow.TextKey = node.Text;
                var choiceIndex = 0;
                foreach (var choiceRow in nodeRow.Choices)
                {
                    choiceRow.TextKey = node.Choices[choiceIndex].Text;
                    choiceRow.LockedKey = node.Choices[choiceIndex++].LockedText;
                }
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

        RefreshNextChoices();
        RefreshIssues();
        EditStaged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>The current commit error message, or empty.</summary>
    public string Status { get; private set; } = string.Empty;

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

    internal static ReferenceChoice NextChoiceFor(string? next) =>
        string.IsNullOrEmpty(next) ? new ReferenceChoice(null, "End conversation") : new ReferenceChoice(next, next);

    internal void RefreshNextChoices()
    {
        var keys = _nodes
            .Select(static node => node.Key?.Trim() ?? string.Empty)
            .Where(static key => key.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var choices = new List<ReferenceChoice> { new(null, "End conversation") };
        choices.AddRange(keys.Select(static key => new ReferenceChoice(key, key)));
        var known = choices.Select(static choice => choice.Id ?? string.Empty).ToHashSet(StringComparer.Ordinal);
        foreach (var node in _nodes)
        {
            var missing = node
                .Choices.Select(static choice => choice.Next.Id)
                .Where(id => !string.IsNullOrEmpty(id) && !known.Contains(id!))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach (var key in missing)
            {
                choices.Add(new ReferenceChoice(key, FormattableString.Invariant($"Missing node '{key}'")));
                known.Add(key!);
            }
        }

        var options = choices.AsReadOnly();
        foreach (var node in _nodes)
        {
            node.SetNextOptions(options);
            foreach (var choice in node.Choices)
            {
                choice.SetNextOptions(options);
                if (choice.Next is { IsNone: false } current)
                {
                    var match = options.FirstOrDefault(option =>
                        string.Equals(option.Id, current.Id, StringComparison.Ordinal)
                    );
                    if (match is not null && !ReferenceEquals(match, choice.Next) && match != choice.Next)
                    {
                        choice.Next = match;
                    }
                }
            }
        }
    }

    private DialogueNodeRow CreateNodeRow(DialogueNode node)
    {
        var row = new DialogueNodeRow(this)
        {
            Key = node.Key,
            TextKey = node.Text,
            Text = GameText.Read(_localization, node.Text),
            ConditionQuest = QuestChoiceFor(node.When.Quest),
            ConditionState = node.When.Is,
            ConditionMinLevel = node.When.MinLevel,
            Conditions = ConditionValue(node.Conditions),
        };
        foreach (var choice in node.Choices)
        {
            row.Choices.Add(
                new DialogueChoiceRow(this, row)
                {
                    TextKey = choice.Text,
                    Text = GameText.Read(_localization, choice.Text),
                    LockedKey = choice.LockedText,
                    LockedText = GameText.Read(_localization, choice.LockedText),
                    ConditionQuest = QuestChoiceFor(choice.When.Quest),
                    ConditionState = choice.When.Is,
                    ConditionMinLevel = choice.When.MinLevel,
                    Conditions = ConditionValue(choice.Conditions),
                    Effects = EffectValue(choice.Effects),
                    Next = NextChoiceFor(choice.Next),
                    OpensShop = choice.OpensShop,
                    StartsQuest = QuestChoiceFor(choice.StartsQuest),
                    FinishesQuest = QuestChoiceFor(choice.FinishesQuest),
                }
            );
        }

        return row;
    }

    private void AddNode() => AddNode(null);

    /// <summary>Adds a node, and makes <paramref name="from"/> lead to it in the same edit.</summary>
    internal void AddNode(DialogueChoiceRow? from)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var keys = _nodes.Select(static node => node.Key).ToHashSet(StringComparer.Ordinal);
        var name = "node";
        var number = _nodes.Count + 1;
        while (keys.Contains(FormattableString.Invariant($"{name}_{number}")))
        {
            number++;
        }

        var row = new DialogueNodeRow(this)
        {
            Key = FormattableString.Invariant($"{name}_{number}"),
            ConditionQuest = ReferenceChoice.None,
        };
        _nodes.Add(row);
        // The options come first: a picker shown for the choice drops a target it does not list yet.
        RefreshNextChoices();
        from?.Next = NextChoiceFor(row.Key);

        Commit();
    }

    internal void AddChoice(DialogueNodeRow node)
    {
        if (_loading)
        {
            return;
        }

        var row = new DialogueChoiceRow(this, node)
        {
            ConditionQuest = ReferenceChoice.None,
            Next = new ReferenceChoice(null, "End conversation"),
            StartsQuest = ReferenceChoice.None,
            FinishesQuest = ReferenceChoice.None,
        };
        node.Choices.Add(row);
        RefreshNextChoices();
        Commit();
    }

    internal void RemoveNode(DialogueNodeRow node)
    {
        if (_loading)
        {
            return;
        }

        _nodes.Remove(node);
        RefreshNextChoices();
        Commit();
    }

    internal void RemoveChoice(DialogueNodeRow node, DialogueChoiceRow choice)
    {
        if (_loading)
        {
            return;
        }

        node.Choices.Remove(choice);
        RefreshNextChoices();
        Commit();
    }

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
        if (_session is not null && _session.TryGetDraftSnapshot(out var snapshot))
        {
            UpdateDraft(snapshot);
        }
    }

    private void BuildQuestChoices(DialogueDefinition? dialogue)
    {
        var choices = new List<ReferenceChoice> { ReferenceChoice.None };
        if (_draft is not null)
        {
            foreach (var quest in _draft.Definitions.Get<QuestDefinition>().Items)
            {
                choices.Add(
                    new ReferenceChoice(
                        quest.Id.Value.ToString("D"),
                        DefinitionLabel.For(quest.Id.Value, quest.Name, _draft.Localization)
                    )
                );
            }

            if (dialogue is not null)
            {
                var known = choices
                    .Select(static choice => choice.Id ?? string.Empty)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var questId in QuestIdsOf(dialogue))
                {
                    var key = questId.Value.ToString("D");
                    if (known.Add(key))
                    {
                        choices.Add(new ReferenceChoice(key, FormattableString.Invariant($"Missing quest {key[..8]}")));
                    }
                }
            }
        }

        QuestChoices = choices;
    }

    private static IEnumerable<ContentId<QuestDefinition>> QuestIdsOf(DialogueDefinition dialogue)
    {
        foreach (var node in dialogue.Nodes)
        {
            if (node.When.Quest is { } nodeQuest)
            {
                yield return nodeQuest;
            }

            foreach (var choice in node.Choices)
            {
                if (choice.When.Quest is { } conditionQuest)
                {
                    yield return conditionQuest;
                }

                if (choice.StartsQuest is { } starts)
                {
                    yield return starts;
                }

                if (choice.FinishesQuest is { } finishes)
                {
                    yield return finishes;
                }
            }
        }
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

    private PropertyGridListValue ConditionValue(ImmutableArray<Condition> conditions) =>
        (PropertyGridListValue)
            _rules.GridValue(
                ConditionList with
                {
                    Getter = _ => ConditionRow.From(conditions, _vocabulary),
                },
                conditions
            )!;

    private PropertyGridListValue EffectValue(ImmutableArray<Effect> effects) =>
        (PropertyGridListValue)
            _rules.GridValue(EffectList with { Getter = _ => EffectRow.From(effects, _vocabulary) }, effects)!;

    private ImmutableArray<Condition> ConditionsOf(PropertyGridListValue value) =>
        ConditionRow.Build(
            (ImmutableArray<ConditionRow>)
                _rules.ModelValue(
                    ConditionList with
                    {
                        Getter = static _ => ImmutableArray<ConditionRow>.Empty,
                    },
                    value,
                    value
                )!
        );

    private ImmutableArray<Effect> EffectsOf(PropertyGridListValue value) =>
        EffectRow.Build(
            (ImmutableArray<EffectRow>)
                _rules.ModelValue(
                    EffectList with
                    {
                        Getter = static _ => ImmutableArray<EffectRow>.Empty,
                    },
                    value,
                    value
                )!
        );

    private static DialogueCondition ConditionOf(ReferenceChoice quest, QuestState state, int minLevel) =>
        new(QuestOf(quest), state, minLevel);

    private static ContentId<QuestDefinition>? QuestOf(ReferenceChoice? choice)
    {
        if (choice is null || choice.IsNone || !Guid.TryParse(choice.Id, out var id))
        {
            return null;
        }

        return new ContentId<QuestDefinition>(id);
    }

    private void RefreshIssues()
    {
        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        var keys = _nodes
            .Select(static node => node.Key?.Trim() ?? string.Empty)
            .Where(static key => key.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<Guid> questIds = _draft is null
            ? []
            : [.. _draft.Definitions.Get<QuestDefinition>().Items.Select(static quest => quest.Id.Value)];
        var hasEnd = _nodes.Count == 0 || _nodes.Any(static node => node.Choices.Count == 0);
        foreach (var node in _nodes)
        {
            CheckQuest(node.ConditionQuest);
            foreach (var choice in node.Choices)
            {
                CheckQuest(choice.ConditionQuest);
                CheckQuest(choice.StartsQuest);
                CheckQuest(choice.FinishesQuest);
                if (!choice.Next.IsNone)
                {
                    if (string.IsNullOrEmpty(choice.Next.Id))
                    {
                        hasEnd = true;
                    }
                    else if (!keys.Contains(choice.Next.Id))
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.BrokenChoiceTarget,
                                FormattableString.Invariant(
                                    $"A choice of node '{node.Key}' goes to '{choice.Next.Id}', but no node has that key."
                                )
                            )
                        );
                    }
                    else
                    {
                        // A choice that jumps to a node is not itself an ending.
                    }
                }
                else
                {
                    hasEnd = true;
                }

                if (QuestOf(choice.StartsQuest) is not null && QuestOf(choice.FinishesQuest) is not null)
                {
                    builder.Add(
                        new DefinitionFormIssue(
                            DefinitionFormIssue.StartAndFinish,
                            FormattableString.Invariant(
                                $"A choice of node '{node.Key}' cannot both start and finish a quest."
                            )
                        )
                    );
                }
            }
        }

        if (_nodes.Count > 0 && !hasEnd)
        {
            builder.Add(
                new DefinitionFormIssue(
                    DefinitionFormIssue.ChoiceWithoutEnd,
                    "Every choice continues to another node; add a choice that ends the conversation or a node with no choices."
                )
            );
        }

        foreach (var node in DialogueReach.Unreachable(_nodes))
        {
            builder.Add(
                new DefinitionFormIssue(
                    DefinitionFormIssue.UnreachableLine,
                    FormattableString.Invariant(
                        $"Line '{node.Key}' can never be reached. Make a choice lead to it, or remove it."
                    )
                )
            );
        }

        Issues = builder.ToImmutable();
        OnPropertyChanged(nameof(Issues));
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);

        void CheckQuest(ReferenceChoice choice)
        {
            if (choice is null || choice.IsNone || !Guid.TryParse(choice.Id, out var id))
            {
                return;
            }

            if (!questIds.Contains(id))
            {
                builder.Add(
                    new DefinitionFormIssue(
                        DefinitionFormIssue.MissingReference,
                        FormattableString.Invariant(
                            $"The dialogue references the quest '{id:D}', which does not exist in the quest catalog."
                        )
                    )
                );
            }
        }
    }
}

/// <summary>One editable dialogue node.</summary>
public sealed class DialogueNodeRow : ViewModelBase
{
    private readonly DialogueEditorForm _form;

    internal DialogueNodeRow(DialogueEditorForm form)
    {
        _form = form;
        AddChoiceCommand = new RelayCommand(() => form.AddChoice(this));
        RemoveCommand = new RelayCommand(() => form.RemoveNode(this));
    }

    /// <summary>The node key used by choices.</summary>
    public string Key
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The line the NPC says.</summary>
    public string Text
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The localization key behind <see cref="Text"/>.</summary>
    public LocalizationKey? TextKey { get; internal set; }

    /// <summary>The quest the node condition asks about.</summary>
    public ReferenceChoice ConditionQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The quest state the node condition requires.</summary>
    public QuestState ConditionState
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The minimum level the node condition requires.</summary>
    public int ConditionMinLevel
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The choices this node offers.</summary>
    public ObservableCollection<DialogueChoiceRow> Choices { get; } = [];

    /// <summary>The selectable next nodes of the choices.</summary>
    public IReadOnlyList<ReferenceChoice> NextOptions { get; private set; } = [];

    /// <summary>The quest choices offered by the condition.</summary>
    public IReadOnlyList<ReferenceChoice> QuestChoices => _form.QuestChoices;

    /// <summary>The selectable quest states.</summary>
    public IReadOnlyList<QuestState> QuestStates => _form.QuestStates;

    /// <summary>Adds a choice to the node.</summary>
    public RelayCommand AddChoiceCommand { get; }

    /// <summary>What else must hold for a conversation to start here.</summary>
    public PropertyGridListValue Conditions
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? new PropertyGridListValue([])))
            {
                _form.Commit();
            }
        }
    } = new([]);

    /// <summary>The columns of the conditions list.</summary>
    public IReadOnlyList<PropertyGridListColumn> ConditionColumns => _form.ConditionColumns;

    /// <summary>Removes the node.</summary>
    public RelayCommand RemoveCommand { get; }

    internal void SetNextOptions(IReadOnlyList<ReferenceChoice> options)
    {
        NextOptions = options;
        OnPropertyChanged(nameof(NextOptions));
    }

    internal void NotifyQuestChoices()
    {
        OnPropertyChanged(nameof(QuestChoices));
        OnPropertyChanged(nameof(ConditionColumns));
    }
}

/// <summary>One answer a player may give on a dialogue node.</summary>
public sealed class DialogueChoiceRow : ViewModelBase
{
    private readonly DialogueEditorForm _form;

    internal DialogueChoiceRow(DialogueEditorForm form, DialogueNodeRow node)
    {
        _form = form;
        RemoveCommand = new RelayCommand(() => form.RemoveChoice(node, this));
    }

    /// <summary>The words of the answer.</summary>
    public string Text
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The localization key behind <see cref="Text"/>.</summary>
    public LocalizationKey? TextKey { get; internal set; }

    /// <summary>Why the answer cannot be picked; empty hides it instead.</summary>
    public string LockedText
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The localization key behind <see cref="LockedText"/>.</summary>
    public LocalizationKey? LockedKey { get; internal set; }

    /// <summary>The quest the condition asks about.</summary>
    public ReferenceChoice ConditionQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The quest state the condition requires.</summary>
    public QuestState ConditionState
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The minimum level the condition requires.</summary>
    public int ConditionMinLevel
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The node said next, or the "end conversation" choice.</summary>
    public ReferenceChoice Next
    {
        get;
        set => SetProperty(ref field, value ?? new ReferenceChoice(null, "End conversation"));
    } = new(null, "End conversation");

    /// <summary>Whether the answer opens the NPC's shop.</summary>
    public bool OpensShop
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The quest the answer accepts.</summary>
    public ReferenceChoice StartsQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The quest the answer hands in.</summary>
    public ReferenceChoice FinishesQuest
    {
        get;
        set => SetProperty(ref field, value ?? ReferenceChoice.None);
    } = ReferenceChoice.None;

    /// <summary>The selectable next nodes.</summary>
    public IReadOnlyList<ReferenceChoice> NextOptions { get; private set; } = [];

    /// <summary>The selectable quests.</summary>
    public IReadOnlyList<ReferenceChoice> QuestChoices => _form.QuestChoices;

    /// <summary>The selectable quest states.</summary>
    public IReadOnlyList<QuestState> QuestStates => _form.QuestStates;

    /// <summary>What else must hold for the answer to be offered.</summary>
    public PropertyGridListValue Conditions
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? new PropertyGridListValue([])))
            {
                _form.Commit();
            }
        }
    } = new([]);

    /// <summary>What happens when the answer is chosen.</summary>
    public PropertyGridListValue Effects
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? new PropertyGridListValue([])))
            {
                _form.Commit();
            }
        }
    } = new([]);

    /// <summary>The columns of the conditions list.</summary>
    public IReadOnlyList<PropertyGridListColumn> ConditionColumns => _form.ConditionColumns;

    /// <summary>The columns of the effects list.</summary>
    public IReadOnlyList<PropertyGridListColumn> EffectColumns => _form.EffectColumns;

    /// <summary>Removes the choice.</summary>
    public RelayCommand RemoveCommand { get; }

    internal void SetNextOptions(IReadOnlyList<ReferenceChoice> options)
    {
        NextOptions = options;
        OnPropertyChanged(nameof(NextOptions));
    }

    internal void NotifyQuestChoices()
    {
        OnPropertyChanged(nameof(QuestChoices));
        OnPropertyChanged(nameof(ConditionColumns));
        OnPropertyChanged(nameof(EffectColumns));
    }
}
