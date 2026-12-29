using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The "Object" tool: ready-made chests, doors, shrines and traps placed with one click.</summary>
public sealed class MapObjectTool : ViewModelBase
{
    private readonly MapDraft _draft;
    private readonly MapInspector _inspector;

    internal MapObjectTool(MapDraft draft, MapInspector inspector)
    {
        _draft = draft;
        _inspector = inspector;
    }

    private const string NoPicture = "(no picture)";
    private const string NoKey = "(no key)";
    private const string NoQuest = "(no quest)";
    private ImmutableArray<ContentId<ItemDefinition>> _objectItemIds = [];
    private ImmutableArray<AssetId> _objectPictureIds = [];
    private ImmutableArray<ContentId<QuestDefinition>> _objectQuestIds = [];
    private ImmutableArray<ContentId<EventDefinition>> _objectEventIds = [];
    private List<string> _pictureNames = [];
    private ReadyObject _objectForm = new(ReadyObjectKind.Chest);

    /// <summary>The kinds that can be placed.</summary>
    public IReadOnlyList<string> Kinds { get; } = [.. Enum.GetValues<ReadyObjectKind>().Select(ReadyObjects.Title)];

    /// <summary>The items a chest or pickup can give, or a door can ask for.</summary>
    public IReadOnlyList<string> ItemChoices { get; private set; } = [];

    /// <summary>The optional key choices for locking a chest.</summary>
    public IReadOnlyList<string> KeyChoices { get; private set; } = [NoKey];

    /// <summary>The pictures an object can have.</summary>
    public IReadOnlyList<string> PictureChoices { get; private set; } = [NoPicture];

    /// <summary>Whether the selected kind uses the item picker.</summary>
    public bool ShowsItem => ReadyObjects.UsesItem(_objectForm.Kind);

    /// <summary>The label above the item picker for the selected kind.</summary>
    public string ItemLabel => ReadyObjects.ItemLabel(_objectForm.Kind);

    /// <summary>Whether the selected kind offers an optional key picker.</summary>
    public bool ShowsKey => ReadyObjects.UsesKey(_objectForm.Kind);

    /// <summary>Whether the selected kind uses the amount field.</summary>
    public bool ShowsAmount => ReadyObjects.UsesAmount(_objectForm.Kind);

    /// <summary>The label above the amount field for the selected kind.</summary>
    public string AmountLabel => ReadyObjects.AmountLabel(_objectForm.Kind);

    /// <summary>Whether the selected kind uses a reappear delay in seconds.</summary>
    public bool ShowsSeconds => ReadyObjects.UsesSeconds(_objectForm.Kind);

    /// <summary>The label above the seconds field.</summary>
    public string SecondsLabel => ReadyObjects.SecondsLabel(_objectForm.Kind);

    /// <summary>Whether the selected kind asks for quests.</summary>
    public bool ShowsQuests => ReadyObjects.UsesQuests(_objectForm.Kind);

    /// <summary>Whether the selected kind asks for an existing event.</summary>
    public bool ShowsEvent => ReadyObjects.UsesEvent(_objectForm.Kind);

    /// <summary>The quests a board can offer.</summary>
    public IReadOnlyList<string> QuestChoices { get; private set; } = [NoQuest];

    /// <summary>The events that can be placed again.</summary>
    public IReadOnlyList<string> EventChoices { get; private set; } = [];

    /// <summary>The first quest of a board; 0 means none.</summary>
    public int QuestIndex
    {
        get => _objectQuestIds.IndexOf(_objectForm.Quest) + 1;
        set => SetForm(_objectForm with { Quest = QuestAt(value) });
    }

    /// <summary>The second quest of a board; 0 means none.</summary>
    public int SecondQuestIndex
    {
        get => _objectQuestIds.IndexOf(_objectForm.SecondQuest) + 1;
        set => SetForm(_objectForm with { SecondQuest = QuestAt(value) });
    }

