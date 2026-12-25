using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Folders;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Assets;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Editor.Skia;
using CryBits.Rendering.Text;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;

namespace CryBits.Editor.Panels.Maps;

/// <summary>
/// The Maps module: a chunk-virtualized Skia canvas, content palette, tools, and tile inspector.
/// </summary>
/// <remarks>
/// <para>
/// Every tool stages a typed workspace edit through <see cref="IEditorWorkspaceSession"/>; the module
/// never mutates a catalog or a map payload. Paint and erase pass through the session's stroke
/// coalescing, so a drag is one undo unit even though every tile remains in the publish log.
/// </para>
/// <para>
/// The draft snapshot is read once per session mutation. That snapshot supplies the map chunks, the
/// asset palette, the NPC roster, and the catalog the canvas renders against, so a single edit
/// invalidates the frame exactly once.
/// </para>
/// </remarks>
public sealed partial class MapEditorViewModel : EditorModuleViewModel, IMapCanvasSource, IDisposable
{
    private readonly ObservableCollection<MapPaletteEntry> _palette = [];
    private readonly ObservableCollection<string> _mapChoices = [];

    // One list for the life of the panel: a combo box given a new list writes a selection of its own.
    private readonly ObservableCollection<string> _returnChoices = [];
    private readonly ObservableCollection<string> _npcChoices = [];
    private readonly ObservableCollection<string> _inspectorLines = [];
    private readonly ImmutableArray<string> _toolNames =
    [
        "Select",
        "Paint",
        "Erase",
        "Collision",
        "Attribute",
        "Spawn",
        "NPC",
        "Warp",
        "Object",
    ];
    private readonly ImmutableArray<string> _layerNames = ["Ground", "Fringe"];

    private readonly IAssetImageSource _assetImages;
    private IEditorWorkspaceSession? _session;
    private MapCanvasSceneBuilder _scene = new(AssetCatalog.Empty);
    private AssetCatalog _assets = AssetCatalog.Empty;
    private ImmutableArray<MapContent> _maps = [];
    private MapContent? _map;
    private DefinitionSet _definitions = DefinitionSet.Empty;
    private LocalizationSet _localization = LocalizationSet.Empty;
    private ContentRevision _revision = ContentRevision.Empty;
    private MapCanvasFrame? _frame;
    private SkiaImageCache? _images;
    private SkiaMapRenderer? _renderer;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private ImmutableArray<MapId> _mapIds = [];
    private ImmutableArray<ContentId<NpcDefinition>> _npcIds = [];
    private readonly ObservableCollection<MapExplorerEntry> _allMapEntries = [];
    private readonly ObservableCollection<MapExplorerEntry> _filteredMaps = [];
    private MapExplorerEntry? _selectedMapEntry;
    private string _mapFilter = string.Empty;
    private MapSelection? _selection;
    private MapId _selectedMapId = MapId.Empty;
    private TilePosition _selectedTile;
    private bool _snapToGrid = true;
    private int _areaKindIndex;
    private int _areaX;
    private int _areaY = 64;
    private int _areaWidth = 128;
    private int _areaHeight = 128;
    private string _areaName = string.Empty;
    private string _areaTrigger = string.Empty;
    private MapArea? _selectedArea;
    private MapToolKind _activeTool = MapToolKind.Paint;
    private MapTileLayer _activeLayer = MapTileLayer.Ground;
    private int _selectedPaletteIndex;
    private int _selectedNpcIndex;
    private int _paintSourceX;
    private int _paintSourceY;
    private TileFlags _paintFlags;
    private bool _attributeBlocked;
    private readonly LightField _lightField = new();
    private int _attributeLight;
    private string _attributeTrigger = string.Empty;
    private SpawnKind _spawnKindValue = SpawnKind.Player;
    private Direction _spawnFacing = Direction.Down;
    private MapId _warpTargetMapId = MapId.Empty;
    private int _warpTargetX = -1;
    private int _warpTargetY = -1;
    private Direction _warpTargetFacing = Direction.None;
    private bool _hasSelection;
    private bool _strokeHasEdit;
    private bool _disposed;

    /// <summary>Creates the Maps module.</summary>
    public MapEditorViewModel()
        : this(EditorAssetImageSource.Empty)
    {
    }

    /// <summary>Creates the Maps module with an asset image source.</summary>
    /// <param name="assetImages">
    /// The decoded asset images the canvas uploads, supplied by the host once W9-C imports asset
    /// payloads. The default reports every asset as unavailable.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="assetImages"/> is <see langword="null"/>.</exception>
    public MapEditorViewModel(IAssetImageSource assetImages)
        : base(
            "maps",
            "Maps",
            "Paint tiles, mask collision, author attributes, spawns, NPCs, and warps.")
    {
        ArgumentNullException.ThrowIfNull(assetImages);

        _assetImages = assetImages;
        Viewport = new MapViewport(800, 600, TileRect.Zero);
        ApplyAttributeCommand = new RelayCommand(() => ApplyAttribute(), () => _map is not null);
        InitializeSelectionCommands();
        InitializeMapCommands();
        AddAreaCommand = new RelayCommand(() => AddAreaFromFields(), () => _map is not null);
        RemoveAreaCommand = new RelayCommand(
            () => { if (_selectedArea is { } area) { RemoveArea(area.Id); } },
            () => _map is not null && _selectedArea is not null);
    }

    /// <summary>Raised when the editor-only map diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <inheritdoc />
    public event EventHandler? FrameInvalidated;

    /// <summary>The canvas zoom and pan state.</summary>
    public MapViewport Viewport { get; }

    /// <summary>The map palette entries, in index order.</summary>
    public IReadOnlyList<MapPaletteEntry> Palette => _palette;

    /// <summary>The maps currently in the draft.</summary>
    public IReadOnlyList<MapId> MapIds => _mapIds;

    /// <summary>The map picker labels.</summary>
    public IReadOnlyList<string> MapChoices => _mapChoices;

    /// <summary>The maps the Map Explorer shows after applying <see cref="MapFilter"/>.</summary>
    public IReadOnlyList<MapExplorerEntry> FilteredMaps => _filteredMaps;

    /// <summary>The Map Explorer filter text; empty shows every map.</summary>
    public string MapFilter
    {
        get => _mapFilter;
        set
        {
            if (SetProperty(ref _mapFilter, value ?? string.Empty))
            {
                RefreshMapExplorer();
            }
        }
    }

    /// <summary>The map selected in the Map Explorer list, or <see langword="null"/> when filtered out.</summary>
    public MapExplorerEntry? SelectedMapEntry
    {
        get => _selectedMapEntry;
        set
        {
            if (value is null)
            {
                SetProperty(ref _selectedMapEntry, null);
                return;
            }

            if (value.Id == _selectedMapId)
            {
                SetProperty(ref _selectedMapEntry, value);
                return;
            }

            _selectedMapEntry = value;
            OnPropertyChanged(nameof(SelectedMapEntry));
            SelectMap(value.Id);
        }
    }

    /// <summary>The NPC picker labels.</summary>
    public IReadOnlyList<string> NpcChoices => _npcChoices;

    /// <summary>The tool picker labels.</summary>
    public IReadOnlyList<string> ToolNames => _toolNames;

    /// <summary>The layer picker labels.</summary>
    public IReadOnlyList<string> LayerNames => _layerNames;

    /// <summary>The inspector lines for the selected tile.</summary>
    public IReadOnlyList<string> InspectorLines => _inspectorLines;

    /// <summary>The editor-only map diagnostics.</summary>
    public IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>The current draft map, or <see langword="null"/> when the draft has none.</summary>
    public MapContent? Map => _map;

    /// <summary>The revision the current draft materializes under.</summary>
    public ContentRevision Revision => _revision;

    /// <summary>The selected tile value snapshot, or <see langword="null"/> when nothing is selected.</summary>
    public MapSelection? Selection => _selection;

    /// <summary>Whether a tile is selected.</summary>
    public bool HasSelection => _hasSelection;

    /// <summary>The selected tile position.</summary>
    public TilePosition SelectedTile => _selectedTile;

    /// <summary>The selected palette index.</summary>
    public int SelectedPaletteIndex
    {
        get => _selectedPaletteIndex;
        set
        {
            if (SetProperty(ref _selectedPaletteIndex, Math.Clamp(value, 0, Math.Max(0, _palette.Count - 1))))
            {
                RefreshInspector();
                OnPropertyChanged(nameof(SelectedPaletteImage));
            }
        }
    }

    /// <summary>The image file the tile picker shows, or <see langword="null"/>.</summary>
    public string? SelectedPaletteImage =>
        SelectedPaletteEntry is { } entry && _assetImages is EditorAssetImageSource images
            ? images.FileOf(entry.Asset)
            : null;

    /// <summary>The selected NPC index in <see cref="NpcChoices"/>.</summary>
    public int SelectedNpcIndex
    {
        get => _selectedNpcIndex;
        set => SetProperty(ref _selectedNpcIndex, Math.Clamp(value, 0, Math.Max(0, _npcIds.Length - 1)));
    }

    /// <summary>The selected map index.</summary>
    public int SelectedMapIndex
    {
        get => IndexOfMap(_selectedMapId);
        set
        {
            if (value < 0 || value >= _mapIds.Length || value == IndexOfMap(_selectedMapId))
            {
                return;
            }

            SelectMap(_mapIds[value]);
        }
    }

    /// <summary>The active tool.</summary>
    public MapToolKind ActiveTool
    {
        get => _activeTool;
        set
        {
            if (SetProperty(ref _activeTool, value))
            {
                _pickReturnsTo = MapId.Empty;
                _pickForObject = false;
                // The collision tool shows the blocked tiles.
                OnPropertyChanged(nameof(ActiveToolIndex));
                InvalidateFrame();
            }
        }
    }

    /// <summary>The active tool index for the tool picker.</summary>
    public int ActiveToolIndex
    {
        get => (int)_activeTool;
        set => ActiveTool = (MapToolKind)Math.Clamp(value, 0, _toolNames.Length - 1);
    }

