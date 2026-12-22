using System.Buffers;
using CryBits.Client.Modules;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Events;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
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

/// <summary>A test-only module event naming an entity, to prove unresolved handles are never sent.</summary>
[Event("test.touched")]
public readonly partial record struct Touched(EntityHandle Node, int Value);

/// <summary>A test-only module event with a string, to prove an oversized payload is skipped.</summary>
[Event("test.big")]
public readonly partial record struct Big(string Text);

/// <summary>Registers the test-only module events.</summary>
public sealed class TestEventModule : IGameModule
{
    public void Configure(GameBuilder game) => game
        .AddEvent<Touched>()
        .AddEvent<Big>();
}

/// <summary>Boundary and negative cases for module commands, events, and audiences.</summary>
public sealed class ModuleWireBoundaryTests
{
    private static readonly ContentId<OreDefinition> Copper =
        new(new Guid("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b"));

    private static GameModel Model() => new GameBuilder()
        .Add<RpgShared>()
        .Add<MiningShared>()
        .Add<TestEventModule>()
        .AddServer<MiningServer>()
        .AddClient<MiningClient>()
        .Build();

    private static ContentSnapshot Content()
    {
        var content = ReplicationTestKit.NewContent();
        var node = new NpcDefinition
        {
            Id = MiningContent.NodeDefinition,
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
    public void A_module_command_naming_another_actor_is_unauthorized()
    {
        var harness = new Harness();
        uint actor = harness.ActorAlias;
        uint other = harness.NodeAlias;

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            harness.Decode(
                new ModuleCommand(other, 1, harness.MineContract, harness.MinePayload(actor, other)),
                1));

        Assert.Equal(CommandRejectionReason.Unauthorized, exception.Reason);
    }

    [Fact]
    public void A_module_command_sequence_must_match_its_frame()
    {
        var harness = new Harness();
        uint actor = harness.ActorAlias;

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            harness.Decode(
                new ModuleCommand(actor, 2, harness.MineContract, harness.MinePayload(actor, harness.NodeAlias)),
                1));

        Assert.Equal(CommandRejectionReason.InvalidSequence, exception.Reason);
    }

    [Fact]
    public void A_truncated_module_payload_is_malformed()
    {
        var harness = new Harness();

        CommandDecodeStatus status = harness.Decode(
            new ModuleCommand(harness.ActorAlias, 1, harness.MineContract, new byte[] { 1 }),
            1);

        Assert.Equal(CommandDecodeStatus.MalformedPayload, status);
    }

    [Fact]
    public void An_unknown_module_contract_number_is_malformed()
    {
        var harness = new Harness();

        CommandDecodeStatus status = harness.Decode(
            new ModuleCommand(harness.ActorAlias, 1, ushort.MaxValue, harness.MinePayload(harness.ActorAlias, harness.NodeAlias)),
            1);

        Assert.Equal(CommandDecodeStatus.MalformedPayload, status);
    }

    [Fact]
    public void An_unknown_module_target_alias_is_an_unknown_target()
    {
        var harness = new Harness();

        CommandValidationException exception = Assert.Throws<CommandValidationException>(() =>
            harness.Decode(
                new ModuleCommand(
                    harness.ActorAlias,
                    1,
                    harness.MineContract,
                    harness.MinePayload(harness.ActorAlias, 999_999)),
                1));

        Assert.Equal(CommandRejectionReason.UnknownTarget, exception.Reason);
        Assert.Empty(harness.Boundary.Commands.Get<PlayerCommand<Mine>>().ToArray());
    }

    [Fact]
    public void A_module_command_carries_its_sequence_into_the_player_command()
    {
        var harness = new Harness();

        CommandDecodeStatus status = harness.Decode(
            new ModuleCommand(
                harness.ActorAlias,
                4,
                harness.MineContract,
                harness.MinePayload(harness.ActorAlias, harness.NodeAlias)),
            4);

        Assert.Equal(CommandDecodeStatus.Decoded, status);
        PlayerCommand<Mine> decoded = Assert.Single(harness.Boundary.Commands.Get<PlayerCommand<Mine>>().ToArray());
        Assert.Equal(4u, decoded.Sequence);
        Assert.Equal(harness.Node, decoded.Command.Node);
    }

    [Fact]
    public void A_dead_player_gets_a_command_rejection_instead_of_a_silent_skip()
    {
        var harness = new Harness();
        ReplicationTestKit.SetVitals(harness.Zone, harness.Player, 0);
        harness.Boundary.Commands.Add(new PlayerCommand<Mine>(harness.Player, 9, new Mine(harness.Node)));

        harness.Run(new SystemDescriptor(new MiningSystem(new MiningOptions()), SystemPhase.Simulation));

        CommandRejectedEvent rejection = Assert.Single(harness.Accumulator.Read<CommandRejectedEvent>().ToArray());
        Assert.Equal(harness.Player, rejection.Actor);
        Assert.Equal(9u, rejection.Sequence);
        Assert.Equal(CommandRejectionReason.InvalidState, rejection.Reason);
        Assert.Equal(new MiningSkill(1, 0), harness.Zone.World.Read<MiningSkill>(harness.Player));
    }

