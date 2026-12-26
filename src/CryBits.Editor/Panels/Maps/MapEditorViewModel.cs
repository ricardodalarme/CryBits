using CryBits.Content.Pipeline.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Rendering;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Rendering.Assets;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Maps;

/// <summary>
/// The Maps module: the panels around the map canvas and the tool a click on the canvas uses.
/// </summary>
/// <remarks>
/// <para>
/// Every tool stages a typed workspace edit through <see cref="IProjectSession"/>; the module
/// never mutates a catalog or a map payload. Paint and erase pass through the session's stroke
/// coalescing, so a drag is one undo unit even though every tile remains in the publish log.
/// </para>
/// <para>
/// The draft snapshot is read once per session mutation. That snapshot supplies the map chunks, the
/// asset palette, the NPC roster, and the catalog the canvas renders against, so a single edit
/// invalidates the frame exactly once.
/// </para>
/// </remarks>
public sealed class MapEditorViewModel : EditorModuleViewModel, IDisposable
{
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
    private ImmutableArray<Diagnostic> _diagnostics = [];
    private MapToolKind _activeTool = MapToolKind.Paint;
    private MapTileLayer _activeLayer = MapTileLayer.Ground;
    private bool _snapToGrid = true;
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

        Draft = new MapDraft(message => Status = message);
        Canvas = new MapCanvasView(Draft, this, assetImages);
        Brush = new MapBrush(Draft, assetImages);
        Tiles = new MapTileEditor(Draft, Brush, () => _activeLayer);
        Attribute = new MapAttributeTool(Draft, () => Inspector!.Selection?.Position);
        Spawn = new MapSpawnTool();
        Warp = new MapWarpTool(Draft);
        Placements = new MapPlacements(Draft);
        Npcs = new MapNpcPicker(Draft);
        Inspector = new MapInspector(Draft, Brush, Attribute, Spawn, Warp, () => _activeLayer);
        Spot = new MapSpotPanel(Draft, Inspector, Npcs, Placements);
        Objects = new MapObjectTool(Draft, Inspector);
        Targets = new MapTargetPicker(Draft, Warp, Objects, tool => ActiveTool = tool);
        Explorer = new MapExplorer(Draft, Canvas);
        Rules = new MapPlayRules(Draft);
        Areas = new MapAreaPanel(Draft, Warp);
        Properties = new MapPropertiesPanel(Draft, assetImages);

