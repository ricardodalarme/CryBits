using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editors.ViewModels;
using System.Collections.Immutable;
using System.Globalization;

namespace CryBits.Editors.Modules.Maps;

public sealed partial class MapEditorViewModel
{
    private string _selectedRespawn = string.Empty;
    private MapId _pickReturnsTo = MapId.Empty;

    /// <summary>Whether the selected tile holds an NPC.</summary>
    public bool HasNpcSelection => _selection?.Npc is not null;

    /// <summary>Whether a warp starts on the selected tile.</summary>
    public bool HasWarpSelection => _selection?.Warp is not null;

    /// <summary>The respawn delay of the selected NPC in seconds; empty uses the NPC's own.</summary>
    public string SelectedRespawn
    {
        get => _selectedRespawn;
        set => SetProperty(ref _selectedRespawn, value);
    }

    /// <summary>Removes the selected NPC.</summary>
    public RelayCommand RemoveSelectedNpcCommand { get; private set; } = null!;

    /// <summary>Changes the respawn delay of the selected NPC.</summary>
    public RelayCommand ApplyRespawnCommand { get; private set; } = null!;

    /// <summary>Removes the selected warp.</summary>
    public RelayCommand RemoveSelectedWarpCommand { get; private set; } = null!;

    /// <summary>Shows the warp's target map so that the next click chooses where it leads.</summary>
    public RelayCommand PickWarpTargetCommand { get; private set; } = null!;

    /// <summary>Shows the whole map.</summary>
    public RelayCommand FitMapCommand { get; private set; } = null!;

    private void InitializeSelectionCommands()
    {
        FitMapCommand = new RelayCommand(() =>
        {
            if (Viewport.Fit())
            {
                InvalidateFrame();
            }
        });
        RemoveSelectedNpcCommand = new RelayCommand(() => RemoveNpc(_selectedTile), () => HasNpcSelection);
        ApplyRespawnCommand = new RelayCommand(ApplyRespawn, () => HasNpcSelection);
        RemoveSelectedWarpCommand = new RelayCommand(() => RemoveWarp(_selectedTile), () => HasWarpSelection);
        PickWarpTargetCommand = new RelayCommand(PickWarpTarget, () => _map is not null);
    }

    private void RefreshSelectionActions()
    {
        SelectedRespawn = _selection?.Npc is { InheritsRespawn: false } npc
            ? npc.RespawnSeconds.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        OnPropertyChanged(nameof(HasNpcSelection));
        OnPropertyChanged(nameof(HasWarpSelection));
        RemoveSelectedNpcCommand.RaiseCanExecuteChanged();
        ApplyRespawnCommand.RaiseCanExecuteChanged();
        RemoveSelectedWarpCommand.RaiseCanExecuteChanged();
        PickWarpTargetCommand.RaiseCanExecuteChanged();
    }

    private void ApplyRespawn()
    {
        if (_map is not { } map || _selection?.Npc is not { } npc)
        {
            return;
        }

        var seconds = NpcPlacement.InheritedRespawnSeconds;
        if (SelectedRespawn.Trim().Length > 0 &&
            (!int.TryParse(SelectedRespawn, NumberStyles.None, CultureInfo.InvariantCulture, out seconds)))
        {
            Status = "Respawn is a whole number of seconds, or empty.";
            return;
        }

        ApplySequence(MapEditFactory.RemoveNpc(map, npc)
            .AddRange(MapEditFactory.AddNpc(map, new NpcPlacement(npc.Npc, npc.Position, seconds))));
    }

    private void PickWarpTarget()
    {
        if (_map is null)
        {
            return;
        }

        _pickReturnsTo = _selectedMapId;
        if (!WarpTargetMapId.IsEmpty && WarpTargetMapId != _selectedMapId)
        {
            SelectMap(WarpTargetMapId);
        }

        Status = "Click the tile the warp leads to.";
    }

    private bool TryPickWarpTarget(TilePosition tile)
    {
        if (_pickReturnsTo.IsEmpty || _map is not { } map || !map.Definition.Contains(tile))
        {
            return false;
        }

        var back = _pickReturnsTo;
        _pickReturnsTo = MapId.Empty;
        WarpTargetMapId = map.Definition.Id;
        WarpTargetX = tile.X;
        WarpTargetY = tile.Y;
        if (back != _selectedMapId)
        {
            SelectMap(back);
        }

        ActiveTool = MapToolKind.Warp;
        Status = FormattableString.Invariant($"Warps placed now lead to {tile.X},{tile.Y}. Click where the warp starts.");
        return true;
    }
}
