using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Globalization;

namespace CryBits.Editor.Panels.Maps;

public sealed partial class MapEditorViewModel
{
    private string _selectedRespawn = string.Empty;
    private string _selectedRadius = string.Empty;
    private string _selectedCount = string.Empty;
    private string _selectedNightCount = string.Empty;
    private string _selectedNightTile = string.Empty;
    private MapId _pickReturnsTo = MapId.Empty;
    private bool _pickForObject;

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

    /// <summary>How many tiles around the selected one the NPCs appear in; empty is the tile itself.</summary>
    public string SelectedRadius
    {
        get => _selectedRadius;
        set => SetProperty(ref _selectedRadius, value);
    }

    /// <summary>How many NPCs are kept alive there; empty is one.</summary>
    public string SelectedCount
    {
        get => _selectedCount;
        set => SetProperty(ref _selectedCount, value);
    }

    /// <summary>How many are kept alive at night; empty is as many as by day.</summary>
    public string SelectedNightCount
    {
        get => _selectedNightCount;
        set => SetProperty(ref _selectedNightCount, value);
    }

    /// <summary>Where the NPC goes at night, as <c>x,y</c>; empty stays.</summary>
    public string SelectedNightTile
    {
        get => _selectedNightTile;
        set => SetProperty(ref _selectedNightTile, value);
    }

    /// <summary>The other kinds that also appear at the selected spot, one a line.</summary>
    public string SelectedOtherKinds => _selection?.Npc is { Others.IsDefaultOrEmpty: false } npc
        ? "Also: " + string.Join(", ", npc.Others.Select(other => NpcName(other.Npc)))
        : string.Empty;

    private string NpcName(ContentId<NpcDefinition> id) =>
        _definitions is { } definitions && definitions.Npcs.TryGet(id, out var npc) ? Text(npc.Name) : id.Value.ToString("D");

    /// <summary>Makes the NPC picked in the palette appear at the selected spot too.</summary>
    public RelayCommand AddSpawnKindCommand { get; private set; } = null!;

    /// <summary>Leaves only the placed NPC at the selected spot.</summary>
    public RelayCommand ClearSpawnKindsCommand { get; private set; } = null!;

    /// <summary>Removes the selected NPC.</summary>
    public RelayCommand RemoveSelectedNpcCommand { get; private set; } = null!;