        Draft.Changed += Reload;
        Brush.Picked += () => Inspector.Refresh();
        Inspector.Refreshed += () =>
        {
            Spot.Refresh();
            Objects.RefreshSelection();
            Targets.RefreshCommands();
        };
    }

    /// <summary>Raised when the editor-only map diagnostics changed.</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>The draft being edited and the open map.</summary>
    public MapDraft Draft { get; }

    /// <summary>The canvas, its camera and overlays.</summary>
    public MapCanvasView Canvas { get; }

    /// <summary>What the paint tool paints with.</summary>
    public MapBrush Brush { get; }

    /// <summary>The tile edits of the paint, erase and collision tools.</summary>
    public MapTileEditor Tiles { get; }

    /// <summary>The attribute tool.</summary>
    public MapAttributeTool Attribute { get; }

    /// <summary>The spawn tool.</summary>
    public MapSpawnTool Spawn { get; }

    /// <summary>The warp tool.</summary>
    public MapWarpTool Warp { get; }

    /// <summary>The spawns, NPCs and warps of the open map.</summary>
    public MapPlacements Placements { get; }

    /// <summary>The NPC the NPC tool places.</summary>
    public MapNpcPicker Npcs { get; }

    /// <summary>The selected tile.</summary>
    public MapInspector Inspector { get; }

    /// <summary>The actions on the NPC or warp of the selected tile.</summary>
    public MapSpotPanel Spot { get; }

    /// <summary>The ready-made object tool.</summary>
    public MapObjectTool Objects { get; }

    /// <summary>Picking a warp or teleporter destination on the map.</summary>
    public MapTargetPicker Targets { get; }

    /// <summary>The list of maps.</summary>
    public MapExplorer Explorer { get; }

    /// <summary>The fighting, copy and death rules of the open map.</summary>
    public MapPlayRules Rules { get; }

    /// <summary>The rectangular areas of the open map.</summary>
    public MapAreaPanel Areas { get; }

    /// <summary>The property grid of the open map.</summary>
    public MapPropertiesPanel Properties { get; }

    /// <summary>The tool picker labels.</summary>
    public IReadOnlyList<string> ToolNames => _toolNames;

    /// <summary>The layer picker labels.</summary>
    public IReadOnlyList<string> LayerNames => _layerNames;

    /// <summary>The editor-only map diagnostics.</summary>
    public IReadOnlyList<Diagnostic> EditorDiagnostics => _diagnostics;

    /// <summary>The active tool.</summary>
    public MapToolKind ActiveTool
    {
        get => _activeTool;
        set
        {
            if (SetProperty(ref _activeTool, value))
            {
                Targets.Cancel();
                // The collision tool shows the blocked tiles.
                OnPropertyChanged(nameof(ActiveToolIndex));
                Canvas.Invalidate();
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
                Inspector.Refresh();
            }
        }
    }

    /// <summary>The active layer index for the layer picker.</summary>
    public int ActiveLayerIndex
    {
        get => (int)_activeLayer;
        set => ActiveLayer = (MapTileLayer)Math.Clamp(value, 0, 1);
    }

    /// <summary>Whether a placed object snaps to the tile grid; on by default.</summary>
    public bool SnapToGrid
    {
        get => _snapToGrid;
        set => SetProperty(ref _snapToGrid, value);
    }

    /// <summary>Uses the active tool on a tile.</summary>
    /// <param name="tile">The tile under the pointer.</param>
    /// <param name="world">The exact world position of the pointer.</param>
    /// <param name="beginStroke">Whether this press starts a new stroke.</param>
    /// <returns><see langword="true"/> when the tool produced a staged edit.</returns>
    public bool ApplyTool(TilePosition tile, WorldPosition world, bool beginStroke)
    {
        Inspector.SelectTile(tile, loadAttributeEditor: _activeTool != MapToolKind.Attribute);

        if (Draft.Map is not { } map)
        {
            Status = "Open a workspace before editing.";
            return false;
        }

        if (Targets.TryPick(tile))
        {
            return false;
        }

        if (beginStroke)
        {
            _strokeHasEdit = false;
        }

        if (!map.Definition.Contains(tile))
        {
            Status = FormattableString.Invariant($"Tile {tile.X},{tile.Y} is outside the map bounds.");
            return false;
        }

        bool coalesce = _strokeHasEdit;
        bool applied = _activeTool switch
        {
            MapToolKind.Select => false,
            MapToolKind.Paint => Tiles.Paint(tile, coalesce),
            MapToolKind.Erase => Tiles.Erase(tile, coalesce),
            MapToolKind.Collision => Tiles.ToggleCollision(tile),
            MapToolKind.Attribute => Attribute.Write(tile),
            MapToolKind.Spawn => Placements.PlaceSpawn(tile, Spawn.Kind, Spawn.Facing),
            MapToolKind.Npc => Npcs.Selected is { } npc
                && Placements.PlaceNpc(tile, npc, SnapToGrid ? null : world),
            MapToolKind.Warp => Placements.AddWarp(tile, Warp.Resolve(tile)),
            // A drag must not leave a chest on every tile it crosses.
            MapToolKind.Object => beginStroke && Objects.Place(tile),
            _ => false,
        };

        if (applied)
        {
            _strokeHasEdit = true;
        }

        return applied;
    }

    /// <summary>Attaches a workspace session and reloads the draft.</summary>
    /// <param name="session">The session to read and edit through.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.</exception>
    public void AttachSession(IProjectSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!ReferenceEquals(Draft.Session, session))
        {
            DetachSession();
        }

        Draft.Attach(session);
    }

    /// <summary>Detaches the current session, if any.</summary>
    public void DetachSession()
    {
        Draft.Unsubscribe();
        ClearDraft();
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
        Canvas.Dispose();
    }

    /// <summary>Clears the map state without touching the session subscription.</summary>
    private void ClearDraft()
    {
        Draft.Forget();
        Canvas.Forget();
        Inspector.Clear();
        Brush.Clear();
        Npcs.Clear();
        Rules.Clear();
        _diagnostics = [];
        Explorer.Clear();
        Properties.Clear();
        Attribute.ApplyCommand.RaiseCanExecuteChanged();
        Canvas.Repaint();
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    // The order matters: a picker is given its items before the panels read which one is chosen.
    private void Reload()
    {
        if (Draft.Session is null || !Draft.Session.TryGetDraftSnapshot(out ContentSnapshot? snapshot))
        {
            ClearDraft();
            return;
        }

        MapId previousMapId = Draft.Map?.Definition.Id ?? MapId.Empty;
        MapDefinition? previousDefinition = Draft.Map?.Definition;
        Draft.Load(snapshot);
        Canvas.Load(snapshot, previousMapId, previousDefinition);

        Explorer.Rebuild();
        Npcs.Rebuild();
        Objects.RefreshChoices();
        Targets.RefreshCommands();
        Brush.Rebuild();
        Inspector.Refresh();
        Warp.Refresh();
        Attribute.ApplyCommand.RaiseCanExecuteChanged();
        ScanDiagnostics();
        Areas.Refresh();
        Rules.Refresh();
        Properties.LoadChoices(snapshot.Assets);
        Explorer.RefreshCommands();
        Properties.Refresh(snapshot.Assets);
        Canvas.Repaint();
    }

    private void ScanDiagnostics()
    {
        _diagnostics = Draft.Maps.IsDefaultOrEmpty
            ? []
            : MapValidationScanner.Scan(Draft.Maps, Draft.Assets, Canvas.TileSize);
        DiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }
}
