using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Globalization;

namespace CryBits.Editor.Panels.Maps;

/// <summary>What the inspector can do with the NPC or warp on the selected tile.</summary>
public sealed class MapSpotPanel : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly MapInspector _inspector;
    private readonly MapNpcPicker _npcs;

    internal MapSpotPanel(MapDraft draft, MapInspector inspector, MapNpcPicker npcs, MapPlacements placements)
    {
        _draft = draft;
        _inspector = inspector;
        _npcs = npcs;
        RemoveSelectedNpcCommand = new RelayCommand(
            () => placements.RemoveNpc(_inspector.SelectedTile),
            () => HasNpcSelection);
        ApplyRespawnCommand = new RelayCommand(ApplyRespawn, () => HasNpcSelection);
        AddSpawnKindCommand = new RelayCommand(AddSpawnKind, () => HasNpcSelection);
        ClearSpawnKindsCommand = new RelayCommand(
            () => Replace(static npc => Copy(npc, npc.RespawnSeconds, others: [])),
            () => HasNpcSelection);
        RemoveSelectedWarpCommand = new RelayCommand(
            () => placements.RemoveWarp(_inspector.SelectedTile),
            () => HasWarpSelection);
    }

    private string _selectedRespawn = string.Empty;
    private string _selectedRadius = string.Empty;
    private string _selectedCount = string.Empty;
    private string _selectedNightCount = string.Empty;
    private string _selectedNightTile = string.Empty;

    /// <summary>Whether the selected tile holds an NPC.</summary>
    public bool HasNpcSelection => _inspector.Selection?.Npc is not null;

    /// <summary>Whether a warp starts on the selected tile.</summary>
    public bool HasWarpSelection => _inspector.Selection?.Warp is not null;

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
    public string SelectedOtherKinds => _inspector.Selection?.Npc is { Others.IsDefaultOrEmpty: false } npc
        ? "Also: " + string.Join(", ", npc.Others.Select(other => NpcName(other.Npc)))
        : string.Empty;

    private string NpcName(ContentId<NpcDefinition> id) =>
        _draft.Definitions is { } definitions && definitions.Npcs.TryGet(id, out var npc) ? _draft.Text(npc.Name) : id.Value.ToString("D");

    /// <summary>Makes the NPC picked in the palette appear at the selected spot too.</summary>
    public RelayCommand AddSpawnKindCommand { get; }

    /// <summary>Leaves only the placed NPC at the selected spot.</summary>
    public RelayCommand ClearSpawnKindsCommand { get; }

    /// <summary>Removes the selected NPC.</summary>
    public RelayCommand RemoveSelectedNpcCommand { get; }

    /// <summary>Changes the area, counts and respawn delay of the selected NPC.</summary>
    public RelayCommand ApplyRespawnCommand { get; }

    /// <summary>Removes the selected warp.</summary>
    public RelayCommand RemoveSelectedWarpCommand { get; }

    internal void Refresh()
    {
        SelectedRespawn = _inspector.Selection?.Npc is { InheritsRespawn: false } npc
            ? npc.RespawnSeconds.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        var area = _inspector.Selection?.Npc;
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
    }

    private void ApplyRespawn()
    {
        var seconds = NpcPlacement.InheritedRespawnSeconds;
        if (SelectedRespawn.Trim().Length > 0 && !TryWhole(SelectedRespawn, int.MaxValue, out seconds))
        {
            _draft.Report("Respawn is a whole number of seconds, or empty.");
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
            _draft.Report(FormattableString.Invariant(
                $"Radius is 0 to {NpcPlacement.MaxRadius}; counts are 0 to {NpcPlacement.MaxCount} with at least one NPC."));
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
                _draft.Report("The night tile is written as x,y.");
                return;
            }

            nightTile = new TilePosition(x, y);
        }

        Replace(npc => Copy(npc, seconds, radius, count, night < 0 ? null : night, npc.Others, nightTile));
    }

    private void AddSpawnKind()
    {
        if (_npcs.Selected is not { } kind)
        {
            _draft.Report("Pick an NPC in the palette first.");
            return;
        }

        Replace(npc => npc.Includes(kind)
            ? npc
            : Copy(npc, npc.RespawnSeconds, others: npc.Others.Add(new SpawnChoice(kind, 1))));
    }

    private void Replace(Func<NpcPlacement, NpcPlacement> change)
    {
        if (_draft.Map is not { } map || _inspector.Selection?.Npc is not { } npc)
        {
            return;
        }

        _draft.ApplySequence(MapEditFactory.RemoveNpc(map, npc).AddRange(MapEditFactory.AddNpc(map, change(npc))));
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
}
