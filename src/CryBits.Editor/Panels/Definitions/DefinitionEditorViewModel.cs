using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Cutscenes;
using CryBits.Editor.Panels.Definitions.EventEditing;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Definitions.Kinds;
using CryBits.Editor.Panels.Effects;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// The Definitions screen: the kind tree, the list of one kind, and the editor of the selected definition.
/// </summary>
/// <remarks>
/// What differs between kinds lives in their editors, registered in <see cref="DefinitionKindCatalog"/>. Every
/// mutation is staged through <see cref="IProjectSession"/>, so undo, redo and saving work the same
/// everywhere. The module reports only form-completeness warnings; content rules remain in
/// <c>ContentValidator</c>.
/// </remarks>
public sealed partial class DefinitionEditorViewModel : EditorModuleViewModel, IDisposable
{
    /// <summary>The built-in types edited here.</summary>
    public static IReadOnlyList<ContentType> BuiltInKinds { get; } =
    // Events have a screen of their own shape, so they come last.
    [
        .. ContentType
            .BuiltIn.Where(static type => !type.OwnScreen)
            .OrderBy(static type => type.RecordType == typeof(EventDefinition)),
    ];

    private readonly ObservableCollection<DefinitionListEntry> _definitions = [];
    private readonly List<ContentType> _kinds = [.. BuiltInKinds];
    private readonly Dictionary<ContentType, DefinitionEditor> _editors = [];
    private readonly DefinitionKindCatalog _catalog;
    private readonly DefinitionEditorContext _context;

    private IProjectSession _session;
    private ContentSnapshot? _draft;
    private ContentType _kind;
    private DefinitionListEntry? _selected;
    private object? _loadedDefinition;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;
    private bool _reloading;
    private bool _flushing;
    private string _search = string.Empty;

    /// <summary>Creates the Definitions module of one open game.</summary>
    /// <param name="session">The session to read and edit through.</param>
    /// <param name="assetName">Maps an asset identity to the file name shown in pickers.</param>
    /// <param name="registry">The form registry; the editor default when <see langword="null"/>.</param>
    /// <param name="assetThumbnail">Maps an asset identity to an image file preview.</param>
    /// <param name="images">The pictures of the open game, for the previews.</param>
    /// <param name="projectFolder">The open game folder, where graph places are kept.</param>
    /// <param name="kinds">The definition kinds; the built-in ones when <see langword="null"/>.</param>
    public DefinitionEditorViewModel(
        IProjectSession session,
        Func<AssetId, string?>? assetName = null,
        DefinitionFormRegistry? registry = null,
        Func<AssetId, string?>? assetThumbnail = null,
        EditorAssetImageSource? images = null,
        Func<string?>? projectFolder = null,
        DefinitionKindCatalog? kinds = null
    )
        : base("definitions", "Definitions", "Edit classes, items, NPCs, shops, quests and dialogues.")
    {
        _session = session;
        _catalog = kinds ?? DefinitionKindCatalog.BuiltIn;
        _context = new DefinitionEditorContext
        {
            Session = () => _session,
            Draft = () => _draft,
            Dialogs = () => Dialogs,
            UndoGroup = () => _session.BeginUndoGroup(),
            Forms = registry ?? DefinitionFormRegistry.Default,
            Images = images ?? EditorAssetImageSource.Empty,
            AssetName = assetName,
            AssetThumbnail = assetThumbnail is null ? null : id => CharacterPicture.Of(_draft, id, assetThumbnail(id)),
            ProjectFolder = projectFolder ?? (static () => null),
            Navigate = Navigate,
        };
        Tree.Chosen += kind => SelectedKind = kind;
        _kind = _kinds[0];
        Tree.Show(_catalog, _kinds, _kind);
        _kind = Tree.Groups[0].Kinds[0].Kind;
        Tree.Select(_kind);
        NewCommand = new RelayCommand(StartNew);
        SaveCommand = new RelayCommand(Save);
        DeleteCommand = new AsyncRelayCommand(
            RequestDeleteAsync,
            () => SelectedDefinition is not null,
            exception => Status = exception.Message
        );
        NewFromPresetCommand = new RelayCommand(NewFromPreset);
        DuplicateCommand = new RelayCommand(Duplicate, () => SelectedDefinition is not null);
        Follow();
    }

    /// <summary>The kinds in their groups.</summary>
    public KindTreeViewModel Tree { get; } = new();

    /// <summary>The head of the form.</summary>
    public DefinitionHeaderViewModel Header { get; } = new();

    /// <summary>Opens a document where it is edited; the screen's own documents when nobody else does.</summary>
    public Action<DocumentPath>? Navigator { get; set; }

