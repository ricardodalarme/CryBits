using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Math;
using CryBits.Editor.ViewModels;
using System.Collections.ObjectModel;
using System.Globalization;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The selected tile and what it holds.</summary>
public sealed class MapInspector : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly MapBrush _brush;
    private readonly MapAttributeTool _attribute;
    private readonly MapSpawnTool _spawn;
    private readonly MapWarpTool _warp;
    private readonly Func<MapTileLayer> _layer;

    internal MapInspector(
        MapDraft draft,
        MapBrush brush,
        MapAttributeTool attribute,
        MapSpawnTool spawn,
        MapWarpTool warp,
        Func<MapTileLayer> layer)
    {
        _draft = draft;
        _brush = brush;
        _attribute = attribute;
        _spawn = spawn;
        _warp = warp;
        _layer = layer;
    }

    /// <summary>Raised after the selection was read again.</summary>
    internal event Action? Refreshed;

    private readonly ObservableCollection<string> _inspectorLines = [];
    private MapSelection? _selection;
    private TilePosition _selectedTile;
    private bool _hasSelection;

    /// <summary>The inspector lines for the selected tile.</summary>
    public IReadOnlyList<string> Lines => _inspectorLines;

    /// <summary>The selected tile value snapshot, or <see langword="null"/> when nothing is selected.</summary>
    public MapSelection? Selection => _selection;

    /// <summary>Whether a tile is selected.</summary>
    public bool HasSelection => _hasSelection;

    /// <summary>The selected tile position.</summary>
    public TilePosition SelectedTile => _selectedTile;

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
        Refresh(loadAttributeEditor);
    }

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
            $"blocked {attribute.Blocked} · bridge {attribute.Bridge} · stairs {attribute.Stairs} · light {attribute.Light} · trigger {attribute.Trigger ?? "—"}")
        : "no attribute";

    /// <summary>A readable spawn summary.</summary>
    public string SpawnSummary => _selection?.Spawn is { } spawn
        ? FormattableString.Invariant(
            $"spawn {spawn.Id} · {spawn.Kind} · facing {spawn.Facing}")
        : "no spawn";

    /// <summary>A readable NPC summary.</summary>
    public string NpcSummary => _selection?.Npc is { } npc
        ? FormattableString.Invariant(
            $"npc {(_draft.Definitions.Npcs.TryGet(npc.Npc, out var placed) ? _draft.Text(placed.Name) : MapText.Short(npc.Npc.Value))} · {Respawn(npc)}")
        : "no NPC";

    /// <summary>A readable warp summary.</summary>
    public string WarpSummary => _selection?.Warp is { } warp
        ? FormattableString.Invariant(
            $"warp → {MapText.Short(warp.Target.Map.Value)} at {warp.Target.Position.X},{warp.Target.Position.Y} · facing {warp.Target.Facing}")
        : "no warp";

    internal void Refresh(bool loadAttributeEditor = true)
    {
        _selection = _hasSelection && _draft.Map is { } map
            ? MapSelection.Read(map, _selectedTile, _layer())
            : null;

        if (loadAttributeEditor)
        {
            _attribute.Load(_selection?.Attribute);
        }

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
        _inspectorLines.Add(_spawn.Summary);
        _inspectorLines.Add(_warp.Summary);
        _inspectorLines.Add(_attribute.Summary);
        _inspectorLines.Add(FormattableString.Invariant($"palette: {_brush.Summary}"));

        OnPropertyChanged(nameof(Selection));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(GroundSummary));
        OnPropertyChanged(nameof(FringeSummary));
        OnPropertyChanged(nameof(CollisionSummary));
        OnPropertyChanged(nameof(AttributeSummary));
        OnPropertyChanged(nameof(SpawnSummary));
        OnPropertyChanged(nameof(NpcSummary));
        OnPropertyChanged(nameof(WarpSummary));
        Refreshed?.Invoke();
    }

    private static string TileSummary(MapTile? tile) => tile is { } value
        ? FormattableString.Invariant($"palette {value.AssetIndex} @{value.SourceX},{value.SourceY} · {value.Flags}")
        : "none";

    private static string Respawn(NpcPlacement npc) =>
        npc.InheritsRespawn
            ? "inherits respawn"
            : FormattableString.Invariant($"respawn {npc.RespawnSeconds.ToString(CultureInfo.InvariantCulture)}s");

    /// <summary>Forgets the selection with the draft that held it.</summary>
    internal void Clear()
    {
        _selection = null;
        _hasSelection = false;
        _inspectorLines.Clear();
    }
}
