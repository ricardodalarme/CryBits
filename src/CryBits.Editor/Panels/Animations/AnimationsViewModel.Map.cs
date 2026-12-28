using System.Collections.ObjectModel;
using System.ComponentModel;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The preview on a map of the game.</summary>
public sealed partial class AnimationsViewModel
{
    private readonly ObservableCollection<MapPick> _mapPicks = [];
    private ContentSnapshot? _mapGame;
    private MapId _mapId;

    /// <summary>The maps to stand on.</summary>
    public IReadOnlyList<MapPick> MapPicks => _mapPicks;

    /// <summary>The character on the chosen map.</summary>
    public AnimationMapPreview MapPreview { get; private set; } = null!;

    /// <summary>Whether the map shows.</summary>
    public bool ShowOnMap
    {
        get;
        set
        {
            if (SetProperty(ref field, value) && value)
            {
                MapPreview.Open(_mapGame, _mapId);
                FeedMap();
            }
        }
    }

    /// <summary>The map the character stands on.</summary>
    public MapPick? SelectedMap
    {
        get => _mapPicks.FirstOrDefault(pick => pick.Id == _mapId);
        set
        {
            if (!_reloading && value is not null && value.Id != _mapId)
            {
                _mapId = value.Id;
                MapPreview.Open(_mapGame, _mapId);
                FeedMap();
                OnPropertyChanged();
            }
        }
    }

    private void InitializeMap()
    {
        MapPreview = new AnimationMapPreview(_images);
        PropertyChanged += OnPreviewChanged;
    }

    // Whatever changes the preview above changes the one on the map.
    private void OnPreviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            e.PropertyName
            is nameof(Tick)
                or nameof(Shown)
                or nameof(Layers)
                or nameof(SelectedClip)
                or nameof(SelectedFacing)
        )
        {
            FeedMap();
        }
    }

    private void FeedMap()
    {
        if (ShowOnMap)
        {
            MapPreview.Show(Shown, Layers, SelectedClip, _facing, Tick);
        }
    }

    private void ShowMaps(ContentSnapshot? game)
    {
        _mapGame = game;
        var picks = game?.Maps.Items.Select(map => new MapPick(
                map.Definition.Id,
                DefinitionLabel.For(map.Definition.Id.Value, map.Definition.Name, game.Localization)
            ))
            .OrderBy(static pick => pick.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray()
            ?? [];
        if (!picks.SequenceEqual(_mapPicks))
        {
            var was = _reloading;
            _reloading = true;
            _mapPicks.Clear();
            foreach (var pick in picks)
            {
                _mapPicks.Add(pick);
            }

            _reloading = was;
        }

        if (!picks.Any(pick => pick.Id == _mapId))
        {
            _mapId = picks.Length > 0 ? picks[0].Id : MapId.Empty;
        }

        if (ShowOnMap)
        {
            MapPreview.Open(game, _mapId);
        }

        OnPropertyChanged(nameof(SelectedMap));
    }
}

/// <summary>A map the preview can stand on.</summary>
/// <param name="Id">The map.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record MapPick(MapId Id, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
