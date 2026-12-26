using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The warp tool: where the warps it places lead.</summary>
public sealed class MapWarpTool : ViewModelBase
{
    private readonly MapDraft _draft;

    internal MapWarpTool(MapDraft draft) => _draft = draft;

    private MapId _warpTargetMapId = MapId.Empty;
    private int _warpTargetX = -1;
    private int _warpTargetY = -1;
    private Direction _warpTargetFacing = Direction.None;

    /// <summary>The target map the warp tool stages, or <see cref="MapId.Empty"/> for the default.</summary>
    public MapId TargetMapId
    {
        get => _warpTargetMapId;
        set
        {
            if (SetProperty(ref _warpTargetMapId, value))
            {
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(TargetMapIndex));
            }
        }
    }

    /// <summary>The selected warp target map index, or negative when the default target is used.</summary>
    public int TargetMapIndex
    {
        get => TargetMapId.IsEmpty ? -1 : _draft.IndexOfMap(TargetMapId);
        set
        {
            if (value >= 0 && value < _draft.MapIds.Length)
            {
                TargetMapId = _draft.MapIds[value];
            }
        }
    }

    /// <summary>The warp target tile X, or negative to use the target map origin.</summary>
    public int TargetX
    {
        get => _warpTargetX;
        set
        {
            if (SetProperty(ref _warpTargetX, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>The warp target tile Y, or negative to use the target map origin.</summary>
    public int TargetY
    {
        get => _warpTargetY;
        set
        {
            if (SetProperty(ref _warpTargetY, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    /// <summary>The warp target position, or <see langword="null"/> to use the target map origin.</summary>
    public TilePosition? TargetPosition => TargetX >= 0 && TargetY >= 0
        ? new TilePosition(TargetX, TargetY)
        : null;

    /// <summary>The facing the warp target applies.</summary>
    public Direction Facing
    {
        get => _warpTargetFacing;
        set
        {
            if (SetProperty(ref _warpTargetFacing, value))
            {
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(FacingIndex));
            }
        }
    }

    /// <summary>The selected warp facing index.</summary>
    public int FacingIndex
    {
        get => Math.Max(0, MapText.IndexOfChoice(MapText.Directions, Facing));
        set => Facing = MapText.Directions[Math.Clamp(value, 0, MapText.Directions.Count - 1)];
    }

    /// <summary>The target the warp tool will stage.</summary>
    public string Summary => TargetMapId.IsEmpty
        ? FormattableString.Invariant(
            $"warp target: default · facing {Facing}")
        : FormattableString.Invariant(
            $"warp target: {MapText.Short(TargetMapId.Value)} at {TargetX},{TargetY} · facing {Facing}");

    /// <summary>Resolves the warp target the warp tool stages.</summary>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <returns>The configured target, or a sensible default that avoids a self-warp to the source tile.</returns>
    internal WarpTarget Resolve(TilePosition from)
    {
        MapContent? targetMap = null;
        if (!TargetMapId.IsEmpty)
        {
            foreach (MapContent candidate in _draft.Maps)
            {
                if (candidate.Definition.Id == TargetMapId)
                {
                    targetMap = candidate;
                    break;
                }
            }
        }

        if (targetMap is null)
        {
            foreach (MapContent candidate in _draft.Maps)
            {
                if (!_draft.Map!.Definition.Id.Equals(candidate.Definition.Id))
                {
                    targetMap = candidate;
                    break;
                }
            }
        }

        targetMap ??= _draft.Map!;
        MapId targetId = targetMap.Definition.Id;
        TilePosition position = TargetPosition ?? MapText.OriginOf(targetMap.Definition);
        if (targetId == _draft.Map!.Definition.Id && position == from)
        {
            position = NextTile(from, targetMap.Definition.Bounds);
        }

        return new WarpTarget(targetId, position, Facing);
    }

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

    /// <summary>The facing choices the picker shows.</summary>
    public IReadOnlyList<Direction> DirectionOptions => MapText.Directions;

    /// <summary>Raises the values that depend on the maps of the draft.</summary>
    internal void Refresh()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(TargetMapIndex));
    }
}
