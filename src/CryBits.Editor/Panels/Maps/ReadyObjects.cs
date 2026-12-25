using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Assets;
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

    /// <summary>The destination map of a teleporter.</summary>
    public MapId TargetMap { get; init; }

    /// <summary>The destination tile of a teleporter.</summary>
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
public static class ReadyObjects
{
    private static readonly Direction[] RespawnSearchOrder =
        [Direction.Down, Direction.Left, Direction.Right, Direction.Up];

    /// <summary>Whether <paramref name="kind"/> asks for a primary item.</summary>
    public static bool UsesItem(ReadyObjectKind kind) =>
        kind is ReadyObjectKind.Chest or ReadyObjectKind.DailyChest or ReadyObjectKind.SharedChest
            or ReadyObjectKind.Pickup or ReadyObjectKind.GatheringSpot or ReadyObjectKind.LockedDoor
            or ReadyObjectKind.Welcome;

    /// <summary>The label shown above the item picker for <paramref name="kind"/>.</summary>
    public static string ItemLabel(ReadyObjectKind kind) => kind switch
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
        kind is ReadyObjectKind.Chest or ReadyObjectKind.DailyChest or ReadyObjectKind.SharedChest
            or ReadyObjectKind.Pickup or ReadyObjectKind.GatheringSpot or ReadyObjectKind.Spikes
            or ReadyObjectKind.Welcome;

    /// <summary>The label shown above the amount field for <paramref name="kind"/>.</summary>
    public static string AmountLabel(ReadyObjectKind kind) =>
        kind == ReadyObjectKind.Spikes ? "Damage" : "Amount";

    /// <summary>Whether <paramref name="kind"/> asks for a respawn delay in seconds.</summary>
    public static bool UsesSeconds(ReadyObjectKind kind) =>
        kind is ReadyObjectKind.Pickup or ReadyObjectKind.GatheringSpot;

    /// <summary>The label shown above the seconds field for <paramref name="kind"/>.</summary>
    public static string SecondsLabel(ReadyObjectKind kind) =>
        kind == ReadyObjectKind.GatheringSpot ? "Seconds before it can be gathered again" : "Seconds before it reappears";

    /// <summary>Whether <paramref name="kind"/> asks for quests.</summary>
    public static bool UsesQuests(ReadyObjectKind kind) => kind == ReadyObjectKind.QuestBoard;

    /// <summary>Whether <paramref name="kind"/> asks for an existing event.</summary>
    public static bool UsesEvent(ReadyObjectKind kind) => kind == ReadyObjectKind.MyObject;

    /// <summary>Whether <paramref name="kind"/> asks for a destination map and tile.</summary>
    public static bool UsesTarget(ReadyObjectKind kind) => kind == ReadyObjectKind.Teleporter;

    /// <summary>Whether <paramref name="kind"/> asks for a shared switch name.</summary>
    public static bool UsesSwitch(ReadyObjectKind kind) =>
        kind is ReadyObjectKind.Lever or ReadyObjectKind.Gate or ReadyObjectKind.PressurePlate;

    /// <summary>Whether <paramref name="kind"/> asks for a line of text.</summary>
    public static bool UsesText(ReadyObjectKind kind) =>
        kind is not (ReadyObjectKind.Spikes or ReadyObjectKind.Teleporter or ReadyObjectKind.PressurePlate
            or ReadyObjectKind.MyObject);

    /// <summary>The placeholder shown in the text box for <paramref name="kind"/>.</summary>
    public static string TextPlaceholder(ReadyObjectKind kind) => kind switch
    {
        ReadyObjectKind.Chest or ReadyObjectKind.DailyChest or ReadyObjectKind.SharedChest =>
            "What it says when opened (optional)",
        ReadyObjectKind.Sign => "What is written on it",
        ReadyObjectKind.LockedDoor => "What it says while locked (optional)",
        ReadyObjectKind.Lever => "What it says once pulled (optional)",
        ReadyObjectKind.Gate => "What it says while closed (optional)",
        ReadyObjectKind.Welcome => "Welcome message (optional)",
        ReadyObjectKind.Rest => "What it says when resting (optional)",
        ReadyObjectKind.RespawnShrine => "What it says when touched (optional)",
        ReadyObjectKind.Pickup => "Notice when picked up (optional)",
        ReadyObjectKind.GatheringSpot => "What it says when gathered (optional)",
        ReadyObjectKind.QuestBoard => "What the board says (optional)",
        _ => "What it says (optional)",
    };