    /// <summary>The third quest of a board; 0 means none.</summary>
    public int ThirdQuestIndex
    {
        get => _objectQuestIds.IndexOf(_objectForm.ThirdQuest) + 1;
        set => SetForm(_objectForm with { ThirdQuest = QuestAt(value) });
    }

    /// <summary>The event to place another copy of.</summary>
    public int EventIndex
    {
        get => _objectEventIds.IndexOf(_objectForm.Event);
        set =>
            SetForm(
                _objectForm with
                {
                    Event = (uint)value < (uint)_objectEventIds.Length ? _objectEventIds[value] : default,
                }
            );
    }

    /// <summary>Asks the editor to show the commands of the event on the selected tile.</summary>
    public event Action<ContentId<EventDefinition>>? EditEventRequested;

    /// <summary>Opens the event of the object on the selected tile in the event editor.</summary>
    public RelayCommand EditSelectedCommand => field ??= new RelayCommand(EditSelectedObject, () => HasSelection);

    /// <summary>Whether the selected kind uses a destination map and tile.</summary>
    public bool ShowsTarget => ReadyObjects.UsesTarget(_objectForm.Kind);

    /// <summary>Whether the selected kind uses a shared switch name.</summary>
    public bool ShowsSwitch => ReadyObjects.UsesSwitch(_objectForm.Kind);

    /// <summary>Whether the selected kind uses a line of text.</summary>
    public bool ShowsText => ReadyObjects.UsesText(_objectForm.Kind);

    /// <summary>The placeholder shown in the text box for the selected kind.</summary>
    public string TextPlaceholder => ReadyObjects.TextPlaceholder(_objectForm.Kind);

    /// <summary>Whether the selected kind uses a picture before use.</summary>
    public bool ShowsPicture => ReadyObjects.UsesPicture(_objectForm.Kind);

    /// <summary>Whether the selected kind uses a second picture after use.</summary>
    public bool ShowsPictureAfter => ReadyObjects.UsesPictureAfter(_objectForm.Kind);

    /// <summary>The kind the tool places.</summary>
    public int KindIndex
    {
        get => (int)_objectForm.Kind;
        set
        {
            var kind = (ReadyObjectKind)Math.Clamp(value, 0, Kinds.Count - 1);
            if (kind != _objectForm.Kind)
            {
                var next = _objectForm with { Kind = kind };
                if (ReadyObjects.UsesTarget(kind) && next.TargetMap.IsEmpty && _draft.MapIds.Length > 0)
                {
                    next = next with
                    {
                        TargetMap = !_draft.SelectedMapId.IsEmpty ? _draft.SelectedMapId : _draft.MapIds[0],
                        TargetPosition = new TilePosition(1, 1),
                    };
                }

                SetForm(WithLooks(next));
            }
        }
    }

    /// <summary>The chosen item.</summary>
    public int ItemIndex
    {
        get => _objectItemIds.IndexOf(_objectForm.Item);
        set
        {
            var previousItem = _objectForm.Item;
            var item = (uint)value < (uint)_objectItemIds.Length ? _objectItemIds[value] : default;
            var next = _objectForm with { Item = item };
            if (next.Kind == ReadyObjectKind.Pickup && (next.Picture.IsEmpty || next.Picture == ItemIcon(previousItem)))
            {
                next = next with { Picture = ItemIcon(item) };
            }

            SetForm(next);
        }
    }

    /// <summary>The optional key item for locking a chest; 0 means no key.</summary>
    public int KeyIndex
    {
        get => _objectForm.Key.IsEmpty ? 0 : _objectItemIds.IndexOf(_objectForm.Key) + 1;
        set =>
            SetForm(
                _objectForm with
                {
                    Key = value > 0 && value <= _objectItemIds.Length ? _objectItemIds[value - 1] : default,
                }
            );
    }

    /// <summary>Items given, or damage done.</summary>
    public int Amount
    {
        get => _objectForm.Amount;
        set => SetForm(_objectForm with { Amount = value });
    }

