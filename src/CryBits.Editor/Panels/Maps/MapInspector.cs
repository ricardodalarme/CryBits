using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The selected tile and what it holds.</summary>
public sealed class MapInspector : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly MapBrush _brush;
    private readonly MapAttributeTool _attribute;
    private readonly Func<MapLayerId> _layer;

    internal MapInspector(MapDraft draft, MapBrush brush, MapAttributeTool attribute, Func<MapLayerId> layer)
    {
        _draft = draft;
        _brush = brush;
        _attribute = attribute;
        _layer = layer;
    }

    /// <summary>Raised after the selection was read again.</summary>
    internal event Action? Refreshed;

    /// <summary>The selected cell, one labelled value a row.</summary>
    public IReadOnlyList<MapCellRow> Rows { get; private set; } = [];

    /// <summary>The heading of the selected cell.</summary>
    public string CellTitle =>
        Selection is { } selection
            ? FormattableString.Invariant($"Selected cell {selection.Position.X}, {selection.Position.Y}")
            : "Selected cell";

    /// <summary>The selected tile value snapshot, or <see langword="null"/> when nothing is selected.</summary>
    public MapSelection? Selection { get; private set; }

    /// <summary>Whether a tile is selected.</summary>
    public bool HasSelection { get; private set; }

    /// <summary>The selected tile position.</summary>
    public TilePosition SelectedTile { get; private set; }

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
        SelectedTile = tile;
        HasSelection = true;
        Refresh(loadAttributeEditor);
    }

    /// <summary>A readable selection summary.</summary>
    public string SelectionSummary =>
        Selection is { } selection
            ? FormattableString.Invariant(
                $"tile {selection.Position.X},{selection.Position.Y} · {LayerName(selection.Layer)}"
            )
            : "No tile selected";

    internal void Refresh(bool loadAttributeEditor = true)
    {
        Selection = HasSelection && _draft.Map is { } map ? MapSelection.Read(map, SelectedTile, _layer()) : null;

        if (loadAttributeEditor)
        {
            _attribute.Load(Selection?.Attribute);
        }

        Rows = ReadRows();
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(CellTitle));
        OnPropertyChanged(nameof(Selection));
        OnPropertyChanged(nameof(SelectionSummary));
        Refreshed?.Invoke();
    }

    private List<MapCellRow> ReadRows()
    {
        if (Selection is not { } selection)
        {
            return [new MapCellRow("Cell", "Click the map to select one.")];
        }

        var attribute = selection.Attribute;
        List<MapCellRow> rows =
        [
            new("Layer", LayerName(selection.Layer)),
            .. (_draft.Map?.Definition.DrawOrder().Reverse() ?? []).Select(layer => new MapCellRow(
                layer.Name,
                SourceName(selection.TileOn(layer.Id))
            )),
            new("Blocked", YesNo(selection.Blocked || attribute?.Blocked == true)),
            new("Bridge", YesNo(attribute?.Bridge == true)),
            new("Stairs", YesNo(attribute?.Stairs == true)),
            new("Light", attribute is { Light: > 0 } ? MapText.Number(attribute.Light) : "None"),
            new("Trigger", string.IsNullOrEmpty(attribute?.Trigger) ? "None" : attribute.Trigger),
        ];
        if (selection.Spawn is { } spawn)
        {
            rows.Add(new("Spawn", FormattableString.Invariant($"{spawn.Kind}, facing {spawn.Facing}")));
        }

        if (selection.Npc is { } npc)
        {
            var name = _draft.Definitions.Npcs.TryGet(npc.Npc, out var placed)
                ? _draft.Text(placed.Name)
                : MapText.Short(npc.Npc.Value);
            rows.Add(new("NPC", FormattableString.Invariant($"{name}, {Respawn(npc)}")));
        }

        if (selection.Warp is { } warp)
        {
            var index = _draft.IndexOfMap(warp.Target.Map);
            var target =
                index < 0 ? MapText.Short(warp.Target.Map.Value) : _draft.Text(_draft.Maps[index].Definition.Name);
            rows.Add(
                new(
                    "Warp",
                    FormattableString.Invariant(
                        $"{target} {warp.Target.Position.X}, {warp.Target.Position.Y}, facing {warp.Target.Facing}"
                    )
                )
            );
        }

        return rows;
    }

    private string LayerName(MapLayerId id) => _draft.Map?.Definition.FindLayer(id)?.Name ?? string.Empty;

    private string SourceName(MapTile? tile)
    {
        if (
            tile is not { } value
            || _draft.Map is not { } map
            || value.AssetIndex >= map.Definition.AssetPalette.Length
        )
        {
            return "None";
        }

        var asset = map.Definition.AssetPalette[value.AssetIndex];
        var entry = _brush.Entries.FirstOrDefault(candidate => candidate.Asset == asset);
        if (entry is null)
        {
            return "None";
        }

        var name = FormattableString.Invariant(
            $"{entry.Name ?? entry.DisplayText} {value.SourceX / _brush.TileSize}, {value.SourceY / _brush.TileSize}"
        );
        return value.Flags == TileFlags.None ? name : FormattableString.Invariant($"{name} ({value.Flags})");
    }

    private static string YesNo(bool value) => value ? "Yes" : "No";

    private static string Respawn(NpcPlacement npc) =>
        npc.InheritsRespawn ? "inherits respawn" : FormattableString.Invariant($"respawn {npc.RespawnSeconds}s");

    /// <summary>Forgets the selection with the draft that held it.</summary>
    internal void Clear()
    {
        Selection = null;
        HasSelection = false;
    }
}
