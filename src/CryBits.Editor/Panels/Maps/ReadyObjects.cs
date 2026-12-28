using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Tools;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The things a game maker can place on a map without writing commands.</summary>
public enum ReadyObjectKind
{
    /// <summary>Gives each player its item once; optionally locked with a key item.</summary>
    Chest = 0,

    /// <summary>Says a line when read.</summary>
    Sign = 1,

    /// <summary>Hurts whoever steps on it.</summary>
    Spikes = 2,

    /// <summary>Blocks the way until the player brings the key item; opens for that player only.</summary>
    LockedDoor = 3,

    /// <summary>Turns a switch on for the whole world.</summary>
    Lever = 4,

    /// <summary>Blocks the way for everyone until its switch is on.</summary>
    Gate = 5,

    /// <summary>Unseen: gives each player its item the first time they arrive at the map.</summary>
    Welcome = 6,

    /// <summary>Gives each player its item once per game day; optionally locked with a key item.</summary>
    DailyChest = 7,

    /// <summary>Gives its item once to the first player in the world who opens it; optionally locked with a key.</summary>
    SharedChest = 8,

    /// <summary>Moves whoever steps on it to a chosen map and tile.</summary>
    Teleporter = 9,

    /// <summary>A bed or campfire that restores health and mana when used.</summary>
    Rest = 10,

    /// <summary>Binds where the player returns after dying.</summary>
    RespawnShrine = 11,

    /// <summary>An item on the ground that disappears when picked up and reappears after a delay.</summary>
    Pickup = 12,

    /// <summary>Holds its switch on for the whole world while someone stands on it.</summary>
    PressurePlate = 13,

    /// <summary>Gives each player its item again a while after they gathered it.</summary>
    GatheringSpot = 14,

    /// <summary>Offers up to three quests to choose from.</summary>
    QuestBoard = 15,

    /// <summary>Another copy of an event the game already has; changing the event changes every copy.</summary>
    MyObject = 16,

    /// <summary>Blocks the way until every monster on the map is defeated.</summary>
    MonsterGate = 17,

    /// <summary>Climbs to a chosen map and tile when the player interacts with it.</summary>
    Ladder = 18,

    /// <summary>Covers a secret walkable tile until a player steps into it.</summary>
    HiddenPassage = 19,
}

/// <summary>What the form of a ready object was filled in with. A kind reads only the fields it needs.</summary>
public sealed record ReadyObject(ReadyObjectKind Kind)
{
    /// <summary>The chest's content, the pickup's item, or the door's key.</summary>
    public ContentId<ItemDefinition> Item { get; init; }

    /// <summary>An optional key item required to open a chest.</summary>
    public ContentId<ItemDefinition> Key { get; init; }

    /// <summary>How many items are given, or how much damage spikes do.</summary>
    public int Amount { get; init; } = 1;

    /// <summary>The quests a board offers; the first is needed.</summary>
    public ContentId<QuestDefinition> Quest { get; init; }

    /// <summary>The second quest of a board.</summary>
    public ContentId<QuestDefinition> SecondQuest { get; init; }

    /// <summary>The third quest of a board.</summary>
    public ContentId<QuestDefinition> ThirdQuest { get; init; }

    /// <summary>The event another copy is placed of.</summary>
    public ContentId<EventDefinition> Event { get; init; }

    /// <summary>How many seconds pass before a pickup reappears or a spot can be gathered again.</summary>
    public int Seconds { get; init; } = 30;

    /// <summary>The destination map of a teleporter or ladder.</summary>
    public MapId TargetMap { get; init; }

    /// <summary>The destination tile of a teleporter or ladder.</summary>
    public TilePosition TargetPosition { get; init; }

    /// <summary>The line said: by a sign, a locked door, a closed gate, a shrine, a bed, or a chest.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>The name a lever and its gate share.</summary>
    public string Switch { get; init; } = string.Empty;

    /// <summary>How it looks before it is used.</summary>
    public AssetId Picture { get; init; }

    /// <summary>How it looks after it is used.</summary>
    public AssetId PictureAfter { get; init; }
}

/// <summary>Turns a ready object into an ordinary event placed on a tile.</summary>
public static partial class ReadyObjects
{
    private static readonly Direction[] RespawnSearchOrder =
    [
        Direction.Down,
        Direction.Left,
        Direction.Right,
        Direction.Up,
    ];