    /// <summary>The active tile layer.</summary>
    public MapTileLayer ActiveLayer
    {
        get => _activeLayer;
        set
        {
            if (SetProperty(ref _activeLayer, value))
            {
                OnPropertyChanged(nameof(ActiveLayerIndex));
                RefreshSelection();
            }
        }
    }

    /// <summary>The active layer index for the layer picker.</summary>
    public int ActiveLayerIndex
    {
        get => (int)_activeLayer;
        set => ActiveLayer = (MapTileLayer)Math.Clamp(value, 0, 1);
    }

    /// <summary>The selected palette entry, or <see langword="null"/> when there is nothing to paint with.</summary>
    public MapPaletteEntry? SelectedPaletteEntry
    {
        get
        {
            if (_selectedPaletteIndex < 0 || _selectedPaletteIndex >= _palette.Count)
            {
                return null;
            }

            MapPaletteEntry entry = _palette[_selectedPaletteIndex];
            return entry.Autotile is not null
                ? entry.WithCell(PaintSourceX, PaintSourceY, TileFlags.Autotile)
                : entry.WithCell(PaintSourceX, PaintSourceY, PaintFlags);
        }
    }

    /// <summary>The selected NPC identity, or <see langword="null"/> when the draft has no NPCs.</summary>
    public ContentId<NpcDefinition>? SelectedNpc =>
        _selectedNpcIndex >= 0 && _selectedNpcIndex < _npcIds.Length
            ? _npcIds[_selectedNpcIndex]
            : null;

    /// <summary>The command that stages the inspector's attribute values on the selected tile.</summary>
    public RelayCommand ApplyAttributeCommand { get; }

    /// <summary>The number of chunk draw lists currently cached for the selected map.</summary>
    public int CachedChunkCount => _scene.CachedChunkCount;

    /// <summary>The source X cell the paint tool writes inside the selected palette asset.</summary>
    /// <summary>The edge of one tile of the open game, in art pixels.</summary>
    public int TileSize { get; private set; } = MapViewport.TilePixels;

    public int PaintSourceX
    {
        get => _paintSourceX;
        set
        {
            if (SetProperty(ref _paintSourceX, Math.Clamp(value, 0, ushort.MaxValue)))
            {
                OnPropertyChanged(nameof(SelectedPaletteEntry));
                OnPropertyChanged(nameof(PaletteSummary));
            }
        }
    }

    /// <summary>The source Y cell the paint tool writes inside the selected palette asset.</summary>
    public int PaintSourceY
    {
        get => _paintSourceY;
        set
        {
            if (SetProperty(ref _paintSourceY, Math.Clamp(value, 0, ushort.MaxValue)))
            {
                OnPropertyChanged(nameof(SelectedPaletteEntry));
                OnPropertyChanged(nameof(PaletteSummary));
            }
        }
    }

    /// <summary>The flags the paint tool writes on the tile.</summary>
    public TileFlags PaintFlags
    {
        get => _paintFlags;
        set
        {
            if (SetProperty(ref _paintFlags, value))
            {
                OnPropertyChanged(nameof(SelectedPaletteEntry));
                OnPropertyChanged(nameof(PaletteSummary));
                OnPropertyChanged(nameof(PaintFlagsIndex));
            }
        }
    }

    /// <summary>The paint flag choices the picker shows.</summary>
    public static IReadOnlyList<TileFlags> PaintFlagChoices { get; } =
    [
        TileFlags.None,
        TileFlags.FlipX,
        TileFlags.FlipY,
        TileFlags.Rotate90,
        TileFlags.Autotile,
        TileFlags.Animated,
    ];

    /// <summary>The paint flag choices exposed to the view.</summary>
    public IReadOnlyList<TileFlags> PaintFlagOptions => PaintFlagChoices;

    /// <summary>The selected paint flag index.</summary>
    public int PaintFlagsIndex
    {
        get => Math.Max(0, IndexOfChoice(PaintFlagChoices, PaintFlags));
        set => PaintFlags = PaintFlagChoices[Math.Clamp(value, 0, PaintFlagChoices.Count - 1)];
    }

    /// <summary>Whether the attribute tool writes the blocked marker.</summary>
    public bool AttributeBlocked
    {
        get => _attributeBlocked;
        set
        {
            if (SetProperty(ref _attributeBlocked, value))
            {
                OnPropertyChanged(nameof(AttributeEditorSummary));
            }
        }
    }

    /// <summary>The light the attribute tool writes. Zero emits no light.</summary>
    public int AttributeLight
    {
        get => _attributeLight;
        set
        {
            if (SetProperty(ref _attributeLight, Math.Clamp(value, 0, TileAttribute.MaxLightRadius)))
            {
                OnPropertyChanged(nameof(AttributeEditorSummary));
            }
        }
    }

    private static readonly LookTint?[] LightColors =
    [
        null, new LookTint(255, 244, 220), new LookTint(120, 170, 255), new LookTint(110, 220, 130),
        new LookTint(255, 90, 70), new LookTint(180, 110, 255),
    ];

    private int _attributeLightColorIndex;
    private LookTint? _customLightColor;
    private bool _attributeLightFlickers;
    private bool _showLighting = true;

    /// <summary>The names of the light colours the attribute tool offers.</summary>
    public IReadOnlyList<string> LightColorOptions { get; } =
        ["Warm lamp", "White", "Cold blue", "Green", "Red", "Purple", "Keep the authored colour"];

    /// <summary>The chosen entry of <see cref="LightColorOptions"/>.</summary>
    public int AttributeLightColorIndex
    {
        get => _attributeLightColorIndex;
        set => SetProperty(ref _attributeLightColorIndex, Math.Clamp(value, 0, LightColors.Length));
    }

    /// <summary>Whether the light the attribute tool writes wavers like a flame.</summary>
    public bool AttributeLightFlickers
    {
        get => _attributeLightFlickers;
        set => SetProperty(ref _attributeLightFlickers, value);
    }

