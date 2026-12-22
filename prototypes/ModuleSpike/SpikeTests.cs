using System.Diagnostics;
using System.Runtime.Loader;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Input;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Systems.Progression;
using CryBits.Simulation.Zones;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModuleSpike.Api;
using ModuleSpike.Game;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Assets;
using CryBits.Content.Localization;
using CryBits.Content.Rules;
using Xunit;
using Vitals = CryBits.Simulation.Contracts.Components.Vitals;

namespace ModuleSpike;

public sealed class SpikeTests(ITestOutputHelper output)
{
    private static readonly TickContext Context =
        TickContext.Create(new Tick(1), new TickRate(20), new ContentRevision(new Guid(1, 0, 0, new byte[8])), 7);

    private static GameBuilder MiningGame() => new GameBuilder()
        .Add<ProgressionShared>()
        .AddServer<ProgressionServer>()
        .Add<MiningShared>()
        .AddServer<MiningServer>()
        .AddClient<MiningClient>();

    [Fact]
    public void A_registered_game_runs_the_new_and_the_existing_feature()
    {
        var model = MiningGame().Build();
        var world = model.CreateWorld();
        var systems = model.Server().CreateSystems(world);
        var (player, node) = Spawn(world);

        var binding = model.Client().Binding<Mine>("Mine");
        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(player, binding.Create(new InputContext(node))));
        commands.Add(new AllocateStatCommand(player, 1, AttributeKind.Strength));
        Run(systems, world, commands, new EventBuffer());

