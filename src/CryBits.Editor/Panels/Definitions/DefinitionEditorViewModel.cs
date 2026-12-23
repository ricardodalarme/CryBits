using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;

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

    /// <summary>A dialogue tree.</summary>
    Dialogue = 4,

    /// <summary>A quest.</summary>
    Quest = 5,

    /// <summary>A content-defined stat.</summary>
    Stat = 6,

    /// <summary>A content-defined vital.</summary>
    Vital = 7,

    /// <summary>A content-defined equipment slot.</summary>
    EquipmentSlot = 8,

    /// <summary>An item category.</summary>
    ItemCategory = 9,

    /// <summary>A damage type.</summary>
    DamageType = 10,

    /// <summary>An item rarity.</summary>
    Rarity = 11,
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
/// The Definitions module: generated property-grid forms for classes, items, NPCs, shops and quests,
/// plus the dialogue node and choice editor.
/// </summary>
/// <remarks>
/// <para>
/// Forms are generated from <see cref="DefinitionFormRegistry"/> descriptors. A built-in definition
/// carries metadata; a module definition gets an automatic reflected form and may replace one field or
/// the whole form.
/// </para>
/// <para>
/// Every mutation is staged through <see cref="IEditorWorkspaceSession"/> as a typed definition edit,
/// together with any localization edit, so undo/redo and saving work the same everywhere. The module
/// reports only form-completeness and editor warnings; content rules remain in <c>ContentValidator</c>.
/// </para>
/// </remarks>
public sealed class DefinitionEditorViewModel : EditorModuleViewModel, IDisposable
{
    private readonly ObservableCollection<DefinitionListEntry> _definitions = [];
    private readonly ImmutableArray<DefinitionEditorKind> _kinds =
    [
        DefinitionEditorKind.Class,
        DefinitionEditorKind.Item,
        DefinitionEditorKind.Npc,
        DefinitionEditorKind.Shop,
        DefinitionEditorKind.Dialogue,
        DefinitionEditorKind.Quest,
        DefinitionEditorKind.Stat,
        DefinitionEditorKind.Vital,
        DefinitionEditorKind.EquipmentSlot,
        DefinitionEditorKind.ItemCategory,
        DefinitionEditorKind.DamageType,
        DefinitionEditorKind.Rarity,
    ];
    private readonly DefinitionFormRegistry _registry;

    private IEditorWorkspaceSession? _session;
    private ContentSnapshot? _draft;
    private DefinitionEditorKind _kind = DefinitionEditorKind.Item;
    private DefinitionListEntry? _selected;
    private object? _loadedDefinition;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;
    private bool _reloading;