    /// <summary>Seconds before a pickup reappears.</summary>
    public int Seconds
    {
        get => _objectForm.Seconds;
        set => SetForm(_objectForm with { Seconds = value });
    }

    /// <summary>The destination map of a teleporter.</summary>
    public MapId TargetMapId
    {
        get => _objectForm.TargetMap;
        set => SetForm(_objectForm with { TargetMap = value });
    }

    /// <summary>The destination map index in the map pickers.</summary>
    public int TargetMapIndex
    {
        get => _objectForm.TargetMap.IsEmpty ? -1 : _draft.IndexOfMap(_objectForm.TargetMap);
        set
        {
            if ((uint)value < (uint)_draft.MapIds.Length)
            {
                TargetMapId = _draft.MapIds[value];
            }
        }
    }

    /// <summary>The destination tile X of a teleporter.</summary>
    public int TargetX
    {
        get => _objectForm.TargetPosition.X;
        set => SetForm(_objectForm with { TargetPosition = new TilePosition(value, _objectForm.TargetPosition.Y) });
    }

    /// <summary>The destination tile Y of a teleporter.</summary>
    public int TargetY
    {
        get => _objectForm.TargetPosition.Y;
        set => SetForm(_objectForm with { TargetPosition = new TilePosition(_objectForm.TargetPosition.X, value) });
    }

    /// <summary>The line the object says.</summary>
    public string Text
    {
        get => _objectForm.Text;
        set => SetForm(_objectForm with { Text = value ?? string.Empty });
    }

    /// <summary>The switch a lever and its gate share.</summary>
    public string Switch
    {
        get => _objectForm.Switch;
        set => SetForm(_objectForm with { Switch = value ?? string.Empty });
    }

    /// <summary>The picture before use.</summary>
    public int PictureIndex
    {
        get => _objectPictureIds.IndexOf(_objectForm.Picture) + 1;
        set => SetForm(_objectForm with { Picture = PictureAt(value) });
    }

    /// <summary>The picture after use.</summary>
    public int PictureAfterIndex
    {
        get => _objectPictureIds.IndexOf(_objectForm.PictureAfter) + 1;
        set => SetForm(_objectForm with { PictureAfter = PictureAt(value) });
    }

    /// <summary>Whether an object stands on the selected tile.</summary>
    public bool HasSelection =>
        _inspector.HasSelection
        && _draft.Map is { } map
        && (
            map.Definition.Events.Any(placed => ReadyObjects.Covers(placed, _inspector.SelectedTile))
            || (
                _draft.Session?.TryGetDraftSnapshot(out var content) == true
                && ReadyObjects.GatheringSpotAt(content, map.Definition, _inspector.SelectedTile) is not null
            )
        );

    /// <summary>Removes the object on the selected tile.</summary>
    public RelayCommand RemoveSelectedCommand =>
        field ??= new RelayCommand(() => Remove(_inspector.SelectedTile), () => HasSelection);

    /// <summary>Places the object the form describes.</summary>
    public bool Place(TilePosition tile)
    {
        if (_draft.Map is null || _draft.Session is null || !_draft.Session.TryGetDraftSnapshot(out var content))
        {
            _draft.Report("Open a workspace before editing.");
            return false;
        }

        if (!_draft.Map.Definition.Contains(tile))
        {
            _draft.Report("The tile is outside the map bounds.");
            return false;
        }

        var (edits, problem) = ReadyObjects.Place(content, _draft.Map.Definition, tile, _objectForm);
        if (problem is not null)
        {
            _draft.Report(problem);
            return false;
        }

        return _draft.ApplySequence(edits);
    }

    /// <summary>Removes the object standing on a tile.</summary>
    public bool Remove(TilePosition tile) =>
        _draft.Map is not null
        && _draft.Session is not null
        && _draft.Session.TryGetDraftSnapshot(out var content)
        && _draft.ApplySequence(ReadyObjects.Remove(content, _draft.Map.Definition, tile));

