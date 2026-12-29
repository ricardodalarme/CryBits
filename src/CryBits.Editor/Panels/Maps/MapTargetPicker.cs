using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Maps;

/// <summary>Lets the next map click choose where a warp or a teleporter object leads.</summary>
public sealed class MapTargetPicker
{
    private readonly MapDraft _draft;
    private readonly MapWarpTool _warp;
    private readonly MapObjectTool _objects;
    private readonly Action<MapToolKind> _activate;
    private MapId _returnsTo = MapId.Empty;
    private bool _forObject;

    internal MapTargetPicker(MapDraft draft, MapWarpTool warp, MapObjectTool objects, Action<MapToolKind> activate)
    {
        _draft = draft;
        _warp = warp;
        _objects = objects;
        _activate = activate;
        PickWarpTargetCommand = new RelayCommand(PickWarpTarget, () => _draft.Map is not null);
        PickObjectTargetCommand = new RelayCommand(PickObjectTarget, () => _draft.Map is not null);
    }

    /// <summary>Shows the warp's target map so that the next click chooses where it leads.</summary>
    public RelayCommand PickWarpTargetCommand { get; }

    /// <summary>Lets the next map click choose the destination tile of a teleporter object.</summary>
    public RelayCommand PickObjectTargetCommand { get; }

    internal void Cancel()
    {
        _returnsTo = MapId.Empty;
        _forObject = false;
    }

    internal void RefreshCommands()
    {
        PickWarpTargetCommand.RaiseCanExecuteChanged();
        PickObjectTargetCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Takes a click as the answer to a pending pick.</summary>
    internal bool TryPick(TilePosition tile)
    {
        if (_returnsTo.IsEmpty || _draft.Map is not { } map || !map.Definition.Contains(tile))
        {
            return false;
        }

        var back = _returnsTo;
        var forObject = _forObject;
        Cancel();
        if (forObject)
        {
            _objects.TargetMapId = map.Definition.Id;
            _objects.TargetX = tile.X;
            _objects.TargetY = tile.Y;
            Return(back);
            _activate(MapToolKind.Object);
            _draft.Report(
                FormattableString.Invariant($"Destination set to {tile.X},{tile.Y}. Click where the object stands.")
            );
            return true;
        }

        _warp.TargetMapId = map.Definition.Id;
        _warp.TargetX = tile.X;
        _warp.TargetY = tile.Y;
        Return(back);
        _activate(MapToolKind.Warp);
        _draft.Report(
            FormattableString.Invariant($"Warps placed now lead to {tile.X},{tile.Y}. Click where the warp starts.")
        );
        return true;
    }

    private void Return(MapId back)
    {
        if (back != _draft.SelectedMapId)
        {
            _draft.SelectMap(back);
        }
    }

    private void PickWarpTarget() => Start(forObject: false, _warp.TargetMapId, "Click the tile the warp leads to.");

    private void PickObjectTarget() =>
        Start(forObject: true, _objects.TargetMapId, "Click the destination tile on the map.");

    private void Start(bool forObject, MapId target, string message)
    {
        if (_draft.Map is null)
        {
            return;
        }

        _forObject = forObject;
        _returnsTo = _draft.SelectedMapId;
        if (!target.IsEmpty && target != _draft.SelectedMapId)
        {
            _draft.SelectMap(target);
        }

        _draft.Report(message);
    }
}