    /// <summary>Whether <paramref name="kind"/> asks for a primary item.</summary>
    public static bool UsesItem(ReadyObjectKind kind) =>
        kind
            is ReadyObjectKind.Chest
                or ReadyObjectKind.DailyChest
                or ReadyObjectKind.SharedChest
                or ReadyObjectKind.Pickup
                or ReadyObjectKind.GatheringSpot
                or ReadyObjectKind.LockedDoor
                or ReadyObjectKind.Welcome;

    /// <summary>The label shown above the item picker for <paramref name="kind"/>.</summary>
    public static string ItemLabel(ReadyObjectKind kind) =>
        kind switch
        {
            ReadyObjectKind.LockedDoor => "Key item",
            ReadyObjectKind.Pickup => "Item picked up",
            ReadyObjectKind.GatheringSpot => "Item gathered",
            ReadyObjectKind.Welcome => "Gift item",
            _ => "Item inside",
        };

    /// <summary>Whether <paramref name="kind"/> offers an optional key item.</summary>
    public static bool UsesKey(ReadyObjectKind kind) =>
        kind is ReadyObjectKind.Chest or ReadyObjectKind.DailyChest or ReadyObjectKind.SharedChest;

    /// <summary>Whether <paramref name="kind"/> asks for an amount.</summary>
    public static bool UsesAmount(ReadyObjectKind kind) =>
        kind
            is ReadyObjectKind.Chest
                or ReadyObjectKind.DailyChest
                or ReadyObjectKind.SharedChest
                or ReadyObjectKind.Pickup
                or ReadyObjectKind.GatheringSpot
                or ReadyObjectKind.Spikes
                or ReadyObjectKind.Welcome;

    /// <summary>The label shown above the amount field for <paramref name="kind"/>.</summary>
    public static string AmountLabel(ReadyObjectKind kind) => kind == ReadyObjectKind.Spikes ? "Damage" : "Amount";

    /// <summary>Whether <paramref name="kind"/> asks for a respawn delay in seconds.</summary>
    public static bool UsesSeconds(ReadyObjectKind kind) =>
        kind is ReadyObjectKind.Pickup or ReadyObjectKind.GatheringSpot;

    /// <summary>The label shown above the seconds field for <paramref name="kind"/>.</summary>
    public static string SecondsLabel(ReadyObjectKind kind) =>
        kind == ReadyObjectKind.GatheringSpot
            ? "Seconds before it can be gathered again"
            : "Seconds before it reappears";

    /// <summary>Whether <paramref name="kind"/> asks for quests.</summary>
    public static bool UsesQuests(ReadyObjectKind kind) => kind == ReadyObjectKind.QuestBoard;

    /// <summary>Whether <paramref name="kind"/> asks for an existing event.</summary>
    public static bool UsesEvent(ReadyObjectKind kind) => kind == ReadyObjectKind.MyObject;

    /// <summary>Whether <paramref name="kind"/> asks for a destination map and tile.</summary>
    public static bool UsesTarget(ReadyObjectKind kind) => kind is ReadyObjectKind.Teleporter or ReadyObjectKind.Ladder;

    /// <summary>Whether <paramref name="kind"/> asks for a shared switch name.</summary>
    public static bool UsesSwitch(ReadyObjectKind kind) =>
        kind is ReadyObjectKind.Lever or ReadyObjectKind.Gate or ReadyObjectKind.PressurePlate;

    /// <summary>Whether <paramref name="kind"/> asks for a line of text.</summary>
    public static bool UsesText(ReadyObjectKind kind) =>
        kind
            is not (
                ReadyObjectKind.Spikes
                or ReadyObjectKind.Teleporter
                or ReadyObjectKind.PressurePlate
                or ReadyObjectKind.MyObject
            );

    /// <summary>The placeholder shown in the text box for <paramref name="kind"/>.</summary>
    public static string TextPlaceholder(ReadyObjectKind kind) =>
        kind switch
        {
            ReadyObjectKind.Chest or ReadyObjectKind.DailyChest or ReadyObjectKind.SharedChest =>
                "What it says when opened (optional)",
            ReadyObjectKind.Sign => "What is written on it",
            ReadyObjectKind.LockedDoor => "What it says while locked (optional)",
            ReadyObjectKind.Lever => "What it says once pulled (optional)",
            ReadyObjectKind.Gate => "What it says while closed (optional)",
            ReadyObjectKind.MonsterGate => "What it says while monsters remain (optional)",
            ReadyObjectKind.Welcome => "Welcome message (optional)",
            ReadyObjectKind.Rest => "What it says when resting (optional)",
            ReadyObjectKind.RespawnShrine => "What it says when touched (optional)",
            ReadyObjectKind.Pickup => "Notice when picked up (optional)",
            ReadyObjectKind.GatheringSpot => "Its name, shown while gathering (optional)",
            ReadyObjectKind.QuestBoard => "What the board says (optional)",
            ReadyObjectKind.Ladder => "Notice when climbed (optional)",
            ReadyObjectKind.HiddenPassage => "Notice when discovered (optional)",
            _ => "What it says (optional)",
        };

