using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Core.Determinism;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Effects;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.Rendering;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// One definition kind the module can author: one of the engine's kinds or a definition type a module
/// adds.
/// </summary>
public readonly record struct DefinitionEditorKind
{
    private DefinitionEditorKind(
        string title,
        string sourcePrefix,
        string definitionName,
        Type definitionType,
        DefinitionKind builtIn)
    {
        Title = title;
        SourcePrefix = sourcePrefix;
        DefinitionName = definitionName;
        DefinitionType = definitionType;
        BuiltIn = builtIn;
    }

    /// <summary>The tab label a game maker reads.</summary>
    public string Title { get; }

    /// <summary>The prefix diagnostics use for this kind.</summary>
    public string SourcePrefix { get; }

    /// <summary>The content name modules use, or the built-in name when not a module definition.</summary>
    public string DefinitionName { get; }

    /// <summary>The CLR definition type the kind edits.</summary>
    public Type DefinitionType { get; }

    /// <summary>The content document discriminator of the kind.</summary>
    public DefinitionKind BuiltIn { get; }

    /// <summary>Whether the kind is a definition type a module adds.</summary>
    public bool IsModule => BuiltIn == DefinitionKind.Module;

    /// <summary>A playable archetype.</summary>
    public static readonly DefinitionEditorKind Class =
        new("Classes", "class", "class", typeof(ClassDefinition), DefinitionKind.Class);

    /// <summary>A carryable, equippable, or consumable item.</summary>
    public static readonly DefinitionEditorKind Item =
        new("Items", "item", "item", typeof(ItemDefinition), DefinitionKind.Item);

    /// <summary>A non-player character archetype.</summary>
    public static readonly DefinitionEditorKind Npc =
        new("NPCs", "npc", "npc", typeof(NpcDefinition), DefinitionKind.Npc);

    /// <summary>A shop.</summary>
    public static readonly DefinitionEditorKind Shop =
        new("Shops", "shop", "shop", typeof(ShopDefinition), DefinitionKind.Shop);

    /// <summary>A dialogue tree.</summary>
    public static readonly DefinitionEditorKind Event =
        new("Events", "event", "event", typeof(EventDefinition), DefinitionKind.Event);

    /// <summary>Conversations.</summary>
    public static readonly DefinitionEditorKind Dialogue =
        new("Dialogues", "dialogue", "dialogue", typeof(DialogueDefinition), DefinitionKind.Dialogue);

    /// <summary>A quest.</summary>
    public static readonly DefinitionEditorKind Quest =
        new("Quests", "quest", "quest", typeof(QuestDefinition), DefinitionKind.Quest);

    /// <summary>A content-defined stat.</summary>
    public static readonly DefinitionEditorKind Stat =
        new("Stats", "stat", "stat", typeof(StatDefinition), DefinitionKind.Stat);

    /// <summary>A content-defined vital.</summary>
    public static readonly DefinitionEditorKind Vital =
        new("Vitals", "vital", "vital", typeof(VitalDefinition), DefinitionKind.Vital);

    /// <summary>A content-defined equipment slot.</summary>
    public static readonly DefinitionEditorKind EquipmentSlot =
        new("Slots", "slot", "slot", typeof(EquipmentSlotDefinition), DefinitionKind.EquipmentSlot);

    /// <summary>An item category.</summary>
    public static readonly DefinitionEditorKind ItemCategory =
        new("Categories", "category", "category", typeof(ItemCategoryDefinition), DefinitionKind.ItemCategory);

    /// <summary>A damage type.</summary>
    public static readonly DefinitionEditorKind DamageType =
        new("Damage", "damageType", "damageType", typeof(DamageTypeDefinition), DefinitionKind.DamageType);

    /// <summary>An item rarity.</summary>
    public static readonly DefinitionEditorKind Rarity =
        new("Rarities", "rarity", "rarity", typeof(RarityDefinition), DefinitionKind.Rarity);

    /// <summary>A weather.</summary>
    public static readonly DefinitionEditorKind Weather =
        new("Weather", "weather", "weather", typeof(WeatherDefinition), DefinitionKind.Weather);
    /// <summary>A named variable or switch.</summary>
    public static readonly DefinitionEditorKind Variable =
        new("Variables", "variable", "variable", typeof(VariableDefinition), DefinitionKind.Variable);

    /// <summary>A status effect (buff, debuff, poison, stun, shield).</summary>
    public static readonly DefinitionEditorKind Status =
        new("Statuses", "status", "status", typeof(StatusDefinition), DefinitionKind.Status);

    /// <summary>A spell players and NPCs cast.</summary>
    public static readonly DefinitionEditorKind Spell =
        new("Spells", "spell", "spell", typeof(SpellDefinition), DefinitionKind.Spell);

    /// <summary>A shared loot table.</summary>
    public static readonly DefinitionEditorKind LootTable =
        new("Loot", "lootTable", "loot-table", typeof(LootTableDefinition), DefinitionKind.LootTable);

    /// <summary>A visual effect.</summary>
    public static readonly DefinitionEditorKind VisualEffect =
        new("Effects", "visualEffect", "visual-effect", typeof(VisualEffectDefinition), DefinitionKind.VisualEffect);

    /// <summary>The kind of a definition type a module adds.</summary>
    /// <param name="definitionType">The definition type the module registered.</param>
    /// <returns>The kind named by the type's definition attribute, or its type name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="definitionType"/> is <see langword="null"/>.</exception>
    public static DefinitionEditorKind ForModule(Type definitionType)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        var attribute = definitionType.GetCustomAttribute<DefinitionAttribute>(inherit: false);
        var name = attribute?.Name ?? definitionType.Name;
        // "mygame.ore_node" reads as "Ore node": the prefix only keeps modules apart.
        var title = attribute is null
            ? DefinitionFormSchema.Humanize(definitionType.Name.EndsWith("Definition", StringComparison.Ordinal)
                ? definitionType.Name[..^"Definition".Length]
                : definitionType.Name)
            : Sentence(name[(name.LastIndexOf('.') + 1)..]);
        return new DefinitionEditorKind(title, name, name, definitionType, DefinitionKind.Module);
    }

    private static string Sentence(string words)
    {
        var text = words.Replace('_', ' ');
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>The built-in kind of a content document discriminator, or <see langword="null"/>.</summary>
    /// <param name="kind">The discriminator.</param>
    /// <returns>The built-in kind.</returns>
    public static DefinitionEditorKind? FromBuiltIn(DefinitionKind kind) =>
        kind switch
        {
            DefinitionKind.Class => Class,
            DefinitionKind.Item => Item,
            DefinitionKind.Npc => Npc,
            DefinitionKind.Shop => Shop,
            DefinitionKind.Dialogue => Dialogue,
            DefinitionKind.Quest => Quest,
            DefinitionKind.Stat => Stat,
            DefinitionKind.Vital => Vital,
            DefinitionKind.EquipmentSlot => EquipmentSlot,
            DefinitionKind.ItemCategory => ItemCategory,
            DefinitionKind.DamageType => DamageType,
            DefinitionKind.Rarity => Rarity,
            DefinitionKind.Weather => Weather,
            DefinitionKind.Variable => Variable,
            DefinitionKind.Status => Status,
            DefinitionKind.Spell => Spell,
            DefinitionKind.LootTable => LootTable,
            DefinitionKind.VisualEffect => VisualEffect,
            DefinitionKind.Event => Event,
            _ => null,
        };

    /// <inheritdoc />
    public override string ToString() => Title;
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
    private static readonly DefinitionEditorKind[] BuiltInKinds =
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
        DefinitionEditorKind.Weather,
        DefinitionEditorKind.Variable,
        DefinitionEditorKind.Status,
        DefinitionEditorKind.Spell,
        DefinitionEditorKind.LootTable,
        DefinitionEditorKind.VisualEffect,
        DefinitionEditorKind.Event,
    ];

    private readonly ObservableCollection<DefinitionListEntry> _definitions = [];
    private readonly List<DefinitionEditorKind> _kinds = [.. BuiltInKinds];
    private readonly Dictionary<Type, DefinitionForm> _moduleForms = [];
    private readonly DefinitionFormRegistry _registry;
    private readonly Func<AssetId, string?>? _assetName;
    private readonly Func<AssetId, string?>? _assetThumbnail;

    private IEditorWorkspaceSession? _session;
    private ContentSnapshot? _draft;
    private DefinitionEditorKind _kind = DefinitionEditorKind.Item;
    private DefinitionListEntry? _selected;
    private object? _loadedDefinition;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private bool _disposed;
    private bool _reloading;
    private EffectPreset _preset = EffectPreset.All[0];
    private string _search = string.Empty;

    /// <summary>Creates the Definitions module.</summary>
    /// <param name="assetName">Maps an asset identity to the file name shown in pickers.</param>
    /// <param name="registry">The form registry; the editor default when <see langword="null"/>.</param>
    /// <param name="assetThumbnail">Maps an asset identity to an image file preview.</param>
    /// <param name="images">The pictures of the open game, for the effect preview.</param>
    public DefinitionEditorViewModel(
        Func<AssetId, string?>? assetName = null,
        DefinitionFormRegistry? registry = null,
        Func<AssetId, string?>? assetThumbnail = null,
        EditorAssetImageSource? images = null)
        : base(
            "definitions",
            "Definitions",
            "Edit classes, items, NPCs, shops, quests and dialogues.")
    {
        _registry = registry ?? DefinitionFormRegistry.Default;
        _assetName = assetName;
        _assetThumbnail = assetThumbnail;
        EffectPreview = new EffectPreviewViewModel(
            () => (_draft, IsEffectKind ? VisualEffectForm?.Record as VisualEffectDefinition : null),
            images ?? EditorAssetImageSource.Empty);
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
        WeatherForm = new DefinitionForm(typeof(WeatherDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        VariableForm = new DefinitionForm(typeof(VariableDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        StatusForm = new DefinitionForm(typeof(StatusDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        SpellForm = new DefinitionForm(typeof(SpellDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        LootTableForm = new DefinitionForm(typeof(LootTableDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        VisualEffectForm = new DefinitionForm(typeof(VisualEffectDefinition), _registry, assetName: assetName, assetThumbnail: assetThumbnail);
        DialogueForm = new DialogueEditorForm();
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
        DeleteCommand = new RelayCommand(Delete, () => _session is not null && SelectedDefinition is not null);
        NewFromPresetCommand = new RelayCommand(NewFromPreset, () => _session is not null);
        DuplicateCommand = new RelayCommand(Duplicate, () => _session is not null && SelectedDefinition is not null);
    }

    /// <summary>Raised when the module's form diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>Raised after the module staged a typed edit, so the shell can start validation.</summary>
    public event EventHandler? EditStaged;

    /// <summary>The effects a new one can start from.</summary>
    public IReadOnlyList<EffectPreset> EffectPresets => EffectPreset.All;

    /// <summary>The preset <see cref="NewFromPresetCommand"/> copies.</summary>
    public EffectPreset SelectedPreset
    {
        get => _preset;
        set
        {
            // A list being rebuilt reports no choice for a moment.
            if (value is not null)
            {
                SetProperty(ref _preset, value);
            }
        }
    }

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
    public bool IsEffectKind => _kind == DefinitionEditorKind.VisualEffect;

    /// <summary>The definition kinds the module can author, including definition types modules add.</summary>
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

    /// <summary>Whether the event editor is active.</summary>
    public bool IsEventKind => SelectedKind == DefinitionEditorKind.Event;

    /// <summary>Whether a generated form is active rather than a purpose-built editor.</summary>
    public bool IsGeneratedKind => !IsDialogueKind && !IsEventKind;

    /// <summary>The event editor.</summary>
    public EventEditorForm EventForm { get; }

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

    /// <summary>The weather form.</summary>
    public DefinitionForm WeatherForm { get; }
    /// <summary>The variable and switch form.</summary>
    public DefinitionForm VariableForm { get; }

    /// <summary>The status effect form.</summary>
    public DefinitionForm StatusForm { get; }

    /// <summary>The spell form.</summary>
    public DefinitionForm SpellForm { get; }

    /// <summary>The loot table form.</summary>
    public DefinitionForm LootTableForm { get; }

    /// <summary>The visual effect form.</summary>
    public DefinitionForm VisualEffectForm { get; }

    /// <summary>Whether the selection drops loot that can be test rolled.</summary>
    public bool CanRollLoot => SelectedKind == DefinitionEditorKind.LootTable || SelectedKind == DefinitionEditorKind.Npc;

    /// <summary>What the last test roll gave, one line per item.</summary>
    public IReadOnlyList<string> LootRollLines => _lootRollLines;

    /// <summary>Rolls the selected loot source many times.</summary>
    public RelayCommand RollLootCommand { get; }

    /// <summary>The dialogue node and choice editor.</summary>
    public DialogueEditorForm DialogueForm { get; }

    /// <summary>The generated property-grid adapter of the active definition, or <see langword="null"/>.</summary>
    public ImmutableRecordAdapter? ActiveAdapter => CurrentGeneratedForm?.Adapter;

    /// <summary>The generated form of the selected kind, or <see langword="null"/> for dialogues.</summary>
    public DefinitionForm? CurrentGeneratedForm => _kind.BuiltIn switch
    {
        DefinitionKind.Class => ClassForm,
        DefinitionKind.Item => ItemForm,
        DefinitionKind.Npc => NpcForm,
        DefinitionKind.Shop => ShopForm,
        DefinitionKind.Quest => QuestForm,
        DefinitionKind.Stat => StatForm,
        DefinitionKind.Vital => VitalForm,
        DefinitionKind.EquipmentSlot => EquipmentSlotForm,
        DefinitionKind.ItemCategory => ItemCategoryForm,
        DefinitionKind.DamageType => DamageTypeForm,
        DefinitionKind.Rarity => RarityForm,
        DefinitionKind.Weather => WeatherForm,
        DefinitionKind.Variable => VariableForm,
        DefinitionKind.Status => StatusForm,
        DefinitionKind.Spell => SpellForm,
        DefinitionKind.LootTable => LootTableForm,
        DefinitionKind.VisualEffect => VisualEffectForm,
        DefinitionKind.Module => ModuleFormFor(_kind.DefinitionType),
        _ => null,
    };

    /// <summary>The form diagnostics of the selected definition.</summary>
    public IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>Whether the selected form edits a definition that does not exist in the draft yet.</summary>
    public bool IsNewSelection =>
        SelectedKind == DefinitionEditorKind.Dialogue ? DialogueForm.IsNew
        : SelectedKind == DefinitionEditorKind.Event ? EventForm.IsNew
        : CurrentGeneratedForm?.IsNew == true;

    private IEnumerable<DefinitionForm> GeneratedForms =>
        new[]
        {
            ClassForm, ItemForm, NpcForm, ShopForm, QuestForm, StatForm, VitalForm, EquipmentSlotForm,
            ItemCategoryForm, DamageTypeForm, RarityForm, WeatherForm, VariableForm, StatusForm, SpellForm,
            LootTableForm, VisualEffectForm,
        }.Concat(_moduleForms.Values);

    private DefinitionForm? ModuleFormFor(Type definitionType) =>
        _moduleForms.TryGetValue(definitionType, out var form) ? form : null;

    /// <summary>Selects the definition a document path addresses.</summary>
    public bool Select(DocumentPath path)
    {
        if (path.Kind != DocumentKind.Definition)
        {
            return false;
        }

        DefinitionEditorKind? kind = null;
        if (path.DefinitionKind == DefinitionKind.Module)
        {
            foreach (var candidate in _kinds)
            {
                if (candidate.IsModule &&
                    string.Equals(candidate.DefinitionName, path.DefinitionName, StringComparison.Ordinal))
                {
                    kind = candidate;
                    break;
                }
            }
        }
        else
        {
            kind = DefinitionEditorKind.FromBuiltIn(path.DefinitionKind);
        }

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

    /// <summary>The create command.</summary>
    public RelayCommand NewCommand { get; }

    /// <summary>The commit/apply command.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>The remove command.</summary>
    public RelayCommand DeleteCommand { get; }

    /// <summary>The prefix used by diagnostics sources for the selected kind.</summary>
    public string SourcePrefix => _kind.SourcePrefix;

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
        EventForm.AttachSession(session);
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

        foreach (var form in _moduleForms.Values)
        {
            form.EditStaged -= OnFormEditStaged;
            form.PropertyChanged -= OnFormPropertyChanged;
        }

        _moduleForms.Clear();
        DialogueForm.AttachSession(null);
        DialogueForm.Clear();
        EventForm.AttachSession(null);
        EventForm.Clear();
        _draft = null;
        _kinds.Clear();
        _kinds.AddRange(BuiltInKinds);
        if (_kind.IsModule)
        {
            _kind = DefinitionEditorKind.Item;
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

        if (SelectedKind == DefinitionEditorKind.Event)
        {
            Status = EventForm.Commit() ? "Event added." : "Changes are staged as you edit.";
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

    private void NewFromPreset()
    {
        Search = string.Empty;
        AddEffect(SelectedPreset.Template, SelectedPreset.Name);
    }

    private void Duplicate()
    {
        if (SelectedDefinition is { } selection && VisualEffectForm.Record is VisualEffectDefinition effect)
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
        var added = DefinitionForm.DefinitionEditFactory.Add(
            typeof(VisualEffectDefinition),
            template with { Id = new ContentId<VisualEffectDefinition>(id), Name = key });
        _session.ApplyAll(text is null ? [added] : [text, added]);
        Reload(reloadForm: false);
        SelectedDefinition = _definitions.FirstOrDefault(entry => entry.Id == id) ?? SelectedDefinition;
        Status = FormattableString.Invariant($"Added {name}.");
        EditStaged?.Invoke(this, EventArgs.Empty);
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
            WorkspaceEdit edit = DefinitionForm.DefinitionEditFactory.Remove(_kind.DefinitionType, selection.Id);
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

        foreach (var form in _moduleForms.Values)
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

    private void SynchronizeModuleKindsAndForms()
    {
        var catalogs = _draft?.Definitions.ModuleCatalogs.ToArray() ?? [];
        var desiredTypes = catalogs
            .Select(static catalog => catalog.DefinitionType)
            .ToHashSet();
        foreach (var type in _moduleForms.Keys.Where(type => !desiredTypes.Contains(type)).ToArray())
        {
            var form = _moduleForms[type];
            form.EditStaged -= OnFormEditStaged;
            form.PropertyChanged -= OnFormPropertyChanged;
            form.AttachSession(null);
            form.Clear();
            form.DetachSession();
            _moduleForms.Remove(type);
        }

        foreach (var type in catalogs.Select(static catalog => catalog.DefinitionType))
        {
            if (_moduleForms.ContainsKey(type))
            {
                continue;
            }

            var form = new DefinitionForm(
                type,
                _registry,
                assetName: _assetName,
                assetThumbnail: _assetThumbnail);
            form.EditStaged += OnFormEditStaged;
            form.PropertyChanged += OnFormPropertyChanged;
            form.AttachSession(_session);
            _moduleForms.Add(type, form);
        }

        var next = new List<DefinitionEditorKind>(BuiltInKinds.Length + catalogs.Length);
        next.AddRange(BuiltInKinds);
        next.AddRange(catalogs
            .Select(static catalog => DefinitionEditorKind.ForModule(catalog.DefinitionType))
            .OrderBy(static kind => kind.DefinitionName, StringComparer.Ordinal));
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
        _draft = _session is not null && _session.TryGetDraftSnapshot(out var snapshot)
            ? snapshot
            : null;

        SynchronizeModuleKindsAndForms();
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
                for (var index = _definitions.Count - 1; index >= 0; index--)
                {
                    // The one being edited stays, whatever its name becomes.
                    if (!_definitions[index].Label.Contains(_search, StringComparison.CurrentCultureIgnoreCase)
                        && _definitions[index].Id != previousId)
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

        if (SelectedKind == DefinitionEditorKind.Event)
        {
            return EventForm.Id;
        }

        return CurrentGeneratedForm?.Id ?? Guid.Empty;
    }

    private void PopulateEntries(ContentSnapshot draft)
    {
        if (_kind.IsModule)
        {
            var catalog = draft.Definitions.GetModuleCatalog(_kind.DefinitionType);
            if (catalog is not null)
            {
                foreach (var definition in catalog.Definitions)
                {
                    AddEntry(
                        _kind,
                        DefinitionForm.ReadId(definition),
                        DefinitionForm.ReadName(definition));
                }
            }

            return;
        }

        switch (_kind.BuiltIn)
        {
            case DefinitionKind.Class:
                foreach (var definition in draft.Definitions.Classes.Items)
                {
                    AddEntry(DefinitionEditorKind.Class, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Npc:
                foreach (var definition in draft.Definitions.Npcs.Items)
                {
                    AddEntry(DefinitionEditorKind.Npc, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Shop:
                foreach (var definition in draft.Definitions.Shops.Items)
                {
                    AddEntry(DefinitionEditorKind.Shop, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Dialogue:
                foreach (var definition in draft.Definitions.Get<DialogueDefinition>().Items)
                {
                    _definitions.Add(new DefinitionListEntry(
                        DefinitionEditorKind.Dialogue,
                        definition.Id.Value,
                        DialogueLabel.For(definition, draft.Localization)));
                }

                break;

            case DefinitionKind.Event:
                foreach (var definition in draft.Definitions.Events.Items)
                {
                    AddEntry(DefinitionEditorKind.Event, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Quest:
                foreach (var definition in draft.Definitions.Get<QuestDefinition>().Items)
                {
                    AddEntry(DefinitionEditorKind.Quest, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Stat:
                foreach (var definition in draft.Definitions.Stats.Items)
                {
                    AddEntry(DefinitionEditorKind.Stat, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Vital:
                foreach (var definition in draft.Definitions.Vitals.Items)
                {
                    AddEntry(DefinitionEditorKind.Vital, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.EquipmentSlot:
                foreach (var definition in draft.Definitions.EquipmentSlots.Items)
                {
                    AddEntry(DefinitionEditorKind.EquipmentSlot, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.ItemCategory:
                foreach (var definition in draft.Definitions.ItemCategories.Items)
                {
                    AddEntry(DefinitionEditorKind.ItemCategory, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.DamageType:
                foreach (var definition in draft.Definitions.DamageTypes.Items)
                {
                    AddEntry(DefinitionEditorKind.DamageType, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Rarity:
                foreach (var definition in draft.Definitions.Rarities.Items)
                {
                    AddEntry(DefinitionEditorKind.Rarity, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Weather:
                foreach (var definition in draft.Definitions.Weathers.Items)
                {
                    AddEntry(DefinitionEditorKind.Weather, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Variable:
                foreach (var definition in draft.Definitions.Variables.Items)
                {
                    AddEntry(DefinitionEditorKind.Variable, definition.Id.Value, definition.Name);
                }

                break;
            case DefinitionKind.Status:
                foreach (var definition in draft.Definitions.Statuses.Items)
                {
                    AddEntry(DefinitionEditorKind.Status, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.VisualEffect:
                foreach (var definition in draft.Definitions.VisualEffects.Items)
                {
                    AddEntry(DefinitionEditorKind.VisualEffect, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.LootTable:
                foreach (var definition in draft.Definitions.LootTables.Items)
                {
                    AddEntry(DefinitionEditorKind.LootTable, definition.Id.Value, definition.Name);
                }

                break;

            case DefinitionKind.Spell:
                foreach (var definition in draft.Definitions.Spells.Items)
                {
                    AddEntry(DefinitionEditorKind.Spell, definition.Id.Value, definition.Name);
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

        if (_kind.IsModule)
        {
            var catalog = _draft.Definitions.GetModuleCatalog(_kind.DefinitionType);
            if (catalog is not null)
            {
                foreach (var definition in catalog.Definitions)
                {
                    if (DefinitionForm.ReadId(definition) == entry.Id)
                    {
                        return definition;
                    }
                }
            }

            return null;
        }

        switch (_kind.BuiltIn)
        {
            case DefinitionKind.Class:
                return _draft.Definitions.Classes.TryGet(new ContentId<ClassDefinition>(entry.Id), out var classDefinition)
                    ? classDefinition
                    : null;
            case DefinitionKind.Npc:
                return _draft.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(entry.Id), out var npc)
                    ? npc
                    : null;
            case DefinitionKind.Shop:
                return _draft.Definitions.Shops.TryGet(new ContentId<ShopDefinition>(entry.Id), out var shop)
                    ? shop
                    : null;
            case DefinitionKind.Dialogue:
                return _draft.Definitions.Get<DialogueDefinition>()
                    .TryGet(new ContentId<DialogueDefinition>(entry.Id), out var dialogue)
                    ? dialogue
                    : null;
            case DefinitionKind.Event:
                return _draft.Definitions.Events.TryGet(new ContentId<EventDefinition>(entry.Id), out var mapEvent)
                    ? mapEvent
                    : null;
            case DefinitionKind.Quest:
                return _draft.Definitions.Get<QuestDefinition>()
                    .TryGet(new ContentId<QuestDefinition>(entry.Id), out var quest)
                    ? quest
                    : null;
            case DefinitionKind.Stat:
                return _draft.Definitions.Stats.TryGet(new ContentId<StatDefinition>(entry.Id), out var stat)
                    ? stat
                    : null;
            case DefinitionKind.Vital:
                return _draft.Definitions.Vitals.TryGet(new ContentId<VitalDefinition>(entry.Id), out var vital)
                    ? vital
                    : null;
            case DefinitionKind.EquipmentSlot:
                return _draft.Definitions.EquipmentSlots.TryGet(new ContentId<EquipmentSlotDefinition>(entry.Id), out var slot)
                    ? slot
                    : null;
            case DefinitionKind.ItemCategory:
                return _draft.Definitions.ItemCategories.TryGet(new ContentId<ItemCategoryDefinition>(entry.Id), out var category)
                    ? category
                    : null;
            case DefinitionKind.DamageType:
                return _draft.Definitions.DamageTypes.TryGet(new ContentId<DamageTypeDefinition>(entry.Id), out var damageType)
                    ? damageType
                    : null;
            case DefinitionKind.Rarity:
                return _draft.Definitions.Rarities.TryGet(new ContentId<RarityDefinition>(entry.Id), out var rarity)
                    ? rarity
                    : null;
            case DefinitionKind.Weather:
                return _draft.Definitions.Weathers.TryGet(new ContentId<WeatherDefinition>(entry.Id), out var weather)
                    ? weather
                    : null;
            case DefinitionKind.Variable:
                return _draft.Definitions.Variables.TryGet(new ContentId<VariableDefinition>(entry.Id), out var variable)
                    ? variable
                    : null;
            case DefinitionKind.VisualEffect:
                return _draft.Definitions.VisualEffects.TryGet(new ContentId<VisualEffectDefinition>(entry.Id), out var visual)
                    ? visual
                    : null;
            case DefinitionKind.LootTable:
                return _draft.Definitions.LootTables.TryGet(new ContentId<LootTableDefinition>(entry.Id), out var lootTable)
                    ? lootTable
                    : null;
            case DefinitionKind.Spell:
                return _draft.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(entry.Id), out var spell)
                    ? spell
                    : null;
            case DefinitionKind.Status:
                return _draft.Definitions.Statuses.TryGet(new ContentId<StatusDefinition>(entry.Id), out var status)
                    ? status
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

        if (_kind == DefinitionEditorKind.Event)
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

        if (_kind == DefinitionEditorKind.Event)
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
        if (_kind == DefinitionEditorKind.Dialogue)
        {
            DialogueForm.StartNew(_draft);
            OnPropertyChanged(nameof(ActiveAdapter));
            OnPropertyChanged(nameof(IsNewSelection));
            RefreshDiagnostics();
            return;
        }

        if (_kind == DefinitionEditorKind.Event)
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
        OnPropertyChanged(nameof(IsEffectKind));
        OnPropertyChanged(nameof(IsClassKind));
        OnPropertyChanged(nameof(IsItemKind));
        OnPropertyChanged(nameof(IsNpcKind));
        OnPropertyChanged(nameof(IsShopKind));
        OnPropertyChanged(nameof(IsDialogueKind));
        OnPropertyChanged(nameof(IsEventKind));
        OnPropertyChanged(nameof(IsGeneratedKind));
        OnPropertyChanged(nameof(IsQuestKind));
        OnPropertyChanged(nameof(IsStatKind));
        OnPropertyChanged(nameof(CanRollLoot));
        SetLootRollLines([]);
        OnPropertyChanged(nameof(SourcePrefix));
        OnPropertyChanged(nameof(CurrentGeneratedForm));
    }

    private const int LootTestRolls = 10_000;

    private IReadOnlyList<string> _lootRollLines = [];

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
            source = (ref DeterministicRandom random, ICollection<LootResult> results) =>
                LootRoller.Roll(table, tables, ref random, multiplier, null, results);
        }
        else if (FindDefinition(entry) is NpcDefinition npc)
        {
            source = (ref DeterministicRandom random, ICollection<LootResult> results) =>
                LootRoller.Roll(npc, tables, ref random, multiplier, null, results);
        }

        if (source is null)
        {
            SetLootRollLines(["Save the definition first."]);
            return;
        }

        var tallies = LootTest.Run(LootTestRolls, 1, source);
        var lines = new List<string> { FormattableString.Invariant($"{LootTestRolls:N0} rolls, conditions treated as met:") };
        foreach (var tally in tallies)
        {
            var name = _draft.Definitions.Items.TryGet(tally.Item, out var item)
                ? DefinitionLabel.For(item.Id.Value, item.Name, _draft.Localization)
                : "missing item";
            lines.Add(FormattableString.Invariant(
                $"{name}: {tally.Uses * 100.0 / LootTestRolls:0.0}% of rolls, {(double)tally.Amount / LootTestRolls:0.00} per roll"));
        }

        if (tallies.Count == 0)
        {
            lines.Add("Nothing drops.");
        }

        SetLootRollLines(lines);
    }

    private void SetLootRollLines(IReadOnlyList<string> lines)
    {
        _lootRollLines = lines;
        OnPropertyChanged(nameof(LootRollLines));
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
        NewFromPresetCommand.RaiseCanExecuteChanged();
        DuplicateCommand.RaiseCanExecuteChanged();
        NewCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }
}