    /// <summary>Creates the Definitions module.</summary>
    /// <param name="assetName">Maps an asset identity to the file name shown in pickers.</param>
    /// <param name="registry">The form registry; the editor default when <see langword="null"/>.</param>
    /// <param name="assetThumbnail">Maps an asset identity to an image file preview.</param>
    public DefinitionEditorViewModel(
        Func<AssetId, string?>? assetName = null,
        DefinitionFormRegistry? registry = null,
        Func<AssetId, string?>? assetThumbnail = null)
        : base(
            "definitions",
            "Definitions",
            "Edit classes, items, NPCs, shops, quests and dialogues.")
    {
        _registry = registry ?? DefinitionFormRegistry.Default;
        ClassForm = new DefinitionForm(typeof(ClassDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        ItemForm = new DefinitionForm(typeof(ItemDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        NpcForm = new DefinitionForm(typeof(NpcDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        ShopForm = new DefinitionForm(typeof(ShopDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        QuestForm = new DefinitionForm(typeof(QuestDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        StatForm = new DefinitionForm(typeof(StatDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        VitalForm = new DefinitionForm(typeof(VitalDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        EquipmentSlotForm = new DefinitionForm(typeof(EquipmentSlotDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        ItemCategoryForm = new DefinitionForm(typeof(ItemCategoryDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        DamageTypeForm = new DefinitionForm(typeof(DamageTypeDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        RarityForm = new DefinitionForm(typeof(RarityDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        DialogueForm = new DialogueEditorForm();
        foreach (var form in GeneratedForms)
        {
            form.EditStaged += OnFormEditStaged;
            form.PropertyChanged += OnFormPropertyChanged;
        }

        DialogueForm.EditStaged += OnFormEditStaged;
        DialogueForm.DiagnosticsChanged += OnDialogueDiagnosticsChanged;
        DialogueForm.PropertyChanged += OnFormPropertyChanged;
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
            // A list-box rebind clears its selection while the entry list refreshes. The module already
            // holds a valid selection in that case, so treating the transient null as "start a new
            // definition" would discard the form the author is editing.
            if (value is null &&
                (_reloading || (_selected is not null && _definitions.Any(entry => entry.Id == _selected.Id))))
            {
                return;
            }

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
                RaiseKindFlags();
                Reload();
            }
        }
    }

    /// <summary>The selected kind as a tab index in <see cref="Kinds"/> order.</summary>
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

    /// <summary>Whether the class form is active.</summary>
    public bool IsClassKind => SelectedKind == DefinitionEditorKind.Class;

    /// <summary>Whether the item form is active.</summary>
    public bool IsItemKind => SelectedKind == DefinitionEditorKind.Item;

    /// <summary>Whether the NPC form is active.</summary>
    public bool IsNpcKind => SelectedKind == DefinitionEditorKind.Npc;

    /// <summary>Whether the shop form is active.</summary>
    public bool IsShopKind => SelectedKind == DefinitionEditorKind.Shop;

    /// <summary>Whether the dialogue editor is active.</summary>
    public bool IsDialogueKind => SelectedKind == DefinitionEditorKind.Dialogue;

    /// <summary>Whether the quest form is active.</summary>
    public bool IsQuestKind => SelectedKind == DefinitionEditorKind.Quest;

    /// <summary>Whether the stats page is active.</summary>
    public bool IsStatKind => SelectedKind == DefinitionEditorKind.Stat;

    /// <summary>The live example character values of the stats page.</summary>
    public IReadOnlyList<DefinitionExampleRow> StatExamples => BuildStatExamples();

    /// <summary>Every item and derived stat that uses the selected stat key.</summary>
    public IReadOnlyList<string> StatUsages => BuildStatUsages();

    /// <summary>The class form.</summary>
    public DefinitionForm ClassForm { get; }

    /// <summary>The item form.</summary>
    public DefinitionForm ItemForm { get; }

    /// <summary>The NPC form.</summary>
    public DefinitionForm NpcForm { get; }

    /// <summary>The shop form.</summary>
    public DefinitionForm ShopForm { get; }

    /// <summary>The quest form.</summary>
    public DefinitionForm QuestForm { get; }

    /// <summary>The stat form.</summary>
    public DefinitionForm StatForm { get; }

    /// <summary>The vital form.</summary>
    public DefinitionForm VitalForm { get; }

    /// <summary>The equipment slot form.</summary>
    public DefinitionForm EquipmentSlotForm { get; }

    /// <summary>The item category form.</summary>
    public DefinitionForm ItemCategoryForm { get; }

    /// <summary>The damage type form.</summary>
    public DefinitionForm DamageTypeForm { get; }

    /// <summary>The rarity form.</summary>
    public DefinitionForm RarityForm { get; }

    /// <summary>The dialogue node and choice editor.</summary>
    public DialogueEditorForm DialogueForm { get; }

    /// <summary>The generated property-grid adapter of the active definition, or <see langword="null"/>.</summary>
    public ImmutableRecordAdapter? ActiveAdapter => CurrentGeneratedForm?.Adapter;

    /// <summary>The generated form of the selected kind, or <see langword="null"/> for dialogues.</summary>
    public DefinitionForm? CurrentGeneratedForm => SelectedKind switch
    {
        DefinitionEditorKind.Class => ClassForm,
        DefinitionEditorKind.Item => ItemForm,
        DefinitionEditorKind.Npc => NpcForm,
        DefinitionEditorKind.Shop => ShopForm,
        DefinitionEditorKind.Quest => QuestForm,
        DefinitionEditorKind.Stat => StatForm,
        DefinitionEditorKind.Vital => VitalForm,
        DefinitionEditorKind.EquipmentSlot => EquipmentSlotForm,
        DefinitionEditorKind.ItemCategory => ItemCategoryForm,
        DefinitionEditorKind.DamageType => DamageTypeForm,
        DefinitionEditorKind.Rarity => RarityForm,
        _ => null,
    };

    /// <summary>The form diagnostics of the selected definition.</summary>
    public IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>Whether the selected form edits a definition that does not exist in the draft yet.</summary>
    public bool IsNewSelection => SelectedKind switch
    {
        DefinitionEditorKind.Dialogue => DialogueForm.IsNew,
        _ => CurrentGeneratedForm?.IsNew == true,
    };

    private IEnumerable<DefinitionForm> GeneratedForms =>
        [ClassForm, ItemForm, NpcForm, ShopForm, QuestForm, StatForm, VitalForm, EquipmentSlotForm, ItemCategoryForm, DamageTypeForm, RarityForm];

    /// <summary>Selects the definition a document path addresses.</summary>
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
            case DefinitionKind.Dialogue:
                kind = DefinitionEditorKind.Dialogue;
                break;
            case DefinitionKind.Quest:
                kind = DefinitionEditorKind.Quest;
                break;
            case DefinitionKind.Stat:
                kind = DefinitionEditorKind.Stat;
                break;
            case DefinitionKind.Vital:
                kind = DefinitionEditorKind.Vital;
                break;
            case DefinitionKind.EquipmentSlot:
                kind = DefinitionEditorKind.EquipmentSlot;
                break;
            case DefinitionKind.ItemCategory:
                kind = DefinitionEditorKind.ItemCategory;
                break;
            case DefinitionKind.DamageType:
                kind = DefinitionEditorKind.DamageType;
                break;
            case DefinitionKind.Rarity:
                kind = DefinitionEditorKind.Rarity;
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

    /// <summary>The commit/apply command.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>The remove command.</summary>
    public RelayCommand DeleteCommand { get; }

    /// <summary>The prefix used by diagnostics sources for the selected kind.</summary>
    public string SourcePrefix => _kind switch
    {
        DefinitionEditorKind.Class => "class",
        DefinitionEditorKind.Npc => "npc",
        DefinitionEditorKind.Shop => "shop",
        DefinitionEditorKind.Dialogue => "dialogue",
        DefinitionEditorKind.Quest => "quest",
        DefinitionEditorKind.Stat => "stat",
        DefinitionEditorKind.Vital => "vital",
        DefinitionEditorKind.EquipmentSlot => "slot",
        DefinitionEditorKind.ItemCategory => "category",
        DefinitionEditorKind.DamageType => "damageType",
        DefinitionEditorKind.Rarity => "rarity",
        _ => "item",
    };

    /// <summary>Attaches a workspace session and loads the draft.</summary>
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
        foreach (var form in GeneratedForms)
        {
            form.AttachSession(session);
        }

        DialogueForm.AttachSession(session);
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

        foreach (var form in GeneratedForms)
        {
            form.AttachSession(null);
            form.Clear();
        }

        DialogueForm.AttachSession(null);
        DialogueForm.Clear();
        _draft = null;
        _loadedDefinition = null;
        _definitions.Clear();
        _selected = null;
        OnPropertyChanged(nameof(SelectedDefinition));
        OnPropertyChanged(nameof(ActiveAdapter));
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
        Status = FormattableString.Invariant($"New {SourcePrefix} definition. Fill the fields to add it.");
        RefreshDiagnostics();
        RaiseCommandStates();
    }

    /// <summary>Commits any pending dialogue rows; generated forms stage each edit immediately.</summary>
    public void Save()
    {
        if (_session is null || _draft is null)
        {
            Status = "Open a workspace before editing.";
            return;
        }

        if (SelectedKind == DefinitionEditorKind.Dialogue)
        {
            var staged = DialogueForm.Commit();
            Status = staged ? "Dialogue changes staged." : "No dialogue changes.";
            RefreshDiagnostics();
            return;
        }

        Status = "Changes are staged as you edit.";
    }

    /// <summary>Commits pending edits in the active form, used by keyboard and focus handlers in the view.</summary>
    public void CommitActive()
    {
        if (SelectedKind == DefinitionEditorKind.Dialogue)
        {
            if (DialogueForm.Commit())
            {
                Status = "Dialogue changes staged.";
            }

            RefreshDiagnostics();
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
                    new ContentId<ClassDefinition>(selection.Id)),
                DefinitionEditorKind.Npc => new RemoveDefinitionEdit<NpcDefinition>(
                    new ContentId<NpcDefinition>(selection.Id)),
                DefinitionEditorKind.Shop => new RemoveDefinitionEdit<ShopDefinition>(
                    new ContentId<ShopDefinition>(selection.Id)),
                DefinitionEditorKind.Dialogue => new RemoveDefinitionEdit<DialogueDefinition>(
                    new ContentId<DialogueDefinition>(selection.Id)),
                DefinitionEditorKind.Quest => new RemoveDefinitionEdit<QuestDefinition>(
                    new ContentId<QuestDefinition>(selection.Id)),
                DefinitionEditorKind.Stat => new RemoveDefinitionEdit<StatDefinition>(
                    new ContentId<StatDefinition>(selection.Id)),
                DefinitionEditorKind.Vital => new RemoveDefinitionEdit<VitalDefinition>(
                    new ContentId<VitalDefinition>(selection.Id)),
                DefinitionEditorKind.EquipmentSlot => new RemoveDefinitionEdit<EquipmentSlotDefinition>(
                    new ContentId<EquipmentSlotDefinition>(selection.Id)),
                DefinitionEditorKind.ItemCategory => new RemoveDefinitionEdit<ItemCategoryDefinition>(
                    new ContentId<ItemCategoryDefinition>(selection.Id)),
                DefinitionEditorKind.DamageType => new RemoveDefinitionEdit<DamageTypeDefinition>(
                    new ContentId<DamageTypeDefinition>(selection.Id)),
                DefinitionEditorKind.Rarity => new RemoveDefinitionEdit<RarityDefinition>(
                    new ContentId<RarityDefinition>(selection.Id)),
                _ => new RemoveDefinitionEdit<ItemDefinition>(
                    new ContentId<ItemDefinition>(selection.Id)),
            };
            _session.Apply(edit);
            var usageSuffix = _kind == DefinitionEditorKind.Stat && StatUsages is { Count: > 0 } usages
                ? FormattableString.Invariant($" Used by: {string.Join("; ", usages)}.")
                : string.Empty;
            Status = FormattableString.Invariant($"Staged removal of {selection.Label}.{usageSuffix}");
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
        foreach (var form in GeneratedForms)
        {
            form.EditStaged -= OnFormEditStaged;
            form.PropertyChanged -= OnFormPropertyChanged;
        }

        DialogueForm.EditStaged -= OnFormEditStaged;
        DialogueForm.DiagnosticsChanged -= OnDialogueDiagnosticsChanged;
        DialogueForm.PropertyChanged -= OnFormPropertyChanged;
        DetachSession();
        foreach (var form in GeneratedForms)
        {
            form.DetachSession();
        }
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload(reloadForm: false);

    private void OnFormEditStaged(object? sender, EventArgs e)
    {
        RefreshDiagnostics();
        EditStaged?.Invoke(this, EventArgs.Empty);
    }

    private void OnDialogueDiagnosticsChanged(object? sender, EventArgs e) => RefreshDiagnostics();

    private void OnFormPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DefinitionForm.Adapter) or nameof(DefinitionForm.HasDefinition))
        {
            OnPropertyChanged(nameof(ActiveAdapter));
        }

        if (e.PropertyName is nameof(DefinitionForm.IsNew) or nameof(DialogueEditorForm.IsNew))
        {
            OnPropertyChanged(nameof(IsNewSelection));
        }
    }

    private void Reload() => Reload(reloadForm: true);

    private void Reload(bool reloadForm)
    {
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot)
            ? snapshot
            : null;

        var activeForm = CurrentGeneratedForm;
        var applying = activeForm?.IsApplying == true || DialogueForm.IsApplying;
        var previousId = _selected?.Id ?? (applying && ActiveId() is var applyingId && applyingId != Guid.Empty
            ? applyingId
            : (Guid?)null);
        var keepNewForm = !reloadForm && IsNewSelection && _selected is null;

        _reloading = true;
        try
        {
            _definitions.Clear();
            if (_draft is not null)
            {
                PopulateEntries(_draft);
            }
        }
        finally
        {
            _reloading = false;
        }

        var current = previousId is { } id
            ? _definitions.FirstOrDefault(entry => entry.Id == id)
            : null;
        if (current is null && !applying && !keepNewForm)
        {
            current = _definitions.FirstOrDefault();
        }

        var selectionChanged = current?.Id != _selected?.Id;
        if (current is not null || applying)
        {
            _selected = current;
            OnPropertyChanged(nameof(SelectedDefinition));
        }
        else if (!keepNewForm)
        {
            _selected = null;
            OnPropertyChanged(nameof(SelectedDefinition));
        }

        OnPropertyChanged(nameof(IsNewSelection));
        OnPropertyChanged(nameof(ActiveAdapter));

        if (applying)
        {
            RefreshDiagnostics();
            RaiseCommandStates();
            return;
        }

        if (_selected is null)
        {
            if (reloadForm || !keepNewForm)
            {
                LoadNewForm();
            }
            else
            {
                SyncForms(null, force: false);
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
                LoadForm(definition, _selected);
            }
            else
            {
                SyncForms(definition, force: false);
            }
        }

        OnPropertyChanged(nameof(ActiveAdapter));
        RefreshDiagnostics();
        RaiseCommandStates();
    }

    private Guid ActiveId()
    {
        if (SelectedKind == DefinitionEditorKind.Dialogue)
        {
            return DialogueForm.Id;
        }

        return CurrentGeneratedForm?.Id ?? Guid.Empty;
    }

    private void PopulateEntries(ContentSnapshot draft)
    {
        switch (_kind)
        {
            case DefinitionEditorKind.Class:
                foreach (var definition in draft.Definitions.Classes.Items)
                {
                    AddEntry(DefinitionEditorKind.Class, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.Npc:
                foreach (var definition in draft.Definitions.Npcs.Items)
                {
                    AddEntry(DefinitionEditorKind.Npc, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.Shop:
                foreach (var definition in draft.Definitions.Shops.Items)
                {
                    AddEntry(DefinitionEditorKind.Shop, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.Dialogue:
                foreach (var definition in draft.Definitions.Get<DialogueDefinition>().Items)
                {
                    _definitions.Add(new DefinitionListEntry(
                        DefinitionEditorKind.Dialogue,
                        definition.Id.Value,
                        DialogueLabel.For(definition, draft.Localization)));
                }

                break;

            case DefinitionEditorKind.Quest:
                foreach (var definition in draft.Definitions.Get<QuestDefinition>().Items)
                {
                    AddEntry(DefinitionEditorKind.Quest, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.Stat:
                foreach (var definition in draft.Definitions.Stats.Items)
                {
                    AddEntry(DefinitionEditorKind.Stat, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.Vital:
                foreach (var definition in draft.Definitions.Vitals.Items)
                {
                    AddEntry(DefinitionEditorKind.Vital, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.EquipmentSlot:
                foreach (var definition in draft.Definitions.EquipmentSlots.Items)
                {
                    AddEntry(DefinitionEditorKind.EquipmentSlot, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.ItemCategory:
                foreach (var definition in draft.Definitions.ItemCategories.Items)
                {
                    AddEntry(DefinitionEditorKind.ItemCategory, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.DamageType:
                foreach (var definition in draft.Definitions.DamageTypes.Items)
                {
                    AddEntry(DefinitionEditorKind.DamageType, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionEditorKind.Rarity:
                foreach (var definition in draft.Definitions.Rarities.Items)
                {
                    AddEntry(DefinitionEditorKind.Rarity, definition.Id.Value, definition.Name);
                }

                break;

            default:
                foreach (var definition in draft.Definitions.Items.Items)
                {
                    AddEntry(DefinitionEditorKind.Item, definition.Id.Value, definition.Name);
                }

                break;
        }
    }

    private void AddEntry(DefinitionEditorKind kind, Guid id, LocalizationKey name) =>
        _definitions.Add(new DefinitionListEntry(kind, id, DefinitionLabel.For(id, name, _draft?.Localization)));

    private object? FindDefinition(DefinitionListEntry entry)
    {
        if (_draft is null)
        {
            return null;
        }

        switch (_kind)
        {
            case DefinitionEditorKind.Class:
                return _draft.Definitions.Classes.TryGet(new ContentId<ClassDefinition>(entry.Id), out var classDefinition)
                    ? classDefinition
                    : null;
            case DefinitionEditorKind.Npc:
                return _draft.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(entry.Id), out var npc)
                    ? npc
                    : null;
            case DefinitionEditorKind.Shop:
                return _draft.Definitions.Shops.TryGet(new ContentId<ShopDefinition>(entry.Id), out var shop)
                    ? shop
                    : null;
            case DefinitionEditorKind.Dialogue:
                return _draft.Definitions.Get<DialogueDefinition>()
                    .TryGet(new ContentId<DialogueDefinition>(entry.Id), out var dialogue)
                    ? dialogue
                    : null;
            case DefinitionEditorKind.Quest:
                return _draft.Definitions.Get<QuestDefinition>()
                    .TryGet(new ContentId<QuestDefinition>(entry.Id), out var quest)
                    ? quest
                    : null;
            case DefinitionEditorKind.Stat:
                return _draft.Definitions.Stats.TryGet(new ContentId<StatDefinition>(entry.Id), out var stat)
                    ? stat
                    : null;
            case DefinitionEditorKind.Vital:
                return _draft.Definitions.Vitals.TryGet(new ContentId<VitalDefinition>(entry.Id), out var vital)
                    ? vital
                    : null;
            case DefinitionEditorKind.EquipmentSlot:
                return _draft.Definitions.EquipmentSlots.TryGet(new ContentId<EquipmentSlotDefinition>(entry.Id), out var slot)
                    ? slot
                    : null;
            case DefinitionEditorKind.ItemCategory:
                return _draft.Definitions.ItemCategories.TryGet(new ContentId<ItemCategoryDefinition>(entry.Id), out var category)
                    ? category
                    : null;
            case DefinitionEditorKind.DamageType:
                return _draft.Definitions.DamageTypes.TryGet(new ContentId<DamageTypeDefinition>(entry.Id), out var damageType)
                    ? damageType
                    : null;
            case DefinitionEditorKind.Rarity:
                return _draft.Definitions.Rarities.TryGet(new ContentId<RarityDefinition>(entry.Id), out var rarity)
                    ? rarity
                    : null;
            default:
                return _draft.Definitions.Items.TryGet(new ContentId<ItemDefinition>(entry.Id), out var item)
                    ? item
                    : null;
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

        var definition = FindDefinition(_selected);
        if (definition is null)
        {
            LoadNewForm();
            return;
        }

        LoadForm(definition, _selected);
        RefreshDiagnostics();
    }

    private void LoadForm(object definition, DefinitionListEntry entry)
    {
        _loadedDefinition = definition;
        if (_kind == DefinitionEditorKind.Dialogue)
        {
            DialogueForm.LoadExisting((DialogueDefinition)definition, _draft!);
            OnPropertyChanged(nameof(ActiveAdapter));
            RefreshDiagnostics();
            return;
        }

        var form = CurrentGeneratedForm;
        if (form is not null)
        {
            form.Sync(_draft, definition, sameId: true);
            form.LoadExisting(definition);
        }

        OnPropertyChanged(nameof(ActiveAdapter));
        RefreshDiagnostics();
    }

    private void SyncForms(object? definition, bool force)
    {
        if (_kind == DefinitionEditorKind.Dialogue)
        {
            DialogueForm.Sync(_draft, definition as DialogueDefinition, force);
            if (_selected is null && definition is null)
            {
                DialogueForm.RefreshChoices();
            }

            OnPropertyChanged(nameof(ActiveAdapter));
            return;
        }

        var form = CurrentGeneratedForm;
        if (form is not null)
        {
            if (definition is not null)
            {
                form.Sync(_draft, definition, sameId: true);
            }
            else if (form.HasDefinition)
            {
                form.Sync(_draft, null, sameId: true);
            }

            OnPropertyChanged(nameof(ActiveAdapter));
        }
    }

    private void LoadNewForm()
    {
        if (_draft is null)
        {
            return;
        }

        _loadedDefinition = null;
        if (_kind == DefinitionEditorKind.Dialogue)
        {
            DialogueForm.StartNew(_draft);
            OnPropertyChanged(nameof(ActiveAdapter));
            OnPropertyChanged(nameof(IsNewSelection));
            RefreshDiagnostics();
            return;
        }

        var form = CurrentGeneratedForm;
        if (form is not null)
        {
            form.Sync(_draft, null, sameId: true);
            form.StartNew();
        }

        OnPropertyChanged(nameof(ActiveAdapter));
        OnPropertyChanged(nameof(IsNewSelection));
        RefreshDiagnostics();
    }

    private void RefreshDiagnostics()
    {
        var issues = _kind == DefinitionEditorKind.Dialogue
            ? DialogueForm.Issues
            : CurrentGeneratedForm is { IsPristine: false } form ? form.Issues : [];
        var id = _kind == DefinitionEditorKind.Dialogue
            ? DialogueForm.Id
            : CurrentGeneratedForm?.Id ?? Guid.Empty;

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
        OnPropertyChanged(nameof(StatExamples));
        OnPropertyChanged(nameof(StatUsages));
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseKindFlags()
    {
        OnPropertyChanged(nameof(IsClassKind));
        OnPropertyChanged(nameof(IsItemKind));
        OnPropertyChanged(nameof(IsNpcKind));
        OnPropertyChanged(nameof(IsShopKind));
        OnPropertyChanged(nameof(IsDialogueKind));
        OnPropertyChanged(nameof(IsQuestKind));
        OnPropertyChanged(nameof(IsStatKind));
        OnPropertyChanged(nameof(SourcePrefix));
        OnPropertyChanged(nameof(CurrentGeneratedForm));
    }

    private IReadOnlyList<DefinitionExampleRow> BuildStatExamples()
    {
        var definitions = _draft?.Definitions;
        if (definitions is null || definitions.Stats.Count == 0)
        {
            return [];
        }

        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        var attributes = definitions.Classes.Items.Count > 0
            ? definitions.Classes.Items[0].BaseStats
            : StatBlock.Zero;
        values["strength"] = attributes.Strength;
        values["endurance"] = attributes.Endurance;
        values["intelligence"] = attributes.Intelligence;
        values["agility"] = attributes.Agility;
        values["will"] = attributes.Will;
        values["level"] = 1;

        var all = definitions.Stats.All;
        var count = Math.Min(all.Length, StatDefinition.MaxCount);
        for (var index = 0; index < count; index++)
        {
            var definition = all[index];
            if (!definition.IsDerived)
            {
                values[definition.Key] = Math.Clamp(
                    definition.StartingValue,
                    definition.Minimum,
                    definition.Maximum);
            }
        }

        var resolved = new bool[count];
        for (var pass = 0; pass <= count; pass++)
        {
            var progress = false;
            for (var index = 0; index < count; index++)
            {
                var definition = all[index];
                if (!definition.IsDerived || resolved[index] || definition.Formula is not { } formula)
                {
                    continue;
                }

                if (StatFormula.TryEvaluate(formula, values, out var value))
                {
                    values[definition.Key] = Math.Clamp(value, definition.Minimum, definition.Maximum);
                    resolved[index] = true;
                    progress = true;
                }
            }

            if (!progress)
            {
                break;
            }
        }

        var rows = new List<DefinitionExampleRow>(BuiltInStats.Keys.Length + count);
        foreach (var key in BuiltInStats.Keys)
        {
            rows.Add(new DefinitionExampleRow(
                ExampleName(BuiltInStats.NameKey(key), key),
                values.GetValueOrDefault(key).ToString(CultureInfo.InvariantCulture)));
        }

        var ordered = new List<(StatDefinition Definition, int Index)>(count);
        for (var index = 0; index < count; index++)
        {
            ordered.Add((all[index], index));
        }

        ordered.Sort(static (left, right) =>
        {
            var comparison = left.Definition.SortOrder.CompareTo(right.Definition.SortOrder);
            return comparison != 0 ? comparison : left.Definition.Id.CompareTo(right.Definition.Id);
        });
        foreach (var (definition, index) in ordered)
        {
            var value = definition.IsDerived && !resolved[index]
                ? "?"
                : values.GetValueOrDefault(definition.Key).ToString(CultureInfo.InvariantCulture);
            rows.Add(new DefinitionExampleRow(ExampleName(definition.Name, definition.Key), value));
        }

        return rows;
    }

    private IReadOnlyList<string> BuildStatUsages()
    {
        if (_draft is null || _selected is null || FindDefinition(_selected) is not StatDefinition selected)
        {
            return [];
        }

        var key = selected.Key;
        var usages = new List<string>();
        foreach (var item in _draft.Definitions.Items.Items)
        {
            foreach (var modifier in item.StatModifiers)
            {
                if (string.Equals(modifier.StatKey, key, StringComparison.Ordinal))
                {
                    usages.Add(FormattableString.Invariant(
                        $"Item: {ExampleName(item.Name, item.Id.Value.ToString("D", CultureInfo.InvariantCulture))}"));
                    break;
                }
            }
        }

        foreach (var definition in _draft.Definitions.Stats.Items)
        {
            if (definition.Id == selected.Id
                || definition.Formula is not { } formula
                || !StatFormula.TryValidate(formula, out var identifiers, out _)
                || !identifiers.Contains(key))
            {
                continue;
            }

            usages.Add(FormattableString.Invariant(
                $"Stat: {ExampleName(definition.Name, definition.Key)} (formula)"));
        }

        usages.Sort(StringComparer.Ordinal);
        return usages;
    }

    private string ExampleName(LocalizationKey name, string fallback)
    {
        var text = _draft?.Localization.Get(name) ?? string.Empty;
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }

    private void RaiseCommandStates()
    {
        NewCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }
}