    [Fact]
    public void A_to_player_event_is_not_sent_to_a_bystander()
    {
        var harness = new Harness(withBystander: true);
        harness.Boundary.Commands.Add(new PlayerCommand<Mine>(harness.Player, 1, new Mine(harness.Node)));
        harness.Run(new SystemDescriptor(new MiningSystem(new MiningOptions()), SystemPhase.Simulation));

        var toActor = new List<ModuleEvent>();
        var toBystander = new List<ModuleEvent>();
        harness.Events.Dispatch(harness.Observer, harness.Player, harness.Accumulator, 1, toActor.Add);
        harness.Events.Dispatch(harness.Bystander!, harness.BystanderPlayer, harness.Accumulator, 1, toBystander.Add);

        ModuleEvent emitted = Assert.Single(toActor);
        Assert.Equal(ModuleEventAudience.Player, emitted.Audience);
        Assert.Equal(harness.ActorAlias, emitted.Target);
        Assert.Empty(toBystander);
    }

    [Fact]
    public void A_to_zone_event_reaches_every_observer_with_the_zone_audience()
    {
        var harness = new Harness(withBystander: true);
        harness.Run(new SystemDescriptor(new EmitZoneSystem(), SystemPhase.Simulation));

        var first = new List<ModuleEvent>();
        var second = new List<ModuleEvent>();
        harness.Events.Dispatch(harness.Observer, harness.Player, harness.Accumulator, 1, first.Add);
        harness.Events.Dispatch(harness.Bystander!, harness.BystanderPlayer, harness.Accumulator, 1, second.Add);

        ModuleEvent one = Assert.Single(first);
        ModuleEvent two = Assert.Single(second);
        Assert.Equal(ModuleEventAudience.Zone, one.Audience);
        Assert.Equal(0u, one.Target);
        Assert.Equal(ModuleEventAudience.Zone, two.Audience);
        Assert.Equal(0u, two.Target);
    }

    [Fact]
    public void An_event_with_an_unaliased_entity_is_skipped_for_that_observer()
    {
        var harness = new Harness();
        EntityHandle far = ReplicationTestKit.NewNpc(harness.Zone, 50, 50, MiningContent.NodeDefinition);
        harness.Run(new SystemDescriptor(new EmitTouchedSystem(far), SystemPhase.Simulation));

        var sent = new List<ModuleEvent>();
        harness.Events.Dispatch(harness.Observer, harness.Player, harness.Accumulator, 1, sent.Add);

        Assert.Empty(sent);
    }

    [Fact]
    public void An_oversized_event_payload_is_skipped()
    {
        var harness = new Harness();
        harness.Run(new SystemDescriptor(new EmitBigSystem(new string('x', 5000)), SystemPhase.Simulation));

        var sent = new List<ModuleEvent>();
        harness.Events.Dispatch(harness.Observer, harness.Player, harness.Accumulator, 1, sent.Add);

        Assert.Empty(sent);
    }

    [Fact]
    public async Task An_oversized_module_event_envelope_is_not_sent()
    {
        var harness = new Harness();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);
        var oversized = new ModuleEvent(
            harness.MineContract,
            0,
            ModuleEventAudience.Zone,
            1,
            new byte[FrameCodec.MaxControlPayloadLength]);

