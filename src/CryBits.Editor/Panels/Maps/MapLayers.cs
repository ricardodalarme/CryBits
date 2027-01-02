using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Maps;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Maps;

/// <summary>An entry of the layer list: a layer or the line where characters are drawn.</summary>
public interface IMapLayerItem
{
    /// <summary>Whether the entry is a layer and can be selected.</summary>
    bool IsLayer { get; }
}

/// <summary>The place of the characters between the fringe and the ground layers.</summary>
public sealed class MapCharacterDivider : IMapLayerItem
{
    /// <inheritdoc />
    public bool IsLayer => false;

    /// <inheritdoc />
    public override string ToString() => "Characters";
}

/// <summary>One tile layer in the list.</summary>
public sealed class MapLayerRow : ViewModelBase, IMapLayerItem
{
    private readonly Action<bool> _shownChanged;

    internal MapLayerRow(MapLayers layers, MapLayer layer, bool canSwitchKind, bool shown, Action<bool> shownChanged)
    {
        CanSwitchKind = canSwitchKind;
        EditCommand = new RelayCommand(() => layers.Edit(this));
        SaveCommand = new RelayCommand(() => layers.Save(this));
        Id = layer.Id;
        Name = layer.Name;
        Kind = layer.Kind;
        IsShown = shown;
        _shownChanged = shownChanged;
    }

    /// <inheritdoc />
    public bool IsLayer => true;

    /// <summary>The layer.</summary>
    public MapLayerId Id { get; }

    /// <summary>The layer name.</summary>
    public string Name { get; }

    /// <summary>Whether it is drawn below or above characters.</summary>
    public MapLayerKind Kind { get; }

    /// <summary>The automation name of the eye button.</summary>
    public string ToggleName => $"Show {Name} layer";

    /// <summary>The automation name of the pencil button.</summary>
    public string EditButtonName => $"Edit {Name} layer";

    /// <summary>Opens the name and the kind of this row for editing.</summary>
    public RelayCommand EditCommand { get; }

    /// <summary>Gives the layer the name and the kind being edited.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Whether the row shows the name box and the kind switch.</summary>
    public bool IsEditing
    {
        get;
        internal set => SetProperty(ref field, value);
    }

    /// <summary>How many times editing started, which moves the focus to the name box.</summary>
    public int EditCount
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The name being edited.</summary>
    public string DraftName
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Whether the layer can switch between ground and fringe.</summary>
    public bool CanSwitchKind { get; }

    /// <summary>The choices of <see cref="DraftKindIndex"/>.</summary>
    public IReadOnlyList<string> KindOptions { get; } = ["Ground", "Fringe"];

    /// <summary>The kind being edited, as a <see cref="MapLayerKind"/> number.</summary>
    public int DraftKindIndex
    {
        get;
        set
        {
            // A list reports no selection while it is built.
            if (value >= 0)
            {
                SetProperty(ref field, value);
            }
        }
    }

    internal void BeginEdit()
    {
        (DraftName, DraftKindIndex) = (Name, (int)Kind);
        IsEditing = true;
        EditCount++;
    }

    /// <summary>Whether the canvas draws the layer.</summary>
    public bool IsShown
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _shownChanged?.Invoke(value);
            }
        }
    }

    /// <summary>The layer name, which is how an agent chooses the row.</summary>
    public override string ToString() => Name;
}

