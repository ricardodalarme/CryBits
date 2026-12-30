using System.Collections.ObjectModel;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Dialogs.Picking;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The rules of the open map: fighting, copies, death, and the summaries of its settings.</summary>
public sealed class MapPlayRules : ViewModelBase
{
    private readonly MapDraft _draft;

    // One list for the life of the panel: a combo box given a new list writes a selection of its own.
    private readonly ObservableCollection<string> _returnChoices = [];

    internal MapPlayRules(MapDraft draft)
    {
        _draft = draft;
    }

    /// <summary>A readable map bounds and zone summary.</summary>
    public string MapSummary =>
        _draft.Map is { } map
            ? FormattableString.Invariant(
                $"bounds {map.Definition.Bounds.Width}x{map.Definition.Bounds.Height} at {map.Definition.Bounds.X},{map.Definition.Bounds.Y} · zone {MapText.Short(map.Definition.Zone.Value)}"
            )
            : "No map open";

    /// <summary>The choices of the map's player combat rule, in <see cref="MapFightRule"/> order.</summary>
    public static IReadOnlyList<string> FightRuleOptions { get; } =
    ["Follow the game's rule", "Safe: players cannot hurt each other", "Free: everyone can attack"];

    /// <summary>Whether players can hurt each other on the open map.</summary>
    public int FightRuleIndex
    {
        get => (int)(_draft.Map?.Definition.FightRule ?? MapFightRule.Game);
        set
        {
            // The combo box reports -1 while its items reload.
            if (
                _draft.Map is { } map
                && value >= 0
                && value < FightRuleOptions.Count
                && value != (int)map.Definition.FightRule
            )
            {
                _ = _draft.Apply(new SetMapFightRuleEdit(map.Definition.Id, (MapFightRule)value), coalesce: false);
            }
        }
    }

    /// <summary>The choices of who shares the map, in <see cref="MapCopies"/> order.</summary>
    public static IReadOnlyList<string> CopyOptions { get; } =
    ["Everyone", "Each party gets its own copy", "Each player gets their own copy"];

    /// <summary>Who shares the open map.</summary>
    public int CopyIndex
    {
        get => (int)(_draft.Map?.Definition.Copy.Kind ?? MapCopies.Shared);
        set
        {
            // The combo box reports -1 while its items reload.
            if (
                _draft.Map is { } map
                && value >= 0
                && value < CopyOptions.Count
                && value != (int)map.Definition.Copy.Kind
            )
            {
                var rule = map.Definition.Copy with { Kind = (MapCopies)value };
                _ = _draft.Apply(new SetMapCopyEdit(map.Definition.Id, rule), coalesce: false);
            }
        }
    }

    /// <summary>Whether the open map is copied, so the wait of an empty copy applies.</summary>
    public bool HasCopies => _draft.Map?.Definition.Copy.IsShared == false;

    /// <summary>How long an empty copy waits before it starts over, in seconds; empty means one minute.</summary>
    public string CopyResetText
    {
        get => _draft.Map?.Definition.Copy.ResetSeconds?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            if (_draft.Map is not { } map)
            {
                return;
            }

            int? seconds = null;
            if (!string.IsNullOrWhiteSpace(value))
            {
                if (
                    !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var typed)
                    || typed > MapCopyRule.MaxResetSeconds
                )
                {
                    _draft.Report("Type 0 to 86400 seconds, or leave it empty for one minute.");
                    return;
                }

                seconds = typed;
            }