    private void EditSelectedObject()
    {
        if (
            _draft.Map?.Definition.Events.FirstOrDefault(placed =>
                ReadyObjects.Covers(placed, _inspector.SelectedTile)
            ) is
            { } placed
        )
        {
            EditEventRequested?.Invoke(placed.Event);
        }
    }

    private ContentId<QuestDefinition> QuestAt(int index) =>
        index > 0 && index <= _objectQuestIds.Length ? _objectQuestIds[index - 1] : default;

    // A game that names its pictures event-<kind>.png gets them without choosing.
    private ReadyObject WithLooks(ReadyObject form)
    {
        AssetId Find(params string[] names)
        {
            foreach (var name in names)
            {
                var index = _pictureNames.FindIndex(file =>
                    Path.GetFileNameWithoutExtension(file).Equals(name, StringComparison.OrdinalIgnoreCase)
                );
                if (index >= 0)
                {
                    return _objectPictureIds[index];
                }
            }

            return AssetId.Empty;
        }

        if (form.Kind == ReadyObjectKind.Pickup)
        {
            var found = Find("event-pickup");
            return form with { Picture = !found.IsEmpty ? found : ItemIcon(form.Item), PictureAfter = AssetId.Empty };
        }

        string[] before = form.Kind switch
        {
            ReadyObjectKind.DailyChest => ["event-dailychest", "event-daily-chest", "event-chest"],
            ReadyObjectKind.SharedChest => ["event-sharedchest", "event-shared-chest", "event-chest"],
            ReadyObjectKind.LockedDoor => _pictureNames.Any(static file =>
                file.StartsWith("event-door", StringComparison.OrdinalIgnoreCase)
            )
                ? ["event-door", "event-door-off"]
                : ["event-gate", "event-gate-off"],
            ReadyObjectKind.MonsterGate => ["event-monstergate", "event-monster-gate", "event-gate", "event-gate-off"],
            ReadyObjectKind.PressurePlate =>
            [
                "event-pressureplate",
                "event-pressure-plate",
                "event-plate",
                "event-lever-off",
            ],
            ReadyObjectKind.HiddenPassage => ["event-hiddenpassage", "event-hidden-passage", "event-fence"],
            ReadyObjectKind.Ladder => ["event-ladder", "event-stairs"],
            ReadyObjectKind.Rest => ["event-rest", "event-bed", "event-fire"],
            ReadyObjectKind.RespawnShrine => ["event-shrine", "event-respawnshrine", "event-respawn-shrine"],
            _ =>
            [
                $"event-{form.Kind.ToString().ToLowerInvariant()}",
                $"event-{form.Kind.ToString().ToLowerInvariant()}-off",
            ],
        };
        string[] after = form.Kind switch
        {
            ReadyObjectKind.DailyChest => ["event-dailychest-open", "event-daily-chest-open", "event-chest-open"],
            ReadyObjectKind.SharedChest => ["event-sharedchest-open", "event-shared-chest-open", "event-chest-open"],
            ReadyObjectKind.LockedDoor => _pictureNames.Any(static file =>
                file.StartsWith("event-door", StringComparison.OrdinalIgnoreCase)
            )
                ? ["event-door-open", "event-door-on"]
                : ["event-gate-open", "event-gate-on"],
            ReadyObjectKind.MonsterGate =>
            [
                "event-monstergate-open",
                "event-monster-gate-open",
                "event-gate-open",
                "event-gate-on",
            ],
            ReadyObjectKind.PressurePlate =>
            [
                "event-pressureplate-on",
                "event-pressure-plate-on",
                "event-plate-on",
                "event-lever-on",
            ],
            ReadyObjectKind.HiddenPassage => ["event-hiddenpassage-open", "event-hidden-passage-open"],
            _ =>
            [
                $"event-{form.Kind.ToString().ToLowerInvariant()}-open",
                $"event-{form.Kind.ToString().ToLowerInvariant()}-on",
            ],
        };

        return form with
        {
            Picture = ReadyObjects.UsesPicture(form.Kind) ? Find(before) : AssetId.Empty,
            PictureAfter = ReadyObjects.UsesPictureAfter(form.Kind) ? Find(after) : AssetId.Empty,
        };
    }

