using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Rules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Cutscenes;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Effects;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>One entry in the definition list.</summary>
/// <param name="Kind">The definition kind.</param>
/// <param name="Id">The definition identity.</param>
/// <param name="Label">The display label.</param>
public sealed record DefinitionListEntry(ContentType Kind, Guid Id, string Label)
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
/// Every mutation is staged through <see cref="IProjectSession"/> as a typed definition edit,
/// together with any localization edit, so undo/redo and saving work the same everywhere. The module
/// reports only form-completeness and editor warnings; content rules remain in <c>ContentValidator</c>.
/// </para>
/// </remarks>
public sealed class DefinitionEditorViewModel : EditorModuleViewModel, IDisposable
{
    /// <summary>The built-in types edited here, one tab each.</summary>
    public static IReadOnlyList<ContentType> BuiltInKinds { get; } =
    // Events have a screen of their own shape, so their tab comes last.
    [
        .. ContentType
            .BuiltIn.Where(static type => !type.OwnScreen)
            .OrderBy(static type => type.RecordType == typeof(EventDefinition)),
    ];

    private readonly ObservableCollection<DefinitionListEntry> _definitions = [];
    private readonly List<ContentType> _kinds = [.. BuiltInKinds];
    private readonly Dictionary<Type, DefinitionForm> _forms = [];
    private readonly DefinitionFormRegistry _registry;
    private readonly Func<AssetId, string?>? _assetName;
    private readonly Func<AssetId, string?>? _assetThumbnail;

    private IProjectSession? _session;
    private ContentSnapshot? _draft;
    private ContentType _kind = ContentType.Of<ItemDefinition>();
    private DefinitionListEntry? _selected;
    private object? _loadedDefinition;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;
    private bool _reloading;
    private string _search = string.Empty;

    /// <summary>Creates the Definitions module.</summary>
    /// <param name="assetName">Maps an asset identity to the file name shown in pickers.</param>
    /// <param name="registry">The form registry; the editor default when <see langword="null"/>.</param>
    /// <param name="assetThumbnail">Maps an asset identity to an image file preview.</param>
    /// <param name="images">The pictures of the open game, for the effect preview.</param>
    /// <param name="projectFolder">The open game folder, where graph places are kept.</param>
    public DefinitionEditorViewModel(
        Func<AssetId, string?>? assetName = null,
        DefinitionFormRegistry? registry = null,
        Func<AssetId, string?>? assetThumbnail = null,
        EditorAssetImageSource? images = null,
        Func<string?>? projectFolder = null
    )
        : base("definitions", "Definitions", "Edit classes, items, NPCs, shops, quests and dialogues.")
    {
        _registry = registry ?? DefinitionFormRegistry.Default;
        _assetName = assetName;
        _assetThumbnail = assetThumbnail;
        EffectPreview = new EffectPreviewViewModel(
            () => (_draft, IsEffectKind ? Form<VisualEffectDefinition>()?.Record as VisualEffectDefinition : null),
            images ?? EditorAssetImageSource.Empty
        );
        CutscenePreview = new CutscenePreviewViewModel(
            () => (_draft, IsCutsceneKind ? Form<CutsceneDefinition>() : null),
            images ?? EditorAssetImageSource.Empty
        );
        foreach (var type in BuiltInKinds)
        {
            if (type.RecordType != typeof(DialogueDefinition) && type.RecordType != typeof(EventDefinition))
            {
                _forms.Add(
                    type.RecordType,
                    new DefinitionForm(type.RecordType, _registry, assetName: assetName, assetThumbnail: assetThumbnail)
                );
            }
        }

        DialogueForm = new DialogueEditorForm();
        DialogueGraph = new DialogueGraph(DialogueForm, projectFolder ?? (static () => null));
        EventForm = new EventEditorForm(assetName);
        EventForm.EditStaged += OnFormEditStaged;
        foreach (var form in GeneratedForms)
        {
            form.EditStaged += OnFormEditStaged;
            form.PropertyChanged += OnFormPropertyChanged;
        }

        DialogueForm.EditStaged += OnFormEditStaged;
        DialogueForm.DiagnosticsChanged += OnDialogueDiagnosticsChanged;
        DialogueForm.PropertyChanged += OnFormPropertyChanged;
        RollLootCommand = new RelayCommand(RollLoot, () => _session is not null);
        NewCommand = new RelayCommand(StartNew, () => _session is not null);
        SaveCommand = new RelayCommand(Save, () => _session is not null);
        DeleteCommand = new AsyncRelayCommand(
            RequestDeleteAsync,
            () => _session is not null && SelectedDefinition is not null,
            exception => Status = exception.Message
        );
        NewFromPresetCommand = new RelayCommand(NewFromPreset, () => _session is not null);
        DuplicateCommand = new RelayCommand(Duplicate, () => _session is not null && SelectedDefinition is not null);
    }