    /// <summary>Whether <paramref name="kind"/> shows a picture before use.</summary>
    public static bool UsesPicture(ReadyObjectKind kind) =>
        kind is not (ReadyObjectKind.Welcome or ReadyObjectKind.MyObject);

    /// <summary>Whether <paramref name="kind"/> shows a second picture after use.</summary>
    public static bool UsesPictureAfter(ReadyObjectKind kind) =>
        kind
            is ReadyObjectKind.Chest
                or ReadyObjectKind.DailyChest
                or ReadyObjectKind.SharedChest
                or ReadyObjectKind.LockedDoor
                or ReadyObjectKind.Lever
                or ReadyObjectKind.Gate
                or ReadyObjectKind.MonsterGate
                or ReadyObjectKind.PressurePlate
                or ReadyObjectKind.GatheringSpot
                or ReadyObjectKind.HiddenPassage;

    /// <summary>The name a kind shows in the editor.</summary>
    public static string Title(ReadyObjectKind kind) =>
        kind switch
        {
            ReadyObjectKind.LockedDoor => "Locked door",
            ReadyObjectKind.Welcome => "Welcome gift",
            ReadyObjectKind.DailyChest => "Daily chest",
            ReadyObjectKind.SharedChest => "Shared chest",
            ReadyObjectKind.Rest => "Bed or fire",
            ReadyObjectKind.RespawnShrine => "Respawn shrine",
            ReadyObjectKind.PressurePlate => "Pressure plate",
            ReadyObjectKind.GatheringSpot => "Gathering spot",
            ReadyObjectKind.QuestBoard => "Quest board",
            ReadyObjectKind.MyObject => "My object",
            ReadyObjectKind.MonsterGate => "Monster gate",
            ReadyObjectKind.HiddenPassage => "Hidden passage",
            _ => kind.ToString(),
        };

    /// <summary>Whether <paramref name="placement"/> covers <paramref name="tile"/>.</summary>
    public static bool Covers(EventPlacement placement, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(placement);
        return tile.X >= placement.Position.X
            && tile.X < placement.Position.X + placement.Width
            && tile.Y >= placement.Position.Y
            && tile.Y < placement.Position.Y + placement.Height;
    }