    /// <summary>The centre of the screen.</summary>
    public object Body => Current.Body;

    /// <summary>The right panel.</summary>
    public object? Inspector => Current.Inspector;

    /// <summary>The width of the right panel, zero when the kind has none.</summary>
    public double InspectorWidth => Current.Inspector is null ? 0 : Current.InspectorWidth;

    /// <summary>Whether the fields can be narrowed by a word.</summary>
    public bool CanFilter => Current.CanFilter;

    /// <summary>Shows only the fields with this in their label.</summary>
    public string Filter
    {
        get => Current.Filter;
        set
        {
            Current.Filter = value ?? string.Empty;
            OnPropertyChanged();
        }
    }

    /// <summary>The effects a new one can start from.</summary>
    public IReadOnlyList<EffectPreset> EffectPresets => EffectPreset.All;

    /// <summary>Whether new ones can start from a preset.</summary>
    public bool HasPresets => _catalog.For(_kind).HasPresets;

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

    /// <summary>Adds a copy of the selected definition.</summary>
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

    /// <summary>The definition kinds the module can author, including definition types modules add.</summary>
    public IReadOnlyList<ContentType> Kinds => _kinds;

    /// <summary>The definitions of the selected kind.</summary>
    public IReadOnlyList<DefinitionListEntry> Definitions => _definitions;

    /// <summary>What the list is called.</summary>
    public string ListTitle => _kind.Title;

    /// <summary>The hint of the search box.</summary>
    public string SearchHint =>
        $"Search {_kind.Title.ToLowerInvariant().Replace("npcs", "NPCs", StringComparison.Ordinal)}";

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
                _flushing
                || (
                    value is null
                    && (_reloading || (_selected is not null && _definitions.Any(entry => entry.Id == _selected.Id)))
                )
            )
            {
                return;
            }

            var target = value?.Id;
            if (target != _selected?.Id)
            {
                Flush();
                value = _definitions.FirstOrDefault(entry => entry.Id == target) ?? value;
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
            if (value == _kind || _flushing)
            {
                return;
            }

            Flush();
            Current.Filter = string.Empty;
            _kind = value;
            _selected = null;
            _search = string.Empty;
            // What the last kind reported says nothing about this one.
            Status = string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Search));
            OnPropertyChanged(nameof(SelectedDefinition));
            OnPropertyChanged(nameof(SelectedKindIndex));
            Tree.Select(value);
            RaiseKindChanged();
            Reload();
        }
    }

    /// <summary>The selected kind as an index in <see cref="Kinds"/> order.</summary>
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

    /// <summary>The generated form of a definition type.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    public DefinitionForm Form<T>()
        where T : Definition<T> => ((FormDefinitionEditor)Editor(ContentType.Of<T>())).Form;

    /// <summary>The dialogue node and choice editor.</summary>
    public DialogueEditorForm DialogueForm => Dialogue.Form;

    /// <summary>The same dialogue drawn as a graph.</summary>
    public DialogueGraph DialogueGraph => Dialogue.Graph;

    /// <summary>The event editor.</summary>
    public EventEditorForm EventForm => ((EventDefinitionEditor)Editor(ContentType.Of<EventDefinition>())).Form;

    /// <summary>The live preview of the visual effect being edited.</summary>
    public EffectPreviewViewModel EffectPreview =>
        ((VisualEffectDefinitionEditor)Editor(ContentType.Of<VisualEffectDefinition>())).Preview;

    /// <summary>The time line and picture of the cutscene being edited.</summary>
    public CutscenePreviewViewModel CutscenePreview =>
        ((CutsceneDefinitionEditor)Editor(ContentType.Of<Content.Definitions.Cutscenes.CutsceneDefinition>())).Preview;

    /// <summary>The generated form of the selected kind, or <see langword="null"/> for dialogues and events.</summary>
    public DefinitionForm? CurrentGeneratedForm => (Current as FormDefinitionEditor)?.Form;

    /// <summary>The form diagnostics of the selected definition.</summary>
    public override IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>Whether the selected form edits a definition that does not exist in the draft yet.</summary>
    public bool IsNewSelection => Current.IsNew;

    private DialogueDefinitionEditor Dialogue => (DialogueDefinitionEditor)Editor(ContentType.Of<DialogueDefinition>());

    private DefinitionEditor Current => Editor(_kind);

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
    public override void RevealField(ValidationPath path)
    {
        if (Current.CanFilter)
        {
            Current.Filter = string.Empty;
        }

        Current.Reveal(path);
    }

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
}
