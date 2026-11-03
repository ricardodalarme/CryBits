using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editors.Rendering;
using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using CryBits.Rendering.Skia;
using CryBits.Rendering.Text;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;

namespace CryBits.Editors.Modules.Maps;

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
public sealed class MapEditorViewModel : EditorModuleViewModel, IMapCanvasSource, IDisposable
{
    private readonly ObservableCollection<MapPaletteEntry> _palette = [];
    private readonly ObservableCollection<string> _mapChoices = [];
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
    ];
    private readonly ImmutableArray<string> _layerNames = ["Ground", "Fringe"];

    private IEditorWorkspaceSession? _session;
    private MapCanvasSceneBuilder _scene = new(AssetCatalog.Empty);
    private AssetCatalog _assets = AssetCatalog.Empty;
    private MapContent? _map;
    private ContentRevision _revision = ContentRevision.Empty;
    private MapCanvasFrame? _frame;
    private SkiaImageCache? _images;
    private SkiaMapRenderer? _renderer;
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private ImmutableArray<MapId> _mapIds = [];
    private ImmutableArray<ContentId<NpcDefinition>> _npcIds = [];
    private MapSelection? _selection;
    private MapId _selectedMapId = MapId.Empty;
    private TilePosition _selectedTile;
    private MapToolKind _activeTool = MapToolKind.Paint;
    private MapTileLayer _activeLayer = MapTileLayer.Ground;
    private int _selectedPaletteIndex;
    private int _selectedNpcIndex;
    private bool _hasSelection;
    private bool _strokeHasEdit;
    private bool _disposed;

    /// <summary>Creates the Maps module.</summary>
    public MapEditorViewModel()
        : base(
            "maps",
            "Maps",
            "Paint tiles, mask collision, author attributes, spawns, NPCs, and warps.")
    {
        Viewport = new MapViewport(800, 600, TileRect.Zero);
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
            }
        }
    }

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
        set => SetProperty(ref _activeTool, value);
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

    /// <summary>The selected palette entry, or <see langword="null"/> when the palette is empty.</summary>
    public MapPaletteEntry? SelectedPaletteEntry =>
        _selectedPaletteIndex >= 0 && _selectedPaletteIndex < _palette.Count
            ? _palette[_selectedPaletteIndex]
            : null;

    /// <summary>The selected NPC identity, or <see langword="null"/> when the draft has no NPCs.</summary>
    public ContentId<NpcDefinition>? SelectedNpc =>
        _selectedNpcIndex >= 0 && _selectedNpcIndex < _npcIds.Length
            ? _npcIds[_selectedNpcIndex]
            : null;

    /// <summary>A readable map bounds and zone summary.</summary>
    public string MapSummary => _map is { } map
        ? FormattableString.Invariant(
            $"bounds {map.Definition.Bounds.Width}x{map.Definition.Bounds.Height} at {map.Definition.Bounds.X},{map.Definition.Bounds.Y} · zone {Short(map.Definition.Zone.Value)}")
        : "No map open";

    /// <summary>A readable environment summary.</summary>
    public string EnvironmentSummary => _map is { } map
        ? FormattableString.Invariant(
            $"light {map.Definition.Environment.AmbientLight} · weather {map.Definition.Environment.Weather} · music {Asset(map.Definition.Environment.Music)} · fog {Asset(map.Definition.Environment.FogTexture)}")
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
            $"npc {Short(npc.Npc.Value)} · {Respawn(npc)}")
        : "no NPC";

    /// <summary>A readable warp summary.</summary>
    public string WarpSummary => _selection?.Warp is { } warp
        ? FormattableString.Invariant(
            $"warp → {Short(warp.Target.Map.Value)} at {warp.Target.Position.X},{warp.Target.Position.Y} · facing {warp.Target.Facing}")
        : "no warp";

    /// <summary>A readable active palette summary.</summary>
    public string PaletteSummary => SelectedPaletteEntry?.DisplayText ?? "No palette entry";

    /// <inheritdoc />
    public SkiaMapRenderer Renderer => _renderer ??= new SkiaMapRenderer(
        _images ??= new SkiaImageCache(EditorAssetImageSource.Empty, new SkiaImageFactory()),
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
        _npcChoices.Clear();
        _inspectorLines.Clear();
        _mapIds = [];
        _npcIds = [];
        _diagnostics = [];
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
            _frame = _scene.Build(_map, _revision, Viewport.Camera);
        }

        return _frame;
    }

    /// <inheritdoc />
    public void SelectTile(int screenX, int screenY) => SelectTile(Viewport.ScreenToTile(screenX, screenY));

    /// <summary>Selects a tile and refreshes the inspector.</summary>
    /// <param name="tile">The tile to select.</param>
    public void SelectTile(TilePosition tile)
    {
        _selectedTile = tile;
        _hasSelection = true;
        RefreshSelection();
    }

    /// <inheritdoc />
    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke)
    {
        TilePosition tile = Viewport.ScreenToTile(screenX, screenY);
        SelectTile(tile);

        if (_map is null)
        {
            Status = "Open a workspace before editing.";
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
            MapToolKind.Attribute => ToggleAttributeBlockedInternal(tile),
            MapToolKind.Spawn => PlaceSpawnInternal(tile, SpawnKind.Player, Direction.Down),
            MapToolKind.Npc => TrySelectedNpc(tile),
            MapToolKind.Warp => PlaceDefaultWarpInternal(tile),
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
    /// <returns><see langword="true"/> when the placement was staged.</returns>
    public bool PlaceNpc(TilePosition tile, ContentId<NpcDefinition> npc) => PlaceNpcInternal(tile, npc);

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

        MapTile value = new(
            checked((ushort)Math.Clamp(_selectedPaletteIndex, 0, ushort.MaxValue)),
            0,
            0,
            TileFlags.None);
        return Apply(
            MapEditFactory.Paint(_map.Definition.Id, tile, _activeLayer, value),
            continueStroke);
    }

    private bool EraseInternal(TilePosition tile, bool continueStroke)
    {
        if (_map is null)
        {
            return false;
        }

        return Apply(
            MapEditFactory.Erase(_map.Definition, tile, _activeLayer),
            continueStroke);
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

    private bool ToggleAttributeBlockedInternal(TilePosition tile)
    {
        if (_map is null)
        {
            return false;
        }

        TileAttribute current = MapEditFactory.ReadAttribute(_map, tile) ?? TileAttribute.Empty;
        TileAttribute? next = current with { Blocked = !current.Blocked };
        if (next.IsEmpty)
        {
            next = null;
        }

        return Apply(MapEditFactory.SetAttribute(_map.Definition.Id, tile, next), coalesce: false);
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

        var spawn = new SpawnPoint(MapEditFactory.NextSpawnId(_map.Definition), tile, facing, kind);
        return ApplySequence(MapEditFactory.AddSpawn(_map, spawn));
    }

    private bool PlaceNpcInternal(TilePosition tile, ContentId<NpcDefinition> npc)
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

        return ApplySequence(MapEditFactory.AddNpc(_map, new NpcPlacement(npc, tile)));
    }

    private bool PlaceDefaultWarpInternal(TilePosition tile)
    {
        if (_map is not { } map)
        {
            return false;
        }

        WarpTarget target = new(
            map.Definition.Id,
            map.Definition.Bounds.IsEmpty ? TilePosition.Zero : new TilePosition(map.Definition.Bounds.X, map.Definition.Bounds.Y),
            Direction.None);
        return AddWarp(tile, target);
    }

    private bool TrySelectedNpc(TilePosition tile) =>
        SelectedNpc is { } npc && PlaceNpcInternal(tile, npc);

    private bool Apply(WorkspaceEdit edit, bool coalesce)
    {
        if (_session is null)
        {
            Status = "Open a workspace before editing.";
            return false;
        }

        try
        {
            _session.Apply(edit, coalesce);
            Status = "Edit staged.";
            return true;
        }
        catch (ArgumentException exception)
        {
            Status = exception.Message;
            return false;
        }
    }

    private bool ApplySequence(ImmutableArray<WorkspaceEdit> edits)
    {
        if (edits.IsDefaultOrEmpty)
        {
            return false;
        }

        foreach (var edit in edits)
        {
            if (!Apply(edit, coalesce: false))
            {
                return false;
            }
        }

        return true;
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
        _revision = snapshot.Revision;
        _mapIds = [.. snapshot.Maps.Items.Select(static map => map.Definition.Id)];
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

        if (!ReferenceEquals(_assets, snapshot.Assets))
        {
            _assets = snapshot.Assets;
            _scene = new MapCanvasSceneBuilder(_assets);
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
        ScanDiagnostics();
        OnPropertyChanged(nameof(Map));
        OnPropertyChanged(nameof(MapSummary));
        OnPropertyChanged(nameof(EnvironmentSummary));
        FrameInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildChoices()
    {
        _mapChoices.Clear();
        foreach (MapId id in _mapIds)
        {
            _mapChoices.Add(Short(id.Value));
        }

        _npcChoices.Clear();
        foreach (ContentId<NpcDefinition> npc in _npcIds)
        {
            _npcChoices.Add(Short(npc.Value));
        }

        OnPropertyChanged(nameof(SelectedMapIndex));
        OnPropertyChanged(nameof(SelectedNpcIndex));
    }

    private void RebuildPalette()
    {
        _palette.Clear();
        if (_map is { } map)
        {
            ImmutableArray<AssetId> palette = map.Definition.AssetPalette;
            for (var index = 0; index < palette.Length; index++)
            {
                AssetId asset = palette[index];
                AssetDescriptor? descriptor = null;
                if (!asset.IsEmpty)
                {
                    _assets.TryGet(asset, out descriptor);
                }

                _palette.Add(new MapPaletteEntry(index, asset, descriptor));
            }
        }

        SelectedPaletteIndex = Math.Min(_selectedPaletteIndex, Math.Max(0, _palette.Count - 1));
        OnPropertyChanged(nameof(SelectedPaletteEntry));
        OnPropertyChanged(nameof(PaletteSummary));
    }

    private void RefreshSelection()
    {
        _selection = _hasSelection && _map is { } map
            ? MapSelection.Read(map, _selectedTile, _activeLayer)
            : null;
        RefreshInspector();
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
        OnPropertyChanged(nameof(SelectedPaletteEntry));
        OnPropertyChanged(nameof(PaletteSummary));
    }

    private void ScanDiagnostics()
    {
        _diagnostics = _map is null
            ? []
            : MapValidationScanner.Scan(_map, _assets);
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
