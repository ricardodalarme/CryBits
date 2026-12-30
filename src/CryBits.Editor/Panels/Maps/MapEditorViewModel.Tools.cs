using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

// The tools of the rail and what the inspector shows for each.
public sealed partial class MapEditorViewModel
{
    /// <summary>The tools of the rail.</summary>
    public IReadOnlyList<MapToolButton> Tools { get; }

    /// <summary>The word for the active tool.</summary>
    public string ActiveToolTitle => Tools[(int)ActiveTool].Title;

    /// <summary>Chooses the paint tool.</summary>
    public RelayCommand PaintCommand { get; }

    /// <summary>Whether the inspector shows the brush.</summary>
    public bool IsBrushTool => ActiveTool <= MapToolKind.Collision;

    /// <summary>Whether the NPC tool is active.</summary>
    public bool IsNpcTool => ActiveTool == MapToolKind.Npc;

    /// <summary>Whether the object tool is active.</summary>
    public bool IsObjectTool => ActiveTool == MapToolKind.Object;

    /// <summary>Whether the spawn tool is active.</summary>
    public bool IsSpawnTool => ActiveTool == MapToolKind.Spawn;

    /// <summary>Whether the warp tool is active.</summary>
    public bool IsWarpTool => ActiveTool == MapToolKind.Warp;

    /// <summary>Whether the attribute tool is active.</summary>
    public bool IsAttributeTool => ActiveTool == MapToolKind.Attribute;

    private void OnToolChanged()
    {
        foreach (var tool in Tools)
        {
            tool.Refresh();
        }

        OnPropertyChanged(nameof(ActiveToolTitle));
        OnPropertyChanged(nameof(IsBrushTool));
        OnPropertyChanged(nameof(IsNpcTool));
        OnPropertyChanged(nameof(IsObjectTool));
        OnPropertyChanged(nameof(IsSpawnTool));
        OnPropertyChanged(nameof(IsWarpTool));
        OnPropertyChanged(nameof(IsAttributeTool));
    }

    /// <summary>Takes the tile under the pointer as the brush and switches to painting.</summary>
    /// <param name="position">The picked tile.</param>
    public void PickTile(TilePosition position)
    {
        Inspector.SelectTile(position);
        if (Draft.Map is { } map && MapSelection.Read(map, position, ActiveLayer) is var selection)
        {
            var tile = ActiveLayer == MapTileLayer.Ground ? selection.Ground : selection.Fringe;
            if (tile is { } picked && Brush.Pick(map.Definition.AssetPalette, picked))
            {
                ActiveTool = MapToolKind.Paint;
            }
        }
    }
}