    private AssetId ItemIcon(ContentId<ItemDefinition> id) =>
        !id.IsEmpty && _draft.Definitions.Items.TryGet(id, out var item) && _objectPictureIds.Contains(item.Icon)
            ? item.Icon
            : AssetId.Empty;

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

    internal void RefreshChoices()
    {
        var items = _draft
            .Definitions.Items.Items.Select(item => (item.Id, Name: GameText.Read(_draft.Localization, item.Name)))
            .OrderBy(static item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        var pictures = _draft
            .Assets.Items.Where(static asset => asset.Kind == AssetKind.Texture)
            .Select(asset => (asset.Id, Name: _draft.AssetName?.Invoke(asset.Id) ?? asset.Id.Value.ToString("D")))
            .OrderBy(static asset => asset.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        var quests = _draft
            .Definitions.Quests.Items.Select(quest => (quest.Id, Name: GameText.Read(_draft.Localization, quest.Name)))
            .OrderBy(static quest => quest.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        var events = _draft
            .Definitions.Events.Items.Select(one => (one.Id, Name: GameText.Read(_draft.Localization, one.Name)))
            .OrderBy(static one => one.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        _objectQuestIds = [.. quests.Select(static quest => quest.Id)];
        _objectEventIds = [.. events.Select(static one => one.Id)];
        List<string> questNames = [NoQuest, .. quests.Select(static quest => quest.Name)];
        if (!questNames.SequenceEqual(QuestChoices))
        {
            QuestChoices = questNames;
            OnPropertyChanged(nameof(QuestChoices));
            OnPropertyChanged(nameof(QuestIndex));
            OnPropertyChanged(nameof(SecondQuestIndex));
            OnPropertyChanged(nameof(ThirdQuestIndex));
        }

        var eventNames = events.Select(static one => one.Name).ToList();
        if (!eventNames.SequenceEqual(EventChoices))
        {
            EventChoices = eventNames;
            OnPropertyChanged(nameof(EventChoices));
            OnPropertyChanged(nameof(EventIndex));
        }

        _objectItemIds = [.. items.Select(static item => item.Id)];
        _objectPictureIds = [.. pictures.Select(static asset => asset.Id)];

        if (_objectForm.TargetMap.IsEmpty && _draft.MapIds.Length > 0)
        {
            _objectForm = _objectForm with
            {
                TargetMap = !_draft.SelectedMapId.IsEmpty ? _draft.SelectedMapId : _draft.MapIds[0],
                TargetPosition = new TilePosition(1, 1),
            };
        }

        // Replacing an unchanged list would clear what the combo box shows.
        var names = items.Select(static item => item.Name).ToList();
        if (!names.SequenceEqual(ItemChoices))
        {
            ItemChoices = names;
            KeyChoices = [NoKey, .. names];
            OnPropertyChanged(nameof(ItemChoices));
            OnPropertyChanged(nameof(KeyChoices));
            OnPropertyChanged(nameof(ItemIndex));
            OnPropertyChanged(nameof(KeyIndex));
        }

        List<string> shown = [NoPicture, .. pictures.Select(static asset => asset.Name)];
        if (!shown.SequenceEqual(PictureChoices))
        {
            _pictureNames = [.. pictures.Select(static asset => asset.Name)];
            _objectForm = WithLooks(_objectForm);
            PictureChoices = shown;
            OnPropertyChanged(nameof(PictureChoices));
            OnPropertyChanged(nameof(PictureIndex));
            OnPropertyChanged(nameof(PictureAfterIndex));
        }

        OnPropertyChanged(nameof(TargetMapIndex));
    }

    internal void RefreshSelection()
    {
        OnPropertyChanged(nameof(HasSelection));
        RemoveSelectedCommand.RaiseCanExecuteChanged();
        EditSelectedCommand.RaiseCanExecuteChanged();
    }
}