    /// <summary>Whether the canvas draws the map's darkness, lights, weather and fog as players see them.</summary>
    public bool ShowLighting
    {
        get => _showLighting;
        set
        {
            if (SetProperty(ref _showLighting, value))
            {
                _frame = null;
                FrameInvalidated?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>The trigger name the attribute tool writes, or the empty string for none.</summary>
    public string AttributeTrigger
    {
        get => _attributeTrigger;
        set
        {
            if (SetProperty(ref _attributeTrigger, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(AttributeEditorSummary));
            }
        }
    }

    /// <summary>The spawn kind the spawn tool stages.</summary>
    /// <remarks>
    /// An NPC spawn is authored through the NPC tool, which also writes the placement the mirror
    /// validation requires, so the spawn tool exposes only player and event spawns.
    /// </remarks>
    public SpawnKind SpawnKindValue
    {
        get => _spawnKindValue;
        set
        {
            if (SetProperty(ref _spawnKindValue, value))
            {
                OnPropertyChanged(nameof(SpawnToolSummary));
                OnPropertyChanged(nameof(SpawnKindIndex));
            }
        }
    }

    /// <summary>The spawn facing the spawn tool stages.</summary>
    public Direction SpawnFacing
    {
        get => _spawnFacing;
        set
        {
            if (SetProperty(ref _spawnFacing, value))
            {
                OnPropertyChanged(nameof(SpawnToolSummary));
                OnPropertyChanged(nameof(SpawnFacingIndex));
            }
        }
    }

    /// <summary>The spawn kind choices the picker shows.</summary>
    public static IReadOnlyList<SpawnKind> SpawnKindChoices { get; } =
        [SpawnKind.Player, SpawnKind.Event];

    /// <summary>The spawn kind choices exposed to the view.</summary>
    public IReadOnlyList<SpawnKind> SpawnKindOptions => SpawnKindChoices;

    /// <summary>The selected spawn kind index.</summary>
    public int SpawnKindIndex
    {
        get => Math.Max(0, IndexOfChoice(SpawnKindChoices, SpawnKindValue));
        set => SpawnKindValue = SpawnKindChoices[Math.Clamp(value, 0, SpawnKindChoices.Count - 1)];
    }

    /// <summary>The direction choices the pickers show.</summary>
    public static IReadOnlyList<Direction> DirectionChoices { get; } =
        [Direction.None, Direction.Up, Direction.Right, Direction.Down, Direction.Left];

    /// <summary>The direction choices exposed to the view.</summary>
    public IReadOnlyList<Direction> DirectionOptions => DirectionChoices;

    /// <summary>The selected spawn facing index.</summary>
    public int SpawnFacingIndex
    {
        get => Math.Max(0, IndexOfChoice(DirectionChoices, SpawnFacing));
        set => SpawnFacing = DirectionChoices[Math.Clamp(value, 0, DirectionChoices.Count - 1)];
    }

    /// <summary>The target map the warp tool stages, or <see cref="MapId.Empty"/> for the default.</summary>
    public MapId WarpTargetMapId
    {
        get => _warpTargetMapId;
        set
        {
            if (SetProperty(ref _warpTargetMapId, value))
            {
                OnPropertyChanged(nameof(WarpToolSummary));
                OnPropertyChanged(nameof(WarpTargetMapIndex));
            }
        }
    }

    /// <summary>The selected warp target map index, or negative when the default target is used.</summary>
    public int WarpTargetMapIndex
    {
        get => WarpTargetMapId.IsEmpty ? -1 : IndexOfMap(WarpTargetMapId);
        set
        {
            if (value >= 0 && value < _mapIds.Length)
            {
                WarpTargetMapId = _mapIds[value];
            }
        }
    }

    /// <summary>The warp target tile X, or negative to use the target map origin.</summary>
    public int WarpTargetX
    {
        get => _warpTargetX;
        set
        {
            if (SetProperty(ref _warpTargetX, value))
            {
                OnPropertyChanged(nameof(WarpToolSummary));
            }
        }
    }

    /// <summary>The warp target tile Y, or negative to use the target map origin.</summary>
    public int WarpTargetY
    {
        get => _warpTargetY;
        set
        {
            if (SetProperty(ref _warpTargetY, value))
            {
                OnPropertyChanged(nameof(WarpToolSummary));
            }
        }
    }

    /// <summary>The warp target position, or <see langword="null"/> to use the target map origin.</summary>
    public TilePosition? WarpTargetPosition => WarpTargetX >= 0 && WarpTargetY >= 0
        ? new TilePosition(WarpTargetX, WarpTargetY)
        : null;

    /// <summary>The facing the warp target applies.</summary>
    public Direction WarpTargetFacing
    {
        get => _warpTargetFacing;
        set
        {
            if (SetProperty(ref _warpTargetFacing, value))
            {
                OnPropertyChanged(nameof(WarpToolSummary));
                OnPropertyChanged(nameof(WarpTargetFacingIndex));
            }
        }
    }

    /// <summary>The selected warp facing index.</summary>
    public int WarpTargetFacingIndex
    {
        get => Math.Max(0, IndexOfChoice(DirectionChoices, WarpTargetFacing));
        set => WarpTargetFacing = DirectionChoices[Math.Clamp(value, 0, DirectionChoices.Count - 1)];
    }

    /// <summary>The spawn and facing the spawn tool will stage.</summary>
    public string SpawnToolSummary =>
        FormattableString.Invariant($"spawn tool: {SpawnKindValue} · facing {SpawnFacing}");

    /// <summary>The target the warp tool will stage.</summary>
    public string WarpToolSummary => WarpTargetMapId.IsEmpty
        ? FormattableString.Invariant(
            $"warp target: default · facing {WarpTargetFacing}")
        : FormattableString.Invariant(
            $"warp target: {Short(WarpTargetMapId.Value)} at {WarpTargetX},{WarpTargetY} · facing {WarpTargetFacing}");

    /// <summary>The attribute values the attribute tool and inspector will stage.</summary>
    public string AttributeEditorSummary =>
        FormattableString.Invariant(
            $"attribute editor: blocked {AttributeBlocked} · light {AttributeLight} · trigger {(AttributeTrigger.Length == 0 ? "—" : AttributeTrigger)}");

    /// <summary>A readable map bounds and zone summary.</summary>
    public string MapSummary => _map is { } map
        ? FormattableString.Invariant(
            $"bounds {map.Definition.Bounds.Width}x{map.Definition.Bounds.Height} at {map.Definition.Bounds.X},{map.Definition.Bounds.Y} · zone {Short(map.Definition.Zone.Value)}")
        : "No map open";

    /// <summary>The choices of the map's player combat rule, in <see cref="MapFightRule"/> order.</summary>
    public static IReadOnlyList<string> FightRuleOptions { get; } =
        ["Follow the game's rule", "Safe: players cannot hurt each other", "Free: everyone can attack"];

    /// <summary>Whether players can hurt each other on the open map.</summary>
    public int FightRuleIndex
    {
        get => (int)(_map?.Definition.FightRule ?? MapFightRule.Game);
        set
        {
            // The combo box reports -1 while its items reload.
            if (_map is { } map && value >= 0 && value < FightRuleOptions.Count && value != (int)map.Definition.FightRule)
            {
                _ = Apply(new SetMapFightRuleEdit(map.Definition.Id, (MapFightRule)value), coalesce: false);
            }
        }
    }

    /// <summary>The choices of who shares the map, in <see cref="MapCopies"/> order.</summary>
    public static IReadOnlyList<string> CopyOptions { get; } =
        ["Everyone", "Each party gets its own copy", "Each player gets their own copy"];

    /// <summary>Who shares the open map.</summary>
    public int CopyIndex
    {
        get => (int)(_map?.Definition.Copy.Kind ?? MapCopies.Shared);
        set
        {
            // The combo box reports -1 while its items reload.
            if (_map is { } map && value >= 0 && value < CopyOptions.Count && value != (int)map.Definition.Copy.Kind)
            {
                var rule = map.Definition.Copy with { Kind = (MapCopies)value };
                _ = Apply(new SetMapCopyEdit(map.Definition.Id, rule), coalesce: false);
            }
        }
    }

    /// <summary>Whether the open map is copied, so the wait of an empty copy applies.</summary>
    public bool HasCopies => _map?.Definition.Copy.IsShared == false;

    /// <summary>How long an empty copy waits before it starts over, in seconds; empty means one minute.</summary>
    public string CopyResetText
    {
        get => _map?.Definition.Copy.ResetSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            if (_map is not { } map)
            {
                return;
            }

            int? seconds = null;
            if (!string.IsNullOrWhiteSpace(value))
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var typed)
                    || typed > MapCopyRule.MaxResetSeconds)
                {
                    Status = "Type 0 to 86400 seconds, or leave it empty for one minute.";
                    return;
                }

                seconds = typed;
            }

            if (seconds != map.Definition.Copy.ResetSeconds)
            {
                _ = Apply(
                    new SetMapCopyEdit(map.Definition.Id, map.Definition.Copy with { ResetSeconds = seconds }),
                    coalesce: true);
            }
        }
    }

    /// <summary>The share of experience a death takes here, in percent; empty follows the game's rule.</summary>
    public string DeathPercentText
    {
        get => _map?.Definition.Death.ExperiencePercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            if (_map is not { } map)
            {
                return;
            }

            int? percent = null;
            if (!string.IsNullOrWhiteSpace(value))
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var typed) || typed > 100)
                {
                    Status = "Type 0 to 100, or leave it empty to follow the game's rule.";
                    return;
                }

                percent = typed;
            }

            SetDeathRule(map, map.Definition.Death with { ExperiencePercent = percent });
        }
    }

    /// <summary>The places a death on this map can lead to: the class start, then every map.</summary>
    public IReadOnlyList<string> ReturnMapOptions => _returnChoices;

    /// <summary>The map a player who died here comes back on; zero is the class start.</summary>
    public int ReturnMapIndex
    {
        get => _map?.Definition.Death.Respawn is { } respawn ? IndexOfMap(respawn.Map) + 1 : 0;
        set
        {
            // The combo box reports -1 while its items reload.
            if (_map is not { } map || value < 0 || value > _mapIds.Length || value == ReturnMapIndex)
            {
                return;
            }

            SetDeathRule(map, map.Definition.Death with
            {
                Respawn = value == 0
                    ? null
                    : new WarpTarget(_mapIds[value - 1], map.Definition.Death.Respawn?.Position ?? new TilePosition(1, 1), Direction.Down),
            });
        }
    }

    /// <summary>The column of the tile a player comes back on.</summary>
    public string ReturnX
    {
        get => _map?.Definition.Death.Respawn?.Position.X.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set => SetReturnTile(value, static (tile, x) => new TilePosition(x, tile.Y));
    }

    /// <summary>The row of the tile a player comes back on.</summary>
    public string ReturnY
    {
        get => _map?.Definition.Death.Respawn?.Position.Y.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set => SetReturnTile(value, static (tile, y) => new TilePosition(tile.X, y));
    }

    private void SetReturnTile(string text, Func<TilePosition, int, TilePosition> change)
    {
        if (_map is { } map
            && map.Definition.Death.Respawn is { } respawn
            && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            SetDeathRule(map, map.Definition.Death with { Respawn = respawn with { Position = change(respawn.Position, value) } });
        }
    }

    private void SetDeathRule(MapContent map, MapDeathRule rule)
    {
        if (rule != map.Definition.Death)
        {
            _ = Apply(new SetMapDeathRuleEdit(map.Definition.Id, rule), coalesce: false);
        }
    }

    private string WeatherName(ContentId<WeatherDefinition>? id) =>
        id is not { } weather ? "none"
        : _definitions.Weathers.TryGet(weather, out var found) ? GameText.Read(_localization, found.Name)
        : "missing";

    /// <summary>A readable environment summary.</summary>
    public string EnvironmentSummary => _map is { } map
        ? FormattableString.Invariant(
            $"darkness {map.Definition.Environment.Darkness} · weather {WeatherName(map.Definition.Environment.Weather)} · music {Asset(map.Definition.Environment.Music)} · fog {Asset(map.Definition.Environment.FogTexture)}")
        : "No map open";

    /// <summary>A readable selection summary.</summary>
    public string SelectionSummary => _selection is { } selection
        ? FormattableString.Invariant(
            $"tile {selection.Position.X},{selection.Position.Y} · {selection.Layer}")
        : "No tile selected";

    /// <summary>A readable ground tile summary.</summary>
    public string GroundSummary => TileSummary(_selection?.Ground);

    /// <summary>A readable fringe tile summary.</summary>
    public string FringeSummary => TileSummary(_selection?.Fringe);

    /// <summary>A readable collision summary.</summary>
    public string CollisionSummary => _selection is { } selection
        ? selection.Blocked ? "blocked" : "walkable"
        : "—";

    /// <summary>A readable attribute summary.</summary>
    public string AttributeSummary => _selection?.Attribute is { } attribute
        ? FormattableString.Invariant(
            $"blocked {attribute.Blocked} · light {attribute.Light} · trigger {attribute.Trigger ?? "—"}")
        : "no attribute";

    /// <summary>A readable spawn summary.</summary>
    public string SpawnSummary => _selection?.Spawn is { } spawn
        ? FormattableString.Invariant(
            $"spawn {spawn.Id} · {spawn.Kind} · facing {spawn.Facing}")
        : "no spawn";

    /// <summary>A readable NPC summary.</summary>
    public string NpcSummary => _selection?.Npc is { } npc
        ? FormattableString.Invariant(
            $"npc {(_definitions.Npcs.TryGet(npc.Npc, out var placed) ? Text(placed.Name) : Short(npc.Npc.Value))} · {Respawn(npc)}")
        : "no NPC";

    /// <summary>A readable warp summary.</summary>
    public string WarpSummary => _selection?.Warp is { } warp
        ? FormattableString.Invariant(
            $"warp → {Short(warp.Target.Map.Value)} at {warp.Target.Position.X},{warp.Target.Position.Y} · facing {warp.Target.Facing}")
        : "no warp";

    /// <summary>A readable active palette summary.</summary>
    public string PaletteSummary => SelectedPaletteEntry is { } entry
        ? entry.Autotile is { } autotile
            ? FormattableString.Invariant($"{entry.DisplayText} · {autotile.Tiles.Length} tiles")
            : FormattableString.Invariant(
                $"{entry.DisplayText} · cell {PaintSourceX},{PaintSourceY} · {PaintFlags}")
        : "No palette entry";

    /// <inheritdoc />
    public SkiaMapRenderer Renderer => _renderer ??= new SkiaMapRenderer(
        _images ??= new SkiaImageCache(_assetImages, new SkiaImageFactory()),
        FontAtlasCatalog.Empty);

    /// <summary>Attaches a workspace session and reloads the draft.</summary>
    /// <param name="session">The session to read and edit through.</param>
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

        ClearDraft();
    }

    /// <summary>Clears the map state without touching the session subscription.</summary>
    private void ClearDraft()
    {
        _map = null;
        _frame = null;
        _selection = null;
        _hasSelection = false;
        _palette.Clear();
        _mapChoices.Clear();
        _returnChoices.Clear();
        _npcChoices.Clear();
        _inspectorLines.Clear();
        _mapIds = [];
        _maps = [];
        _npcIds = [];
        _diagnostics = [];
        _allMapEntries.Clear();
        _filteredMaps.Clear();
        _selectedMapEntry = null;
        _mapFilter = string.Empty;
        OnPropertyChanged(nameof(MapFilter));
        OnPropertyChanged(nameof(SelectedMapEntry));
        ClearMapProperties();
        ApplyAttributeCommand.RaiseCanExecuteChanged();
        FrameInvalidated?.Invoke(this, EventArgs.Empty);
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public MapCanvasFrame? BuildFrame(int width, int height)
    {
        Viewport.Resize(width, height);

        if (_map is null)
        {
            return null;
        }

        if (_frame is null
            || _frame.Revision != _revision
            || _frame.Camera != Viewport.Camera)
        {
            _frame = _scene.Build(_map, _revision, Viewport.Camera, Overlay(_map));
        }

        return _frame;
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY) => SelectTile(Viewport.ScreenToTile(screenX, screenY));

    /// <summary>The rectangular warp, event and safe areas of the open map.</summary>
    public IReadOnlyList<MapArea> Areas => _map?.Definition.Areas ?? [];

    /// <summary>The area choices the editor offers.</summary>
    public static IReadOnlyList<string> AreaKindOptions { get; } = ["Warp", "Event", "Safe", "Indoors"];

    /// <summary>The selected area kind index.</summary>
    public int AreaKindIndex
    {
        get => _areaKindIndex;
        set => SetProperty(ref _areaKindIndex, Math.Clamp(value, 0, AreaKindOptions.Count - 1));
    }

    /// <summary>The left edge of the new area in world units.</summary>
    public int AreaX { get => _areaX; set => SetProperty(ref _areaX, value); }

    /// <summary>The top edge of the new area in world units.</summary>
    public int AreaY { get => _areaY; set => SetProperty(ref _areaY, value); }

    /// <summary>The width of the new area in world units.</summary>
    public int AreaWidth { get => _areaWidth; set => SetProperty(ref _areaWidth, value); }

    /// <summary>The height of the new area in world units.</summary>
    public int AreaHeight { get => _areaHeight; set => SetProperty(ref _areaHeight, value); }

    /// <summary>The optional place name of the new area.</summary>
    public string AreaName { get => _areaName; set => SetProperty(ref _areaName, value ?? string.Empty); }

    /// <summary>The optional event trigger name of the new area.</summary>
    public string AreaTrigger { get => _areaTrigger; set => SetProperty(ref _areaTrigger, value ?? string.Empty); }

    /// <summary>The selected area in the inspector list.</summary>
    public MapArea? SelectedArea
    {
        get => _selectedArea;
        set
        {
            if (SetProperty(ref _selectedArea, value))
            {
                RemoveAreaCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>The command that adds an area from the inspector fields.</summary>
    public RelayCommand AddAreaCommand { get; }

    /// <summary>The command that removes the selected area.</summary>
    public RelayCommand RemoveAreaCommand { get; }

    /// <summary>Whether a placed object snaps to the tile grid; on by default.</summary>
    public bool SnapToGrid
    {
        get => _snapToGrid;
        set => SetProperty(ref _snapToGrid, value);
    }

    /// <summary>Selects a tile and refreshes the inspector.</summary>
    /// <param name="tile">The tile to select.</param>
    public void SelectTile(TilePosition tile) => SelectTile(tile, loadAttributeEditor: true);

    /// <summary>Selects a tile, optionally keeping the attribute editor values.</summary>
    /// <param name="tile">The tile to select.</param>
    /// <param name="loadAttributeEditor">
    /// Whether to load the tile's authored attribute into the inspector editor. A tool stroke keeps the
    /// author's configured values instead of overwriting them with each clicked tile.
    /// </param>
    public void SelectTile(TilePosition tile, bool loadAttributeEditor)
    {
        _selectedTile = tile;
        _hasSelection = true;
        RefreshSelection(loadAttributeEditor);
    }

    /// <inheritdoc />
    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke)
    {
        TilePosition tile = Viewport.ScreenToTile(screenX, screenY);
        WorldPosition world = Viewport.ScreenToWorld(screenX, screenY);
        SelectTile(tile, loadAttributeEditor: _activeTool != MapToolKind.Attribute);

        if (_map is null)
        {
            Status = "Open a workspace before editing.";
            return false;
        }

        if (TryPickWarpTarget(tile))
        {
            return false;
        }

        if (beginStroke)
        {
            _strokeHasEdit = false;
        }

        if (!_map.Definition.Contains(tile))
        {
            Status = FormattableString.Invariant($"Tile {tile.X},{tile.Y} is outside the map bounds.");
            return false;
        }

        bool coalesce = _strokeHasEdit;
        bool applied = _activeTool switch
        {
            MapToolKind.Select => false,
            MapToolKind.Paint => PaintInternal(tile, coalesce),
            MapToolKind.Erase => EraseInternal(tile, coalesce),
            MapToolKind.Collision => ToggleCollisionInternal(tile),
            MapToolKind.Attribute => ApplyAttributeInternal(tile),
            MapToolKind.Spawn => PlaceSpawnInternal(tile, SpawnKindValue, SpawnFacing),
            MapToolKind.Npc => TrySelectedNpc(tile, SnapToGrid ? null : world),
            MapToolKind.Warp => PlaceDefaultWarpInternal(tile),
            // A drag must not leave a chest on every tile it crosses.
            MapToolKind.Object => beginStroke && PlaceObject(tile),
            _ => false,
        };

        if (applied)
        {
            _strokeHasEdit = true;
        }

        return applied;
    }

    /// <inheritdoc />
    public void PanByScreen(int deltaX, int deltaY)
    {
        Viewport.PanByScreen(deltaX, deltaY);
        InvalidateFrame();
    }

    /// <inheritdoc />
    public void ZoomAt(int screenX, int screenY, int direction)
    {
        if (Viewport.ZoomBy(direction, screenX, screenY))
        {
            InvalidateFrame();
        }
    }

    /// <summary>Paints the active palette tile on the active layer.</summary>
    /// <param name="tile">The global tile to paint.</param>
    /// <param name="continueStroke">Whether the edit continues an adjacent tile stroke.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Paint(TilePosition tile, bool continueStroke) => PaintInternal(tile, continueStroke);

    /// <summary>Erases the active layer tile.</summary>
    /// <param name="tile">The global tile to erase.</param>
    /// <param name="continueStroke">Whether the edit continues an adjacent tile stroke.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Erase(TilePosition tile, bool continueStroke) => EraseInternal(tile, continueStroke);

    /// <summary>Sets the collision mask of a tile.</summary>
    /// <param name="tile">The global tile.</param>
    /// <param name="blocked">Whether the tile becomes blocked.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool SetCollision(TilePosition tile, bool blocked)
    {
        if (_map is null)
        {
            return false;
        }

        return Apply(MapEditFactory.SetCollision(_map.Definition.Id, tile, blocked), coalesce: false);
    }

    /// <summary>Sets the sparse attribute of a tile.</summary>
    /// <param name="tile">The global tile.</param>
    /// <param name="attribute">The attribute to store, or <see langword="null"/> to remove it.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool SetTileAttribute(TilePosition tile, TileAttribute? attribute)
    {
        if (_map is null)
        {
            return false;
        }

        return Apply(MapEditFactory.SetAttribute(_map.Definition.Id, tile, attribute), coalesce: false);
    }

    private void AddAreaFromFields()
    {
        if (_map is null)
        {
            return;
        }

        var kind = (MapAreaKind)Math.Clamp(_areaKindIndex, 0, AreaKindOptions.Count - 1);
        var nextId = 1;
        foreach (var existing in _map.Definition.Areas)
        {
            nextId = Math.Max(nextId, existing.Id + 1);
        }

        WarpTarget? warp = null;
        if (kind == MapAreaKind.Warp)
        {
            var targetMap = _warpTargetMapId.IsEmpty ? _map.Definition.Id : _warpTargetMapId;
            var targetPosition = WarpTargetPosition
                ?? (_maps.FirstOrDefault(candidate => candidate.Definition.Id == targetMap) is { } targetContent
                    ? OriginOf(targetContent.Definition)
                    : OriginOf(_map.Definition));
            warp = new WarpTarget(targetMap, targetPosition, WarpTargetFacing);
        }

        var area = new MapArea(
            nextId,
            kind,
            new WorldRect(_areaX, _areaY, _areaWidth, _areaHeight),
            _areaName,
            _areaTrigger,
            warp);
        if (AddArea(area))
        {
            Status = FormattableString.Invariant($"Staged {kind} area {nextId}.");
        }
    }

    /// <summary>Adds a rectangular warp, event or safe area.</summary>
    /// <param name="area">The area to add.</param>
    /// <returns><see langword="true"/> when the area was staged.</returns>
    public bool AddArea(MapArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        if (_map is null)
        {
            Status = "Open a workspace before editing.";
            return false;
        }

        if (_map.Definition.Areas.Any(existing => existing.Id == area.Id))
        {
            Status = FormattableString.Invariant($"A map area with identifier {area.Id} already exists.");
            return false;
        }

        return Apply(new AddMapAreaEdit(_map.Definition.Id, area), coalesce: false);
    }

    /// <summary>Removes a rectangular area by its map-local identifier.</summary>
    /// <param name="areaId">The area identifier.</param>
    /// <returns><see langword="true"/> when the area was removed.</returns>
    public bool RemoveArea(int areaId)
    {
        if (_map is null || !_map.Definition.Areas.Any(area => area.Id == areaId))
        {
            Status = "No map area with that identifier exists.";
            return false;
        }

        return Apply(new RemoveMapAreaEdit(_map.Definition.Id, areaId), coalesce: false);
    }

    /// <summary>Adds a named spawn and its tile mirror.</summary>
    /// <param name="tile">The global tile to spawn on.</param>
    /// <param name="kind">The spawn kind.</param>
    /// <param name="facing">The facing applied to the spawned actor.</param>
    /// <returns><see langword="true"/> when the spawn was staged.</returns>
    public bool PlaceSpawn(TilePosition tile, SpawnKind kind, Direction facing) =>
        PlaceSpawnInternal(tile, kind, facing);

    /// <summary>Removes the spawn authored on a tile and its mirror.</summary>
    /// <param name="tile">The tile that hosts the spawn.</param>
    /// <returns><see langword="true"/> when the spawn was removed.</returns>
    public bool RemoveSpawn(TilePosition tile)
    {
        if (_map is null || MapEditFactory.FindSpawn(_map.Definition, tile) is not { } spawn)
        {
            Status = "No spawn is authored on that tile.";
            return false;
        }

        return ApplySequence(MapEditFactory.RemoveSpawn(_map, spawn));
    }

    /// <summary>Adds an NPC placement and its tile mirror.</summary>
    /// <param name="tile">The global tile to place the NPC on.</param>
    /// <param name="npc">The NPC definition to reference.</param>
    /// <param name="world">The exact world position inside the tile, or <see langword="null"/> for the tile center.</param>
    /// <returns><see langword="true"/> when the placement was staged.</returns>
    public bool PlaceNpc(TilePosition tile, ContentId<NpcDefinition> npc, WorldPosition? world = null) =>
        PlaceNpcInternal(tile, npc, world);

    /// <summary>Removes the NPC placement authored on a tile and its mirror.</summary>
    /// <param name="tile">The tile that hosts the placement.</param>
    /// <returns><see langword="true"/> when the placement was removed.</returns>
    public bool RemoveNpc(TilePosition tile)
    {
        if (_map is null || MapEditFactory.FindNpc(_map.Definition, tile) is not { } placement)
        {
            Status = "No NPC placement is authored on that tile.";
            return false;
        }

        return ApplySequence(MapEditFactory.RemoveNpc(_map, placement));
    }

    /// <summary>Moves the NPC placement authored on one tile to another tile.</summary>
    /// <param name="from">The tile that currently hosts the placement.</param>
    /// <param name="to">The destination tile.</param>
    /// <returns><see langword="true"/> when the move was staged.</returns>
    public bool MoveNpc(TilePosition from, TilePosition to)
    {
        if (_map is null)
        {
            return false;
        }

        if (MapEditFactory.FindNpc(_map.Definition, from) is null)
        {
            Status = "No NPC placement is authored on that tile.";
            return false;
        }

        if (!_map.Definition.Contains(to))
        {
            Status = "The NPC destination is outside the map bounds.";
            return false;
        }

        if (MapEditFactory.FindNpc(_map.Definition, to) is not null
            || MapEditFactory.FindSpawn(_map.Definition, to) is not null)
        {
            Status = "The destination tile already hosts a placement or spawn.";
            return false;
        }

        return ApplySequence(MapEditFactory.MoveNpc(_map, from, to));
    }

    /// <summary>Adds a warp edge and its tile mirror.</summary>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <param name="target">The warp destination.</param>
    /// <returns><see langword="true"/> when the warp was staged.</returns>
    public bool AddWarp(TilePosition from, WarpTarget target)
    {
        if (_map is null)
        {
            return false;
        }

        if (!_map.Definition.Contains(from))
        {
            Status = "The warp source is outside the map bounds.";
            return false;
        }

        if (MapEditFactory.FindWarp(_map.Definition, from) is not null)
        {
            Status = "A warp already starts on that tile.";
            return false;
        }

        return ApplySequence(MapEditFactory.AddWarp(_map, new WarpEdge(from, target)));
    }

    /// <summary>Removes the warp that starts on a tile and its mirror.</summary>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <returns><see langword="true"/> when the warp was removed.</returns>
    public bool RemoveWarp(TilePosition from)
    {
        if (_map is null || MapEditFactory.FindWarp(_map.Definition, from) is null)
        {
            Status = "No warp starts on that tile.";
            return false;
        }

        return ApplySequence(MapEditFactory.RemoveWarp(_map, from));
    }

    /// <summary>Selects one map of the draft.</summary>
    /// <param name="id">The map identity.</param>
    public void SelectMap(MapId id)
    {
        _selectedMapId = id;
        Reload();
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
        _images?.Dispose();
        _images = null;
        _renderer = null;
    }

    private bool PaintInternal(TilePosition tile, bool continueStroke)
    {
        if (_map is null)
        {
            return false;
        }

        if (SelectedPaletteEntry is not { } entry)
        {
            Status = "Create a tileset first, then paint with it.";
            return false;
        }

        if (ResolveAutotile(entry) is { } autotile)
        {
            return PaintAutotile(tile, entry, autotile, continueStroke);
        }

        var definition = _map.Definition;
        var slot = entry.Index >= 0 ? entry.Index : definition.AssetPalette.Length;
        var paint = MapEditFactory.Paint(
            definition.Id,
            tile,
            _activeLayer,
            new MapTile(checked((ushort)slot), checked((ushort)PaintSourceX), checked((ushort)PaintSourceY), PaintFlags));

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(10);
        if (entry.Index < 0)
        {
            // The first tile of a tileset also lists its image in the map.
            edits.Add(new SetMapEdit(
                definition.Id,
                definition with { AssetPalette = definition.AssetPalette.Add(entry.Asset) }));
        }

        AddOverwrittenAutotileEdits(
            edits,
            definition,
            tile,
            FindAutotileForTile(definition, tile),
            newCells: null);
        edits.Add(paint);

        return edits.Count == 1
            ? Apply(paint, continueStroke)
            : ApplySequence(edits.ToImmutable(), continueStroke);
    }

    /// <summary>Resolves the autotile rule a palette entry paints, or <see langword="null"/> for a plain tile.</summary>
    private (TilesetDefinition Tileset, AutotileDefinition Autotile)? ResolveAutotile(MapPaletteEntry entry)
    {
        if (entry.Autotile is { } explicitRule && entry.Tileset is { } explicitTileset)
        {
            return (explicitTileset, explicitRule);
        }

        if ((PaintFlags & TileFlags.Autotile) == 0)
        {
            return null;
        }

        foreach (TilesetDefinition tileset in _definitions.Tilesets.Items)
        {
            if (tileset.Texture != entry.Asset)
            {
                continue;
            }

            foreach (AutotileDefinition autotile in tileset.Autotiles)
            {
                if (ContainsSourceCell(tileset, autotile, PaintSourceX, PaintSourceY))
                {
                    return (tileset, autotile);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Paints an autotile cell and re-evaluates every adjacent cell of the same autotile so the new
    /// edges and inner corners match the neighbours.
    /// </summary>
    private bool PaintAutotile(
        TilePosition tile,
        MapPaletteEntry entry,
        (TilesetDefinition Tileset, AutotileDefinition Autotile) rule,
        bool continueStroke)
    {
        if (_map is null)
        {
            return false;
        }

        var definition = _map.Definition;
        if (!definition.Contains(tile))
        {
            return false;
        }

        var (tileset, autotile) = rule;
        if (!TryBuildPattern(tileset, autotile, out var patternTiles, out var patternCells))
        {
            Status = "The autotile rule has no tiles.";
            return false;
        }

        var slot = entry.Index >= 0 ? entry.Index : definition.AssetPalette.Length;
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        if (entry.Index < 0)
        {
            edits.Add(new SetMapEdit(
                definition.Id,
                definition with { AssetPalette = definition.AssetPalette.Add(entry.Asset) }));
        }

        bool IsMember(TilePosition position)
        {
            if (position == tile)
            {
                return true;
            }

            return IsAutotileMember(definition, position, slot, patternCells);
        }

        var affected = new List<TilePosition>(9) { tile };
        foreach ((int dx, int dy) in NeighborOffsets)
        {
            var neighbour = new TilePosition(tile.X + dx, tile.Y + dy);
            if (neighbour != tile && definition.Contains(neighbour) && IsMember(neighbour))
            {
                affected.Add(neighbour);
            }
        }

        var oldRule = FindAutotileForTile(definition, tile);
        var sameRule = oldRule is { } existing &&
            existing.Slot == slot &&
            existing.Tileset.Id == tileset.Id &&
            existing.Autotile == autotile;
        if (!sameRule)
        {
            AddOverwrittenAutotileEdits(edits, definition, tile, oldRule, affected);
        }

        AddAutotileEdits(edits, definition, affected, slot, autotile, patternTiles, IsMember);
        return ApplySequence(edits.ToImmutable(), continueStroke);
    }

    /// <summary>
    /// Re-evaluates the cells of an autotile rule that loses a cell to another tile or autotile, so the
    /// remaining edges stay correct.
    /// </summary>
    private void AddOverwrittenAutotileEdits(
        ImmutableArray<WorkspaceEdit>.Builder edits,
        MapDefinition definition,
        TilePosition tile,
        (TilesetDefinition Tileset, AutotileDefinition Autotile, int Slot)? oldRule,
        IReadOnlyCollection<TilePosition>? newCells)
    {
        if (oldRule is not { } rule)
        {
            return;
        }

        var (tileset, autotile, oldSlot) = rule;
        if (!TryBuildPattern(tileset, autotile, out var oldPatternTiles, out var oldPatternCells))
        {
            return;
        }

        var replaced = new HashSet<TilePosition> { tile };
        if (newCells is not null)
        {
            foreach (TilePosition cell in newCells)
            {
                replaced.Add(cell);
            }
        }

        bool WasOldMember(TilePosition position) =>
            !replaced.Contains(position) &&
            IsAutotileMember(definition, position, oldSlot, oldPatternCells);

        var changed = new HashSet<TilePosition> { tile };
        if (newCells is not null)
        {
            foreach (TilePosition cell in newCells)
            {
                if (cell != tile && IsAutotileMember(definition, cell, oldSlot, oldPatternCells))
                {
                    changed.Add(cell);
                }
            }
        }

        var affected = new HashSet<TilePosition>();
        foreach (TilePosition cell in changed)
        {
            foreach ((int dx, int dy) in NeighborOffsets)
            {
                var neighbour = new TilePosition(cell.X + dx, cell.Y + dy);
                if (definition.Contains(neighbour) && WasOldMember(neighbour))
                {
                    affected.Add(neighbour);
                }
            }
        }

        if (affected.Count == 0)
        {
            return;
        }

        var ordered = affected
            .OrderBy(static position => position.Y)
            .ThenBy(static position => position.X)
            .ToList();
        AddAutotileEdits(edits, definition, ordered, oldSlot, autotile, oldPatternTiles, WasOldMember);
    }

    private void AddAutotileEdits(
        ImmutableArray<WorkspaceEdit>.Builder edits,
        MapDefinition definition,
        List<TilePosition> positions,
        int slot,
        AutotileDefinition autotile,
        Dictionary<int, TilesetTile> patternTiles,
        Func<TilePosition, bool> isMember)
    {
        foreach (TilePosition position in positions)
        {
            var mask = AutotileRules.NeighborMask((dx, dy) =>
            {
                var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                return neighbour != position && isMember(neighbour);
            });
            var tileIndex = autotile.ResolveTileIndex(mask);
            if (!patternTiles.TryGetValue(tileIndex, out TilesetTile resolved))
            {
                continue;
            }

            var value = new MapTile(
                checked((ushort)slot),
                checked((ushort)resolved.SourceX),
                checked((ushort)resolved.SourceY),
                TileFlags.Autotile);
            edits.Add(MapEditFactory.Paint(definition.Id, position, _activeLayer, value));
        }
    }

    private bool TryBuildPattern(
        TilesetDefinition tileset,
        AutotileDefinition autotile,
        out Dictionary<int, TilesetTile> patternTiles,
        out HashSet<(int X, int Y)> patternCells)
    {
        patternTiles = [];
        patternCells = [];
        foreach (TilesetTile pattern in tileset.Tiles)
        {
            patternTiles.TryAdd(pattern.Index, pattern);
        }

        foreach (var index in autotile.Tiles)
        {
            if (patternTiles.TryGetValue(index, out TilesetTile pattern))
            {
                patternCells.Add((pattern.SourceX, pattern.SourceY));
            }
        }

        return patternCells.Count > 0;
    }

    private bool IsAutotileMember(
        MapDefinition definition,
        TilePosition position,
        int slot,
        HashSet<(int X, int Y)> patternCells)
    {
        if (!definition.Contains(position) || ReadTile(_map!, position, _activeLayer) is not { } current)
        {
            return false;
        }

        return current.AssetIndex == slot
            && (current.Flags & TileFlags.Autotile) != 0
            && patternCells.Contains((current.SourceX, current.SourceY));
    }

    private (TilesetDefinition Tileset, AutotileDefinition Autotile, int Slot)? FindAutotileForTile(
        MapDefinition definition,
        TilePosition position)
    {
        if (ReadTile(_map!, position, _activeLayer) is not { } tile ||
            (tile.Flags & TileFlags.Autotile) == 0 ||
            tile.AssetIndex >= definition.AssetPalette.Length)
        {
            return null;
        }

        var asset = definition.AssetPalette[tile.AssetIndex];
        foreach (TilesetDefinition tileset in _definitions.Tilesets.Items)
        {
            if (tileset.Texture != asset)
            {
                continue;
            }

            foreach (AutotileDefinition autotile in tileset.Autotiles)
            {
                if (ContainsSourceCell(tileset, autotile, tile.SourceX, tile.SourceY))
                {
                    return (tileset, autotile, tile.AssetIndex);
                }
            }
        }

        return null;
    }

    /// <summary>The eight neighbour offsets in <see cref="AutotileNeighbors"/> order.</summary>
    private static readonly (int X, int Y)[] NeighborOffsets =
    [
        (0, -1),
        (1, -1),
        (1, 0),
        (1, 1),
        (0, 1),
        (-1, 1),
        (-1, 0),
        (-1, -1),
    ];

    private static bool ContainsSourceCell(
        TilesetDefinition tileset,
        AutotileDefinition autotile,
        int sourceX,
        int sourceY)
    {
        foreach (TilesetTile tile in tileset.Tiles)
        {
            if (tile.SourceX != sourceX || tile.SourceY != sourceY)
            {
                continue;
            }

            foreach (var index in autotile.Tiles)
            {
                if (index == tile.Index)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static MapTile? ReadTile(MapContent map, TilePosition position, MapTileLayer layer)
    {
        ChunkCoord coord = TileGeometry.ChunkOf(position);
        if (!map.TryGetChunk(coord, out MapChunk? chunk))
        {
            return null;
        }

        TileLayer tiles = layer == MapTileLayer.Ground ? chunk.Ground : chunk.Fringe;
        if (tiles.IsEmpty)
        {
            return null;
        }

        return tiles[TileGeometry.LocalIndex(position)];
    }

    private bool EraseInternal(TilePosition tile, bool continueStroke)
    {
        if (_map is null)
        {
            return false;
        }

        // Without an empty palette slot, the unauthored cell is palette 0, cell 0,0.
        var edit = MapEditFactory.Erase(_map.Definition, tile, _activeLayer)
            ?? MapEditFactory.Paint(_map.Definition.Id, tile, _activeLayer, MapEditFactory.EmptyTile);
        var definition = _map.Definition;
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(10);
        edits.Add(edit);
        AddOverwrittenAutotileEdits(
            edits,
            definition,
            tile,
            FindAutotileForTile(definition, tile),
            newCells: null);
        return edits.Count > 1
            ? ApplySequence(edits.ToImmutable(), continueStroke)
            : Apply(edit, continueStroke);
    }

    private bool ToggleCollisionInternal(TilePosition tile)
    {
        if (_map is null)
        {
            return false;
        }

        bool blocked = MapSelection.Read(_map, tile, _activeLayer).Blocked;
        return Apply(MapEditFactory.SetCollision(_map.Definition.Id, tile, !blocked), coalesce: false);
    }

    /// <summary>Stages the inspector's attribute values on the selected tile.</summary>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool ApplyAttribute()
    {
        if (_selection is not { } selection)
        {
            Status = "Select a tile before editing its attribute.";
            return false;
        }

        return ApplyAttributeInternal(selection.Position);
    }

    private bool ApplyAttributeInternal(TilePosition tile)
    {
        if (_map is null)
        {
            return false;
        }

        // Merge into the authored attribute: Spawn, Warp, and the NPC mirror are authored data, so a
        // blocked/light/trigger edit must not erase them.
        TileAttribute current = MapEditFactory.ReadAttribute(_map, tile) ?? TileAttribute.Empty;
        TileAttribute merged = current with
        {
            Blocked = AttributeBlocked,
            Light = AttributeLight,
            LightColor = AttributeLight == 0
                ? null
                : AttributeLightColorIndex < LightColors.Length ? LightColors[AttributeLightColorIndex] : _customLightColor,
            LightFlickers = AttributeLight != 0 && AttributeLightFlickers,
            Trigger = AttributeTrigger,
        };

        TileAttribute? value = merged.IsEmpty ? null : merged;
        return Apply(MapEditFactory.SetAttribute(_map.Definition.Id, tile, value), coalesce: false);
    }

    private bool PlaceSpawnInternal(TilePosition tile, SpawnKind kind, Direction facing)
    {
        if (_map is null)
        {
            return false;
        }

        if (!_map.Definition.Contains(tile))
        {
            Status = "The spawn tile is outside the map bounds.";
            return false;
        }

        if (MapEditFactory.FindSpawn(_map.Definition, tile) is not null)
        {
            Status = "A spawn already exists on that tile.";
            return false;
        }

        if (MapEditFactory.FindNpc(_map.Definition, tile) is not null)
        {
            Status = "An NPC placement hosts that tile; the spawn mirror would overwrite it.";
            return false;
        }

        if (kind == SpawnKind.Npc)
        {
            Status = "Use the NPC tool to author an NPC spawn and its placement.";
            return false;
        }

        var spawn = new SpawnPoint(MapEditFactory.NextSpawnId(_map.Definition), tile, facing, kind);
        return ApplySequence(MapEditFactory.AddSpawn(_map, spawn));
    }

    private bool PlaceNpcInternal(TilePosition tile, ContentId<NpcDefinition> npc, WorldPosition? world = null)
    {
        if (_map is null)
        {
            return false;
        }

        if (!_map.Definition.Contains(tile))
        {
            Status = "The NPC tile is outside the map bounds.";
            return false;
        }

        if (MapEditFactory.FindNpc(_map.Definition, tile) is not null)
        {
            Status = "An NPC placement already exists on that tile.";
            return false;
        }

        if (MapEditFactory.FindSpawn(_map.Definition, tile) is not null)
        {
            Status = "A spawn already hosts that tile; the NPC mirror would overwrite it.";
            return false;
        }

        return ApplySequence(MapEditFactory.AddNpc(_map, new NpcPlacement(npc, tile, world: world)));
    }

    private bool PlaceDefaultWarpInternal(TilePosition tile)
    {
        if (_map is null)
        {
            return false;
        }

        return AddWarp(tile, ResolveWarpTarget(tile));
    }

    /// <summary>Resolves the warp target the warp tool stages.</summary>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <returns>The configured target, or a sensible default that avoids a self-warp to the source tile.</returns>
    private WarpTarget ResolveWarpTarget(TilePosition from)
    {
        MapContent? targetMap = null;
        if (!WarpTargetMapId.IsEmpty)
        {
            foreach (MapContent candidate in _maps)
            {
                if (candidate.Definition.Id == WarpTargetMapId)
                {
                    targetMap = candidate;
                    break;
                }
            }
        }

        if (targetMap is null)
        {
            foreach (MapContent candidate in _maps)
            {
                if (!_map!.Definition.Id.Equals(candidate.Definition.Id))
                {
                    targetMap = candidate;
                    break;
                }
            }
        }

        targetMap ??= _map!;
        MapId targetId = targetMap.Definition.Id;
        TilePosition position = WarpTargetPosition ?? OriginOf(targetMap.Definition);
        if (targetId == _map!.Definition.Id && position == from)
        {
            position = NextTile(from, targetMap.Definition.Bounds);
        }

        return new WarpTarget(targetId, position, WarpTargetFacing);
    }

    private static TilePosition OriginOf(MapDefinition definition) =>
        definition.Bounds.IsEmpty ? TilePosition.Zero : new TilePosition(definition.Bounds.X, definition.Bounds.Y);

    private static TilePosition NextTile(TilePosition from, TileRect bounds)
    {
        if (bounds.IsEmpty)
        {
            return from;
        }

        if (from.X + 1 < bounds.Right)
        {
            return new TilePosition(from.X + 1, from.Y);
        }

        if (from.Y + 1 < bounds.Bottom)
        {
            return new TilePosition(from.X, from.Y + 1);
        }

        return new TilePosition(bounds.X, bounds.Y);
    }

    private bool TrySelectedNpc(TilePosition tile, WorldPosition? world = null) =>
        SelectedNpc is { } npc && PlaceNpcInternal(tile, npc, world);

    private bool Apply(WorkspaceEdit edit, bool coalesce)
    {
        if (_session is null)
        {
            Status = "Open a workspace before editing.";
            return false;
        }

        try
        {
            var before = _session.Diff();
            _session.Apply(edit, coalesce);
            var after = _session.Diff();
            if (before.Changes.SequenceEqual(after.Changes))
            {
                Status = "No change.";
                return false;
            }

            Status = "Edit staged.";
            return true;
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
    }

    /// <summary>Stages a multi-document operation as one undo step, or nothing when a step is rejected.</summary>
    /// <param name="edits">The edits to apply in order.</param>
    /// <param name="coalesceWithPrevious">
    /// Whether the operation continues an open stroke group.
    /// </param>
    /// <returns><see langword="true"/> when every step was staged.</returns>
    public bool ApplySequence(ImmutableArray<WorkspaceEdit> edits, bool coalesceWithPrevious = false)
    {
        if (edits.IsDefaultOrEmpty)
        {
            return false;
        }

        if (_session is null)
        {
            Status = "Open a workspace before editing.";
            return false;
        }

        try
        {
            _session.ApplyAll(edits, coalesceWithPrevious);
            Status = "Edit staged.";
            return true;
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        if (_session is null)
        {
            ClearDraft();
            return;
        }

        if (!_session.TryGetDraftSnapshot(out ContentSnapshot? snapshot))
        {
            ClearDraft();
            return;
        }

        MapId previousMapId = _map?.Definition.Id ?? MapId.Empty;
        MapDefinition? previousDefinition = _map?.Definition;
        _revision = snapshot.Revision;
        _definitions = snapshot.Definitions;
        _localization = snapshot.Localization;
        _maps = [.. snapshot.Maps.Items];
        _mapIds = [.. _maps.Select(static map => map.Definition.Id)];
        _npcIds = [.. snapshot.Definitions.Npcs.Items.Select(static npc => npc.Id)];

        MapContent? selected = null;
        if (!_selectedMapId.IsEmpty)
        {
            snapshot.Maps.TryGet(_selectedMapId, out selected);
        }

        selected ??= snapshot.Maps.Items.Count > 0 ? snapshot.Maps.Items[0] : null;
        _map = selected;
        _selectedMapId = selected?.Definition.Id ?? MapId.Empty;

        if (!previousMapId.IsEmpty && previousMapId != _selectedMapId)
        {
            // A different map can never reuse the previous map's cached chunk lists, even when the
            // content revision did not change.
            _scene.Invalidate(previousMapId);
        }

        TileSize = snapshot.Rules.TileSize;
        Viewport.SetTileSize(TileSize);
        OnPropertyChanged(nameof(TileSize));

        if (_scene.Chunks.TileSize != TileSize
            || !ReferenceEquals(_assets, snapshot.Assets)
            || !ReferenceEquals(previousDefinition, _map?.Definition))
        {
            // A changed map definition invalidates the chunk cache even when the chunk hashes and the
            // asset catalog are unchanged, because the palette, bounds, or authored collections moved.
            _assets = snapshot.Assets;
            _scene = new MapCanvasSceneBuilder(_assets, snapshot.Rules.TileSize);
        }
        else
        {
            _scene.Activate(_revision);
        }

        if (_map is not null)
        {
            Viewport.SetBounds(_map.Definition.Bounds);
        }

        RebuildChoices();
        RebuildPalette();
        _frame = null;
        RefreshSelection();
        OnPropertyChanged(nameof(CachedChunkCount));
        OnPropertyChanged(nameof(SpawnToolSummary));
        OnPropertyChanged(nameof(WarpToolSummary));
        OnPropertyChanged(nameof(WarpTargetMapIndex));
        OnPropertyChanged(nameof(AttributeEditorSummary));
        ApplyAttributeCommand.RaiseCanExecuteChanged();
        ScanDiagnostics();
        OnPropertyChanged(nameof(Map));
        OnPropertyChanged(nameof(Areas));
        SelectedArea = null;
        AddAreaCommand?.RaiseCanExecuteChanged();
        RemoveAreaCommand?.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(MapSummary));
        OnPropertyChanged(nameof(EnvironmentSummary));
        OnPropertyChanged(nameof(FightRuleIndex));
        OnPropertyChanged(nameof(CopyIndex));
        OnPropertyChanged(nameof(HasCopies));
        OnPropertyChanged(nameof(CopyResetText));
        OnPropertyChanged(nameof(ReturnMapIndex));
        OnPropertyChanged(nameof(DeathPercentText));
        OnPropertyChanged(nameof(ReturnX));
        OnPropertyChanged(nameof(ReturnY));
        LoadMapChoices(snapshot.Assets);
        RefreshMapProperties(snapshot.Assets);
        FrameInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildChoices()
    {
        _mapChoices.Clear();
        _returnChoices.Clear();
        _returnChoices.Add("The class start");
        _allMapEntries.Clear();
        foreach (MapContent map in _maps)
        {
            var name = Text(map.Definition.Name);
            _mapChoices.Add(name);
            _returnChoices.Add(name);
            _allMapEntries.Add(new MapExplorerEntry(map.Definition.Id, name));
        }

        _npcChoices.Clear();
        foreach (ContentId<NpcDefinition> npc in _npcIds)
        {
            _npcChoices.Add(_definitions.Npcs.TryGet(npc, out var definition) ? Text(definition.Name) : Short(npc.Value));
        }

        OnPropertyChanged(nameof(SelectedMapIndex));
        OnPropertyChanged(nameof(SelectedNpcIndex));
        RefreshObjectChoices();
        RefreshMapExplorer();
    }

    /// <summary>Applies <see cref="MapFilter"/> to the Map Explorer list without changing the map picker.</summary>
    private void RefreshMapExplorer()
    {
        var filter = _mapFilter.Trim();
        _filteredMaps.Clear();
        foreach (MapExplorerEntry entry in _allMapEntries)
        {
            if (filter.Length == 0 || entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                _filteredMaps.Add(entry);
            }
        }

        MapExplorerEntry? selected = _filteredMaps.FirstOrDefault(entry => entry.Id == _selectedMapId);
        if (!ReferenceEquals(_selectedMapEntry, selected))
        {
            _selectedMapEntry = selected;
            OnPropertyChanged(nameof(SelectedMapEntry));
        }
    }

    /// <summary>
    /// What can be painted: the images this map already uses, then every other tileset of the game.
    /// </summary>
    private void RebuildPalette()
    {
        MapPaletteEntry? selectedEntry = SelectedPaletteEntry;
        var selected = selectedEntry?.Asset;
        var selectedAutotile = selectedEntry?.Autotile;
        var selectedTileset = selectedEntry?.Tileset;
        _palette.Clear();
        if (_map is { } map)
        {
            var palette = map.Definition.AssetPalette;
            for (var index = 0; index < palette.Length; index++)
            {
                if (!palette[index].IsEmpty && palette[index] != BlankTileAsset.Id)
                {
                    AddEntry(index, palette[index]);
                }
            }

            foreach (var tileset in _definitions.Tilesets.Items)
            {
                if (!palette.Contains(tileset.Texture) && _palette.All(entry => entry.Asset != tileset.Texture))
                {
                    AddEntry(-1, tileset.Texture);
                }

                foreach (var autotile in tileset.Autotiles)
                {
                    var index = -1;
                    for (var i = 0; i < palette.Length; i++)
                    {
                        if (palette[i] == tileset.Texture)
                        {
                            index = i;
                            break;
                        }
                    }

                    _assets.TryGet(tileset.Texture, out var descriptor);
                    _palette.Add(new MapPaletteEntry(index, tileset.Texture, descriptor)
                    {
                        Name = GameText.Read(_localization, tileset.Name),
                        Tileset = tileset,
                        Autotile = autotile,
                    });
                }
            }
        }

        var kept = -1;
        if (selectedAutotile is not null)
        {
            for (var i = 0; i < _palette.Count; i++)
            {
                if (_palette[i].Asset == selected &&
                    _palette[i].Autotile is { } candidate &&
                    candidate.Name == selectedAutotile.Name &&
                    _palette[i].Tileset?.Id == selectedTileset?.Id)
                {
                    kept = i;
                    break;
                }
            }
        }
        else if (selected is { } asset)
        {
            for (var i = 0; i < _palette.Count; i++)
            {
                if (_palette[i].Asset == asset && _palette[i].Autotile is null)
                {
                    kept = i;
                    break;
                }
            }
        }

        _selectedPaletteIndex = kept >= 0 ? kept : Math.Clamp(_selectedPaletteIndex, 0, Math.Max(0, _palette.Count - 1));
        OnPropertyChanged(nameof(SelectedPaletteIndex));
        OnPropertyChanged(nameof(SelectedPaletteImage));
        OnPropertyChanged(nameof(SelectedPaletteEntry));
        OnPropertyChanged(nameof(PaletteSummary));

        void AddEntry(int index, AssetId asset)
        {
            _assets.TryGet(asset, out var descriptor);
            var tileset = _definitions.Tilesets.Items.FirstOrDefault(candidate => candidate.Texture == asset);
            _palette.Add(new MapPaletteEntry(index, asset, descriptor)
            {
                Name = tileset is null ? null : GameText.Read(_localization, tileset.Name),
            });
        }
    }

    private string Text(LocalizationKey key) => _localization.Get(key);

    // The sky and the dark as players see them, standing still.
    private IReadOnlyList<DrawCommand> Atmosphere(MapContent map)
    {
        var environment = map.Definition.Environment;
        var view = Viewport.Camera.VisibleWorld;
        var pixel = Math.Max(1, _scene.Chunks.ToWorldUnits(1));
        var builder = new DrawListBuilder();
        if (environment.FogTexture is { } fog && _assets.TryGet(fog, out var picture))
        {
            WeatherField.AddFog(builder, view, pixel, fog, picture.Width, picture.Height, environment.FogOpacity / 100f, 0);
        }

        var darkness = environment.Darkness;
        if (!environment.Indoors
            && environment.Weather is { } id
            && _definitions.Weathers.TryGet(id, out var weather))
        {
            if (weather.FogPicture is { } mist && _assets.TryGet(mist, out var drawn))
            {
                WeatherField.AddFog(builder, view, pixel, mist, drawn.Width, drawn.Height, weather.FogOpacity / 100f, 0);
            }

            WeatherField.AddParticles(builder, view, pixel, weather, seconds: 0, amount: 1);
            darkness = 100 - ((100 - darkness) * (100 - weather.Darkness) / 100);
        }

        if (darkness > 0)
        {
            _lightField.Add(
                builder,
                view,
                WorldUnits.PerTile / 4,
                LightField.Darkness(darkness),
                LightSource.FromTiles(map),
                tick: 0);
        }

        return builder.Build().Items;
    }

    /// <summary>What the tiles do not show: characters, warps, the player start and blocked tiles.</summary>
    private IEnumerable<DrawCommand> Overlay(MapContent map)
    {
        if (ShowLighting)
        {
            foreach (var command in Atmosphere(map))
            {
                yield return command;
            }
        }

        if (ActiveToolIndex == (int)MapToolKind.Collision)
        {
            foreach (var chunk in map.Chunks.Values)
            {
                var origin = chunk.Coord.ToTileRect();
                for (var index = 0; index < TileLayer.Length; index++)
                {
                    var x = index % ChunkCoord.SizeInTiles;
                    var y = index / ChunkCoord.SizeInTiles;
                    if (chunk.Collision.IsBlocked(x, y))
                    {
                        yield return Marker(new TilePosition(origin.X + x, origin.Y + y), new Rgba(230, 70, 60, 110));
                    }
                }
            }
        }

        foreach (var area in map.Definition.Areas)
        {
            var color = area.Kind switch
            {
                MapAreaKind.Warp => new Rgba(70, 140, 255, 70),
                MapAreaKind.Event => new Rgba(255, 170, 40, 70),
                MapAreaKind.Indoors => new Rgba(190, 130, 255, 70),
                _ => new Rgba(80, 220, 120, 70),
            };
            yield return new DrawQuad(
                RectF.FromWorld(area.Rect.X, area.Rect.Y, area.Rect.Width, area.Rect.Height),
                color,
                SceneLayers.Overlays,
                area.Rect.Y);
        }

        foreach (var warp in map.Definition.Warps)
        {
            yield return Marker(warp.From, new Rgba(70, 140, 255, 150));
        }

        foreach (var spawn in map.Definition.Spawns)
        {
            yield return Marker(spawn.Position, new Rgba(80, 230, 120, 150));
        }

        foreach (var placed in map.Definition.Events)
        {
            var look = _definitions.Events.TryGet(placed.Event, out var definition) && definition.Pages.Length > 0
                ? definition.Pages[0].Picture
                : AssetId.Empty;
            if (look.IsEmpty || !_assets.TryGet(look, out var picture))
            {
                yield return Marker(placed.Position, new Rgba(255, 120, 200, 170));
                continue;
            }

            var at = placed.Position.ToWorld();
            yield return new DrawSprite(
                look,
                RectF.FromWorld(
                    at.X,
                    at.Y,
                    _scene.Chunks.ToWorldUnits(picture.Width),
                    _scene.Chunks.ToWorldUnits(picture.Height)),
                new RectF(0, 0, picture.Width, picture.Height),
                SceneLayers.Characters,
                at.Y,
                Rgba.White,
                SpriteFlip.None);
        }

        foreach (var placement in map.Definition.Npcs)
        {
            if (!_definitions.Npcs.TryGet(placement.Npc, out var npc) ||
                !_assets.TryGet(npc.Sprite, out var sprite))
            {
                yield return Marker(placement.Position, new Rgba(255, 190, 40, 180));
                continue;
            }

            // A sheet shows its standing frame facing down; any other image is shown whole.
            var frame = sprite.Frames.Length == 12 ? sprite.Frames[6] : default;
            var source = sprite.Frames.Length == 12
                ? new RectF(frame.X, frame.Y, frame.Width, frame.Height)
                : new RectF(0, 0, sprite.Width, sprite.Height);
            var world = placement.Position.ToWorld();
            yield return new DrawSprite(
                npc.Sprite,
                RectF.FromWorld(
                    world.X,
                    world.Y,
                    _scene.Chunks.ToWorldUnits((int)source.Width),
                    _scene.Chunks.ToWorldUnits((int)source.Height)),
                source,
                SceneLayers.Characters,
                world.Y,
                Rgba.White,
                SpriteFlip.None);
        }
    }

    private static DrawQuad Marker(TilePosition tile, Rgba color)
    {
        var world = tile.ToWorld();
        return new DrawQuad(
            RectF.FromWorld(world.X, world.Y, WorldUnits.PerTile, WorldUnits.PerTile),
            color,
            SceneLayers.Overlays,
            world.Y);
    }

    private void RefreshSelection(bool loadAttributeEditor = true)
    {
        _selection = _hasSelection && _map is { } map
            ? MapSelection.Read(map, _selectedTile, _activeLayer)
            : null;

        if (loadAttributeEditor)
        {
            LoadAttributeEditor();
        }

        RefreshInspector();
    }

    private void LoadAttributeEditor()
    {
        TileAttribute? attribute = _selection?.Attribute;
        AttributeBlocked = attribute?.Blocked ?? false;
        AttributeLight = attribute?.Light ?? 0;
        _customLightColor = attribute?.LightColor;
        var preset = Array.IndexOf(LightColors, attribute?.LightColor);
        AttributeLightColorIndex = preset >= 0 ? preset : LightColors.Length;
        AttributeLightFlickers = attribute?.LightFlickers ?? false;
        AttributeTrigger = attribute?.Trigger ?? string.Empty;
    }

    private void RefreshInspector()
    {
        _inspectorLines.Clear();
        _inspectorLines.Add(SelectionSummary);
        _inspectorLines.Add(FormattableString.Invariant($"ground: {GroundSummary}"));
        _inspectorLines.Add(FormattableString.Invariant($"fringe: {FringeSummary}"));
        _inspectorLines.Add(FormattableString.Invariant($"collision: {CollisionSummary}"));
        _inspectorLines.Add(FormattableString.Invariant($"attribute: {AttributeSummary}"));
        _inspectorLines.Add(SpawnSummary);
        _inspectorLines.Add(NpcSummary);
        _inspectorLines.Add(WarpSummary);
        _inspectorLines.Add(SpawnToolSummary);
        _inspectorLines.Add(WarpToolSummary);
        _inspectorLines.Add(AttributeEditorSummary);
        _inspectorLines.Add(FormattableString.Invariant($"palette: {PaletteSummary}"));

        OnPropertyChanged(nameof(Selection));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(GroundSummary));
        OnPropertyChanged(nameof(FringeSummary));
        OnPropertyChanged(nameof(CollisionSummary));
        OnPropertyChanged(nameof(AttributeSummary));
        OnPropertyChanged(nameof(SpawnSummary));
        OnPropertyChanged(nameof(NpcSummary));
        OnPropertyChanged(nameof(WarpSummary));
        OnPropertyChanged(nameof(SpawnToolSummary));
        OnPropertyChanged(nameof(WarpToolSummary));
        OnPropertyChanged(nameof(AttributeEditorSummary));
        OnPropertyChanged(nameof(SelectedPaletteEntry));
        OnPropertyChanged(nameof(PaletteSummary));
        RefreshSelectionActions();
        RefreshObjectSelection();
    }

    private void ScanDiagnostics()
    {
        _diagnostics = _maps.IsDefaultOrEmpty
            ? []
            : MapValidationScanner.Scan(_maps, _assets, TileSize);
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void InvalidateFrame()
    {
        _frame = null;
        FrameInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private int IndexOfMap(MapId id)
    {
        for (var index = 0; index < _mapIds.Length; index++)
        {
            if (_mapIds[index] == id)
            {
                return index;
            }
        }

        return -1;
    }

    private static int IndexOfChoice<T>(IReadOnlyList<T> choices, T value)
    {
        for (var index = 0; index < choices.Count; index++)
        {
            if (EqualityComparer<T>.Default.Equals(choices[index], value))
            {
                return index;
            }
        }

        return -1;
    }

    private static string TileSummary(MapTile? tile) => tile is { } value
        ? FormattableString.Invariant($"palette {value.AssetIndex} @{value.SourceX},{value.SourceY} · {value.Flags}")
        : "none";

    private static string Respawn(NpcPlacement npc) =>
        npc.InheritsRespawn
            ? "inherits respawn"
            : FormattableString.Invariant($"respawn {npc.RespawnSeconds.ToString(CultureInfo.InvariantCulture)}s");

    private static string Asset(AssetId? asset) =>
        asset is { IsEmpty: false } value ? Short(value.Value) : "—";

    private static string Short(Guid id) => id.ToString("D")[..8];
}