            if (seconds != map.Definition.Copy.ResetSeconds)
            {
                _ = _draft.Apply(
                    new SetMapCopyEdit(map.Definition.Id, map.Definition.Copy with { ResetSeconds = seconds }),
                    coalesce: true
                );
            }
        }
    }

    /// <summary>The share of experience a death takes here, in percent; empty follows the game's rule.</summary>
    public string DeathPercentText
    {
        get => _draft.Map?.Definition.Death.ExperiencePercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set
        {
            if (_draft.Map is not { } map)
            {
                return;
            }

            int? percent = null;
            if (!string.IsNullOrWhiteSpace(value))
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var typed) || typed > 100)
                {
                    _draft.Report("Type 0 to 100, or leave it empty to follow the game's rule.");
                    return;
                }

                percent = typed;
            }

            SetDeathRule(map, map.Definition.Death with { ExperiencePercent = percent });
        }
    }

    /// <summary>The places a death on this map can lead to: the class start, then every map.</summary>
    public IReadOnlyList<string> ReturnMapOptions => _returnChoices;

    /// <summary>The map a player who died here comes back on; zero is the class start.</summary>
    public int ReturnMapIndex
    {
        get => _draft.Map?.Definition.Death.Respawn is { } respawn ? _draft.IndexOfMap(respawn.Map) + 1 : 0;
        set
        {
            // The combo box reports -1 while its items reload.
            if (_draft.Map is not { } map || value < 0 || value > _draft.MapIds.Length || value == ReturnMapIndex)
            {
                return;
            }

            SetDeathRule(
                map,
                map.Definition.Death with
                {
                    Respawn =
                        value == 0
                            ? null
                            : new WarpTarget(
                                _draft.MapIds[value - 1],
                                map.Definition.Death.Respawn?.Position ?? new TilePosition(1, 1),
                                Direction.Down
                            ),
                }
            );
        }
    }

    /// <summary>The column of the tile a player comes back on.</summary>
    public string ReturnX
    {
        get => _draft.Map?.Definition.Death.Respawn?.Position.X.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set => SetReturnTile(value, static (tile, x) => new TilePosition(x, tile.Y));
    }

    /// <summary>The row of the tile a player comes back on.</summary>
    public string ReturnY
    {
        get => _draft.Map?.Definition.Death.Respawn?.Position.Y.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        set => SetReturnTile(value, static (tile, y) => new TilePosition(tile.X, y));
    }

    /// <summary>Whether a return place is set, so a tile can be picked for it.</summary>
    public bool HasReturnPlace => _draft.Map?.Definition.Death.Respawn is not null;

    /// <summary>Chooses the return place by clicking it.</summary>
    internal async Task PickReturnTileAsync(IEditorDialogs dialogs)
    {
        if (_draft.Map is not { } map || map.Definition.Death.Respawn is not { } respawn)
        {
            return;
        }

        if (await dialogs.PickTileAsync(respawn.Map, respawn.Position).ConfigureAwait(true) is { } picked)
        {
            SetDeathRule(
                map,
                map.Definition.Death with
                {
                    Respawn = respawn with { Map = picked.Map, Position = picked.Tile },
                }
            );
        }
    }

    private void SetReturnTile(string text, Func<TilePosition, int, TilePosition> change)
    {
        if (
            _draft.Map is { } map
            && map.Definition.Death.Respawn is { } respawn
            && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
        )
        {
            SetDeathRule(
                map,
                map.Definition.Death with
                {
                    Respawn = respawn with { Position = change(respawn.Position, value) },
                }
            );
        }
    }

    private void SetDeathRule(MapContent map, MapDeathRule rule)
    {
        if (rule != map.Definition.Death)
        {
            _ = _draft.Apply(new SetMapDeathRuleEdit(map.Definition.Id, rule), coalesce: false);
        }
    }

    private string WeatherName(ContentId<WeatherDefinition>? id) =>
        id is not { } weather ? "none"
        : _draft.Definitions.Weathers.TryGet(weather, out var found) ? GameText.Read(_draft.Localization, found.Name)
        : "missing";

    /// <summary>A readable environment summary.</summary>
    public string EnvironmentSummary =>
        _draft.Map is { } map
            ? FormattableString.Invariant(
                $"darkness {map.Definition.Environment.Darkness} · weather {WeatherName(map.Definition.Environment.Weather)} · music {Asset(map.Definition.Environment.Music)} · fog {Asset(map.Definition.Environment.FogTexture)}"
            )
            : "No map open";

    private static string Asset(AssetId? asset) => asset is { IsEmpty: false } value ? MapText.Short(value.Value) : "—";

    internal void Refresh()
    {
        // A list rebuilt with the same names would still drop the picker's choice.
        string[] choices = ["The class start", .. _draft.Maps.Select(map => _draft.Text(map.Definition.Name))];
        if (!_returnChoices.SequenceEqual(choices))
        {
            _returnChoices.Clear();
            foreach (var choice in choices)
            {
                _returnChoices.Add(choice);
            }
        }

        OnPropertyChanged(nameof(MapSummary));
        OnPropertyChanged(nameof(EnvironmentSummary));
        OnPropertyChanged(nameof(FightRuleIndex));
        OnPropertyChanged(nameof(CopyIndex));
        OnPropertyChanged(nameof(HasCopies));
        OnPropertyChanged(nameof(CopyResetText));
        OnPropertyChanged(nameof(ReturnMapIndex));
        OnPropertyChanged(nameof(HasReturnPlace));
        OnPropertyChanged(nameof(DeathPercentText));
        OnPropertyChanged(nameof(ReturnX));
        OnPropertyChanged(nameof(ReturnY));
    }

    internal void Clear() => _returnChoices.Clear();
}