    /// <summary>The effects a new one can start from.</summary>
    public IReadOnlyList<EffectPreset> EffectPresets => EffectPreset.All;

    /// <summary>The preset <see cref="NewFromPresetCommand"/> copies.</summary>
    public EffectPreset SelectedPreset
    {
        get;
        set
        {
            // A list being rebuilt reports no choice for a moment.
            if (value is not null)
            {
                SetProperty(ref field, value);
            }
        }
    } = EffectPreset.All[0];

    /// <summary>Adds an effect made from the chosen preset.</summary>
    public RelayCommand NewFromPresetCommand { get; }

    /// <summary>Adds a copy of the selected effect.</summary>
    public RelayCommand DuplicateCommand { get; }

    /// <summary>Lists only the definitions whose name has this in it.</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value ?? string.Empty))
            {
                Reload(reloadForm: false);
            }
        }
    }

    /// <summary>The live preview of the visual effect being edited.</summary>
    public EffectPreviewViewModel EffectPreview { get; }

    /// <summary>Whether visual effects are being edited.</summary>
    public bool IsEffectKind => _kind == ContentType.Of<VisualEffectDefinition>();

    /// <summary>The time line and picture of the cutscene being edited.</summary>
    public CutscenePreviewViewModel CutscenePreview { get; }

    /// <summary>Whether cutscenes are being edited.</summary>
    public bool IsCutsceneKind => _kind == ContentType.Of<CutsceneDefinition>();

    /// <summary>The definition kinds the module can author, including definition types modules add.</summary>
    public IReadOnlyList<ContentType> Kinds => _kinds;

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
            if (
                value is null
                && (_reloading || (_selected is not null && _definitions.Any(entry => entry.Id == _selected.Id)))
            )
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
    public ContentType SelectedKind
    {
        get => _kind;
        set
        {
            if (SetProperty(ref _kind, value))
            {
                _selected = null;
                _search = string.Empty;
                OnPropertyChanged(nameof(Search));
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
            if ((uint)value < (uint)_kinds.Count)
            {
                SelectedKind = _kinds[value];
            }
        }
    }

    /// <summary>Whether the dialogue editor is active.</summary>
    public bool IsDialogueKind => SelectedKind == ContentType.Of<DialogueDefinition>();

    /// <summary>Whether the event editor is active.</summary>
    public bool IsEventKind => SelectedKind == ContentType.Of<EventDefinition>();

    /// <summary>Whether a generated form is active rather than a purpose-built editor.</summary>
    public bool IsGeneratedKind => !IsDialogueKind && !IsEventKind;

    /// <summary>The event editor.</summary>
    public EventEditorForm EventForm { get; }

    /// <summary>Whether the stats page is active.</summary>
    public bool IsStatKind => SelectedKind == ContentType.Of<StatDefinition>();

    /// <summary>The live example character values of the stats page.</summary>
    public IReadOnlyList<DefinitionExampleRow> StatExamples => BuildStatExamples();

    /// <summary>Every item and derived stat that uses the selected stat key.</summary>
    public IReadOnlyList<string> StatUsages => BuildStatUsages();

    /// <summary>The generated form of a definition type.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    public DefinitionForm Form<T>()
        where T : Definition<T> => _forms[typeof(T)];

    /// <summary>Whether the selection drops loot that can be test rolled.</summary>
    public bool CanRollLoot =>
        SelectedKind == ContentType.Of<LootTableDefinition>() || SelectedKind == ContentType.Of<NpcDefinition>();

    /// <summary>What the last test roll gave, one line per item.</summary>
    public IReadOnlyList<string> LootRollLines { get; private set; } = [];

    /// <summary>Rolls the selected loot source many times.</summary>
    public RelayCommand RollLootCommand { get; }

    /// <summary>The dialogue node and choice editor.</summary>
    public DialogueEditorForm DialogueForm { get; }

    /// <summary>The same dialogue drawn as a graph.</summary>
    public DialogueGraph DialogueGraph { get; }

    /// <summary>The generated property-grid adapter of the active definition, or <see langword="null"/>.</summary>
    public ImmutableRecordAdapter? ActiveAdapter => CurrentGeneratedForm?.Adapter;

    /// <summary>The generated form of the selected kind, or <see langword="null"/> for dialogues and events.</summary>
    public DefinitionForm? CurrentGeneratedForm => _forms.GetValueOrDefault(_kind.RecordType);

    /// <summary>The form diagnostics of the selected definition.</summary>
    public override IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>Whether the selected form edits a definition that does not exist in the draft yet.</summary>
    public bool IsNewSelection =>
        SelectedKind == ContentType.Of<DialogueDefinition>() ? DialogueForm.IsNew
        : SelectedKind == ContentType.Of<EventDefinition>() ? EventForm.IsNew
        : CurrentGeneratedForm?.IsNew == true;

    private IEnumerable<DefinitionForm> GeneratedForms => _forms.Values;

    /// <summary>Selects the definition a document path addresses.</summary>
    public bool Select(DocumentPath path)
    {
        if (path.Kind != DocumentKind.Definition)
        {
            return false;
        }

        var kind = _kinds.FirstOrDefault(candidate => candidate == path.Type);
        if (kind is not { } selectedKind)
        {
            return false;
        }

        if (SelectedKind != selectedKind)
        {
            SelectedKind = selectedKind;
        }

        var entry = _definitions.FirstOrDefault(candidate => candidate.Id == path.Id);
        if (entry is null)
        {
            return false;
        }

        SelectedDefinition = entry;
        return true;
    }

    /// <inheritdoc />
    public override bool Handles(DocumentPath path) =>
        path.Kind == DocumentKind.Definition && path.Type != ContentType.Of<TilesetDefinition>();

    /// <inheritdoc />
    public override void Reveal(DocumentPath path) => Select(path);

    /// <inheritdoc />
    public override string? NameOf(DocumentPath path) =>
        _draft is null || path.Type is not { } type ? null : DefinitionNames.Find(_draft, type, path.Id);

    /// <summary>The create command.</summary>
    public RelayCommand NewCommand { get; }

    /// <summary>The commit/apply command.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>The remove command.</summary>
    public AsyncRelayCommand DeleteCommand { get; }

    /// <summary>The prefix used by diagnostics sources for the selected kind.</summary>
    public string SourcePrefix => _kind.Name;

    /// <summary>Attaches a workspace session and loads the draft.</summary>
    public override void AttachSession(IProjectSession session)
    {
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
        EventForm.AttachSession(session);
        Reload();
    }

    /// <summary>Detaches the current session, if any.</summary>
    public void DetachSession()
    {
        _session?.StateChanged -= OnSessionStateChanged;
        _session = null;

        foreach (var form in GeneratedForms)
        {
            form.AttachSession(null);
            form.Clear();
        }

        foreach (var type in _forms.Keys.Where(static type => !ContentType.Of(type).IsBuiltIn).ToArray())
        {
            _forms[type].EditStaged -= OnFormEditStaged;
            _forms[type].PropertyChanged -= OnFormPropertyChanged;
            _forms.Remove(type);
        }

        DialogueForm.AttachSession(null);
        DialogueForm.Clear();
        DialogueGraph.Forget();
        EventForm.AttachSession(null);
        EventForm.Clear();
        _draft = null;
        _kinds.Clear();
        _kinds.AddRange(BuiltInKinds);
        if (!_kind.IsBuiltIn)
        {
            _kind = ContentType.Of<ItemDefinition>();
            OnPropertyChanged(nameof(SelectedKind));
            RaiseKindFlags();
        }

        OnPropertyChanged(nameof(Kinds));
        OnPropertyChanged(nameof(SelectedKindIndex));
        _loadedDefinition = null;
        _definitions.Clear();
        _selected = null;
        OnPropertyChanged(nameof(SelectedDefinition));
        OnPropertyChanged(nameof(ActiveAdapter));
        _diagnostics = [];
        RaiseDiagnosticsChanged();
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

        if (SelectedKind == ContentType.Of<DialogueDefinition>())
        {
            var staged = DialogueForm.Commit();
            Status = staged ? "Dialogue changes staged." : "No dialogue changes.";
            RefreshDiagnostics();
            return;
        }

        if (SelectedKind == ContentType.Of<EventDefinition>())
        {
            Status = EventForm.Commit() ? "Event added." : "Changes are staged as you edit.";
            return;
        }

        Status = "Changes are staged as you edit.";
    }

    /// <summary>Commits pending edits in the active form, used by keyboard and focus handlers in the view.</summary>
    public void CommitActive()
    {
        if (SelectedKind == ContentType.Of<DialogueDefinition>())
        {
            if (DialogueForm.Commit())
            {
                Status = "Dialogue changes staged.";
            }

            RefreshDiagnostics();
        }
    }

    private void NewFromPreset()
    {
        Search = string.Empty;
        AddEffect(SelectedPreset.Template, SelectedPreset.Name);
    }

    private void Duplicate()
    {
        if (
            SelectedDefinition is { } selection
            && Form<VisualEffectDefinition>().Record is VisualEffectDefinition effect
        )
        {
            Search = string.Empty;
            AddEffect(effect, selection.Label + " copy");
        }
    }

    // A new effect with its own name, as one step to undo.
    private void AddEffect(VisualEffectDefinition template, string name)
    {
        if (_session is null || _draft is null || !IsEffectKind)
        {
            return;
        }

        // Two effects with one name cannot be told apart where one is chosen.
        var stem = name;
        for (var number = 2; _definitions.Any(entry => entry.Label == name); number++)
        {
            name = FormattableString.Invariant($"{stem} {number}");
        }

        var (key, text) = GameText.Write(_draft.Localization, LocalizationKey.Empty, name, "effect", "name");
        var id = Guid.CreateVersion7();
        var added = DefinitionEdit.Add(template with { Id = new ContentId<VisualEffectDefinition>(id), Name = key });
        _session.ApplyAll(text is null ? [added] : [text, added]);
        Reload(reloadForm: false);
        SelectedDefinition = _definitions.FirstOrDefault(entry => entry.Id == id) ?? SelectedDefinition;
        Status = FormattableString.Invariant($"Added {name}.");
        RaiseEditStaged();
    }

    private async Task RequestDeleteAsync()
    {
        if (_draft is null || SelectedDefinition is not { } selection)
        {
            Delete();
            return;
        }

        var usedBy = DefinitionNames.UsesOf(_draft, _kind, selection.Id);
        if (await ConfirmDeleteAsync(selection.Label, _kind.Title.ToLowerInvariant(), usedBy).ConfigureAwait(true))
        {
            Delete();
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
            var edit = DefinitionEdit.Remove(_kind, selection.Id);
            var usageSuffix =
                _kind == ContentType.Of<StatDefinition>() && StatUsages is { Count: > 0 } usages
                    ? FormattableString.Invariant($" Used by: {string.Join("; ", usages)}.")
                    : string.Empty;
            _session.Apply(edit);
            Status = FormattableString.Invariant($"Staged removal of {selection.Label}.{usageSuffix}");
            RaiseEditStaged();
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

        foreach (var form in _forms.Values)
        {
            form.DetachSession();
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
        RaiseEditStaged();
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

    private void SynchronizeModuleKindsAndForms()
    {
        var catalogs = _draft?.Definitions.ModuleCatalogs.ToArray() ?? [];
        var desiredTypes = catalogs.Select(static catalog => catalog.DefinitionType).ToHashSet();
        foreach (
            var type in _forms
                .Keys.Where(type => !ContentType.Of(type).IsBuiltIn && !desiredTypes.Contains(type))
                .ToArray()
        )
        {
            var form = _forms[type];
            form.EditStaged -= OnFormEditStaged;
            form.PropertyChanged -= OnFormPropertyChanged;
            form.AttachSession(null);
            form.Clear();
            form.DetachSession();
            _forms.Remove(type);
        }

        foreach (var type in catalogs.Select(static catalog => catalog.DefinitionType))
        {
            if (_forms.ContainsKey(type))
            {
                continue;
            }

            var form = new DefinitionForm(type, _registry, assetName: _assetName, assetThumbnail: _assetThumbnail);
            form.EditStaged += OnFormEditStaged;
            form.PropertyChanged += OnFormPropertyChanged;
            form.AttachSession(_session);
            _forms.Add(type, form);
        }

        var next = new List<ContentType>(BuiltInKinds.Count + catalogs.Length);
        next.AddRange(BuiltInKinds);
        next.AddRange(
            catalogs
                .Select(static catalog => ContentType.Of(catalog.DefinitionType))
                .OrderBy(static kind => kind.Name, StringComparer.Ordinal)
        );
        if (_kinds.SequenceEqual(next))
        {
            return;
        }

        if (!next.Contains(_kind) && next.Count > 0)
        {
            _kind = next[0];
            OnPropertyChanged(nameof(SelectedKind));
            RaiseKindFlags();
        }

        _kinds.Clear();
        _kinds.AddRange(next);
        OnPropertyChanged(nameof(Kinds));
        OnPropertyChanged(nameof(SelectedKindIndex));
    }

    private void Reload(bool reloadForm)
    {
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot) ? snapshot : null;

        SynchronizeModuleKindsAndForms();
        var activeForm = CurrentGeneratedForm;
        var applying = activeForm?.IsApplying == true || DialogueForm.IsApplying;
        var previousId = _selected?.Id
            ?? (applying && ActiveId() is var applyingId && applyingId != Guid.Empty ? applyingId : (Guid?)null);
        var keepNewForm = !reloadForm && IsNewSelection && _selected is null;

        _reloading = true;
        try
        {
            _definitions.Clear();
            if (_draft is not null)
            {
                PopulateEntries(_draft);
                for (var index = _definitions.Count - 1; index >= 0; index--)
                {
                    // The one being edited stays, whatever its name becomes.
                    if (
                        !_definitions[index].Label.Contains(_search, StringComparison.CurrentCultureIgnoreCase)
                        && _definitions[index].Id != previousId
                    )
                    {
                        _definitions.RemoveAt(index);
                    }
                }
            }
        }
        finally
        {
            _reloading = false;
        }

        var current = previousId is { } id ? _definitions.FirstOrDefault(entry => entry.Id == id) : null;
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
                LoadForm(definition);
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
        if (SelectedKind == ContentType.Of<DialogueDefinition>())
        {
            return DialogueForm.Id;
        }

        if (SelectedKind == ContentType.Of<EventDefinition>())
        {
            return EventForm.Id;
        }

        return CurrentGeneratedForm?.Id ?? Guid.Empty;
    }

    private void PopulateEntries(ContentSnapshot draft)
    {
        foreach (var definition in _kind.Items(draft.Definitions))
        {
            var id = _kind.IdOf(definition);
            if (definition is DialogueDefinition dialogue)
            {
                _definitions.Add(new DefinitionListEntry(_kind, id, DialogueLabel.For(dialogue, draft.Localization)));
                continue;
            }

            AddEntry(_kind, id, DefinitionForm.ReadName(definition));
        }
    }

    private void AddEntry(ContentType kind, Guid id, LocalizationKey name) =>
        _definitions.Add(new DefinitionListEntry(kind, id, DefinitionLabel.For(id, name, _draft?.Localization)));

    private object? FindDefinition(DefinitionListEntry entry) =>
        _draft is null
            ? null
            : _kind.Items(_draft.Definitions).FirstOrDefault(definition => _kind.IdOf(definition) == entry.Id);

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

        LoadForm(definition);
        RefreshDiagnostics();
    }

    private void LoadForm(object definition)
    {
        _loadedDefinition = definition;
        if (_kind == ContentType.Of<DialogueDefinition>())
        {
            DialogueForm.LoadExisting((DialogueDefinition)definition, _draft!);
            OnPropertyChanged(nameof(ActiveAdapter));
            RefreshDiagnostics();
            return;
        }

        if (_kind == ContentType.Of<EventDefinition>())
        {
            EventForm.Load((EventDefinition)definition, _draft!);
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
        if (_kind == ContentType.Of<DialogueDefinition>())
        {
            DialogueForm.Sync(_draft, definition as DialogueDefinition, force);
            if (_selected is null && definition is null)
            {
                DialogueForm.RefreshChoices();
            }

            OnPropertyChanged(nameof(ActiveAdapter));
            return;
        }

        if (_kind == ContentType.Of<EventDefinition>())
        {
            EventForm.Sync(_draft, definition as EventDefinition);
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
        if (_kind == ContentType.Of<DialogueDefinition>())
        {
            DialogueForm.StartNew(_draft);
            OnPropertyChanged(nameof(ActiveAdapter));
            OnPropertyChanged(nameof(IsNewSelection));
            RefreshDiagnostics();
            return;
        }

        if (_kind == ContentType.Of<EventDefinition>())
        {
            EventForm.StartNew(_draft);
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
        var issues =
            _kind == ContentType.Of<DialogueDefinition>() ? DialogueForm.Issues
            : CurrentGeneratedForm is { IsPristine: false } form ? form.Issues
            : [];
        var id =
            _kind == ContentType.Of<DialogueDefinition>() ? DialogueForm.Id : CurrentGeneratedForm?.Id ?? Guid.Empty;

        var source = id == Guid.Empty ? null : FormattableString.Invariant($"{SourcePrefix}/{id:D}");

        var builder = ImmutableArray.CreateBuilder<Diagnostic>(issues.Length);
        foreach (var issue in issues)
        {
            builder.Add(
                new Diagnostic(
                    issue.Code,
                    issue.Code == DefinitionFormIssue.InvalidValue
                        ? DiagnosticSeverity.Error
                        : DiagnosticSeverity.Warning,
                    issue.Message,
                    source
                )
            );
        }

        _diagnostics = builder.ToImmutable();
        OnPropertyChanged(nameof(EditorDiagnostics));
        OnPropertyChanged(nameof(StatExamples));
        OnPropertyChanged(nameof(StatUsages));
        RaiseDiagnosticsChanged();
    }

    private void RaiseKindFlags()
    {
        OnPropertyChanged(nameof(IsEffectKind));
        OnPropertyChanged(nameof(IsCutsceneKind));
        OnPropertyChanged(nameof(IsDialogueKind));
        OnPropertyChanged(nameof(IsEventKind));
        OnPropertyChanged(nameof(IsGeneratedKind));
        OnPropertyChanged(nameof(IsStatKind));
        OnPropertyChanged(nameof(CanRollLoot));
        SetLootRollLines([]);
        OnPropertyChanged(nameof(SourcePrefix));
        OnPropertyChanged(nameof(CurrentGeneratedForm));
    }

    private const int LootTestRolls = 10_000;

    private void RollLoot()
    {
        if (_draft is null || SelectedDefinition is not { } entry)
        {
            return;
        }

        var tables = _draft.Definitions.LootTables;
        var multiplier = _draft.Rules.Loot.GlobalChanceMultiplierPerMille;
        LootSource? source = null;
        if (FindDefinition(entry) is LootTableDefinition table)
        {
            source = (ref random, results) => LootRoller.Roll(table, tables, ref random, multiplier, null, results);
        }
        else if (FindDefinition(entry) is NpcDefinition npc)
        {
            source = (ref random, results) => LootRoller.Roll(npc, tables, ref random, multiplier, null, results);
        }

        if (source is null)
        {
            SetLootRollLines(["Save the definition first."]);
            return;
        }

        var tallies = LootTest.Run(LootTestRolls, 1, source);
        var lines = new List<string>
        {
            FormattableString.Invariant($"{LootTestRolls:N0} rolls, conditions treated as met:"),
        };
        foreach (var tally in tallies)
        {
            var name = _draft.Definitions.Items.TryGet(tally.Item, out var item)
                ? DefinitionLabel.For(item.Id.Value, item.Name, _draft.Localization)
                : "missing item";
            lines.Add(
                FormattableString.Invariant(
                    $"{name}: {tally.Uses * 100.0 / LootTestRolls:0.0}% of rolls, {(double)tally.Amount / LootTestRolls:0.00} per roll"
                )
            );
        }

        if (tallies.Count == 0)
        {
            lines.Add("Nothing drops.");
        }

        SetLootRollLines(lines);
    }

    private void SetLootRollLines(IReadOnlyList<string> lines)
    {
        LootRollLines = lines;
        OnPropertyChanged(nameof(LootRollLines));
    }

    private List<DefinitionExampleRow> BuildStatExamples()
    {
        var definitions = _draft?.Definitions;
        if (definitions is null || definitions.Stats.Count == 0)
        {
            return [];
        }

        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        var attributes = definitions.Classes.Items.Count > 0 ? definitions.Classes.Items[0].BaseStats : StatBlock.Zero;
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
                values[definition.Key] = Math.Clamp(definition.StartingValue, definition.Minimum, definition.Maximum);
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
            rows.Add(
                new DefinitionExampleRow(
                    ExampleName(BuiltInStats.NameKey(key), key),
                    values.GetValueOrDefault(key).ToString(CultureInfo.InvariantCulture)
                )
            );
        }

        var ordered = new List<(StatDefinition Definition, int Index)>(count);
        for (var index = 0; index < count; index++)
        {
            ordered.Add((all[index], index));
        }

        ordered.Sort(
            static (left, right) =>
            {
                var comparison = left.Definition.SortOrder.CompareTo(right.Definition.SortOrder);
                return comparison != 0 ? comparison : left.Definition.Id.CompareTo(right.Definition.Id);
            }
        );
        foreach (var (definition, index) in ordered)
        {
            var value =
                definition.IsDerived && !resolved[index]
                    ? "?"
                    : values.GetValueOrDefault(definition.Key).ToString(CultureInfo.InvariantCulture);
            rows.Add(new DefinitionExampleRow(ExampleName(definition.Name, definition.Key), value));
        }

        return rows;
    }

    private List<string> BuildStatUsages()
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
                    usages.Add(
                        FormattableString.Invariant(
                            $"Item: {ExampleName(item.Name, item.Id.Value.ToString("D", CultureInfo.InvariantCulture))}"
                        )
                    );
                    break;
                }
            }
        }

        foreach (var definition in _draft.Definitions.Stats.Items)
        {
            if (
                definition.Id == selected.Id
                || definition.Formula is not { } formula
                || !StatFormula.TryValidate(formula, out var identifiers, out _)
                || !identifiers.Contains(key)
            )
            {
                continue;
            }

            usages.Add(FormattableString.Invariant($"Stat: {ExampleName(definition.Name, definition.Key)} (formula)"));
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
        NewFromPresetCommand.RaiseCanExecuteChanged();
        DuplicateCommand.RaiseCanExecuteChanged();
        NewCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }
}