    /// <summary>
    /// The edits that create the event, its lines and its place, to be applied as one step. A problem
    /// with the form is returned instead, and then there are no edits.
    /// </summary>
    public static (ImmutableArray<WorkspaceEdit> Edits, string? Problem) Place(
        ContentSnapshot content,
        MapDefinition map,
        TilePosition tile,
        ReadyObject form
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(form);

        if (map.Events.Any(placed => Covers(placed, tile)) || map.Npcs.Any(placed => placed.Position == tile))
        {
            return ([], "An object already stands on that tile.");
        }

        if (map.Events.Length >= EventPlacement.MaxPerMap)
        {
            return ([], FormattableString.Invariant($"A map holds at most {EventPlacement.MaxPerMap} objects."));
        }

        if (UsesEvent(form.Kind))
        {
            return PlaceExistingObject(content, map, tile, form);
        }

        if (UsesQuests(form.Kind) && !content.Definitions.Quests.TryGet(form.Quest, out _))
        {
            return ([], "Choose the first quest of the board.");
        }

        if (UsesItem(form.Kind) && !content.Definitions.Items.TryGet(form.Item, out _))
        {
            return ([], form.Kind == ReadyObjectKind.LockedDoor ? "Choose the key item." : "Choose what is given.");
        }

        if (UsesKey(form.Kind) && !form.Key.IsEmpty && !content.Definitions.Items.TryGet(form.Key, out _))
        {
            return ([], "Choose a valid key item, or leave it unlocked.");
        }

        if (UsesAmount(form.Kind) && form.Amount < 1)
        {
            return ([], "The amount must be 1 or more.");
        }

        if (UsesSeconds(form.Kind) && form.Seconds is < 1 or > 86_400)
        {
            return ([], "The delay must be between 1 and 86400 seconds.");
        }

        if (form.Kind == ReadyObjectKind.RespawnShrine && !map.Copy.IsShared)
        {
            return ([], "A respawn shrine cannot stand on a private or party-copy map.");
        }

        if (
            form.Kind == ReadyObjectKind.HiddenPassage
            && content.Maps.TryGet(map.Id, out var passageMap)
            && IsChunkTileBlocked(passageMap, tile)
        )
        {
            return ([], "Clear the blocked collision on that tile so players can walk through the hidden passage.");
        }

        if (UsesTarget(form.Kind))
        {
            if (
                !content.Maps.TryGet(form.TargetMap, out var targetMap)
                || !targetMap.Definition.Contains(form.TargetPosition)
            )
            {
                return ([], "Choose a destination tile inside the target map.");
            }

            if (IsTileBlocked(content, targetMap.Definition, targetMap, form.TargetPosition))
            {
                return ([], "Choose a destination tile nothing blocks.");
            }

            if (form.TargetMap == map.Id && form.TargetPosition == tile)
            {
                return ([], "Choose a destination tile different from where the object stands.");
            }
        }

        if (form.Kind == ReadyObjectKind.GatheringSpot && form.Picture.IsEmpty)
        {
            return ([], "Choose how the spot looks.");
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        var reservedKeys = new HashSet<LocalizationKey>();

        LocalizationKey Line(string typed, string fallback, string suffix) =>
            AllocateLine(content.Localization, edits, reservedKeys, typed, fallback, suffix);

        if (form.Kind == ReadyObjectKind.GatheringSpot)
        {
            if (!content.Maps.TryGet(map.Id, out var spotMap))
            {
                return ([], "Open a map first.");
            }

            AddGatheringSpot(spotMap, tile, form, Line(form.Text, Title(form.Kind), "name"), edits);
            return (edits.ToImmutable(), null);
        }

        var name = Line(string.Empty, Title(form.Kind), "name");
        var pages = BuildPages(content, map, tile, form, Line);
        var definition = new EventDefinition
        {
            Id = new ContentId<EventDefinition>(Guid.NewGuid()),
            Name = name,
            Pages = pages,
        };
        edits.Add(new AddDefinitionEdit<EventDefinition>(definition));
        edits.Add(new SetEventPlacementEdit(map.Id, new EventPlacement(Guid.NewGuid(), definition.Id, tile)));
        return (edits.ToImmutable(), null);
    }

    private static (ImmutableArray<WorkspaceEdit> Edits, string? Problem) PlaceExistingObject(
        ContentSnapshot content,
        MapDefinition map,
        TilePosition tile,
        ReadyObject form
    ) =>
        content.Definitions.Events.TryGet(form.Event, out _)
            ? ([new SetEventPlacementEdit(map.Id, new EventPlacement(Guid.NewGuid(), form.Event, tile))], null)
            : ([], "Choose which of your events to place.");

    /// <summary>
    /// The edits that take an object off the map, and its event and text keys when nothing else uses them.
    /// </summary>
    public static ImmutableArray<WorkspaceEdit> Remove(ContentSnapshot content, MapDefinition map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(map);

        if (map.Events.FirstOrDefault(placed => Covers(placed, tile)) is not { } placement)
        {
            return RemoveGatheringSpot(content, map, tile);
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        edits.Add(new RemoveEventPlacementEdit(map.Id, placement.Key));
        // An event another map, command or object still names, or one the maker renamed, stays.
        if (
            IsEventUsedElsewhere(content, map, placement)
            || !content.Definitions.Events.TryGet(placement.Event, out var definition)
            || !StillUnnamed(content, definition)
        )
        {
            return edits.ToImmutable();
        }

        edits.Add(new RemoveDefinitionEdit<EventDefinition>(placement.Event));
        RemoveUnusedLocalizationKeys(content, placement.Event, definition, edits);
        return edits.ToImmutable();
    }

    /// <summary>The gathering spot standing on a tile, as the NPC that is one.</summary>
    public static NpcDefinition? GatheringSpotAt(ContentSnapshot content, MapDefinition map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(map);
        return
            map.Npcs.FirstOrDefault(placed => placed.Position == tile) is { } placement
            && content.Definitions.Npcs.TryGet(placement.Npc, out var npc)
            && npc.Gathering is not null
            ? npc
            : null;
    }

    // A spot is an NPC that cannot be harmed, what is gathered from it, and its place on the map.
    private static void AddGatheringSpot(
        MapContent mapContent,
        TilePosition tile,
        ReadyObject form,
        LocalizationKey name,
        ImmutableArray<WorkspaceEdit>.Builder edits
    )
    {
        var spot = new GatheringDefinition
        {
            Id = new ContentId<GatheringDefinition>(Guid.NewGuid()),
            Name = name,
            Results = [new RecipeItem { Item = form.Item, Amount = form.Amount }],
            BackSeconds = form.Seconds,
            EmptyPicture = form.PictureAfter,
        };
        var npc = new NpcDefinition
        {
            Id = new ContentId<NpcDefinition>(Guid.NewGuid()),
            Name = name,
            Sprite = form.Picture,
            Behavior = NpcBehavior.Idle,
            Unattackable = true,
            Stats = new StatBlock(1, 1, 1, 1, 1),
            Vitals = new Vitals(1, 0, 1, 0),
            AggroRangeTiles = 0,
            MovementSpeed = 1,
            ExperienceReward = 0,
            RespawnSeconds = 0,
            Gathering = spot.Id,
        };
        edits.Add(new AddDefinitionEdit<GatheringDefinition>(spot));
        edits.Add(new AddDefinitionEdit<NpcDefinition>(npc));
        edits.AddRange(MapEditFactory.AddNpc(mapContent, new NpcPlacement(npc.Id, tile)));
    }

    // Takes the spot off the map. What the tool made for it goes too, unless something else uses it.
    private static ImmutableArray<WorkspaceEdit> RemoveGatheringSpot(
        ContentSnapshot content,
        MapDefinition map,
        TilePosition tile
    )
    {
        if (
            GatheringSpotAt(content, map, tile) is not { } npc
            || !content.Definitions.GatheringSpots.TryGet(npc.Gathering!.Value, out var spot)
        )
        {
            return [];
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        if (!content.Maps.TryGet(map.Id, out var mapContent))
        {
            return [];
        }

        edits.AddRange(MapEditFactory.RemoveNpc(mapContent, map.Npcs.First(placed => placed.Position == tile)));
        var others = content
            .Maps.Items.SelectMany(static other => other.Definition.Npcs)
            .Count(placed => placed.Includes(npc.Id));
        var shared = content.Definitions.Npcs.Items.Any(other =>
            other.Id != npc.Id && other.Gathering == npc.Gathering
        );
        // The tool gives both one name; a maker who changed either keeps them.
        if (
            others > 1
            || shared
            || npc.Name != spot.Name
            || !npc.Name.Value.StartsWith("event.", StringComparison.Ordinal)
        )
        {
            return edits.ToImmutable();
        }

        edits.Add(new RemoveDefinitionEdit<NpcDefinition>(npc.Id));
        edits.Add(new RemoveDefinitionEdit<GatheringDefinition>(spot.Id));
        foreach (var locale in content.Localization.SortedLocales)
        {
            if (content.Localization.Locales[locale].Entries.ContainsKey(npc.Name))
            {
                edits.Add(new SetLocalizationEdit(locale, npc.Name, null));
            }
        }

        return edits.ToImmutable();
    }

    internal static LocalizationKey AllocateLine(
        LocalizationSet localization,
        ImmutableArray<WorkspaceEdit>.Builder edits,
        HashSet<LocalizationKey> reservedKeys,
        string typed,
        string fallback,
        string suffix
    )
    {
        var value = string.IsNullOrWhiteSpace(typed) ? fallback : typed;
        var (key, edit) = GameText.Write(localization, default, value, "event", suffix);
        if (!key.IsEmpty && !reservedKeys.Add(key))
        {
            var stem = key.Value[..^(suffix.Length + 1)];
            for (var number = 2; ; number++)
            {
                var candidate = new LocalizationKey(FormattableString.Invariant($"{stem}-{number}.{suffix}"));
                if (!ExistsInLocalization(localization, candidate) && reservedKeys.Add(candidate))
                {
                    key = candidate;
                    edit = new SetLocalizationEdit(localization.FallbackLocale, key, value.Trim());
                    break;
                }
            }
        }

        if (edit is not null)
        {
            edits.Add(edit);
        }

        return key;
    }

    internal static void RemoveUnusedLocalizationKeys(
        ContentSnapshot content,
        ContentId<EventDefinition> removedEvent,
        EventDefinition definition,
        ImmutableArray<WorkspaceEdit>.Builder edits
    )
    {
        foreach (var key in CollectLocalizationKeys(definition))
        {
            if (IsKeyUsedElsewhere(content, removedEvent, key))
            {
                continue;
            }

            foreach (var locale in content.Localization.SortedLocales)
            {
                if (content.Localization.Locales[locale].Entries.ContainsKey(key))
                {
                    edits.Add(new SetLocalizationEdit(locale, key, null));
                }
            }
        }
    }

    private static bool StillUnnamed(ContentSnapshot content, EventDefinition definition)
    {
        var name = GameText.Read(content.Localization, definition.Name);
        return Enum.GetValues<ReadyObjectKind>()
            .Any(kind => string.Equals(name, Title(kind), StringComparison.Ordinal));
    }

    private static bool IsChunkTileBlocked(MapContent mapContent, TilePosition tile)
    {
        var local = TileGeometry.LocalIndex(tile);
        return mapContent.TryGetChunk(TileGeometry.ChunkOf(tile), out var chunk)
            && chunk.Collision.IsBlocked(TileGeometry.LocalX(local), TileGeometry.LocalY(local));
    }

    private static bool IsTileBlocked(
        ContentSnapshot content,
        MapDefinition map,
        MapContent? mapContent,
        TilePosition tile
    )
    {
        if (mapContent is not null && IsChunkTileBlocked(mapContent, tile))
        {
            return true;
        }

        foreach (var placed in map.Events)
        {
            if (
                Covers(placed, tile)
                && content.Definitions.Events.TryGet(placed.Event, out var definition)
                && definition.Pages.Any(static page => page.Blocks)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool ExistsInLocalization(LocalizationSet text, LocalizationKey key) =>
        text.Locales.Values.Any(locale => locale.Entries.ContainsKey(key));

    internal static IReadOnlyCollection<LocalizationKey> CollectLocalizationKeys(EventDefinition definition)
    {
        var keys = new HashSet<LocalizationKey>();
        void Add(LocalizationKey key)
        {
            if (!key.IsEmpty)
            {
                keys.Add(key);
            }
        }

        void Walk(ImmutableArray<EventCommand> commands)
        {
            foreach (var command in commands.IsDefault ? [] : commands)
            {
                switch (command)
                {
                    case SayCommand say:
                        Add(say.Text);
                        break;
                    case NoticeCommand notice:
                        Add(notice.Text);
                        break;
                    case TitleCommand title:
                        Add(title.Title);
                        break;
                    case ChoicesCommand question:
                        Add(question.Text);
                        foreach (var choice in question.Choices)
                        {
                            Add(choice.Text);
                            Walk(choice.Commands);
                        }

                        break;
                    case IfCommand branch:
                        Walk(branch.Then);
                        Walk(branch.Else);
                        break;
                    case RepeatCommand loop:
                        Walk(loop.Commands);
                        break;
                }
            }
        }

        Add(definition.Name);
        foreach (var page in definition.Pages)
        {
            Add(page.Help);
            Walk(page.Commands);
        }

        return keys;
    }

    internal static bool IsEventUsedElsewhere(
        ContentSnapshot content,
        MapDefinition map,
        EventPlacement removedPlacement
    )
    {
        var updatedMaps = content.Maps.Items.Select(existing =>
            existing.Definition.Id == map.Id
                ? new MapContent(
                    existing.Definition with
                    {
                        Events = [.. existing.Definition.Events.Where(other => other.Key != removedPlacement.Key)],
                    },
                    existing.Chunks
                )
                : existing
        );
        var withoutPlacement = new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            new MapCatalog(updatedMaps),
            content.Assets,
            content.Rules,
            content.Localization
        );
        var selfId = removedPlacement.Event.Value.ToString("D");
        return ContentProject
            .UsesOfDefinition(withoutPlacement, removedPlacement.Event)
            .Any(usage =>
                !(usage.Kind == "event" && string.Equals(usage.Id, selfId, StringComparison.OrdinalIgnoreCase))
            );
    }

    private static bool IsKeyUsedElsewhere(
        ContentSnapshot content,
        ContentId<EventDefinition> removedEvent,
        LocalizationKey key
    )
    {
        var withoutRemoved = content.WithDefinitions(
            content.Definitions with
            {
                Events = new DefinitionCatalog<EventDefinition>(
                    content.Definitions.Events.Items.Where(other => other.Id != removedEvent)
                ),
            }
        );
        return ContentProject.UsesOfLocalizationKey(withoutRemoved, key).Count > 0;
    }
}
