using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Combat;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Dialogues;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Hotbar;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Quests;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Shops;
using CryBits.Gameplay.Server.Spawning;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Dialogues;

/// <summary>Deterministic content and a zone fixture for dialogue and quest tests.</summary>
internal static class DialogueQuestTestKit
{
    /// <summary>A crafting place an event can open.</summary>
    internal static readonly ContentId<CraftingStationDefinition> Campfire = new(
        Guid.Parse("50000000-0000-4000-8000-0000000000c1")
    );

    /// <summary>The currency item.</summary>
    internal static readonly ContentId<ItemDefinition> Gold = new(Guid.Parse("10000000-0000-4000-8000-000000000001"));

    /// <summary>The item a collection quest asks for.</summary>
    internal static readonly ContentId<ItemDefinition> Pelt = new(Guid.Parse("10000000-0000-4000-8000-000000000002"));

    /// <summary>The first non-stackable reward of the atomic quest.</summary>
    internal static readonly ContentId<ItemDefinition> Blade = new(Guid.Parse("10000000-0000-4000-8000-000000000003"));

    /// <summary>The second non-stackable reward of the atomic quest.</summary>
    internal static readonly ContentId<ItemDefinition> Buckler = new(
        Guid.Parse("10000000-0000-4000-8000-000000000004")
    );

    /// <summary>A non-stackable filler for a full-inventory case.</summary>
    internal static readonly ContentId<ItemDefinition> Filler = new(Guid.Parse("10000000-0000-4000-8000-000000000005"));

    /// <summary>The shop the speaker and shop-only NPC open.</summary>
    internal static readonly ContentId<ShopDefinition> Market = new(Guid.Parse("20000000-0000-4000-8000-000000000001"));

    /// <summary>The NPC that holds the main conversation and keeps the shop.</summary>
    internal static readonly ContentId<NpcDefinition> Speaker = new(Guid.Parse("30000000-0000-4000-8000-000000000001"));

    /// <summary>The NPC that only says one line.</summary>
    internal static readonly ContentId<NpcDefinition> SingleLine = new(
        Guid.Parse("30000000-0000-4000-8000-000000000002")
    );

    /// <summary>The NPC that only opens a shop.</summary>
    internal static readonly ContentId<NpcDefinition> ShopOnly = new(
        Guid.Parse("30000000-0000-4000-8000-000000000003")
    );

    /// <summary>The NPC whose only node needs a higher level.</summary>
    internal static readonly ContentId<NpcDefinition> GatedSpeaker = new(
        Guid.Parse("30000000-0000-4000-8000-000000000004")
    );

    /// <summary>The NPC the kill quest counts.</summary>
    internal static readonly ContentId<NpcDefinition> Wolf = new(Guid.Parse("30000000-0000-4000-8000-000000000005"));

    /// <summary>The NPC with no conversation, line, or shop.</summary>
    internal static readonly ContentId<NpcDefinition> Plain = new(Guid.Parse("30000000-0000-4000-8000-000000000006"));

    /// <summary>The main conversation.</summary>
    internal static readonly ContentId<DialogueDefinition> MainDialogue = new(
        Guid.Parse("40000000-0000-4000-8000-000000000001")
    );

    /// <summary>The conversation whose single node needs a higher level.</summary>
    internal static readonly ContentId<DialogueDefinition> GatedDialogue = new(
        Guid.Parse("40000000-0000-4000-8000-000000000002")
    );

    internal static readonly ContentId<LookDefinition> HeroLook = new(
        Guid.Parse("10000000-0000-4000-8000-0000000000a1")
    );

    /// <summary>The quest that counts defeated wolves.</summary>
    internal static readonly ContentId<QuestDefinition> KillQuest = new(
        Guid.Parse("50000000-0000-4000-8000-000000000001")
    );

    /// <summary>The quest that asks for pelts.</summary>
    internal static readonly ContentId<QuestDefinition> ItemQuest = new(
        Guid.Parse("50000000-0000-4000-8000-000000000002")
    );

