using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The "Object" tool: ready-made chests, doors and traps placed with one click.</summary>
public sealed partial class MapEditorViewModel
{
    private const string NoPicture = "(no picture)";

    private ImmutableArray<ContentId<ItemDefinition>> _objectItemIds = [];
    private ImmutableArray<AssetId> _objectPictureIds = [];
    private List<string> _pictureNames = [];
    private ReadyObject _objectForm = new(ReadyObjectKind.Chest);

    /// <summary>The kinds that can be placed.</summary>
    public IReadOnlyList<string> ObjectKinds { get; } =
        [.. Enum.GetValues<ReadyObjectKind>().Select(ReadyObjects.Title)];

    /// <summary>The items a chest can give or a door can ask for.</summary>
    public IReadOnlyList<string> ObjectItemChoices { get; private set; } = [];

    /// <summary>The pictures an object can have.</summary>
    public IReadOnlyList<string> ObjectPictureChoices { get; private set; } = [NoPicture];

    /// <summary>The kind the tool places.</summary>
    public int ObjectKindIndex
    {
        get => (int)_objectForm.Kind;
        set
        {
            var kind = (ReadyObjectKind)Math.Clamp(value, 0, ObjectKinds.Count - 1);
            if (kind != _objectForm.Kind)
            {
                SetForm(WithLooks(_objectForm with { Kind = kind }));
            }
        }
    }

    /// <summary>The chosen item.</summary>
    public int ObjectItemIndex
    {
        get => _objectItemIds.IndexOf(_objectForm.Item);
        set => SetForm(_objectForm with
        {
            Item = (uint)value < (uint)_objectItemIds.Length ? _objectItemIds[value] : default,
        });
    }

    /// <summary>Items given, or damage done.</summary>
    public int ObjectAmount
    {
        get => _objectForm.Amount;
        set => SetForm(_objectForm with { Amount = value });
    }

    /// <summary>The line the object says.</summary>
    public string ObjectText
    {
        get => _objectForm.Text;
        set => SetForm(_objectForm with { Text = value ?? string.Empty });
    }

    /// <summary>The switch a lever and its gate share.</summary>
    public string ObjectSwitch
    {
        get => _objectForm.Switch;
        set => SetForm(_objectForm with { Switch = value ?? string.Empty });
    }

    /// <summary>The picture before use.</summary>
    public int ObjectPictureIndex
    {
        get => _objectPictureIds.IndexOf(_objectForm.Picture) + 1;
        set => SetForm(_objectForm with { Picture = PictureAt(value) });
    }

    /// <summary>The picture after use.</summary>
    public int ObjectPictureAfterIndex
    {
        get => _objectPictureIds.IndexOf(_objectForm.PictureAfter) + 1;
        set => SetForm(_objectForm with { PictureAfter = PictureAt(value) });
    }

    /// <summary>Whether an object stands on the selected tile.</summary>
    public bool HasObjectSelection =>
        _hasSelection && _map is { } map && map.Definition.Events.Any(placed => placed.Position == _selectedTile);

    /// <summary>Removes the object on the selected tile.</summary>
    public RelayCommand RemoveSelectedObjectCommand =>
        field ??= new RelayCommand(() => RemoveObject(_selectedTile), () => HasObjectSelection);

    /// <summary>Places the object the form describes.</summary>
    public bool PlaceObject(TilePosition tile)
    {
        if (_map is null || _session is null || !_session.TryGetDraftSnapshot(out var content))
        {
            Status = "Open a workspace before editing.";
            return false;
        }

        if (!_map.Definition.Contains(tile))
        {
            Status = "The tile is outside the map bounds.";
            return false;
        }

        var (edits, problem) = ReadyObjects.Place(content, _map.Definition, tile, _objectForm);
        if (problem is not null)
        {
            Status = problem;
            return false;
        }

        return ApplySequence(edits);
    }

    /// <summary>Removes the object standing on a tile.</summary>
    public bool RemoveObject(TilePosition tile) =>
        _map is not null
        && _session is not null
        && _session.TryGetDraftSnapshot(out var content)
        && ApplySequence(ReadyObjects.Remove(content, _map.Definition, tile));

    // A game that names its pictures event-<kind>.png gets them without choosing.
    private ReadyObject WithLooks(ReadyObject form)
    {
        // A game without door art of its own shows a locked door as a gate.
        var stem = form.Kind != ReadyObjectKind.LockedDoor
            ? form.Kind.ToString().ToLowerInvariant()
            : _pictureNames.Any(static file => file.StartsWith("event-door", StringComparison.OrdinalIgnoreCase))
                ? "door"
                : "gate";

        AssetId Find(params string[] names)
        {
            foreach (var name in names)
            {
                var index = _pictureNames.FindIndex(
                    file => Path.GetFileNameWithoutExtension(file).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    return _objectPictureIds[index];
                }
            }

            return AssetId.Empty;
        }

        return form with
        {
            Picture = Find($"event-{stem}", $"event-{stem}-off"),
            PictureAfter = Find($"event-{stem}-open", $"event-{stem}-on"),
        };
    }

    private AssetId PictureAt(int index) =>
        index > 0 && index <= _objectPictureIds.Length ? _objectPictureIds[index - 1] : AssetId.Empty;

    private void SetForm(ReadyObject form)
    {
        if (form != _objectForm)
        {
            _objectForm = form;
            OnPropertyChanged(string.Empty);
        }
    }

    private void RefreshObjectChoices()
    {
        var items = _definitions.Items.Items.Select(item => (item.Id, Name: GameText.Read(_localization, item.Name)))
            .OrderBy(static item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        var pictures = _assets.Items
            .Where(static asset => asset.Kind == AssetKind.Texture)
            .Select(asset => (asset.Id, Name: AssetName?.Invoke(asset.Id) ?? asset.Id.Value.ToString("D")))
            .OrderBy(static asset => asset.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        _objectItemIds = [.. items.Select(static item => item.Id)];
        _objectPictureIds = [.. pictures.Select(static asset => asset.Id)];

        // Replacing an unchanged list would clear what the combo box shows.
        var names = items.Select(static item => item.Name).ToList();
        if (!names.SequenceEqual(ObjectItemChoices))
        {
            ObjectItemChoices = names;
            OnPropertyChanged(nameof(ObjectItemChoices));
            OnPropertyChanged(nameof(ObjectItemIndex));
        }

        List<string> shown = [NoPicture, .. pictures.Select(static asset => asset.Name)];
        if (!shown.SequenceEqual(ObjectPictureChoices))
        {
            _pictureNames = [.. pictures.Select(static asset => asset.Name)];
            _objectForm = WithLooks(_objectForm);
            ObjectPictureChoices = shown;
            OnPropertyChanged(nameof(ObjectPictureChoices));
            OnPropertyChanged(nameof(ObjectPictureIndex));
            OnPropertyChanged(nameof(ObjectPictureAfterIndex));
        }
    }

    private void RefreshObjectSelection()
    {
        OnPropertyChanged(nameof(HasObjectSelection));
        RemoveSelectedObjectCommand.RaiseCanExecuteChanged();
    }
}
