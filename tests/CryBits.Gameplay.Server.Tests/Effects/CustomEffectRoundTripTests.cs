using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Tests.Compiler;
using CryBits.Content.Reading;
using CryBits.Content.Validation;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Inventory;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;
using Mining.Server;
using Mining.Shared;

namespace CryBits.Gameplay.Server.Tests.Effects;

/// <summary>
/// Proves a module effect stays open at every boundary: authored JSON, the compiled bundle, validation,
/// module server registration, and the deterministic effect system with a running handler.
/// </summary>
public sealed class CustomEffectRoundTripTests
{
    private static readonly ContentId<ItemDefinition> SampleItem = new(
        Guid.Parse("b1f3a2c4-5d6e-4f70-8a91-0b2c3d4e5f60")
    );

    /// <summary>The sample module item compiles with its custom effect, round-trips, validates, and knocks back.</summary>
    [Fact]
    public void Sample_module_knockback_item_round_trips_json_bundle_validation_and_system()
    {
        var registry = new GameBuilder().Add<RpgShared>().Add<MiningShared>().Build().Effects;
        var sampleRoot = Path.Combine(AppContext.BaseDirectory, "content");
        var sampleItems = JsonNode.Parse(
            File.ReadAllText(Path.Combine(sampleRoot, "definitions", "items", "mining.json"))
        )!["items"]!.AsArray();
        var sampleLocalization = JsonNode.Parse(File.ReadAllText(Path.Combine(sampleRoot, "localization", "en.json")))![
            "entries"
        ]!.AsObject();

        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            var items = definitions["items"]!.AsArray();
            foreach (var item in sampleItems)
            {
                items.Add(item!.DeepClone());
            }

            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();

            var assets = JsonNode.Parse(files.Authoring["assets.json"])!.AsObject();
            assets["assets"]!
                .AsArray()
                .Add(
                    new JsonObject
                    {
                        ["id"] = "3732bc89-e2cd-5f79-813c-d848c966c29f",
                        ["kind"] = "texture",
                        ["path"] = "textures/icon.png",
                    }
                );
            files.Authoring["assets.json"] = assets.ToJsonString();

            var localization = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.LocalizationPath])!.AsObject();
            var entries = localization["entries"]!.AsObject();
            foreach (var pair in sampleLocalization)
            {
                entries[pair.Key] = pair.Value!.DeepClone();
            }

            files.Authoring[CompilerTestWorkspace.LocalizationPath] = localization.ToJsonString();
        });

        var (bytes, result) = workspace.CompileToBytes(effects: registry);
        var read = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash, effects: registry);

        Assert.True(read.Success, read.Error?.Message);
        var validation = ContentValidator.Validate(read.Snapshot!, registry);
        Assert.True(validation.IsValid, string.Join("; ", validation.Diagnostics.Select(static d => d.Message)));
        Assert.True(read.Snapshot!.Definitions.Items.TryGet(SampleItem, out var item));
        Assert.Equal(new KnockbackEffect(2), Assert.Single(item.Effects));

        var model = new GameBuilder().Add<RpgShared>().Add<MiningShared>().AddServer<MiningServer>().Build();
        Assert.True(model.Server().EffectHandlers.Contains<KnockbackEffect>());
        Assert.Contains(typeof(Position), model.Server().EffectHandlers.Writes);

        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        world.Components.Register<VitalPools>(RpgShared.Model.Components.NumberOf<VitalPools>());
        world.Components.Register<InventoryState>(RpgShared.Model.Components.NumberOf<InventoryState>());
        var player = world.Create(new EntityKey(new Guid(1, 0, 0, new byte[8])));
        var map = new MapId(CompilerTestWorkspace.FirstMapId);
        world.Add(player, new Position(map, new TilePosition(1, 1).ToWorldCenter(), Direction.Right));
        world.Add(player, new VitalPools(100, 50, 100, 50));
        world.Add(player, InventoryState.Empty.WithSlot(0, new ItemStack(SampleItem, 1)));

        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<UseItem>(player, 1, new UseItem(0)));
        var events = new EventBuffer();
        events.BeginPhase();
        var context = new SystemContext(
            world,
            read.Snapshot,
            TickContext.Create(
                new Tick(1),
                new TickRate(30),
                read.Snapshot.Revision,
                CompilerTestWorkspace.ZoneId == Guid.Empty ? 1UL : 7UL
            ),
            new ZoneSpatialIndex(),
            new ZoneRandomStreams(7, new ZoneId(CompilerTestWorkspace.ZoneId)),
            commands,
            events,
            null
        );

        new InventorySystem().Execute(context);
        new EffectSystem(null, model.Server().EffectHandlers).Execute(context);
        events.EndPhase();

        Assert.True(world.Read<InventoryState>(player).GetSlot(0).IsEmpty);
        var position = world.Read<Position>(player);
        Assert.Equal(map, position.Map);
        Assert.Equal(new TilePosition(3, 1), position.Tile);
        var applied = Assert.Single(events.Read<EffectAppliedEvent>().ToArray());
        Assert.Equal(MiningEffects.KnockbackType, applied.Type.ToString());
        Assert.Equal(player, applied.Target);
    }

    /// <summary>A handler that writes a module component declares that write on the effect system descriptor.</summary>
    [Fact]
    public void Module_effect_handler_declares_its_component_write_for_enforced_graphs()
    {
        var model = new GameBuilder().Add<RpgShared>().Add<StaggerShared>().AddServer(new StaggerServer()).Build();
        var handlers = model.Server().EffectHandlers;
        var effectSystem = new EffectSystem(null, handlers);
        var descriptor = effectSystem.CreateDescriptor(enforceWrites: true);

        Assert.Contains(typeof(Stagger), descriptor.Writes);
        var world = model.Server().CreateWorld();
        var player = world.CreateExternal();
        world.Add(player, new Position(CoreMap, new TilePosition(1, 1).ToWorldCenter(), Direction.Down));
        world.Add(player, new Stagger(0));
        var commands = new CommandBuffer();
        commands.Add(new EffectRequest(player, player, new StaggerEffect(3)));
        var events = new EventBuffer();
        events.BeginPhase();
        var graph = SystemGraph.Build(
            world.Components,
            [
                new SystemDescriptor(
                    effectSystem,
                    SystemPhase.Simulation,
                    reads: [.. descriptor.Reads],
                    writes: [.. descriptor.Writes],
                    enforceWrites: true
                ),
            ]
        );
        var content = ContentSnapshot.Empty.WithRevision(new ContentRevision(new Guid(2, 0, 0, new byte[8])));
        graph.Execute(
            new SystemContext(
                world,
                content,
                TickContext.Create(new Tick(1), new TickRate(30), content.Revision, 7),
                new ZoneSpatialIndex(),
                new ZoneRandomStreams(7, StaggerZone),
                commands,
                events,
                null
            )
        );
        events.EndPhase();

        Assert.Equal(new Stagger(3), world.Read<Stagger>(player));
        Assert.Single(events.Read<EffectAppliedEvent>().ToArray());
    }

    private static readonly MapId CoreMap = new(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"));
    private static readonly ZoneId StaggerZone = new(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000002"));

    [Component("mygame.stagger")]
    private readonly record struct Stagger(int Ticks);

    private sealed record StaggerEffect(int Ticks) : Effect
    {
        public override string Type => "mygame.stagger";
    }

    private sealed class StaggerHandler : IEffectHandler<StaggerEffect>
    {
        public bool Apply(EffectContext context, StaggerEffect effect)
        {
            using var stagger = context.World.Write<Stagger>(context.Target);
            stagger.Value = new Stagger(effect.Ticks);
            return true;
        }
    }

    private sealed class StaggerShared : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<Stagger>();
    }

    private sealed class StaggerServer : IServerModule
    {
        public void Configure(ServerBuilder server) =>
            server.AddEffectHandler(new StaggerHandler(), writes: [typeof(Stagger)]);
    }
}