    /// <summary>The quest whose two non-stackable rewards can overflow a full inventory.</summary>
    internal static readonly ContentId<QuestDefinition> AtomicQuest = new(
        Guid.Parse("50000000-0000-4000-8000-000000000003")
    );

    /// <summary>The greeting node index while the kill quest is active.</summary>
    internal const int ActiveGreetingNode = 0;

    /// <summary>The greeting node index while the kill quest is not active.</summary>
    internal const int GreetNode = 1;

    /// <summary>The node shown after accepting the kill quest.</summary>
    internal const int AcceptedKillNode = 2;

    /// <summary>The node shown after handing in the item quest.</summary>
    internal const int FinishedItemNode = 3;

    /// <summary>The node shown after handing in the atomic quest.</summary>
    internal const int FinishedAtomicNode = 4;

    /// <summary>The node shown after opening the shop from a choice.</summary>
    internal const int ShopOpenNode = 5;

    /// <summary>The node shown by the level-gated choice.</summary>
    internal const int SecretNode = 6;

    /// <summary>The greeting choices of the main conversation, in index order.</summary>
    internal const int AcceptKillChoice = 0;

    /// <summary>The hand-in choice for the item quest.</summary>
    internal const int FinishItemChoice = 1;

    /// <summary>The hand-in choice for the atomic quest.</summary>
    internal const int FinishAtomicChoice = 2;

    /// <summary>The shop choice.</summary>
    internal const int OpenShopChoice = 3;

    /// <summary>The level-gated choice.</summary>
    internal const int SecretChoice = 4;

    /// <summary>The leave choice.</summary>
    internal const int LeaveChoice = 5;

    /// <summary>The bitmask of choices the greeting node offers before any quest.</summary>
    internal const int GreetingChoices = (1 << AcceptKillChoice) | (1 << OpenShopChoice) | (1 << LeaveChoice);

    /// <summary>The bitmask of choices the greeting node offers when the item quest is ready.</summary>
    internal const int ReadyItemChoices =
        (1 << AcceptKillChoice) | (1 << FinishItemChoice) | (1 << OpenShopChoice) | (1 << LeaveChoice);