        Assert.Equal(InputControl.E, binding.Key);
        Assert.Equal(5, world.Read<Mining>(player).Experience);
        Assert.Equal(1, world.Read<Progression>(player).Strength);
        Assert.Equal(3, model.Client().Value<Mining, int>("mining.level").Read(world.Read<Mining>(player)));
    }

    [Fact]
    public void Registration_order_changes_neither_numbers_nor_the_contract()
    {
        var one = MiningGame().Build();
        var two = new GameBuilder()
            .AddClient<MiningClient>()
            .AddServer<MiningServer>()
            .Add<MiningShared>()
            .AddServer<ProgressionServer>()
            .Add<ProgressionShared>()
            .Build();

        Assert.Equal(one.ContractHash, two.ContractHash);
        Assert.Equal(one.Components.NumberOf<Mining>(), two.Components.NumberOf<Mining>());
        Assert.Equal(
            one.Server().CreateSystems(one.CreateWorld()).Systems.Select(s => s.SystemType),
            two.Server().CreateSystems(two.CreateWorld()).Systems.Select(s => s.SystemType));
    }

    [Fact]
    public void Two_different_games_live_in_one_process()
    {
        var mining = MiningGame().Build();
        var plain = new GameBuilder().Add<ProgressionShared>().AddServer<ProgressionServer>().Build();

        Assert.NotEqual(mining.ContractHash, plain.ContractHash);
        Assert.Single(plain.Server().CreateSystems(plain.CreateWorld()).Systems);
        Assert.Equal(2, mining.Server().CreateSystems(mining.CreateWorld()).Systems.Count);
        Assert.Throws<KeyNotFoundException>(() => plain.Components.NumberOf<Mining>());
    }

    [Component("mygame.mining")]
    private readonly record struct OtherMining(int Value);

    private sealed class Clash : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<OtherMining>();
    }

    [System(Writes = [typeof(Mining)])]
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
        Fails(() => new GameBuilder().Add<MiningShared>().Add<Clash>(), "Clash", "mygame.mining", "MiningShared");
        Fails(() => new GameBuilder().Add<MiningShared>().Add<MiningShared>(), "added twice");
        Fails(() => new GameBuilder().AddServer<MiningServer>().Build(), "MiningServer", "Mining");
        Fails(() => new GameBuilder().AddClient<MiningClient>().Build(), "MiningClient", "AddCommand");
        Fails(
            () => new GameBuilder().Add<MiningShared>().AddServer<MiningServer>().AddServer<SecondServer>().Build(),
            "MiningServer",
            "SecondServer",
            "without an ordering");

        static void Fails(Func<object> build, params string[] words)
        {
            var error = Assert.Throws<ModuleException>(build);
            Assert.All(words, word => Assert.Contains(word, error.Message, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Lookups_do_not_allocate()
    {
        var model = MiningGame().Build();
        var world = model.CreateWorld();
        var (player, _) = Spawn(world);
        var client = model.Client();
        _ = Read();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            _ = Read();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        int Read() => model.Components.NumberOf<Mining>() + model.Commands.NumberOf<Mine>()
            + client.Value<Mining, int>("mining.level").Read(world.Read<Mining>(player));
    }

    [Fact]
    public void A_compiled_script_loads_through_the_same_builder()
    {
        const string source = """
            using ModuleSpike.Api;
            public static class MagicChest
            {
                [EventScript("magic_chest")]
                public static void Open(EventContext e)
                {
                    if (e.Level < 10) { e.Say("locked"); return; }
                    e.Give("iron_sword");
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Append(typeof(EventContext).Assembly.Location)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "scripts",
            [CSharpSyntaxTree.ParseText(source, path: "scripts/MagicChest.cs", cancellationToken: TestContext.Current.CancellationToken)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics));

        var load = new AssemblyLoadContext("scripts", isCollectible: true);
        bytes.Position = 0;
        var model = new GameBuilder().AddScripts(load.LoadFromStream(bytes)).Build();

        var chest = new EventContext(12);
        model.Server().Scripts["magic_chest"](chest);
        Assert.Equal("iron_sword", chest.Given);
        load.Unload();
    }

    [Fact]
    public void Benchmark_registered_systems_against_a_fixed_list()
    {
        const int players = 1000;
        var model = MiningGame().Build();

        var registered = model.CreateWorld();
        var fixedWorld = new World();
        fixedWorld.Components.Register<EquipmentState>(1);
        fixedWorld.Components.Register<Mining>(2);
        fixedWorld.Components.Register<OreNode>(3);
        fixedWorld.Components.Register<PlayerProfile>(4);
        fixedWorld.Components.Register<Progression>(5);
        fixedWorld.Components.Register<Vitals>(6);

        var a = Prepare(registered, model.Server().CreateSystems(registered));
        var b = Prepare(fixedWorld, SystemGraph.Build(
            fixedWorld.Components,
            [SystemDescriptor.FromInstance(new LevelingSystem()), SystemDescriptor.FromInstance(new MiningSystem())]));

        double best = double.MaxValue, bestFixed = double.MaxValue;
        long bytes = 0, bytesFixed = 0;
        for (var round = 0; round < 50; round++)
        {
            (var time, bytes) = Measure(a);
            best = Math.Min(best, time);
            (time, bytesFixed) = Measure(b);
            bestFixed = Math.Min(bestFixed, time);
        }

        output.WriteLine($"{players} miners per tick, best of 50: registered {best:F1} us / {bytes} B, fixed {bestFixed:F1} us / {bytesFixed} B");
        Assert.Equal(bytesFixed, bytes);

        static (SystemGraph, World, CommandBuffer, EventBuffer) Prepare(World world, SystemGraph systems)
        {
            var commands = new CommandBuffer();
            for (var i = 0; i < players; i++)
            {
                var (player, node) = Spawn(world);
                commands.Add(new PlayerCommand<Mine>(player, new Mine(node)));
            }

            return (systems, world, commands, new EventBuffer());
        }

        static (double Microseconds, long Bytes) Measure((SystemGraph Systems, World World, CommandBuffer Commands, EventBuffer Events) zone)
        {
            const int ticks = 200;
            var before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < ticks; i++)
            {
                Run(zone.Systems, zone.World, zone.Commands, zone.Events);
                zone.World.Changes.Clear();
            }

            return (clock.Elapsed.TotalMicroseconds / ticks, (GC.GetAllocatedBytesForCurrentThread() - before) / ticks);
        }
    }

    private static (EntityHandle Player, EntityHandle Node) Spawn(World world)
    {
        var player = world.CreateExternal();
        world.Add(player, new Mining(3, 0));
        world.Add(player, new Progression(0, 1, 1000, 0, 0, 0, 0, 0));
        world.Add(player, new Vitals(10, 10, 10, 10));
        world.Add(player, default(PlayerProfile));
        var node = world.CreateExternal();
        world.Add(node, new OreNode(5));
        return (player, node);
    }

    private static void Run(SystemGraph systems, World world, CommandBuffer commands, EventBuffer events) =>
        systems.Execute(new SystemContext(
            world,
            EmptyContent,
            Context,
            Spatial,
            Journal,
            new ZoneRandomStreams(Context.WorldSeed, new ZoneId(new Guid(2, 0, 0, new byte[8]))),
            commands,
            events,
            null));

    private static readonly ContentSnapshot EmptyContent = new(
        Context.ContentRevision,
        ContentSchemaVersion.Current,
        DefinitionSet.Empty,
        MapCatalog.Empty,
        AssetCatalog.Empty,
        GameRules.Default,
        LocalizationSet.Empty);

    private static readonly ZoneSpatialIndex Spatial = new();

    private static readonly ReplicationJournal Journal = new();
}