    /// <summary>Whether <paramref name="kind"/> shows a picture before use.</summary>
    public static bool UsesPicture(ReadyObjectKind kind) =>
        kind is not (ReadyObjectKind.Welcome or ReadyObjectKind.MyObject);

    /// <summary>Whether <paramref name="kind"/> shows a second picture after use.</summary>
    public static bool UsesPictureAfter(ReadyObjectKind kind) =>
        kind is ReadyObjectKind.Chest or ReadyObjectKind.DailyChest or ReadyObjectKind.SharedChest
            or ReadyObjectKind.LockedDoor or ReadyObjectKind.Lever or ReadyObjectKind.Gate
            or ReadyObjectKind.PressurePlate or ReadyObjectKind.GatheringSpot;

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
        ReadyObject form)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(form);

        if (map.Events.Any(placed => Covers(placed, tile)))
        {
            return ([], "An object already stands on that tile.");
        }

        if (map.Events.Length >= EventPlacement.MaxPerMap)
        {
            return ([], FormattableString.Invariant($"A map holds at most {EventPlacement.MaxPerMap} objects."));
        }

        if (UsesEvent(form.Kind))
        {
            return content.Definitions.Events.TryGet(form.Event, out _)
                ? ([new SetEventPlacementEdit(map.Id, new EventPlacement(Guid.NewGuid(), form.Event, tile))], null)
                : ([], "Choose which of your events to place.");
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

        if (UsesTarget(form.Kind))
        {
            if (!content.Maps.TryGet(form.TargetMap, out var targetMap)
                || !targetMap.Definition.Contains(form.TargetPosition))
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

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        var reservedKeys = new HashSet<LocalizationKey>();

        LocalizationKey Line(string typed, string fallback, string suffix)
        {
            var value = string.IsNullOrWhiteSpace(typed) ? fallback : typed;
            var (key, edit) = GameText.Write(content.Localization, default, value, "event", suffix);
            if (!key.IsEmpty && !reservedKeys.Add(key))
            {
                var stem = key.Value[..^(suffix.Length + 1)];
                for (var number = 2; ; number++)
                {
                    var candidate = new LocalizationKey(FormattableString.Invariant($"{stem}-{number}.{suffix}"));
                    if (!ExistsInLocalization(content.Localization, candidate) && reservedKeys.Add(candidate))
                    {
                        key = candidate;
                        edit = new SetLocalizationEdit(content.Localization.FallbackLocale, key, value.Trim());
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

        var name = Line(string.Empty, Title(form.Kind), "name");
        var after = form.PictureAfter.IsEmpty ? form.Picture : form.PictureAfter;
        var switchName = GameText.Slug(form.Switch, "gate").Replace('-', '_');
        var switchOn = new VariableCondition(switchName, VariableScope.World);
        var opened = new VariableCondition("self.opened");

        ImmutableArray<EventPage> pages = form.Kind switch
        {
            ReadyObjectKind.Chest => BuildChestPages(
                form,
                after,
                Line,
                new SetVariableEffect("self.opened", VariableScope.Character, VariableOperation.Set, 1),
                opened,
                "It is empty."),
            ReadyObjectKind.DailyChest => BuildChestPages(
                form,
                after,
                Line,
                new SetVariableEffect("self.day", VariableScope.Character, VariableOperation.Set, 1)
                {
                    AmountFormula = "day",
                },
                new FormulaCondition("var.self.day == day"),
                "Come back tomorrow."),
            ReadyObjectKind.SharedChest => BuildChestPages(
                form,
                after,
                Line,
                new SetVariableEffect("self.opened", VariableScope.World, VariableOperation.Set, 1),
                new VariableCondition("self.opened", VariableScope.World),
                "It is empty."),
            ReadyObjectKind.Pickup => BuildPickupPages(form, Line),
            ReadyObjectKind.GatheringSpot => BuildGatheringPages(form, after, Line),
            ReadyObjectKind.QuestBoard => BuildBoardPages(content, form, Line),
            ReadyObjectKind.PressurePlate =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = form.Picture,
                    Commands =
                    [
                        new EffectsCommand(
                            [new SetVariableEffect(switchName, VariableScope.World, VariableOperation.Set, 1)]),
                    ],
                },
                new EventPage
                {
                    Conditions = [switchOn],
                    Trigger = EventTrigger.Leave,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = after,
                    Commands =
                    [
                        new EffectsCommand(
                            [new SetVariableEffect(switchName, VariableScope.World, VariableOperation.Set, 0)]),
                    ],
                },
            ],
            ReadyObjectKind.Teleporter =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = form.Picture,
                    Commands = [new EffectsCommand([new WarpEffect(form.TargetMap, form.TargetPosition)])],
                },
            ],
            ReadyObjectKind.Rest =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new EffectsCommand([new FullRestoreEffect()]),
                        new SayCommand(Line(form.Text, "You rest and recover your strength.", "rest")),
                    ],
                },
            ],
            ReadyObjectKind.RespawnShrine =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new EffectsCommand([new SetRespawnEffect(map.Id, ChooseShrineReturnTile(content, map, tile))]),
                        new SayCommand(Line(form.Text, "You will return here if you fall.", "shrine")),
                    ],
                },
            ],
            ReadyObjectKind.Welcome =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Arrive,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Commands =
                    [
                        new EffectsCommand(
                        [
                            new GiveItemEffect(form.Item, form.Amount),
                            new SetVariableEffect("self.welcomed", VariableScope.Character, VariableOperation.Set, 1),
                        ]),
                        new SayCommand(Line(form.Text, "Welcome! Here is something to start with.", "welcome")),
                    ],
                },
                new EventPage
                {
                    Conditions = [new VariableCondition("self.welcomed")],
                    Blocks = false,
                    Layer = EventLayer.Below,
                },
            ],
            ReadyObjectKind.Sign =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands = [new SayCommand(Line(form.Text, "Nothing is written here.", "text"))],
                },
            ],
            ReadyObjectKind.Spikes =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = form.Picture,
                    Commands = [new EffectsCommand([new DamageEffect(form.Amount)])],
                },
            ],
            ReadyObjectKind.LockedDoor =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new IfCommand(
                            [new HasItemCondition(form.Item)],
                            [
                                new EffectsCommand(
                                [
                                    new SetVariableEffect(
                                        "self.opened", VariableScope.Character, VariableOperation.Set, 1),
                                ]),
                            ],
                            [new SayCommand(Line(form.Text, "It is locked.", "locked"))]),
                    ],
                },
                new EventPage { Conditions = [opened], Blocks = false, Layer = EventLayer.Below, Picture = after },
            ],
            ReadyObjectKind.Lever =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new EffectsCommand(
                            [new SetVariableEffect(switchName, VariableScope.World, VariableOperation.Set, 1)]),
                    ],
                },
                new EventPage
                {
                    Conditions = [switchOn],
                    Picture = after,
                    Blocks = true,
                    Commands = [new SayCommand(Line(form.Text, "The lever does not move.", "stuck"))],
                },
            ],
            _ =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands = [new SayCommand(Line(form.Text, "The gate is closed.", "closed"))],
                },
                new EventPage { Conditions = [switchOn], Blocks = false, Layer = EventLayer.Below, Picture = after },
            ],
        };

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

    /// <summary>
    /// The edits that take an object off the map, and its event and text keys when nothing else uses them.
    /// </summary>
    public static ImmutableArray<WorkspaceEdit> Remove(ContentSnapshot content, MapDefinition map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(map);

        if (map.Events.FirstOrDefault(placed => Covers(placed, tile)) is not { } placement)
        {
            return [];
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        edits.Add(new RemoveEventPlacementEdit(map.Id, placement.Key));
        // An event another map, command or object still names, or one the maker renamed, stays.
        if (IsEventUsedElsewhere(content, map, placement)
            || !content.Definitions.Events.TryGet(placement.Event, out var definition)
            || !StillUnnamed(content, definition))
        {
            return edits.ToImmutable();
        }

        edits.Add(new RemoveDefinitionEdit<EventDefinition>(placement.Event));
        foreach (var key in CollectLocalizationKeys(definition))
        {
            if (IsKeyUsedElsewhere(content, placement.Event, key))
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

        return edits.ToImmutable();
    }

    private static bool StillUnnamed(ContentSnapshot content, EventDefinition definition)
    {
        var name = GameText.Read(content.Localization, definition.Name);
        return Enum.GetValues<ReadyObjectKind>().Any(kind => string.Equals(name, Title(kind), StringComparison.Ordinal));
    }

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
            _ => kind.ToString(),
        };

    private static ImmutableArray<EventPage> BuildChestPages(
        ReadyObject form,
        AssetId after,
        Func<string, string, string, LocalizationKey> line,
        SetVariableEffect markOpened,
        Condition openedCondition,
        string emptyFallback)
    {
        // One command: a full bag leaves the chest closed, and a shared chest can never pay twice.
        ImmutableArray<EventCommand> openCommands =
        [
            new EffectsCommand(
            [
                new GiveItemEffect(form.Item, form.Amount),
                markOpened,
            ]),
            new SayCommand(line(
                form.Text,
                form.Key.IsEmpty ? "You open the chest." : "You unlock the chest.",
                "found")),
        ];

        var emptyPage = new EventPage
        {
            Conditions = [openedCondition],
            Picture = after,
            Blocks = true,
            Commands = [new SayCommand(line(string.Empty, emptyFallback, "empty"))],
        };

        if (form.Key.IsEmpty)
        {
            return
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands = openCommands,
                },
                emptyPage,
            ];
        }

        return
        [
            new EventPage
            {
                Picture = form.Picture,
                Blocks = true,
                Commands = [new SayCommand(line(string.Empty, "It is locked.", "locked"))],
            },
            new EventPage
            {
                Conditions = [new HasItemCondition(form.Key)],
                Picture = form.Picture,
                Blocks = true,
                Commands = openCommands,
            },
            emptyPage,
        ];
    }

    private static ImmutableArray<EventPage> BuildPickupPages(
        ReadyObject form,
        Func<string, string, string, LocalizationKey> line)
    {
        var delay = string.Create(CultureInfo.InvariantCulture, $"{form.Seconds} * hertz");
        var commands = ImmutableArray.CreateBuilder<EventCommand>(2);
        commands.Add(new EffectsCommand(
        [
            new GiveItemEffect(form.Item, form.Amount),
            new SetVariableEffect("self.ready", VariableScope.World, VariableOperation.Set, 1)
            {
                AmountFormula = $"tick + {delay}",
            },
        ]));
        if (!string.IsNullOrWhiteSpace(form.Text))
        {
            commands.Add(new NoticeCommand(line(form.Text, string.Empty, "pickup")));
        }

        return
        [
            new EventPage
            {
                Trigger = EventTrigger.Enter,
                Blocks = false,
                Layer = EventLayer.Below,
                Picture = form.Picture,
                Commands = commands.ToImmutable(),
            },
            new EventPage
            {
                Conditions = [new FormulaCondition($"world.self.ready > tick && world.self.ready <= tick + {delay}")],
                Blocks = false,
                Layer = EventLayer.Below,
            },
        ];
    }

    private static ImmutableArray<EventPage> BuildGatheringPages(
        ReadyObject form,
        AssetId after,
        Func<string, string, string, LocalizationKey> line)
    {
        var delay = string.Create(CultureInfo.InvariantCulture, $"{form.Seconds} * hertz");
        return
        [
            new EventPage
            {
                Picture = form.Picture,
                Blocks = true,
                Commands =
                [
                    new EffectsCommand(
                    [
                        new GiveItemEffect(form.Item, form.Amount),
                        new SetVariableEffect("self.ready", VariableScope.Character, VariableOperation.Set, 1)
                        {
                            AmountFormula = $"tick + {delay}",
                        },
                    ]),
                    new SayCommand(line(form.Text, "You gather something.", "gathered")),
                ],
            },

            // The upper bound keeps a spot from staying empty when the server's clock starts again.
            new EventPage
            {
                Conditions = [new FormulaCondition($"var.self.ready > tick && var.self.ready <= tick + {delay}")],
                Picture = after,
                Blocks = true,
                Commands = [new SayCommand(line(string.Empty, "There is nothing to gather yet.", "waiting"))],
            },
        ];
    }

    private static ImmutableArray<EventPage> BuildBoardPages(
        ContentSnapshot content,
        ReadyObject form,
        Func<string, string, string, LocalizationKey> line)
    {
        var choices = ImmutableArray.CreateBuilder<EventChoice>();
        var taken = line(string.Empty, "You already took that one.", "taken");
        foreach (var id in new[] { form.Quest, form.SecondQuest, form.ThirdQuest }.Distinct())
        {
            if (content.Definitions.Quests.TryGet(id, out var quest))
            {
                choices.Add(new EventChoice(
                    quest.Name,
                    [],
                    [
                        new IfCommand(
                            [new QuestStateCondition(id, QuestState.Available)],
                            [new QuestCommand(id, Finish: false)],
                            [new SayCommand(taken)]),
                    ]));
            }
        }

        choices.Add(new EventChoice(line(string.Empty, "Not now", "leave"), [], []));
        return
        [
            new EventPage
            {
                Picture = form.Picture,
                Blocks = true,
                Commands =
                [
                    new ChoicesCommand(line(form.Text, "Notices", "board"), choices.ToImmutable()),
                ],
            },
        ];
    }

    private static TilePosition ChooseShrineReturnTile(
        ContentSnapshot content,
        MapDefinition map,
        TilePosition shrineTile)
    {
        content.Maps.TryGet(map.Id, out var mapContent);
        foreach (var direction in RespawnSearchOrder)
        {
            var delta = direction.Delta();
            var x = (long)shrineTile.X + delta.X;
            var y = (long)shrineTile.Y + delta.Y;
            if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
            {
                continue;
            }

            var candidate = new TilePosition((int)x, (int)y);
            if (map.Contains(candidate) && !IsTileBlocked(content, map, mapContent, candidate))
            {
                return candidate;
            }
        }

        return shrineTile;
    }

    private static bool IsTileBlocked(
        ContentSnapshot content,
        MapDefinition map,
        MapContent? mapContent,
        TilePosition tile)
    {
        var local = TileGeometry.LocalIndex(tile);
        if (mapContent is not null
            && mapContent.TryGetChunk(TileGeometry.ChunkOf(tile), out var chunk)
            && chunk.Collision.IsBlocked(TileGeometry.LocalX(local), TileGeometry.LocalY(local)))
        {
            return true;
        }

        foreach (var placed in map.Events)
        {
            if (Covers(placed, tile)
                && content.Definitions.Events.TryGet(placed.Event, out var definition)
                && definition.Pages.Any(static page => page.Blocks))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ExistsInLocalization(LocalizationSet text, LocalizationKey key) =>
        text.Locales.Values.Any(locale => locale.Entries.ContainsKey(key));

    private static IReadOnlyCollection<LocalizationKey> CollectLocalizationKeys(EventDefinition definition)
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
            Walk(page.Commands);
        }

        return keys;
    }

    private static bool IsEventUsedElsewhere(
        ContentSnapshot content,
        MapDefinition map,
        EventPlacement removedPlacement)
    {
        var updatedMaps = content.Maps.Items.Select(existing =>
            existing.Definition.Id == map.Id
                ? new MapContent(
                    existing.Definition with
                    {
                        Events = [.. existing.Definition.Events.Where(other => other.Key != removedPlacement.Key)],
                    },
                    existing.Chunks)
                : existing);
        var withoutPlacement = new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            new MapCatalog(updatedMaps),
            content.Assets,
            content.Rules,
            content.Localization);
        var selfId = removedPlacement.Event.Value.ToString("D");
        return ContentProject.UsesOfDefinition(withoutPlacement, removedPlacement.Event)
            .Any(usage => !(usage.Kind == "event" && string.Equals(usage.Id, selfId, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsKeyUsedElsewhere(
        ContentSnapshot content,
        ContentId<EventDefinition> removedEvent,
        LocalizationKey key)
    {
        var withoutRemoved = content.WithDefinitions(
            content.Definitions with
            {
                Events = new DefinitionCatalog<EventDefinition>(
                    content.Definitions.Events.Items.Where(other => other.Id != removedEvent)),
            });
        return ContentProject.UsesOfLocalizationKey(withoutRemoved, key).Count > 0;
    }
}