    /// <summary>Creates the fixture content snapshot.</summary>
    /// <returns>The pinned content.</returns>
    internal static ContentSnapshot NewContent(ImmutableArray<DialogueChoice> greetingChoices = default)
    {
        var classes = new DefinitionCatalog<ClassDefinition>([
            new ClassDefinition
            {
                Id = CoreSystemTestKit.ClassId,
                Name = new LocalizationKey("class.hero.name"),
                Sprite = CoreSystemTestKit.Asset,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(2, 4, 3, 1, 1),
                BaseVitals = new Content.Definitions.Stats.Vitals(100, 50, 100, 50),
                StartMap = CoreSystemTestKit.Map,
                StartPosition = new TilePosition(1, 1),
                StartDirection = Direction.Down,
                Looks = [new LookDefinition { Id = HeroLook, Name = new LocalizationKey("look.hero.name") }],
            },
        ]);

        var items = new DefinitionCatalog<ItemDefinition>([
            new ItemDefinition
            {
                Id = Gold,
                Name = new LocalizationKey("item.gold.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Currency,
                Stackable = true,
                MaxStack = 999,
                Price = 1,
            },
            new ItemDefinition
            {
                Id = Pelt,
                Name = new LocalizationKey("item.pelt.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Material,
                Stackable = true,
                MaxStack = 10,
                Price = 2,
            },
            new ItemDefinition
            {
                Id = Blade,
                Name = new LocalizationKey("item.blade.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Material,
                Stackable = false,
                MaxStack = 1,
                Price = 5,
            },
            new ItemDefinition
            {
                Id = Buckler,
                Name = new LocalizationKey("item.buckler.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Material,
                Stackable = false,
                MaxStack = 1,
                Price = 5,
            },
            new ItemDefinition
            {
                Id = Filler,
                Name = new LocalizationKey("item.filler.name"),
                Icon = CoreSystemTestKit.Asset,
                Kind = ItemKind.Material,
                Stackable = false,
                MaxStack = 1,
                Price = 1,
            },
        ]);

        var shops = new DefinitionCatalog<ShopDefinition>([
            new ShopDefinition
            {
                Id = Market,
                Name = new LocalizationKey("shop.market.name"),
                Items = [new ShopItem(Pelt, 2, 1)],
            },
        ]);

        var npcs = new DefinitionCatalog<NpcDefinition>([
            CreateNpc(Speaker, "npc.speaker.name", conversation: MainDialogue, shop: Market),
            CreateNpc(SingleLine, "npc.single.name", dialogue: new LocalizationKey("npc.single.line")),
            CreateNpc(ShopOnly, "npc.shop.name", shop: Market),
            CreateNpc(GatedSpeaker, "npc.gated.name", conversation: GatedDialogue),
            CreateNpc(Wolf, "npc.wolf.name"),
            CreateNpc(Plain, "npc.plain.name"),
        ]);

        var dialogues = new DefinitionCatalog<DialogueDefinition>([
            new DialogueDefinition
            {
                Id = MainDialogue,
                Name = LocalizationKey.Empty,
                Nodes =
                [
                    new DialogueNode
                    {
                        Key = "active_greeting",
                        Text = new LocalizationKey("dialogue.active"),
                        When = new DialogueCondition(KillQuest, QuestState.Active, 0),
                    },
                    new DialogueNode
                    {
                        Key = "greet",
                        Text = new LocalizationKey("dialogue.greet"),
                        Choices = !greetingChoices.IsDefault
                            ? greetingChoices
                            :
                            [
                                new DialogueChoice
                                {
                                    Text = new LocalizationKey("dialogue.accept_kill"),
                                    Next = "accepted_kill",
                                    StartsQuest = KillQuest,
                                },
                                new DialogueChoice
                                {
                                    Text = new LocalizationKey("dialogue.finish_item"),
                                    When = new DialogueCondition(ItemQuest, QuestState.Ready, 0),
                                    Next = "finished_item",
                                    FinishesQuest = ItemQuest,
                                },
                                new DialogueChoice
                                {
                                    Text = new LocalizationKey("dialogue.finish_atomic"),
                                    When = new DialogueCondition(AtomicQuest, QuestState.Ready, 0),
                                    Next = "finished_atomic",
                                    FinishesQuest = AtomicQuest,
                                },
                                new DialogueChoice
                                {
                                    Text = new LocalizationKey("dialogue.open_shop"),
                                    Next = "shop_open",
                                    OpensShop = true,
                                },
                                new DialogueChoice
                                {
                                    Text = new LocalizationKey("dialogue.secret"),
                                    When = new DialogueCondition(null, default, 5),
                                    Next = "secret",
                                },
                                new DialogueChoice { Text = new LocalizationKey("dialogue.leave") },
                            ],
                    },
                    new DialogueNode { Key = "accepted_kill", Text = new LocalizationKey("dialogue.accepted_kill") },
                    new DialogueNode { Key = "finished_item", Text = new LocalizationKey("dialogue.finished_item") },
                    new DialogueNode
                    {
                        Key = "finished_atomic",
                        Text = new LocalizationKey("dialogue.finished_atomic"),
                    },
                    new DialogueNode { Key = "shop_open", Text = new LocalizationKey("dialogue.shop_open") },
                    new DialogueNode { Key = "secret", Text = new LocalizationKey("dialogue.secret") },
                ],
            },
            new DialogueDefinition
            {
                Id = GatedDialogue,
                Name = LocalizationKey.Empty,
                Nodes =
                [
                    new DialogueNode
                    {
                        Key = "start",
                        Text = new LocalizationKey("dialogue.secret"),
                        When = new DialogueCondition(null, default, 10),
                    },
                ],
            },
        ]);

        var quests = new DefinitionCatalog<QuestDefinition>([
            new QuestDefinition
            {
                Id = KillQuest,
                Name = new LocalizationKey("quest.kill.name"),
                Objectives = [new QuestObjective(Wolf, null, 2)],
                Experience = 30,
                Rewards = [new ItemStackDefinition(Gold, 10)],
            },
            new QuestDefinition
            {
                Id = ItemQuest,
                Name = new LocalizationKey("quest.item.name"),
                Objectives = [new QuestObjective(null, Pelt, 2)],
                Experience = 20,
                Rewards = [new ItemStackDefinition(Gold, 5)],
            },
            new QuestDefinition
            {
                Id = AtomicQuest,
                Name = new LocalizationKey("quest.atomic.name"),
                Objectives = [new QuestObjective(null, Pelt, 1)],
                Experience = 10,
                Rewards = [new ItemStackDefinition(Blade, 1), new ItemStackDefinition(Buckler, 1)],
            },
        ]);

        var rules = new GameRules(
            new MovementRules(1024, 1024, 3, 2),
            GameRules.Default.Combat,
            new VitalsRules(0, 0, 0),
            GameRules.Default.Progression,
            GameRules.Default.Loot,
            GameRules.Default.Shops
        );

        return new ContentSnapshot(
            CoreSystemTestKit.Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(classes, items, npcs, shops, DefinitionCatalog<TilesetDefinition>.Empty)
            {
                Dialogues = dialogues,
                CraftingStations = new DefinitionCatalog<CraftingStationDefinition>([
                    new CraftingStationDefinition
                    {
                        Id = Campfire,
                        Name = new LocalizationKey("station.campfire.name"),
                    },
                ]),
                Quests = quests,
            },
            CoreSystemTestKit.NewMapCatalog(includeWarpMap: true),
            AssetCatalog.Empty,
            rules,
            LocalizationSet.Empty
        );
    }

    /// <summary>Builds an inventory whose slots hold the supplied stacks, from slot zero.</summary>
    /// <param name="stacks">The stacks to place, in slot order.</param>
    /// <returns>The inventory value.</returns>
    internal static InventoryState Inventory(params (ContentId<ItemDefinition> Item, int Amount)[] stacks)
    {
        var inventory = InventoryState.Empty;

        for (var index = 0; index < stacks.Length; index++)
        {
            inventory = inventory.WithSlot(index, new ItemStack(stacks[index].Item, stacks[index].Amount));
        }

        return inventory;
    }

    /// <summary>Builds an inventory full of filler except for the supplied leading stacks.</summary>
    /// <param name="stacks">The stacks placed from slot zero before the filler.</param>
    /// <returns>The full inventory value.</returns>
    internal static InventoryState FullExcept(params (ContentId<ItemDefinition> Item, int Amount)[] stacks)
    {
        var inventory = Inventory(stacks);

        for (var index = stacks.Length; index < InventoryState.Capacity; index++)
        {
            inventory = inventory.WithSlot(index, new ItemStack(Filler, 1));
        }

        return inventory;
    }

    /// <summary>Counts the total amount of one item a player carries.</summary>
    /// <param name="zone">The zone that owns the player.</param>
    /// <param name="player">The player handle.</param>
    /// <param name="item">The item to count.</param>
    /// <returns>The total across every inventory slot.</returns>
    internal static int Quantity(DialogueQuestZone zone, EntityHandle player, ContentId<ItemDefinition> item)
    {
        var total = 0;
        var slots = zone.World.Read<InventoryState>(player).Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item == item)
            {
                total += slots[index].Amount;
            }
        }

        return total;
    }

    private static NpcDefinition CreateNpc(
        ContentId<NpcDefinition> id,
        string name,
        LocalizationKey? dialogue = null,
        ContentId<DialogueDefinition>? conversation = null,
        ContentId<ShopDefinition>? shop = null
    ) =>
        new()
        {
            Id = id,
            Name = new LocalizationKey(name),
            Sprite = CoreSystemTestKit.Asset,
            Behavior = NpcBehavior.Idle,
            Stats = new StatBlock(1, 1, 1, 1, 1),
            Vitals = new Content.Definitions.Stats.Vitals(10, 0, 10, 0),
            AggroRangeTiles = 0,
            MovementSpeed = 0,
            ExperienceReward = 0,
            RespawnSeconds = 1,
            Dialogue = dialogue,
            Conversation = conversation,
            Shop = shop,
        };
}

/// <summary>One dialogue and quest zone fixture: the real systems plus party state.</summary>
internal sealed class DialogueQuestZone
{
    /// <summary>Initializes the fixture.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="reservations">The trade reservation stub, or <see langword="null"/>.</param>
    /// <param name="day">The optional game day provider.</param>
    /// <param name="commands">The handlers of a game's event commands.</param>
    /// <param name="registerComponents">Registers extra game components before the system graph is built.</param>
    internal DialogueQuestZone(
        ContentSnapshot content,
        IInventoryReservationQuery? reservations = null,
        IGameDay? day = null,
        EventCommandHandlers? commands = null,
        Action<ComponentRegistry>? registerComponents = null
    )
    {
        Content = content;
        World = NewWorld();
        registerComponents?.Invoke(World.Components);
        Spatial = new ZoneSpatialIndex();
        Boundary = new BuffersPhaseBoundary(World);
        Random = new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone);
        Parties = new PartyRegistry(PartyRules.Default);
        Variables = new VariableStore();
        EventState = new EventStateStore();
        CutsceneHistory = new Server.Cutscenes.CutsceneHistoryStore();
        QuestHistory = new Server.Conditions.QuestHistoryStore();
        var stage = new EventStage();
        var places = RpgServer.CreateBuiltInPlaces(Variables, Parties, day, stage);

        ISystem[] systems =
        [
            new MovementSystem(stage: stage),
            new CombatSystem(places: places),
            new VitalsRegenSystem(),
            new CustomVitalsSystem(),
            new LevelRewardSystem(),
            new LevelingSystem(),
            new DeathSystem(Parties, Variables),
            new HotbarSystem(),
            new InventorySystem(reservations, variables: Variables, parties: Parties),
            new EquipmentSystem(reservations),
            new ShopSystem(reservations, stage: stage),
            new MapAreaSystem(Variables, Parties),
            new EventSystem(
                Variables,
                Parties,
                stage,
                day: day,
                commands: commands,
                places: places,
                state: EventState,
                cutscenes: CutsceneHistory,
                questHistory: QuestHistory
            ),
            new DialogueSystem(
                reservations,
                variables: Variables,
                parties: Parties,
                places: places,
                questHistory: QuestHistory
            ),
            new EffectSystem(reservations, variables: Variables, parties: Parties, day: day, places: places),
            new EventTriggerSystem(Variables, EventState),
            new QuestSystem(Parties, Variables, day, QuestHistory),
            new Server.Trade.TradeSystem(
                new Server.Trade.TradeRegistry(
                    Server.Trade.TradeRules.Default,
                    CoreSystemTestKit.Zone,
                    new RecordingTradeJournal()
                )
            ),
            new ChatSystem(),
            new GroundItemSystem(reservations),
            new NpcSpawnSystem(stage: stage),
            new Server.Cutscenes.CutsceneSystem(CutsceneHistory),
        ];

        var descriptors = new SystemDescriptor[systems.Length];
        for (var index = 0; index < systems.Length; index++)
        {
            descriptors[index] = systems[index] is IDescribedSystem described
                ? described.CreateDescriptor()
                : SystemDescriptor.FromInstance(systems[index]);
        }

        Graph = SystemGraph.Build(World.Components, descriptors, Boundary);
    }

    /// <summary>The pinned content snapshot.</summary>
    internal ContentSnapshot Content { get; }

    /// <summary>The world the systems mutate.</summary>
    internal World World { get; }

    /// <summary>The zone spatial index.</summary>
    internal ZoneSpatialIndex Spatial { get; }

    /// <summary>The phase boundary that owns the buffers.</summary>
    internal BuffersPhaseBoundary Boundary { get; }

    /// <summary>The deterministic random streams.</summary>
    internal ZoneRandomStreams Random { get; }

    /// <summary>The variables the dialogue and its effects share.</summary>
    internal VariableStore Variables { get; }

    /// <summary>The per-character event runtime state store.</summary>
    internal EventStateStore EventState { get; }

    /// <summary>The per-character cutscene history store.</summary>
    internal Server.Cutscenes.CutsceneHistoryStore CutsceneHistory { get; }

    /// <summary>The per-character quest history store.</summary>
    internal Server.Conditions.QuestHistoryStore QuestHistory { get; }

    /// <summary>The party registry shared with the quest system.</summary>
    internal PartyRegistry Parties { get; }

    /// <summary>The validated scheduler graph.</summary>
    internal SystemGraph Graph { get; }

    /// <summary>Adds a player with every component the dialogue and quest systems read.</summary>
    /// <param name="key">The entity key value.</param>
    /// <param name="tile">The spawn tile.</param>
    /// <param name="inventory">The starting inventory, or <see langword="null"/> for empty.</param>
    /// <param name="hp">The current hit points.</param>
    /// <param name="level">The character level.</param>
    /// <param name="experience">The accumulated experience.</param>
    /// <param name="map">The map, or <see langword="null"/> for the primary map.</param>
    /// <returns>The player handle.</returns>
    internal EntityHandle AddPlayer(
        int key,
        TilePosition tile,
        InventoryState? inventory = null,
        int hp = 100,
        int level = 1,
        long experience = 0,
        MapId? map = null
    )
    {
        var handle = World.Create(CoreSystemTestKit.Key(key));
        var rules = Content.Rules;
        var placement = map ?? CoreSystemTestKit.Map;
        var position = new Position(placement, tile.ToWorldCenter(), Direction.Right);

        World.Add(handle, position);
        World.Add(handle, new MovementState(0, MovementMode.Walk, rules.Movement.WalkUnitsPerTick, Moving: false));
        World.Add(handle, new VitalPools(hp, 50, 100, 50));
        World.Add(handle, new Appearance(default, 0, 0, 0, 0));
        World.Add(handle, new PlayerProfile(FixedString64.From("Hero"), CoreSystemTestKit.ClassId, 0));
        World.Add(handle, new ProgressionState(experience, level, 0, 0, 0, 0, 0, 0));
        World.Add(handle, inventory ?? InventoryState.Empty);
        World.Add(handle, EquipmentState.Empty);
        World.Add(handle, HotbarState.Empty);
        World.Add(handle, default(ShopSession));
        World.Add(handle, default(CraftingSession));
        World.Add(handle, default(DialogueSession));
        World.Add(handle, default(EventViews));
        World.Add(handle, default(Shared.Cutscenes.CutsceneWatch));
        World.Add(handle, default(HiddenNpcs));
        World.Add(handle, default(NameStyle));
        World.Add(handle, default(TextValues));
        World.Add(handle, default(QuestLog));
        World.Add(handle, new AttackState(EntityHandle.None, 0, rules.Combat.AttackCycleTicks));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        World.Add(handle, default(Shared.Death.DeathLocation));
        World.Add(handle, default(Shared.Death.RespawnLocation));

        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Adds an NPC with the components the dialogue and quest systems read.</summary>
    /// <param name="key">The entity key value.</param>
    /// <param name="tile">The spawn tile.</param>
    /// <param name="definition">The NPC definition.</param>
    /// <param name="hp">The current hit points.</param>
    /// <param name="map">The map, or <see langword="null"/> for the primary map.</param>
    /// <returns>The NPC handle.</returns>
    internal EntityHandle AddNpc(
        int key,
        TilePosition tile,
        ContentId<NpcDefinition> definition,
        int hp = 10,
        MapId? map = null
    )
    {
        var handle = World.Create(CoreSystemTestKit.Key(key));
        var rules = Content.Rules;
        var placement = map ?? CoreSystemTestKit.Map;
        var position = new Position(placement, tile.ToWorldCenter(), Direction.Right);

        World.Add(handle, position);
        World.Add(handle, new MovementState(0, MovementMode.Walk, rules.Movement.WalkUnitsPerTick, Moving: false));
        World.Add(handle, new VitalPools(hp, 0, 10, 0));
        World.Add(handle, new NpcState(definition, EntityHandle.None, -1, 0));
        World.Add(handle, new AttackState(EntityHandle.None, 0, rules.Combat.AttackCycleTicks));
        World.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        World.Add(handle, PathFollow.Empty);
        World.Add(handle, default(DialogueSession));
        World.Add(handle, default(QuestLog));

        Spatial.Add(handle, position, collidable: false);
        return handle;
    }

    /// <summary>Adds a command to the buffer the systems consume.</summary>
    /// <typeparam name="T">The command type.</typeparam>
    /// <param name="command">The command value.</param>
    internal void AddCommand<T>(in T command)
        where T : struct => Boundary.Commands.Add(in command);

    /// <summary>Stages an event so that the next phase reads it as the previous generation.</summary>
    /// <typeparam name="T">The event type.</typeparam>
    /// <param name="event">The event value.</param>
    internal void StageEvent<T>(in T @event)
        where T : struct
    {
        Boundary.Events.BeginPhase();
        Boundary.Events.Emit(in @event);
        Boundary.Events.EndPhase();
    }

    /// <summary>Runs one phase and clears the commands the phase consumed.</summary>
    /// <param name="phase">The phase to run.</param>
    /// <param name="tick">The tick number.</param>
    internal void RunPhase(SystemPhase phase, long tick)
    {
        var context = Context(tick);
        Graph.ExecutePhase(phase, in context);
        Boundary.Commands.Clear();
    }

    /// <summary>Reads the events the last completed phase emitted.</summary>
    /// <typeparam name="T">The event type.</typeparam>
    /// <returns>The readable events of that type.</returns>
    internal ReadOnlySpan<T> Events<T>()
        where T : struct => Boundary.Events.Read<T>();

    /// <summary>Moves an entity to a tile centre on its current map.</summary>
    /// <param name="handle">The entity to move.</param>
    /// <param name="tile">The new tile.</param>
    internal void MoveTo(EntityHandle handle, TilePosition tile)
    {
        var position = World.Read<Position>(handle);
        using var write = World.Write<Position>(handle);
        write.Value = position with { World = tile.ToWorldCenter() };
    }

    /// <summary>Turns a character toward a tile, as a player does before the talk key.</summary>
    internal void Face(EntityHandle handle, TilePosition tile)
    {
        var position = World.Read<Position>(handle);
        var x = tile.ToWorldCenter().X - position.World.X;
        var y = tile.ToWorldCenter().Y - position.World.Y;
        var facing =
            Math.Abs(x) > Math.Abs(y)
                ? (x < 0 ? Direction.Left : Direction.Right)
                : (y < 0 ? Direction.Up : Direction.Down);
        using var write = World.Write<Position>(handle);
        write.Value = position with { Facing = facing };
    }

    /// <summary>Writes a quest into the first empty slot of a player's quest log.</summary>
    /// <param name="player">The player handle.</param>
    /// <param name="quest">The quest to accept.</param>
    internal void AcceptQuest(EntityHandle player, ContentId<QuestDefinition> quest)
    {
        var log = World.Read<QuestLog>(player);
        var slot = log.IndexOf(default);
        Assert.True(slot >= 0, "The test player has no empty quest slot.");
        using var write = World.Write<QuestLog>(player);
        write.Value = log.With(slot, new QuestEntry(quest, 0, 0, 0, 0, Done: false));
    }

    /// <summary>The context a system outside the graph is run with.</summary>
    /// <param name="tick">The tick number.</param>
    internal SystemContext SystemContext(long tick) => Context(tick);

    private SystemContext Context(long tick) =>
        new(
            World,
            Content,
            new TickContext(new Tick(tick), new TickRate(30), CoreSystemTestKit.Revision, CoreSystemTestKit.WorldSeed),
            Spatial,
            Random,
            Boundary.Commands,
            Boundary.Events,
            Boundary.Structural
        );

    private static World NewWorld()
    {
        return RpgWorld.Create();
    }
}
