using System.Buffers;
using CryBits.Client.Modules;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using Mining.Client;
using Mining.Server;
using Mining.Shared;
using Xunit;

namespace CryBits.Server.Tests.Modules;

/// <summary>Proves a mining command and its event cross the wire between the client and server codecs.</summary>
public sealed class ModuleWireTests
{
    private static readonly ContentId<OreDefinition> Copper =
        new(new Guid("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b"));

    private static readonly ContentId<NpcDefinition> OreNodeDefinition =
        new(new Guid("0198f2d4-6c1a-7b3e-9d20-0000000000a1"));

    private static GameModel Model() => new GameBuilder()
        .Add<RpgShared>()
        .Add<MiningShared>()
        .AddServer<MiningServer>()
        .AddClient<MiningClient>()
        .Build();

    private static ContentSnapshot Content()
    {
        var content = ReplicationTestKit.NewContent();
        var node = new NpcDefinition
        {
            Id = OreNodeDefinition,
            Name = new LocalizationKey("npc.ore_node.name"),
            Sprite = ReplicationTestKit.NpcSprite,
            Behavior = NpcBehavior.Idle,
            Stats = StatBlock.Zero,
            Vitals = new CryBits.Content.Definitions.Vitals(1000, 0, 1000, 0),
            AggroRangeTiles = 0,
            MovementSpeed = 0,
            RespawnSeconds = 5,
        };
        var npcs = new DefinitionCatalog<NpcDefinition>([.. content.Definitions.Npcs.Items, node]);
        var definitions = new DefinitionSet(
                content.Definitions.Classes,
                content.Definitions.Items,
                npcs,
                content.Definitions.Shops,
                content.Definitions.Tilesets)
            .With(new DefinitionCatalog<OreDefinition>(
            [
                new OreDefinition
                {
                    Id = Copper,
                    Name = new LocalizationKey("ore.copper.name"),
                    Experience = 25,
                },
            ]));
        return content.WithDefinitions(definitions);
    }

    [Fact]
    public void A_mining_command_and_event_travel_client_to_server_to_client()
    {
        GameModel model = Model();
        ContentSnapshot content = Content();
        var world = model.Server().CreateWorld();
        var zone = new ZoneState(
            ReplicationTestKit.ZoneId,
            world,
            content,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            worldSeed: 7);
        var interest = new InterestManager(new InterestPolicy(2));
        interest.RegisterZone(zone);
        SessionId session = ReplicationTestKit.NewSession(1);
        var state = new ObserverState();
        state.EnterZone(zone.Id);
        EntityHandle player = ReplicationTestKit.NewPlayer(zone, 10, 10, "Miner");
        ObserverInterest observer = interest.RegisterObserver(
            session,
            zone.Id,
            player,
            world.Read<Position>(player));
        EntityHandle node = ReplicationTestKit.NewNpc(zone, 11, 10, OreNodeDefinition);
        world.Add(node, new OreNode(Copper));
        interest.SyncFrom(session, state, world.Read<Position>(player));
        var visible = new List<EntityHandle>();
        _ = interest.Query(session, visible);

        // Client side: the binding makes a Mine command naming the target's session alias.
        Assert.True(observer.Aliases.TryGetAlias(player, out WireEntityId actorAlias));
        Assert.True(observer.Aliases.TryGetAlias(node, out WireEntityId nodeAlias));
        var encoder = new ModuleCommandEncoder(model);
        Assert.True(encoder.TryEncode(
            typeof(Mine),
            new Mine(new EntityHandle(nodeAlias.Value, 1)),
            out ushort contract,
            out byte[] commandPayload));

        var messageWriter = new ArrayBufferWriter<byte>(64);
        var command = new ModuleCommand(actorAlias.Value, 1, contract, commandPayload);
        Assert.True(MessageRegistry.TryWrite(MessageIds.ModuleCommand, command, messageWriter));

        // Server side: ingress decodes the envelope into the typed command buffer of the tick boundary.
        var accumulator = new TickEventAccumulator();
        var events = new ModuleEventDispatcher(model);
        events.RegisterCaptures(accumulator);
        var boundary = new BuffersPhaseBoundary(world, accumulator);
        var decoder = new GameplayCommandMessageDecoder(
            interest,
            modules: new ModuleCommandDecoder(model));
        CommandDecodeStatus status = decoder.Decode(
            new CommandFrame(
                session,
                zone.Id,
                player,
                1,
                MessageChannel.Commands,
                MessageIds.ModuleCommand,
                messageWriter.WrittenMemory),
            boundary.Commands);
        Assert.Equal(CommandDecodeStatus.Decoded, status);
        PlayerCommand<Mine> decoded = Assert.Single(boundary.Commands.Get<PlayerCommand<Mine>>().ToArray());
        Assert.Equal(player, decoded.Actor);
        Assert.Equal(node, decoded.Command.Node);

        // Server tick: the module system mines, emits a player event, and the fan-out frames it.
        SystemGraph graph = SystemGraph.Build(world.Components, model.Server().CreateDescriptors(), boundary);
        var tick = new Tick(1);
        var context = new SystemContext(
            world,
            content,
            TickContext.Create(tick, new TickRate(30), content.Revision, 7),
            zone.Spatial,
            zone.Journal,
            zone.Random,
            boundary.Commands,
            boundary.Events,
            boundary.Structural);
        graph.Execute(in context);

        Assert.Equal(new MiningSkill(1, 25, 21), world.Read<MiningSkill>(player));
        var sent = new List<ModuleEvent>();
        events.Dispatch(observer, player, accumulator, (ulong)tick.Value, sent.Add);
        ModuleEvent emitted = Assert.Single(sent);
        Assert.Equal(ModuleEventDispatcher.PlayerAudience, emitted.Audience);
        Assert.Equal(actorAlias.Value, emitted.Target);

        // Client side: the event decoder turns the payload back into the module event.
        var eventDecoder = new ModuleEventDecoder(model);
        Assert.True(eventDecoder.TryDecode(emitted.Contract, emitted.Payload.Span, null, out object? decodedEvent));
        var mined = Assert.IsType<Mined>(decodedEvent);
        Assert.Equal(1, mined.Level);
        Assert.Equal(25, mined.ExperienceGained);
        Assert.Equal(Copper, mined.Ore);
    }
}
