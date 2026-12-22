using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The definition kinds the module can author.</summary>
public enum DefinitionEditorKind
{
    /// <summary>A playable archetype.</summary>
    Class = 0,

    /// <summary>A carryable, equippable, or consumable item.</summary>
    Item = 1,

    /// <summary>A non-player character archetype.</summary>
    Npc = 2,

    /// <summary>A shop.</summary>
    Shop = 3,
}

/// <summary>One entry in the definition list.</summary>
/// <param name="Kind">The definition kind.</param>
/// <param name="Id">The definition identity.</param>
/// <param name="Label">The display label.</param>
public sealed record DefinitionListEntry(DefinitionEditorKind Kind, Guid Id, string Label)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>
/// The Definitions module: typed class, item, and NPC forms with reference pickers and typed edits.
/// </summary>
/// <remarks>
/// <para>
/// Every mutation is a typed <see cref="WorkspaceEdit"/> — <c>AddDefinitionEdit</c>,
/// <c>UpdateDefinitionEdit</c>, or <c>RemoveDefinitionEdit</c> — applied through
/// <see cref="IEditorWorkspaceSession"/>. The module never mutates a catalog, so undo/redo and the
/// publish replay include definition edits exactly like map edits.
/// </para>
/// <para>
/// The module reports only form-completeness issues (a name key or asset still missing). Content rules
/// — reference integrity, ranges, animation frames — stay in <c>ContentValidator</c> and reach the same
/// diagnostics panel through the workspace validation pass, so no rule is duplicated here.
/// </para>
/// </remarks>
public sealed class DefinitionEditorViewModel : EditorModuleViewModel, IDisposable
{
    private readonly ObservableCollection<DefinitionListEntry> _definitions = [];
    private readonly ImmutableArray<DefinitionEditorKind> _kinds =
        [DefinitionEditorKind.Class, DefinitionEditorKind.Item, DefinitionEditorKind.Npc, DefinitionEditorKind.Shop];

    private IEditorWorkspaceSession? _session;
    private ContentSnapshot? _draft;
    private DefinitionEditorKind _kind = DefinitionEditorKind.Item;
    private DefinitionListEntry? _selected;
    private object? _loadedDefinition;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;

    /// <summary>Creates the Definitions module.</summary>
    public DefinitionEditorViewModel(Func<AssetId, string?>? assetName = null)
        : base(
            "definitions",
            "Definitions",
            "Edit classes, items, NPCs and shops.")
    {
        ItemForm.Icon.NameOf = assetName;
        NpcForm.Sprite.NameOf = assetName;
        ClassForm.Sprite.NameOf = assetName;
        ClassForm.FemaleSprite.NameOf = assetName;
        NewCommand = new RelayCommand(StartNew, () => _session is not null);
        SaveCommand = new RelayCommand(Save, () => _session is not null);
        DeleteCommand = new RelayCommand(Delete, () => _session is not null && SelectedDefinition is not null);
    }

    /// <summary>Raised when the module's form diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>Raised after the module staged a typed edit, so the shell can start validation.</summary>
    public event EventHandler? EditStaged;

    /// <summary>The definition kinds the module can author.</summary>
    public IReadOnlyList<DefinitionEditorKind> Kinds => _kinds;

    /// <summary>The definitions of the selected kind.</summary>
    public IReadOnlyList<DefinitionListEntry> Definitions => _definitions;