    /// <summary>Changes the area, counts and respawn delay of the selected NPC.</summary>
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
        AddSpawnKindCommand = new RelayCommand(AddSpawnKind, () => HasNpcSelection);
        ClearSpawnKindsCommand = new RelayCommand(
            () => Replace(static npc => Copy(npc, npc.RespawnSeconds, others: [])),
            () => HasNpcSelection);
        RemoveSelectedWarpCommand = new RelayCommand(() => RemoveWarp(_selectedTile), () => HasWarpSelection);
        PickWarpTargetCommand = new RelayCommand(PickWarpTarget, () => _map is not null);
    }

    private void RefreshSelectionActions()
    {
        SelectedRespawn = _selection?.Npc is { InheritsRespawn: false } npc
            ? npc.RespawnSeconds.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        var area = _selection?.Npc;
        SelectedRadius = area is { Radius: > 0 } ? Text(area.Radius) : string.Empty;
        SelectedCount = area is { Count: not 1 } ? Text(area.Count) : string.Empty;
        SelectedNightCount = area?.NightCount is { } night ? Text(night) : string.Empty;
        SelectedNightTile = area?.NightPosition is { } tile ? $"{Text(tile.X)},{Text(tile.Y)}" : string.Empty;
        OnPropertyChanged(nameof(SelectedOtherKinds));
        AddSpawnKindCommand.RaiseCanExecuteChanged();
        ClearSpawnKindsCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(HasNpcSelection));
        OnPropertyChanged(nameof(HasWarpSelection));
        RemoveSelectedNpcCommand.RaiseCanExecuteChanged();
        ApplyRespawnCommand.RaiseCanExecuteChanged();
        RemoveSelectedWarpCommand.RaiseCanExecuteChanged();
        PickWarpTargetCommand.RaiseCanExecuteChanged();
    }

    private void ApplyRespawn()
    {
        var seconds = NpcPlacement.InheritedRespawnSeconds;
        if (SelectedRespawn.Trim().Length > 0 && !TryWhole(SelectedRespawn, int.MaxValue, out seconds))
        {
            Status = "Respawn is a whole number of seconds, or empty.";
            return;
        }

        var radius = 0;
        var count = 1;
        var night = -1;
        if ((SelectedRadius.Trim().Length > 0 && !TryWhole(SelectedRadius, NpcPlacement.MaxRadius, out radius))
            || (SelectedCount.Trim().Length > 0 && !TryWhole(SelectedCount, NpcPlacement.MaxCount, out count))
            || (SelectedNightCount.Trim().Length > 0 && !TryWhole(SelectedNightCount, NpcPlacement.MaxCount, out night))
            || Math.Max(count, night) < 1)
        {
            Status = FormattableString.Invariant(
                $"Radius is 0 to {NpcPlacement.MaxRadius}; counts are 0 to {NpcPlacement.MaxCount} with at least one NPC.");
            return;
        }

        TilePosition? nightTile = null;
        if (SelectedNightTile.Trim() is { Length: > 0 } written)
        {
            var parts = written.Split(',');
            if (parts.Length != 2
                || !TryWhole(parts[0], int.MaxValue, out var x)
                || !TryWhole(parts[1], int.MaxValue, out var y))
            {
                Status = "The night tile is written as x,y.";
                return;
            }

            nightTile = new TilePosition(x, y);
        }

        Replace(npc => Copy(npc, seconds, radius, count, night < 0 ? null : night, npc.Others, nightTile));
    }

    private void AddSpawnKind()
    {
        if (SelectedNpc is not { } kind)
        {
            Status = "Pick an NPC in the palette first.";
            return;
        }

        Replace(npc => npc.Includes(kind)
            ? npc
            : Copy(npc, npc.RespawnSeconds, others: npc.Others.Add(new SpawnChoice(kind, 1))));
    }

    private void Replace(Func<NpcPlacement, NpcPlacement> change)
    {
        if (_map is not { } map || _selection?.Npc is not { } npc)
        {
            return;
        }

        ApplySequence(MapEditFactory.RemoveNpc(map, npc).AddRange(MapEditFactory.AddNpc(map, change(npc))));
    }

    private static NpcPlacement Copy(NpcPlacement npc, int respawn, ImmutableArray<SpawnChoice> others) =>
        Copy(npc, respawn, npc.Radius, npc.Count, npc.NightCount, others, npc.NightPosition);

    private static NpcPlacement Copy(
        NpcPlacement npc,
        int respawn,
        int radius,
        int count,
        int? nightCount,
        ImmutableArray<SpawnChoice> others,
        TilePosition? nightPosition) =>
        new(npc.Npc, npc.Position, respawn, npc.World)
        {
            NightPosition = nightPosition,
            Radius = radius,
            Count = count,
            NightCount = nightCount,
            Weight = npc.Weight,
            Others = others,
        };

    private static bool TryWhole(string text, int most, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= most;

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private void PickWarpTarget()
    {
        if (_map is null)
        {
            return;
        }

        _pickForObject = false;
        _pickReturnsTo = _selectedMapId;
        if (!WarpTargetMapId.IsEmpty && WarpTargetMapId != _selectedMapId)
        {
            SelectMap(WarpTargetMapId);
        }

        Status = "Click the tile the warp leads to.";
    }

    private void PickObjectTarget()
    {
        if (_map is null)
        {
            return;
        }

        _pickForObject = true;
        _pickReturnsTo = _selectedMapId;
        if (!ObjectTargetMapId.IsEmpty && ObjectTargetMapId != _selectedMapId)
        {
            SelectMap(ObjectTargetMapId);
        }

        Status = "Click the destination tile on the map.";
    }

    private bool TryPickWarpTarget(TilePosition tile)
    {
        if (_pickReturnsTo.IsEmpty || _map is not { } map || !map.Definition.Contains(tile))
        {
            return false;
        }

        var back = _pickReturnsTo;
        var forObject = _pickForObject;
        _pickReturnsTo = MapId.Empty;
        _pickForObject = false;
        if (forObject)
        {
            ObjectTargetMapId = map.Definition.Id;
            ObjectTargetX = tile.X;
            ObjectTargetY = tile.Y;
            if (back != _selectedMapId)
            {
                SelectMap(back);
            }

            ActiveTool = MapToolKind.Object;
            Status = FormattableString.Invariant(
                $"Destination set to {tile.X},{tile.Y}. Click where the object stands.");
            return true;
        }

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
