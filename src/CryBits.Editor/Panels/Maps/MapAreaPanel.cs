using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Math;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The rectangular warp, event and safe areas of the open map and the fields that add one.</summary>
public sealed class MapAreaPanel : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly MapWarpTool _warp;

    internal MapAreaPanel(MapDraft draft, MapWarpTool warp)
    {
        _draft = draft;
        _warp = warp;
        AddCommand = new RelayCommand(() => AddAreaFromFields(), () => _draft.Map is not null);
        RemoveCommand = new RelayCommand(
            () => { if (_selectedArea is { } area) { Remove(area.Id); } },
            () => _draft.Map is not null && _selectedArea is not null);
    }

    private int _areaKindIndex;
    private int _areaX;
    private int _areaY = 64;
    private int _areaWidth = 128;
    private int _areaHeight = 128;
    private string _areaName = string.Empty;
    private string _areaTrigger = string.Empty;
    private MapArea? _selectedArea;

    /// <summary>The rectangular warp, event and safe areas of the open map.</summary>
    public IReadOnlyList<MapArea> Areas => _draft.Map?.Definition.Areas ?? [];

    /// <summary>The area choices the editor offers.</summary>
    public static IReadOnlyList<string> KindOptions { get; } = ["Warp", "Event", "Safe", "Indoors"];

    /// <summary>The selected area kind index.</summary>
    public int KindIndex
    {
        get => _areaKindIndex;
        set => SetProperty(ref _areaKindIndex, Math.Clamp(value, 0, KindOptions.Count - 1));
    }

    /// <summary>The left edge of the new area in world units.</summary>
    public int X { get => _areaX; set => SetProperty(ref _areaX, value); }

    /// <summary>The top edge of the new area in world units.</summary>
    public int Y { get => _areaY; set => SetProperty(ref _areaY, value); }

    /// <summary>The width of the new area in world units.</summary>
    public int Width { get => _areaWidth; set => SetProperty(ref _areaWidth, value); }

    /// <summary>The height of the new area in world units.</summary>
    public int Height { get => _areaHeight; set => SetProperty(ref _areaHeight, value); }

    /// <summary>The optional place name of the new area.</summary>
    public string Name { get => _areaName; set => SetProperty(ref _areaName, value ?? string.Empty); }

    /// <summary>The optional event trigger name of the new area.</summary>
    public string Trigger { get => _areaTrigger; set => SetProperty(ref _areaTrigger, value ?? string.Empty); }

    /// <summary>The selected area in the inspector list.</summary>
    public MapArea? Selected
    {
        get => _selectedArea;
        set
        {
            if (SetProperty(ref _selectedArea, value))
            {
                RemoveCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>The command that adds an area from the inspector fields.</summary>
    public RelayCommand AddCommand { get; }

    /// <summary>The command that removes the selected area.</summary>
    public RelayCommand RemoveCommand { get; }

    private void AddAreaFromFields()
    {
        if (_draft.Map is null)
        {
            return;
        }

        var kind = (MapAreaKind)Math.Clamp(_areaKindIndex, 0, KindOptions.Count - 1);
        var nextId = 1;
        foreach (var existing in _draft.Map.Definition.Areas)
        {
            nextId = Math.Max(nextId, existing.Id + 1);
        }

        WarpTarget? warp = null;
        if (kind == MapAreaKind.Warp)
        {
            var targetMap = _warp.TargetMapId.IsEmpty ? _draft.Map.Definition.Id : _warp.TargetMapId;
            var targetPosition = _warp.TargetPosition
                ?? (_draft.Maps.FirstOrDefault(candidate => candidate.Definition.Id == targetMap) is { } targetContent
                    ? MapText.OriginOf(targetContent.Definition)
                    : MapText.OriginOf(_draft.Map.Definition));
            warp = new WarpTarget(targetMap, targetPosition, _warp.Facing);
        }

        var area = new MapArea(
            nextId,
            kind,
            new WorldRect(_areaX, _areaY, _areaWidth, _areaHeight),
            _areaName,
            _areaTrigger,
            warp);
        if (Add(area))
        {
            _draft.Report(FormattableString.Invariant($"Staged {kind} area {nextId}."));
        }
    }

    /// <summary>Adds a rectangular warp, event or safe area.</summary>
    /// <param name="area">The area to add.</param>
    /// <returns><see langword="true"/> when the area was staged.</returns>
    public bool Add(MapArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        if (_draft.Map is null)
        {
            _draft.Report("Open a workspace before editing.");
            return false;
        }

        if (_draft.Map.Definition.Areas.Any(existing => existing.Id == area.Id))
        {
            _draft.Report(FormattableString.Invariant($"A map area with identifier {area.Id} already exists."));
            return false;
        }

        return _draft.Apply(new AddMapAreaEdit(_draft.Map.Definition.Id, area), coalesce: false);
    }

    /// <summary>Removes a rectangular area by its map-local identifier.</summary>
    /// <param name="areaId">The area identifier.</param>
    /// <returns><see langword="true"/> when the area was removed.</returns>
    public bool Remove(int areaId)
    {
        if (_draft.Map is null || !_draft.Map.Definition.Areas.Any(area => area.Id == areaId))
        {
            _draft.Report("No map area with that identifier exists.");
            return false;
        }

        return _draft.Apply(new RemoveMapAreaEdit(_draft.Map.Definition.Id, areaId), coalesce: false);
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Areas));
        Selected = null;
        AddCommand.RaiseCanExecuteChanged();
        RemoveCommand.RaiseCanExecuteChanged();
    }
}