    /// <summary>The selected definition, or <see langword="null"/> when the author started a new one.</summary>
    public DefinitionListEntry? SelectedDefinition
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                LoadFormForSelection();
                RaiseCommandStates();
            }
        }
    }

    /// <summary>The kind currently being authored.</summary>
    public DefinitionEditorKind SelectedKind
    {
        get => _kind;
        set
        {
            if (SetProperty(ref _kind, value))
            {
                _selected = null;
                OnPropertyChanged(nameof(SelectedDefinition));
                OnPropertyChanged(nameof(SelectedKindIndex));
                OnPropertyChanged(nameof(IsItemKind));
                OnPropertyChanged(nameof(IsNpcKind));
                OnPropertyChanged(nameof(IsClassKind));
                OnPropertyChanged(nameof(IsShopKind));
                OnPropertyChanged(nameof(SourcePrefix));
                Reload();
            }
        }
    }

    /// <summary>The selected kind as a tab index in <see cref="Kinds"/> order.</summary>
    /// <remarks>
    /// The index is resolved through <see cref="Kinds"/> rather than the enum's numeric value, so the tab
    /// order in the view and the kind mapping cannot drift apart.
    /// </remarks>
    public int SelectedKindIndex
    {
        get => _kinds.IndexOf(SelectedKind);
        set
        {
            if ((uint)value < (uint)_kinds.Length)
            {
                SelectedKind = _kinds[value];
            }
        }
    }

    /// <summary>Whether the item form is active.</summary>
    public bool IsItemKind => SelectedKind == DefinitionEditorKind.Item;

    /// <summary>Whether the NPC form is active.</summary>
    public bool IsNpcKind => SelectedKind == DefinitionEditorKind.Npc;

    /// <summary>Whether the class form is active.</summary>
    public bool IsClassKind => SelectedKind == DefinitionEditorKind.Class;

    /// <summary>Whether shops are shown.</summary>
    public bool IsShopKind => SelectedKind == DefinitionEditorKind.Shop;

    /// <summary>The shop form.</summary>
    public ShopDefinitionFormViewModel ShopForm { get; } = new();

    /// <summary>The item form.</summary>
    public ItemDefinitionFormViewModel ItemForm { get; } = new();

    /// <summary>The NPC form.</summary>
    public NpcDefinitionFormViewModel NpcForm { get; } = new();

    /// <summary>The class form.</summary>
    public ClassDefinitionFormViewModel ClassForm { get; } = new();

    /// <summary>The form diagnostics of the selected definition.</summary>
    public IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>Whether the selected form edits a definition that does not exist in the draft yet.</summary>
    public bool IsNewSelection => _kind switch
    {
        DefinitionEditorKind.Class => ClassForm.IsNew,
        DefinitionEditorKind.Npc => NpcForm.IsNew,
        DefinitionEditorKind.Shop => ShopForm.IsNew,
        _ => ItemForm.IsNew,
    };

    /// <summary>Selects the definition a document path addresses.</summary>
    /// <param name="path">The document path to reveal.</param>
    /// <returns><see langword="true"/> when the path is an editable class, item, or NPC definition.</returns>
    /// <remarks>
    /// The shell calls this from navigate-to-source so a diagnostic opens the exact definition rather than
    /// only the module. A path for a shop or an outright unknown identity is not editable here.
    /// </remarks>
    public bool Select(DocumentPath path)
    {
        if (path.Kind != DocumentKind.Definition)
        {
            return false;
        }

        DefinitionEditorKind kind;
        switch (path.DefinitionKind)
        {
            case DefinitionKind.Class:
                kind = DefinitionEditorKind.Class;
                break;
            case DefinitionKind.Item:
                kind = DefinitionEditorKind.Item;
                break;
            case DefinitionKind.Npc:
                kind = DefinitionEditorKind.Npc;
                break;
            case DefinitionKind.Shop:
                kind = DefinitionEditorKind.Shop;
                break;
            default:
                return false;
        }

        if (SelectedKind != kind)
        {
            SelectedKind = kind;
        }

        var entry = _definitions.FirstOrDefault(candidate => candidate.Id == path.Id);
        if (entry is null)
        {
            return false;
        }

        SelectedDefinition = entry;
        return true;
    }

    /// <summary>The create command.</summary>
    public RelayCommand NewCommand { get; }

    /// <summary>The create-or-update command.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>The remove command.</summary>
    public RelayCommand DeleteCommand { get; }

    /// <summary>The prefix used by diagnostics sources for the selected kind.</summary>
    public string SourcePrefix => _kind switch
    {
        DefinitionEditorKind.Class => "class",
        DefinitionEditorKind.Npc => "npc",
        DefinitionEditorKind.Shop => "shop",
        _ => "item",
    };

    /// <summary>Attaches a workspace session and loads the draft.</summary>
    /// <param name="session">The session to edit through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public void AttachSession(IEditorWorkspaceSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (ReferenceEquals(_session, session))
        {
            Reload();
            return;
        }

        DetachSession();
        _session = session;
        _session.StateChanged += OnSessionStateChanged;
        Reload();
    }

    /// <summary>Detaches the current session, if any.</summary>
    public void DetachSession()
    {
        if (_session is not null)
        {
            _session.StateChanged -= OnSessionStateChanged;
            _session = null;
        }

        _draft = null;
        _loadedDefinition = null;
        _definitions.Clear();
        _selected = null;
        OnPropertyChanged(nameof(SelectedDefinition));
        _diagnostics = [];
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
        RaiseCommandStates();
    }

    /// <summary>Starts a new definition of the selected kind.</summary>
    public void StartNew()
    {
        if (_draft is null)
        {
            Status = "Open a workspace before creating a definition.";
            return;
        }

        _selected = null;
        OnPropertyChanged(nameof(SelectedDefinition));
        LoadNewForm();
        Status = FormattableString.Invariant($"New {SourcePrefix} definition. Fill the required fields and save.");
        RefreshDiagnostics();
    }

    /// <summary>Stages the selected form as an add or update edit.</summary>
    public void Save()
    {
        if (_session is null || _draft is null)
        {
            Status = "Open a workspace before editing.";
            return;
        }

        WorkspaceEdit? edit = null;
        Guid id;
        switch (_kind)
        {
            case DefinitionEditorKind.Class:
                if (!ClassForm.TryBuild(out var classDefinition, out var classIssues))
                {
                    ReportBlocked(classIssues);
                    return;
                }

                id = classDefinition!.Id.Value;
                edit = ClassForm.IsNew
                    ? new AddDefinitionEdit<ClassDefinition>(classDefinition)
                    : new UpdateDefinitionEdit<ClassDefinition>(classDefinition.Id, classDefinition);
                break;

            case DefinitionEditorKind.Npc:
                if (!NpcForm.TryBuild(out var npcDefinition, out var npcIssues))
                {
                    ReportBlocked(npcIssues);
                    return;
                }

                id = npcDefinition!.Id.Value;
                edit = NpcForm.IsNew
                    ? new AddDefinitionEdit<NpcDefinition>(npcDefinition)
                    : new UpdateDefinitionEdit<NpcDefinition>(npcDefinition.Id, npcDefinition);
                break;

            case DefinitionEditorKind.Shop:
                if (!ShopForm.TryBuild(out var shopDefinition, out var shopIssues))
                {
                    ReportBlocked(shopIssues);
                    return;
                }

                id = shopDefinition!.Id.Value;
                edit = ShopForm.IsNew
                    ? new AddDefinitionEdit<ShopDefinition>(shopDefinition)
                    : new UpdateDefinitionEdit<ShopDefinition>(shopDefinition.Id, shopDefinition);
                break;

            default:
                if (!ItemForm.TryBuild(out var itemDefinition, out var itemIssues))
                {
                    ReportBlocked(itemIssues);
                    return;
                }

                id = itemDefinition!.Id.Value;
                edit = ItemForm.IsNew
                    ? new AddDefinitionEdit<ItemDefinition>(itemDefinition)
                    : new UpdateDefinitionEdit<ItemDefinition>(itemDefinition.Id, itemDefinition);
                break;
        }

        try
        {
            var text = _kind switch
            {
                DefinitionEditorKind.Class => ClassForm.Text,
                DefinitionEditorKind.Npc => NpcForm.Text,
                DefinitionEditorKind.Shop => ShopForm.Text,
                _ => ItemForm.Text,
            };
            _session.ApplyAll([.. text.Edits, edit!]);
            SelectById(id);
            Status = FormattableString.Invariant($"Staged {SourcePrefix} edit for {id:D}.");
            EditStaged?.Invoke(this, EventArgs.Empty);
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
        }
    }

    /// <summary>Stages a remove edit for the selected definition.</summary>
    public void Delete()
    {
        if (_session is null || SelectedDefinition is not { } selection)
        {
            Status = "Select a definition to remove.";
            return;
        }

        try
        {
            WorkspaceEdit edit = _kind switch
            {
                DefinitionEditorKind.Class => new RemoveDefinitionEdit<ClassDefinition>(
                    new CryBits.Core.Ids.ContentId<ClassDefinition>(selection.Id)),
                DefinitionEditorKind.Npc => new RemoveDefinitionEdit<NpcDefinition>(
                    new CryBits.Core.Ids.ContentId<NpcDefinition>(selection.Id)),
                DefinitionEditorKind.Shop => new RemoveDefinitionEdit<ShopDefinition>(
                    new ContentId<ShopDefinition>(selection.Id)),
                _ => new RemoveDefinitionEdit<ItemDefinition>(
                    new CryBits.Core.Ids.ContentId<ItemDefinition>(selection.Id)),
            };
            _session.Apply(edit);
            Status = FormattableString.Invariant($"Staged removal of {selection.Label}.");
            EditStaged?.Invoke(this, EventArgs.Empty);
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachSession();
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload(reloadForm: false);

    private void Reload() => Reload(reloadForm: true);

    /// <summary>
    /// Rebuilds the list and, when the selected document changed, the form.
    /// </summary>
    /// <param name="reloadForm">
    /// <see langword="false"/> for a session change: an unrelated edit must not discard unsaved form input
    /// or regenerate a new definition's identity, so the form reloads only when its document value changed.
    /// </param>
    private void Reload(bool reloadForm)
    {
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot)
            ? snapshot
            : null;

        var previousId = _selected?.Id;
        var keepNewForm = !reloadForm && IsNewSelection;
        _definitions.Clear();
        if (_draft is not null)
        {
            switch (_kind)
            {
                case DefinitionEditorKind.Class:
                    foreach (var definition in _draft.Definitions.Classes.Items)
                    {
                        _definitions.Add(new DefinitionListEntry(
                            DefinitionEditorKind.Class,
                            definition.Id.Value,
                            Label(definition.Id.Value, definition.Name)));
                    }

                    break;

                case DefinitionEditorKind.Npc:
                    foreach (var definition in _draft.Definitions.Npcs.Items)
                    {
                        _definitions.Add(new DefinitionListEntry(
                            DefinitionEditorKind.Npc,
                            definition.Id.Value,
                            Label(definition.Id.Value, definition.Name)));
                    }

                    break;

                case DefinitionEditorKind.Shop:
                    foreach (var definition in _draft.Definitions.Shops.Items)
                    {
                        _definitions.Add(new DefinitionListEntry(
                            DefinitionEditorKind.Shop,
                            definition.Id.Value,
                            Label(definition.Id.Value, definition.Name)));
                    }

                    break;

                default:
                    foreach (var definition in _draft.Definitions.Items.Items)
                    {
                        _definitions.Add(new DefinitionListEntry(
                            DefinitionEditorKind.Item,
                            definition.Id.Value,
                            Label(definition.Id.Value, definition.Name)));
                    }

                    break;
            }
        }

        var current = previousId is { } id
            ? _definitions.FirstOrDefault(entry => entry.Id == id)
            : null;
        if (current is null && !keepNewForm)
        {
            current = _definitions.FirstOrDefault();
        }

        var selectionChanged = current?.Id != previousId;
        _selected = current;
        OnPropertyChanged(nameof(SelectedDefinition));
        OnPropertyChanged(nameof(IsNewSelection));

        if (_selected is null)
        {
            if (reloadForm || !keepNewForm)
            {
                LoadNewForm();
            }
            else
            {
                RefreshDiagnostics();
            }
        }
        else
        {
            var definition = FindDefinition(_selected);
            if (definition is null)
            {
                _selected = null;
                OnPropertyChanged(nameof(SelectedDefinition));
                LoadNewForm();
            }
            else if (reloadForm || selectionChanged || !ReferenceEquals(definition, _loadedDefinition))
            {
                LoadFormForSelection();
            }
        }

        RaiseCommandStates();
    }

    private object? FindDefinition(DefinitionListEntry entry)
    {
        if (_draft is null)
        {
            return null;
        }

        switch (_kind)
        {
            case DefinitionEditorKind.Class:
                return _draft.Definitions.Classes.TryGet(
                    new ContentId<ClassDefinition>(entry.Id),
                    out var classDefinition)
                    ? classDefinition
                    : null;
            case DefinitionEditorKind.Npc:
                return _draft.Definitions.Npcs.TryGet(
                    new ContentId<NpcDefinition>(entry.Id),
                    out var npcDefinition)
                    ? npcDefinition
                    : null;
            case DefinitionEditorKind.Shop:
                return _draft.Definitions.Shops.TryGet(new ContentId<ShopDefinition>(entry.Id), out var shop)
                    ? shop
                    : null;
            default:
                return _draft.Definitions.Items.TryGet(
                    new ContentId<ItemDefinition>(entry.Id),
                    out var itemDefinition)
                    ? itemDefinition
                    : null;
        }
    }

    private void SelectById(Guid id)
    {
        var entry = _definitions.FirstOrDefault(candidate => candidate.Id == id);
        if (entry is not null)
        {
            SelectedDefinition = entry;
        }
    }

    private void LoadFormForSelection()
    {
        if (_draft is null)
        {
            RefreshDiagnostics();
            return;
        }

        if (_selected is null)
        {
            LoadNewForm();
            return;
        }

        switch (_kind)
        {
            case DefinitionEditorKind.Class:
            {
                var id = new ContentId<ClassDefinition>(_selected.Id);
                _draft.Definitions.Classes.TryGet(id, out var definition);
                _loadedDefinition = definition;
                ClassForm.Load(definition, _draft);
                break;
            }

            case DefinitionEditorKind.Npc:
            {
                var id = new ContentId<NpcDefinition>(_selected.Id);
                _draft.Definitions.Npcs.TryGet(id, out var definition);
                _loadedDefinition = definition;
                NpcForm.Load(definition, _draft);
                break;
            }

            case DefinitionEditorKind.Shop:
            {
                _draft.Definitions.Shops.TryGet(new ContentId<ShopDefinition>(_selected.Id), out var definition);
                _loadedDefinition = definition;
                ShopForm.Load(definition, _draft);
                break;
            }

            default:
            {
                var id = new ContentId<ItemDefinition>(_selected.Id);
                _draft.Definitions.Items.TryGet(id, out var definition);
                _loadedDefinition = definition;
                ItemForm.Load(definition, _draft);
                break;
            }
        }

        RefreshDiagnostics();
    }

    private void LoadNewForm()
    {
        if (_draft is null)
        {
            return;
        }

        _loadedDefinition = null;
        switch (_kind)
        {
            case DefinitionEditorKind.Class:
                ClassForm.Load(null, _draft);
                break;
            case DefinitionEditorKind.Npc:
                NpcForm.Load(null, _draft);
                break;
            case DefinitionEditorKind.Shop:
                ShopForm.Load(null, _draft);
                break;
            default:
                ItemForm.Load(null, _draft);
                break;
        }

        OnPropertyChanged(nameof(IsNewSelection));
        RefreshDiagnostics();
    }

    private void ReportBlocked(ImmutableArray<DefinitionFormIssue> issues)
    {
        RefreshDiagnostics();
        Status = issues.Length == 0
            ? "The definition form is incomplete."
            : issues[0].Message;
    }

    private void RefreshDiagnostics()
    {
        var issues = _kind switch
        {
            DefinitionEditorKind.Class => ClassForm.Issues,
            DefinitionEditorKind.Npc => NpcForm.Issues,
            DefinitionEditorKind.Shop => ShopForm.Issues,
            _ => ItemForm.Issues,
        };

        var id = _kind switch
        {
            DefinitionEditorKind.Class => ClassForm.Id.Value,
            DefinitionEditorKind.Npc => NpcForm.Id.Value,
            DefinitionEditorKind.Shop => ShopForm.Id.Value,
            _ => ItemForm.Id.Value,
        };

        string? source = id == Guid.Empty
            ? null
            : FormattableString.Invariant($"{SourcePrefix}/{id:D}");

        var builder = ImmutableArray.CreateBuilder<Diagnostic>(issues.Length);
        foreach (var issue in issues)
        {
            builder.Add(new Diagnostic(
                issue.Code,
                issue.Code == DefinitionFormIssue.InvalidValue
                    ? DiagnosticSeverity.Error
                    : DiagnosticSeverity.Warning,
                issue.Message,
                source));
        }

        _diagnostics = builder.ToImmutable();
        OnPropertyChanged(nameof(EditorDiagnostics));
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    private string Label(Guid id, LocalizationKey name) => DefinitionLabel.For(id, name, _draft?.Localization);

    private void RaiseCommandStates()
    {
        NewCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }
}