/// <summary>The tile layers of the open map, listed from the top one down, and the changes a maker makes to them.</summary>
public sealed class MapLayers : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly MapEditorViewModel _editor;
    private readonly HashSet<(MapId Map, MapLayerId Layer)> _hidden = [];
    private readonly Action _shownChanged;
    private ImmutableArray<MapLayer> _listed;
    private MapId _map = MapId.Empty;
    private bool _replacing;

    internal MapLayers(MapDraft draft, MapEditorViewModel editor, Action shownChanged)
    {
        _draft = draft;
        _editor = editor;
        _shownChanged = shownChanged;
        AddCommand = new RelayCommand(() => Add(), () => CanAdd);
        MoveUpCommand = new RelayCommand(() => Move(up: true), () => CanMove(up: true));
        MoveDownCommand = new RelayCommand(() => Move(up: false), () => CanMove(up: false));
        DeleteCommand = new RelayCommand(() => Delete(), () => CanDelete);
    }

    /// <summary>The fringe layers, the characters, then the ground layers, each kind from the top down.</summary>
    public IReadOnlyList<IMapLayerItem> Rows { get; private set; } = [];

    /// <summary>The layer that is painted on.</summary>
    public IMapLayerItem? Selected
    {
        get => _replacing ? null : Rows.OfType<MapLayerRow>().FirstOrDefault(row => row.Id == _editor.ActiveLayer);
        set
        {
            if (value is MapLayerRow row)
            {
                _editor.ActiveLayer = row.Id;
            }
        }
    }

    /// <summary>Adds a layer of the selected layer's kind right above it.</summary>
    public RelayCommand AddCommand { get; }

    /// <summary>Moves the selected layer up among the layers of its kind.</summary>
    public RelayCommand MoveUpCommand { get; }

    /// <summary>Moves the selected layer down among the layers of its kind.</summary>
    public RelayCommand MoveDownCommand { get; }

    /// <summary>Deletes the selected layer and what is painted on it.</summary>
    public RelayCommand DeleteCommand { get; }

    /// <summary>The row that is being edited, or <see langword="null"/>.</summary>
    public MapLayerRow? Editing => Rows.OfType<MapLayerRow>().FirstOrDefault(static row => row.IsEditing);

    private MapLayer? Active => _draft.Map?.Definition.FindLayer(_editor.ActiveLayer);

    private bool CanAdd => Active is { } layer && Count(layer.Kind) < MapLayer.MaxPerKind;

    private bool CanDelete => Active is { } layer && Count(layer.Kind) > 1;

    /// <summary>Whether the canvas draws a layer of the open map.</summary>
    /// <param name="layer">The layer.</param>
    public bool IsShown(MapLayerId layer) => !_hidden.Contains((_map, layer));

    /// <summary>The layer of the open map with a name, or <see langword="null"/>.</summary>
    /// <param name="name">The name.</param>
    public MapLayer? Find(string name) =>
        _draft.Map?.Definition.Layers.FirstOrDefault(layer =>
            string.Equals(layer.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)
        );

    /// <summary>Adds a layer above the selected one and selects it.</summary>
    /// <param name="kind">Its kind; the selected layer's by default.</param>
    /// <param name="name">Its name; a free one by default.</param>
    /// <returns><see langword="true"/> when it was added.</returns>
    public bool Add(MapLayerKind? kind = null, string? name = null)
    {
        if (_draft.Map is not { } map)
        {
            return false;
        }

        var added = MapLayerEditing.New(map.Definition, kind ?? Active?.Kind ?? MapLayerKind.Ground, name);
        var above = Active is { } active && active.Kind == added.Kind ? active.Id : (MapLayerId?)null;
        if (!Stage(MapLayerEditing.Add(map.Definition, added, above)))
        {
            return false;
        }

        _editor.ActiveLayer = added.Id;
        _draft.Report($"Added layer '{added.Name}'.");
        return true;
    }

    /// <summary>Opens a row for editing and selects it; any other row is closed unsaved.</summary>
    /// <param name="row">The row.</param>
    public void Edit(MapLayerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (Editing is { } other)
        {
            other.IsEditing = false;
        }

        _editor.ActiveLayer = row.Id;
        row.BeginEdit();
    }

    /// <summary>Saves the name and the kind of the edited row as one undo step.</summary>
    /// <param name="row">The row.</param>
    /// <returns><see langword="false"/> when the change is not allowed; the row stays open then.</returns>
    public bool Save(MapLayerRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.IsEditing)
        {
            return false;
        }

        _editor.ActiveLayer = row.Id;
        if (!Update(row.DraftName, (MapLayerKind)row.DraftKindIndex, null))
        {
            return false;
        }

        row.IsEditing = false;
        return true;
    }

    /// <summary>Closes the edited row without saving.</summary>
    public void CancelEdit()
    {
        if (Editing is { } row)
        {
            row.IsEditing = false;
        }
    }

    /// <summary>Moves the selected layer one step among the layers of its kind.</summary>
    /// <param name="up">Toward the top of the drawing.</param>
    /// <returns><see langword="true"/> when it moved.</returns>
    public bool Move(bool up) => Update(null, null, up);

    /// <summary>Renames, switches the kind of and moves the selected layer as one undo step.</summary>
    /// <param name="name">The new name, or <see langword="null"/> to keep it.</param>
    /// <param name="kind">The new kind, or <see langword="null"/> to keep it.</param>
    /// <param name="moveUp">One step up or down, or <see langword="null"/> to stay.</param>
    /// <returns><see langword="false"/> when the change is not allowed; nothing of it applies then.</returns>
    public bool Update(string? name, MapLayerKind? kind, bool? moveUp)
    {
        if (_draft.Map is not { } map || Active is not { } layer)
        {
            return false;
        }

        if (!MapLayerEditing.TryUpdate(map.Definition, layer.Id, name, kind, moveUp, out var updated, out var problem))
        {
            return Refuse(problem);
        }

        return updated.Layers.SequenceEqual(map.Definition.Layers) || Stage(updated);
    }

    /// <summary>Deletes the selected layer with its tiles, as one undo step.</summary>
    /// <returns><see langword="true"/> when it was deleted.</returns>
    public bool Delete()
    {
        if (_draft.Map is not { } map || Active is not { } layer)
        {
            return false;
        }

        if (MapLayerEditing.RemovalProblem(map.Definition, layer.Id) is { } problem)
        {
            return Refuse(problem);
        }

        // The layer drawn right below it, or right above when it was the bottom one.
        var kindred = map.Definition.Layers.Where(other => other.Kind == layer.Kind).ToList();
        var index = kindred.IndexOf(layer);
        var neighbour = kindred[index > 0 ? index - 1 : 1].Id;
        if (!_draft.ApplySequence([.. MapLayerEditing.Remove(map, layer.Id)]))
        {
            return false;
        }

        _editor.ActiveLayer = neighbour;
        _draft.Report($"Deleted layer '{layer.Name}'. Undo brings it back with its tiles.");
        return true;
    }

    // Rebuilt only when the layers themselves changed, so painting keeps the focus in the list.
    internal void Refresh()
    {
        var definition = _draft.Map?.Definition;
        var map = definition?.Id ?? MapId.Empty;
        var layers = definition?.Layers ?? [];
        var opened = map != _map;
        if (opened || _listed.IsDefault || !_listed.SequenceEqual(layers))
        {
            (_map, _listed) = (map, layers);
            _hidden.RemoveWhere(hidden => hidden.Map == map && definition?.FindLayer(hidden.Layer) is null);
            // Unselect before the items are replaced; the list loses a selection carried over to new items.
            _replacing = true;
            OnPropertyChanged(nameof(Selected));
            Rows = definition is null
                ? []
                :
                [
                    .. Listed(layers, MapLayerKind.Fringe),
                    new MapCharacterDivider(),
                    .. Listed(layers, MapLayerKind.Ground),
                ];
            OnPropertyChanged(nameof(Rows));
            _replacing = false;

            if (definition is not null && (opened || definition.FindLayer(_editor.ActiveLayer) is null))
            {
                _editor.ActiveLayer = definition.DrawOrder().First().Id;
            }
        }

        RefreshSelection();
    }

    internal void RefreshSelection()
    {
        OnPropertyChanged(nameof(Selected));
        AddCommand.RaiseCanExecuteChanged();
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }

    internal void Clear()
    {
        _hidden.Clear();
        Refresh();
    }

    private IEnumerable<IMapLayerItem> Listed(ImmutableArray<MapLayer> layers, MapLayerKind kind) =>
        layers
            .Where(layer => layer.Kind == kind)
            .Reverse()
            .Select(layer => new MapLayerRow(this, layer, CanSwitch(layer.Kind), IsShown(layer.Id), shown =>
                Show(layer.Id, shown)
            ));

    private void Show(MapLayerId layer, bool shown)
    {
        _ = shown ? _hidden.Remove((_map, layer)) : _hidden.Add((_map, layer));
        _shownChanged();
    }

    private bool Stage(MapDefinition updated)
    {
        if (MapLayer.Problem(updated.Layers) is { } problem)
        {
            return Refuse(problem);
        }

        return _draft.Apply(MapEditing.SetMap(updated), coalesce: false);
    }

    private bool Refuse(string problem)
    {
        _draft.Report(problem);
        return false;
    }

    private bool CanMove(bool up) =>
        _draft.Map is { } map && MapLayerEditing.Move(map.Definition, _editor.ActiveLayer, up) is not null;

    private int Count(MapLayerKind kind) => _draft.Map?.Definition.Layers.Count(layer => layer.Kind == kind) ?? 0;

    private bool CanSwitch(MapLayerKind kind) =>
        Count(kind) > 1
        && Count(kind == MapLayerKind.Ground ? MapLayerKind.Fringe : MapLayerKind.Ground) < MapLayer.MaxPerKind;
}