        Assert.False(await emitter.EmitModuleAsync(oversized, TestContext.Current.CancellationToken));
        Assert.Empty(frames.Sent);
        Assert.Equal(1, emitter.SkippedEventCount);
        Assert.Equal(0, emitter.EmittedEventCount);
    }

    private sealed class Harness
    {
        public Harness(bool withBystander = false)
        {
            Model = Model();
            Content = Content();
            Zone = new ZoneState(
                ReplicationTestKit.ZoneId,
                Model.Server().CreateWorld(),
                Content,
                new ZoneSpatialIndex(),
                new ReplicationJournal(),
                worldSeed: 7);
            Interest = new InterestManager(new InterestPolicy(2));
            Interest.RegisterZone(Zone);
            var session = ReplicationTestKit.NewSession(1);
            var state = new ObserverState();
            state.EnterZone(Zone.Id);
            Player = ReplicationTestKit.NewPlayer(Zone, 10, 10, "Miner");
            Observer = Interest.RegisterObserver(session, Zone.Id, Player, Zone.World.Read<Position>(Player));
            Node = ReplicationTestKit.NewNpc(Zone, 11, 10, MiningContent.NodeDefinition);
            Zone.World.Add(Node, new OreNode(Copper));
            Interest.SyncFrom(session, state, Zone.World.Read<Position>(Player));
            var visible = new List<EntityHandle>();
            _ = Interest.Query(session, visible);

            if (withBystander)
            {
                var bystanderSession = ReplicationTestKit.NewSession(2);
                var bystanderState = new ObserverState();
                bystanderState.EnterZone(Zone.Id);
                BystanderPlayer = ReplicationTestKit.NewPlayer(Zone, 12, 10, "Bystander");
                Bystander = Interest.RegisterObserver(
                    bystanderSession,
                    Zone.Id,
                    BystanderPlayer,
                    Zone.World.Read<Position>(BystanderPlayer));
                Interest.SyncFrom(bystanderSession, bystanderState, Zone.World.Read<Position>(BystanderPlayer));
                _ = Interest.Query(bystanderSession, visible);
            }

            Accumulator = new TickEventAccumulator();
            Events = new ModuleEventDispatcher(Model);
            Events.RegisterCaptures(Accumulator);
            Boundary = new BuffersPhaseBoundary(Zone.World, Accumulator);
            Decoder = new GameplayCommandMessageDecoder(Interest, modules: new ModuleCommandDecoder(Model));
            Assert.True(Observer.Aliases.TryGetAlias(Player, out WireEntityId actorAlias));
            Assert.True(Observer.Aliases.TryGetAlias(Node, out WireEntityId nodeAlias));
            ActorAlias = actorAlias.Value;
            NodeAlias = nodeAlias.Value;
            var encoder = new ModuleCommandEncoder(Model);
            Assert.True(encoder.TryEncode(typeof(Mine), new Mine(default), out ushort contract, out _));
            MineContract = contract;
        }

        public GameModel Model { get; }

        public ContentSnapshot Content { get; }

        public ZoneState Zone { get; }

        public InterestManager Interest { get; }

        public ObserverInterest Observer { get; }

        public EntityHandle Player { get; }

        public EntityHandle Node { get; }

        public ObserverInterest? Bystander { get; }

        public EntityHandle BystanderPlayer { get; }

        public uint ActorAlias { get; }

        public uint NodeAlias { get; }

        public ushort MineContract { get; }

        public TickEventAccumulator Accumulator { get; }

        public ModuleEventDispatcher Events { get; }

        public BuffersPhaseBoundary Boundary { get; }

        public GameplayCommandMessageDecoder Decoder { get; }

        public byte[] MinePayload(uint actorAlias, uint nodeAlias)
        {
            var encoder = new ModuleCommandEncoder(Model);
            Assert.True(encoder.TryEncode(
                typeof(Mine),
                new Mine(new EntityHandle(nodeAlias, 1)),
                out _,
                out byte[] payload));
            _ = actorAlias;
            return payload;
        }

        public CommandDecodeStatus Decode(ModuleCommand message, uint frameSequence)
        {
            var body = new ArrayBufferWriter<byte>();
            Assert.True(MessageRegistry.TryWrite(MessageIds.ModuleCommand, message, body));
            return Decoder.Decode(
                new CommandFrame(
                    ReplicationTestKit.NewSession(1),
                    ReplicationTestKit.ZoneId,
                    Player,
                    frameSequence,
                    MessageChannel.Commands,
                    MessageIds.ModuleCommand,
                    body.WrittenMemory),
                Boundary.Commands);
        }

        public void Run(SystemDescriptor descriptor)
        {
            SystemGraph graph = SystemGraph.Build(Zone.World.Components, [descriptor], Boundary);
            var context = new SystemContext(
                Zone.World,
                Content,
                TickContext.Create(new Tick(1), new TickRate(30), Content.Revision, 7),
                Zone.Spatial,
                Zone.Journal,
                Zone.Random,
                Boundary.Commands,
                Boundary.Events,
                Boundary.Structural);
            graph.Execute(in context);
        }
    }

    private sealed class EmitZoneSystem : ISystem
    {
        public void Execute(in SystemContext context) =>
            context.Events?.Emit(new ToZone<Mined>(new Mined(1, 0, 25, Copper)));
    }

    private sealed class EmitTouchedSystem(EntityHandle node) : ISystem
    {
        public void Execute(in SystemContext context) =>
            context.Events?.Emit(new ToZone<Touched>(new Touched(node, 1)));
    }

    private sealed class EmitBigSystem(string text) : ISystem
    {
        public void Execute(in SystemContext context) =>
            context.Events?.Emit(new ToZone<Big>(new Big(text)));
    }

    private sealed class RecordingFrames : ISessionFrames
    {
        public List<(ushort MessageId, MessageChannel Channel, byte[] Payload)> Sent { get; } = [];

        public ValueTask SendProtocolErrorAsync(
            CryBits.Networking.Errors.ProtocolErrorCode code,
            string detail,
            CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SendAuthResultRefusalAsync(ushort errorCode, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SendAsync(
            ushort messageId,
            MessageChannel channel,
            ReadOnlyMemory<byte> payload,
            CancellationToken cancellationToken = default)
        {
            Sent.Add((messageId, channel, payload.ToArray()));
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
