using CryBits.Contracts.Modules;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Buffers;
using CryBits.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Inventory;
using CryBits.Simulation.Tests.Harness;
using CryBits.Simulation.Tests.Motion;
using CryBits.Simulation.Zones;
using CryBits.Testing;
using CryBits.Testing.Fakes;
using CryBits.Testing.Hashing;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Systems.Progression;
using Mining.Server;
using Mining.Shared;
using Xunit;

namespace CryBits.Simulation.Tests.Modules;

public sealed class ServerModuleTests
{
    private static GameBuilder Game() => new GameBuilder()
        .Add<RpgShared>()
        .Add<MiningShared>()
        .AddServer<MiningServer>();

    [Fact]
    public void A_sample_module_runs_in_a_world_built_from_the_game()
    {
        var model = Game().Build();
        var world = model.Server().CreateWorld();
        var systems = model.Server().CreateSystems(world);
        var (player, node) = Spawn(world, Iron);
        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(player, 1, new Mine(node)));

        TestTick.Run(systems, world, commands, Content(model));

        Assert.Equal(new MiningSkill(3, 50, 20), world.Read<MiningSkill>(player));
        Assert.Empty(model.Warnings);
    }

    private static Position At(int tile) =>
        new(default, new TilePosition(tile, 0).ToWorld(), Direction.Down);

    [Fact]
    public void Mining_needs_reach_and_a_rest_between_swings()
    {
        var model = Game().Build();
        var world = model.Server().CreateWorld();
        var systems = model.Server().CreateSystems(world);
        var content = Content(model);
        var (player, near) = Spawn(world, Copper);
        var (_, far) = Spawn(world, Copper, tilesAway: 2);

        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(player, 1, new Mine(far)));
        TestTick.Run(systems, world, commands, content);
        Assert.Equal(new MiningSkill(1, 0), world.Read<MiningSkill>(player));

        commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(player, 2, new Mine(near)));
        TestTick.Run(systems, world, commands, content);
        var mined = world.Read<MiningSkill>(player);
        TestTick.Run(systems, world, commands, content);
        var cooling = world.Read<MiningSkill>(player);

        Assert.Equal(new MiningSkill(1, 25, 20), mined);
        Assert.Equal(mined.Level, cooling.Level);
        Assert.Equal(mined.Experience, cooling.Experience);
        Assert.Equal(19, cooling.CooldownTicksRemaining);
    }

    [Fact]
    public void Standing_anywhere_next_to_an_ore_node_can_mine_it()
    {
        var model = Game().Build();
        var world = model.Server().CreateWorld();
        var systems = model.Server().CreateSystems(world);
        var content = Content(model);
        var (player, node) = Spawn(world, Copper);
        var nodePosition = new Position(default, new TilePosition(5, 5).ToWorldCenter(), Direction.Down);
        var playerPosition = new Position(default, new TilePosition(4, 4).ToWorld(), Direction.Down);
        using (var write = world.Write<Position>(node))
        {
            write.Value = nodePosition;
        }

        using (var write = world.Write<Position>(player))
        {
            write.Value = playerPosition;
        }

        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(player, 1, new Mine(node)));

        TestTick.Run(systems, world, commands, content);

        Assert.Equal(new MiningSkill(1, 25, 20), world.Read<MiningSkill>(player));
    }

    [Fact]
    public void Mining_waits_for_the_remaining_cooldown_ticks_and_then_allows_again()
    {
        var model = Game().Build();
        var world = model.Server().CreateWorld();
        var systems = model.Server().CreateSystems(world);
        var content = Content(model);
        var (player, near) = Spawn(world, Copper);
        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(player, 1, new Mine(near)));
        TestTick.Run(systems, world, commands, content);

        for (var tick = 2; tick <= 20; tick++)
        {
            TestTick.Run(systems, world, commands, content, tick);
        }

        Assert.Equal(new MiningSkill(1, 25, 1), world.Read<MiningSkill>(player));

        TestTick.Run(systems, world, commands, content, 21);

        Assert.Equal(new MiningSkill(1, 50, 20), world.Read<MiningSkill>(player));
    }

    [Fact]
    public void Module_component_values_are_part_of_the_state_hash()
    {
        var world = Game().Build().Server().CreateWorld();
        var (player, _) = Spawn(world, Copper);
        var before = CanonicalStateHasher.Hash(world);

        using (var skill = world.Write<MiningSkill>(player))
        {
            skill.Value = new MiningSkill(1, 1);
        }

        Assert.NotEqual(before, CanonicalStateHasher.Hash(world));
    }

    [Fact]
    public void Module_components_are_numbered_above_the_engine()
    {
        var components = new GameBuilder().Add<MiningShared>().Build().Components;

        Assert.True(components.NumberOf<MiningSkill>() > ComponentSchemaCatalog.All.Length);
        Assert.Throws<ModuleException>(() => new GameBuilder().AddComponent<OtherSkill>("mygame.other", 1));
    }

    private readonly record struct Stats(int Power);

    private readonly record struct Ratio(int Whole, float Part);

    private readonly record struct Holder(Ratio Ratio);

    private readonly record struct Outer(Stats Stats);

    private readonly record struct Renamed(int Speed);

    private readonly record struct OuterRenamed(Renamed Stats);

    [Fact]
    public void The_contract_covers_nested_fields_and_refuses_inexact_numbers()
    {
        var one = new GameBuilder().AddComponent<Outer>("mygame.outer").Build();
        var two = new GameBuilder().AddComponent<OuterRenamed>("mygame.outer").Build();

        Assert.NotEqual(one.ContractHash, two.ContractHash);
        Assert.Contains("Power", one.DescribeDifference(two.Contract), StringComparison.Ordinal);
        Assert.Null(one.DescribeDifference(one.Contract));
        var error = Assert.Throws<ModuleException>(
            () => new GameBuilder().AddComponent<Holder>("mygame.holder").Build());
        Assert.Contains("Ratio.Part", error.Message, StringComparison.Ordinal);
    }

    private readonly record struct Arrow(System.Numerics.Vector2 Way);

    private readonly record struct Wave(System.Numerics.Complex? Phase);

    private readonly record struct Stamped(DateTime At);

    [Fact]
    public void Runtime_values_that_are_not_exact_are_refused()
    {
        Assert.Throws<ModuleException>(() => new GameBuilder().AddComponent<Arrow>("mygame.arrow").Build());
        Assert.Throws<ModuleException>(() => new GameBuilder().AddComponent<Wave>("mygame.wave").Build());
        Assert.Throws<ModuleException>(() => new GameBuilder().AddComponent<Stamped>("mygame.stamped").Build());
    }

    private readonly record struct Choice(int? Target, int Other);

    [Fact]
    public void An_empty_nullable_field_hashes_apart_from_zero()
    {
        var model = new GameBuilder().AddComponent<Choice>("mygame.choice").AddServer(new NoSystems()).Build();
        ulong HashOf(Choice choice)
        {
            var world = model.Server().CreateWorld();
            var entity = world.Create(new EntityKey(Guid.AllBitsSet));
            world.Add(entity, choice);
            return CanonicalStateHasher.Hash(world);
        }

        Assert.NotEqual(HashOf(new Choice(null, 0)), HashOf(new Choice(0, 0)));
        Assert.Equal(HashOf(new Choice(null, 1)), HashOf(new Choice(null, 1)));
    }

    private sealed class NoSystems : IServerModule
    {
        public void Configure(ServerBuilder server)
        {
        }
    }

    [System(Name = "mygame.destroyer")]
    private sealed class Destroyer(EntityHandle[] target) : ISystem
    {
        public void Execute(in SystemContext context) => context.World.Destroy(target[0]);
    }

    private sealed class Destroying(EntityHandle[] target) : IServerModule
    {
        public void Configure(ServerBuilder server) => server.AddSystem(() => new Destroyer(target));
    }

    [Fact]
    public void A_module_system_cannot_destroy_what_it_did_not_declare()
    {
        var target = new EntityHandle[1];
        var model = new GameBuilder().Add<MiningShared>().AddServer(new Destroying(target)).Build();
        var world = model.Server().CreateWorld();
        (target[0], _) = Spawn(world, Copper);

        Assert.Throws<InvalidOperationException>(
            () => TestTick.Run(model.Server().CreateSystems(world), world, new CommandBuffer()));
        Assert.True(world.Entities.IsAlive(target[0]));
    }

    [Fact]
    public void A_program_orders_two_modules_that_do_not_know_each_other()
    {
        var model = Game().AddServer<SecondServer>().OrderSystems("mygame.second", "mygame.mining").Build();

        var systems = model.Server().CreateSystems(model.Server().CreateWorld());

        Assert.Equal([typeof(OreNodeSpawnSystem), typeof(StarterHammerSystem), typeof(SecondWriter), typeof(MiningSystem)], systems.Systems.Select(s => s.SystemType));
        var error = Assert.Throws<ModuleException>(
            () => Game().OrderSystems("mygame.mining", "mygame.nothing").Build());
        Assert.Contains("mygame.nothing", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Module_settings_reach_the_system()
    {
        var model = new GameBuilder()
            .Add<RpgShared>()
            .Add<MiningShared>()
            .AddServer(new MiningServer(new MiningOptions(ExperiencePerLevel: 10)))
            .Build();
        var world = model.Server().CreateWorld();
        var (player, node) = Spawn(world, Copper);
        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(player, 1, new Mine(node)));

        TestTick.Run(model.Server().CreateSystems(world), world, commands, Content(model));

        Assert.Equal(new MiningSkill(3, 5, 20), world.Read<MiningSkill>(player));
    }

    [Fact]
    public void Engine_components_keep_their_published_numbers()
    {
        var world = Game().Build().Server().CreateWorld();
        var columns = world.Components.All.ToDictionary(c => c.ComponentType, c => c.Id);

        // Fails when a component is added to the catalog and not to RpgShared.
        foreach (var schema in ComponentSchemaCatalog.All)
        {
            Assert.Contains(columns, c => c.Key.Name == schema.Name && c.Value == schema.Id);
        }

        Assert.Equal(ComponentSchemaCatalog.All.Length + 2, columns.Count);
        Assert.Equal(ComponentSchemaCatalog.All.Length + 1, columns[typeof(MiningSkill)]);
    }

    [Fact]
    public void Registration_order_changes_neither_numbers_nor_the_contract()
    {
        var one = Game().Build();
        var two = new GameBuilder().AddServer<MiningServer>().Add<MiningShared>().Add<RpgShared>().Build();

        Assert.Equal(one.ContractHash, two.ContractHash);
        Assert.Equal(one.Components.Names, two.Components.Names);
        Assert.NotEqual(one.ContractHash, new GameBuilder().Add<RpgShared>().Build().ContractHash);
    }

    [System(Name = "mygame.bonus", Phase = SystemPhase.PostSimulation, RunsBefore = ["rpg.progression"], Writes = [typeof(Progression)])]
    private sealed class BonusSystem : ISystem
    {
        public void Execute(in SystemContext context)
        {
        }
    }

    private sealed class Engine : IServerModule
    {
        public void Configure(ServerBuilder server) =>
            server.AddSystem<LevelingSystem>("rpg.leveling", "rpg.progression");
    }

    private sealed class Bonus : IServerModule
    {
        public void Configure(ServerBuilder server) => server.AddSystem<BonusSystem>();
    }

    [Fact]
    public void A_module_orders_itself_against_an_engine_system_by_name()
    {
        var model = new GameBuilder().Add<RpgShared>().AddServer<Engine>().AddServer<Bonus>().Build();

        var systems = model.Server().CreateSystems(model.Server().CreateWorld());

        Assert.Equal([typeof(BonusSystem), typeof(LevelingSystem)], systems.Systems.Select(s => s.SystemType));
    }

    [System(Name = "mygame.thief", Writes = [])]
    private sealed class UndeclaredWriter(EntityHandle[] target) : ISystem
    {
        public void Execute(in SystemContext context)
        {
            using var skill = context.World.Write<MiningSkill>(target[0]);
        }
    }

    private sealed class Thief(EntityHandle[] target) : IServerModule
    {
        public void Configure(ServerBuilder server) => server.AddSystem(() => new UndeclaredWriter(target));
    }

    [Fact]
    public void A_module_system_cannot_write_what_it_did_not_declare()
    {
        var target = new EntityHandle[1];
        var model = new GameBuilder().Add<MiningShared>().AddServer(new Thief(target)).Build();
        var world = model.Server().CreateWorld();
        (target[0], _) = Spawn(world, Copper);

        var error = Assert.Throws<InvalidOperationException>(
            () => TestTick.Run(model.Server().CreateSystems(world), world, new CommandBuffer()));

        Assert.Contains("typeof(MiningSkill)", error.Message, StringComparison.Ordinal);
    }

    private sealed class Zone(int value)
    {
        public int Value => value;
    }

    [System(Name = "mygame.zoned")]
    private sealed class ZonedSystem(Zone zone) : ISystem
    {
        public int Value => zone.Value;

        public void Execute(in SystemContext context)
        {
        }
    }

    private sealed class Zoned : IServerModule
    {
        public void Configure(ServerBuilder server) =>
            server.AddSystem((IServiceProvider services) => new ZonedSystem((Zone)services.GetService(typeof(Zone))!));
    }

    private sealed class Services(Zone zone) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(Zone) ? zone : null;
    }

    [Fact]
    public void A_system_can_be_built_from_zone_services()
    {
        var server = new GameBuilder().AddServer<Zoned>().Build().Server();

        var systems = server.CreateSystems(server.CreateWorld(), new Services(new Zone(4)));

        Assert.Equal(4, Assert.IsType<ZonedSystem>(Assert.Single(systems.Systems).Instance).Value);
        var error = Assert.Throws<ModuleException>(() => server.CreateSystems(server.CreateWorld()));
        Assert.Contains("Zoned", error.Message, StringComparison.Ordinal);
    }

    [Component("mygame.mining")]
    private readonly record struct OtherSkill(int Value);

    private sealed class Clash : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<OtherSkill>();
    }

    [System(Name = "mygame.second", Writes = [typeof(MiningSkill)])]
    private sealed class SecondWriter : ISystem
    {
        public void Execute(in SystemContext context)
        {
        }
    }

    private sealed class SecondServer : IServerModule
    {
        public void Configure(ServerBuilder server) => server.AddSystem<SecondWriter>();
    }

    [Fact]
    public void Mistakes_stop_startup_and_name_the_module()
    {
        Fails(() => new GameBuilder().Add<MiningShared>().Add<Clash>().Build(), "Clash", "mygame.mining", "MiningShared");
        Fails(() => new GameBuilder().Add<MiningShared>().Add<MiningShared>().Build(), "added twice");
        Fails(() => new GameBuilder().AddServer<MiningServer>().Build(), "MiningServer", "MiningSkill", "AddComponent");
        Fails(() => new GameBuilder().AddComponent<OtherSkill>("rpg.mine").Build(), "reserved");
        Fails(
            () => Game().AddServer<SecondServer>().Build(),
            "MiningServer",
            "SecondServer",
            "without an ordering");

        static void Fails(Func<object> build, params string[] words)
        {
            var error = Assert.Throws<ModuleException>(build);
            Assert.All(words, word => Assert.Contains(word, error.Message, StringComparison.Ordinal));
        }
    }

    private sealed class MiningWithoutCommand : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<MiningSkill>().AddComponent<OreNode>();
    }

    private sealed class Silent : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddCommand<Mine>();
    }

    [Fact]
    public void Commands_nothing_can_receive_are_reported()
    {
        var unregistered = Assert.Throws<ModuleException>(
            () => new GameBuilder().Add<RpgShared>().Add<MiningWithoutCommand>().AddServer<MiningServer>().Build());
        Assert.Contains("AddCommand", unregistered.Message, StringComparison.Ordinal);

        var unhandled = new GameBuilder().Add<Silent>().AddServer<Zoned>().Build();
        Assert.Contains("mygame.mine", Assert.Single(unhandled.Warnings), StringComparison.Ordinal);
    }

    private static readonly ContentId<OreDefinition> Copper = new(new Guid("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b"));
    private static readonly ContentId<OreDefinition> Iron = new(new Guid("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5c"));

    [Fact]
    public void The_ore_spawner_skips_blocked_and_out_of_bounds_tiles()
    {
        var model = Game().Build();
        var world = model.Server().CreateWorld();
        var content = SpawnContent();
        var boundary = new BuffersPhaseBoundary(world);
        SystemGraph graph = SystemGraph.Build(world.Components, model.Server().CreateDescriptors(), boundary);
        var context = new SystemContext(
            world,
            content,
            TickContext.Create(new Tick(1), new TickRate(30), content.Revision, 7),
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            new ZoneRandomStreams(7, TestMapCatalog.ZoneId),
            boundary.Commands,
            boundary.Events,
            boundary.Structural);

        graph.Execute(in context);

        EntityHandle? spawned = null;
        foreach (var handle in world.Query<OreNode>())
        {
            Assert.Null(spawned);
            spawned = handle;
        }

        Assert.NotNull(spawned);
        Assert.Equal(new TilePosition(3, 0), world.Read<Position>(spawned.Value).Tile);
    }

    private static ContentSnapshot SpawnContent()
    {
        var node = new NpcDefinition
        {
            Id = MiningContent.NodeDefinition,
            Name = new LocalizationKey("npc.ore_node.name"),
            Sprite = TestMapCatalog.AssetId,
            Behavior = NpcBehavior.Idle,
            Stats = StatBlock.Zero,
            Vitals = new CryBits.Content.Definitions.Vitals(1000, 0, 1000, 0),
            AggroRangeTiles = 0,
            MovementSpeed = 0,
            RespawnSeconds = 5,
        };
        var definitions = new DefinitionSet(
                DefinitionCatalog<ClassDefinition>.Empty,
                DefinitionCatalog<ItemDefinition>.Empty,
                new DefinitionCatalog<NpcDefinition>([node]),
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty)
            .With(new DefinitionCatalog<OreDefinition>(
            [
                new OreDefinition
                {
                    Id = Copper,
                    Name = new LocalizationKey("ore.copper.name"),
                    Experience = 25,
                },
            ]));
        MapCatalog catalog = TestMapCatalog.Create(
            new TileRect(0, 0, 4, 4),
            blocked: tile => tile == new TilePosition(2, 0));
        MapContent map = catalog.All[0];
        var spawns = new[] { new SpawnPoint(0, new TilePosition(1, 0), Direction.Down, SpawnKind.Player) };
        var maps = new MapCatalog(
        [
            new MapContent(map.Definition with { Spawns = [.. spawns] }, map.Chunks),
        ]);
        return new ContentSnapshot(
            new ContentRevision(new Guid(1, 0, 0, new byte[8])),
            ContentSchemaVersion.Current,
            definitions,
            maps,
            AssetCatalog.Empty,
            GameRules.Default,
            LocalizationSet.Empty);
    }

    private static ContentSnapshot Content(GameModel model)
    {
        var empty = ContentSnapshot.Empty.WithRevision(new ContentRevision(new Guid(1, 0, 0, new byte[8])));
        var folder = Path.Combine(AppContext.BaseDirectory, "content");
        return empty.WithDefinitions(model.LoadDefinitions(folder, empty.Definitions));
    }

    private static (EntityHandle Player, EntityHandle Node) Spawn(
        World world,
        ContentId<OreDefinition> ore,
        int tilesAway = 1)
    {
        var player = world.CreateExternal();
        world.Add(player, new MiningSkill(1, 0));
        var node = world.CreateExternal();
        world.Add(node, new OreNode(ore));
        if (world.Components.TryGet<Position>(out _))
        {
            world.Add(player, At(0));
            world.Add(node, At(tilesAway));
        }

        return (player, node);
    }

    [Component("test.probe")]
    private readonly record struct ProbeComponent(int Charge);

    private sealed class ProbeModule : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<ProbeComponent>();
    }

    private sealed class EmptyServerModule : IServerModule
    {
        public void Configure(ServerBuilder server)
        {
        }
    }

    [Fact]
    public void Engine_world_registers_every_published_component_from_the_single_list()
    {
        World world = World.CreateEngine();

        Assert.Equal(ComponentSchemaCatalog.All.Length, world.Components.All.Count);
        foreach (ComponentSchema schema in ComponentSchemaCatalog.All)
        {
            Assert.True(world.Components.TryGet(schema.Id, out IComponentColumn? column));
            Assert.Equal(schema.Name, column.ComponentType.Name);
        }
    }

    [Fact]
    public void Adding_a_test_component_needs_one_type_and_one_registration_without_changing_engine_hashes()
    {
        World baseline = World.CreateEngine();
        EntityHandle baseEntity = baseline.Create(new EntityKey(new Guid(1, 0, 0, new byte[8])));
        baseline.Add(baseEntity, At(0));
        ulong baselineHash = CanonicalStateHasher.Hash(baseline);

        GameModel model = new GameBuilder()
            .Add<RpgShared>()
            .Add<ProbeModule>()
            .AddServer<EmptyServerModule>()
            .Build();
        World extended = model.Server().CreateWorld();
        EntityHandle entity = extended.Create(new EntityKey(new Guid(1, 0, 0, new byte[8])));
        extended.Add(entity, At(0));

        // Same engine state hashes identically even when a new component is registered.
        Assert.Equal(baselineHash, CanonicalStateHasher.Hash(extended));

        // Structural add, hash, and structural remove all work from that single registration.
        var buffer = new StructuralCommandBuffer();
        buffer.AddComponent(new AddComponentCommand<ProbeComponent>(entity, new ProbeComponent(42)));
        buffer.Apply(extended);
        Assert.True(buffer.Rejections.IsEmpty);
        Assert.Equal(new ProbeComponent(42), extended.Read<ProbeComponent>(entity));
        Assert.NotEqual(baselineHash, CanonicalStateHasher.Hash(extended));

        ushort probeId = model.Components.NumberOf<ProbeComponent>();
        buffer.RemoveComponent(new RemoveComponentCommand(entity, probeId));
        buffer.Apply(extended);
        Assert.True(buffer.Rejections.IsEmpty);
        Assert.False(extended.Has<ProbeComponent>(entity));
        Assert.Equal(baselineHash, CanonicalStateHasher.Hash(extended));
    }

    [System(
        Name = "test.after_inventory",
        Phase = SystemPhase.Simulation,
        RunsAfter = ["rpg.inventory"],
        Writes = [typeof(ProbeComponent)])]
    private sealed class AfterInventorySystem : ISystem
    {
        public void Execute(in SystemContext context)
        {
        }
    }

    private sealed class AfterInventoryServer : IServerModule
    {
        public void Configure(ServerBuilder server) => server.AddSystem<AfterInventorySystem>();
    }

    [Fact]
    public void A_module_system_can_order_against_a_built_in_rpg_system_by_name()
    {
        GameModel model = new GameBuilder()
            .Add<RpgShared>()
            .Add<ProbeModule>()
            .AddServer<RpgServer>()
            .AddServer<AfterInventoryServer>()
            .Build();

        ServerModel server = model.Server();
        World world = server.CreateWorld();
        var services = new ZoneServiceProvider(
            new TradeRegistry(TradeRules.Default, TestMapCatalog.ZoneId, new InMemoryTradeJournal()),
            new PartyRegistry(PartyRules.Default, new InMemoryPartyStore()),
            new RecordingCharacterSnapshotSink(),
            server.EffectHandlers);

        SystemGraph graph = server.CreateSystems(world, services);
        int inventoryIndex = -1;
        int moduleIndex = -1;
        for (var i = 0; i < graph.Systems.Count; i++)
        {
            if (graph.Systems[i].SystemType == typeof(InventorySystem))
            {
                inventoryIndex = i;
            }
            else if (graph.Systems[i].SystemType == typeof(AfterInventorySystem))
            {
                moduleIndex = i;
            }
        }

        Assert.True(inventoryIndex >= 0);
        Assert.True(moduleIndex > inventoryIndex);
    }

    [Fact]
    public void Shuffling_RpgServer_registration_order_keeps_system_order_and_state_hash()
    {
        var scenario = HarnessFixtures.Scenario();
        HarnessWorld baselineWorld = scenario.CreateWorld();
        Type[] baselineOrder = [.. baselineWorld.Graph.Systems.Select(s => s.SystemType)];
        HarnessRunResult baseline = baselineWorld.Run(scenario.TickCount);

        GameModel reversedModel = new GameBuilder()
            .Add<RpgShared>()
            .AddServer(new RpgServer(items => items.Reverse()))
            .Build();
        HarnessWorld reversedWorld = scenario.CreateWorld(baselineWorld.Options with { Model = reversedModel });
        Type[] reversedOrder = [.. reversedWorld.Graph.Systems.Select(s => s.SystemType)];
        HarnessRunResult reversed = reversedWorld.Run(scenario.TickCount);

        GameModel shuffledModel = new GameBuilder()
            .Add<RpgShared>()
            .AddServer(new RpgServer(items =>
            {
                var copy = items.ToArray();
                var rng = CryBits.Core.Determinism.DeterministicRandom.Create(0x5EED_E033UL);
                for (var i = copy.Length - 1; i > 0; i--)
                {
                    int j = rng.NextInt32(i + 1);
                    (copy[i], copy[j]) = (copy[j], copy[i]);
                }

                return copy;
            }))
            .Build();
        HarnessWorld shuffledWorld = scenario.CreateWorld(baselineWorld.Options with { Model = shuffledModel });
        Type[] shuffledOrder = [.. shuffledWorld.Graph.Systems.Select(s => s.SystemType)];
        HarnessRunResult shuffled = shuffledWorld.Run(scenario.TickCount);

        Assert.Equal(baselineOrder, reversedOrder);
        Assert.Equal(baselineOrder, shuffledOrder);
        Assert.Equal(baseline.FinalHash, reversed.FinalHash);
        Assert.Equal(baseline.FinalHash, shuffled.FinalHash);
        Assert.Equal(baseline.TickHashes, reversed.TickHashes);
        Assert.Equal(baseline.TickHashes, shuffled.TickHashes);
    }
}
