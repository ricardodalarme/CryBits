using System.Buffers;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Server.Accounts;
using CryBits.Server.Metrics;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Tests.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.State;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// A probe system that applies the movement commands ingress bound, so an end-to-end test can observe a
/// real world change instead of a decoded buffer.
/// </summary>
/// <remarks>
/// It is the smallest honest stand-in for the movement system the gameplay layer owns: it reads the typed
/// command the decoder produced, applies one tile, and records what it moved. The tick, the ingress, the
/// decoder, the journal, and replication are all the production path.
/// </remarks>
[System(Phase = SystemPhase.Simulation, Writes = [typeof(Position)])]
internal sealed class MoveCommandProbeSystem : ISystem
{
    /// <summary>The handles whose position the last tick moved.</summary>
    public List<EntityHandle> Moved { get; } = [];

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        foreach (var command in commands.Get<MoveCommand>())
        {
            if (!context.World.Has<Position>(command.Actor))
            {
                continue;
            }

            var (dx, dy) = Offset(new Contracts.Movement.Free.Heading(command.Heading).Facing);
            using var writer = context.World.Write<Position>(command.Actor);
            var position = writer.Value;
            var tile = new TilePosition(position.Tile.X + dx, position.Tile.Y + dy);
            writer.Value = position with { World = tile.ToWorld() };
            Moved.Add(command.Actor);
        }
    }

    private static (int X, int Y) Offset(Direction direction) =>
        direction switch
        {
            Direction.Up => (0, -1),
            Direction.Right => (1, 0),
            Direction.Down => (0, 1),
            Direction.Left => (-1, 0),
            _ => (0, 0),
        };
}

/// <summary>A probe system that emits a dialogue fact for each player on every enabled tick.</summary>
/// <remarks>
/// The fan-out has to route a dialogue fact only to the player it names. This probe produces facts in
/// the real phase buffer so the routing rule is exercised through the whole tick pipeline.
/// </remarks>
[System(Phase = SystemPhase.Simulation, Reads = [typeof(PlayerProfile)])]
internal sealed class DialogueFactProbeSystem : ISystem
{
    /// <summary>Initializes the probe.</summary>
    /// <param name="speaker">The speaker identity on the fact.</param>
    /// <param name="dialogue">The conversation identity on the fact.</param>
    /// <param name="node">The node index on the fact.</param>
    /// <param name="choices">The offered-choices bitmask on the fact.</param>
    public DialogueFactProbeSystem(
        ContentId<NpcDefinition> speaker,
        ContentId<DialogueDefinition> dialogue,
        int node,
        int choices
    )
    {
        Speaker = speaker;
        Dialogue = dialogue;
        Node = node;
        Choices = choices;
    }

    /// <summary>Gets the speaker identity on the fact.</summary>
    public ContentId<NpcDefinition> Speaker { get; }

    /// <summary>Gets the conversation identity on the fact.</summary>
    public ContentId<DialogueDefinition> Dialogue { get; }

    /// <summary>Gets the node index on the fact.</summary>
    public int Node { get; }

    /// <summary>Gets the offered-choices bitmask on the fact.</summary>
    public int Choices { get; }

    /// <summary>Gets or sets a value indicating whether the probe emits facts.</summary>
    public bool Enabled { get; set; }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var events = context.Events;
        if (!Enabled || events is null)
        {
            return;
        }

        foreach (var handle in context.World.Query<PlayerProfile>())
        {
            events.Emit(new DialogueShownEvent(handle, Speaker, Dialogue, Node, Choices, context.Tick.Tick));
            events.Emit(new DialogueClosedEvent(handle, context.Tick.Tick));
        }
    }
}

/// <summary>A probe system that throws on its first tick and succeeds afterwards.</summary>
/// <remarks>
/// A per-zone fault aborts the tick and discards the zone, which the host rebuilds from content (ADR-069);
/// the rebuilt zone runs the next tick.
/// </remarks>
[System(Phase = SystemPhase.Simulation)]
internal sealed class ThrowingProbeSystem : ISystem
{
    /// <summary>The number of times the system ran.</summary>
    public int Calls { get; private set; }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        Calls++;

        if (Calls == 1)
        {
            throw new InvalidOperationException("The probe system fails its first tick on purpose.");
        }
    }
}

/// <summary>A probe system that turns chat commands into the real chat facts.</summary>
/// <remarks>
/// <para>
/// The chat system's validation is covered by its own W4-I tests; this probe exists so a replication test can
/// produce a fact about a chosen entity without re-declaring the whole validation graph. It emits exactly the
/// event the production system emits, through the same phase buffer.
/// </para>
/// <para>
/// A private command resolves its target name exactly like the production system: the emitted fact carries the
/// recipient's durable key, which is what makes the fan-out's audience rule testable.
/// </para>
/// </remarks>
[System(Phase = SystemPhase.Simulation, Reads = [typeof(PlayerProfile), typeof(Position)])]
internal sealed class ChatFactProbeSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var commands = context.Commands;
        if (commands is null)
        {
            return;
        }

        foreach (var command in commands.Get<PlayerCommand<SendChat>>())
        {
            var target =
                command.Command.Channel == ChatChannel.Private
                && TryResolve(context.World, FixedString64.From(command.Command.TargetName), out var recipient)
                    ? recipient
                    : EntityKey.Empty;

            context.Events?.Emit(
                new ChatMessageEvent(
                    command.Actor,
                    command.Command.Channel,
                    FixedString256.From(command.Command.Message),
                    context.Tick.Tick,
                    target
                )
            );
        }
    }

    /// <summary>Finds the live player whose durable name matches the command target.</summary>
    private static bool TryResolve(World world, FixedString64 name, out EntityKey key)
    {
        key = EntityKey.Empty;

        if (name.IsEmpty)
        {
            return false;
        }

        foreach (var handle in world.Query<PlayerProfile>())
        {
            if (world.Read<PlayerProfile>(handle).Name.Equals(name))
            {
                key = world.Entities.Key(handle);
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// A probe system that emits the fact types the fan-out deliberately does not deliver.
/// </summary>
/// <remarks>
/// A death, a respawn and a rejection that name no entity: the batch carries them and nothing is framed.
/// </remarks>
[System(Phase = SystemPhase.Simulation)]
internal sealed class SuppressedFactProbeSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var events = context.Events;
        if (events is null)
        {
            return;
        }

        events.Emit(new EntityDiedEvent(EntityHandle.None, null, context.Tick.Tick));
        events.Emit(new EntityRespawnedEvent(EntityHandle.None, default, context.Tick.Tick));
        events.Emit(
            new CommandRejectedEvent(EntityHandle.None, 1, CommandRejectionReason.InvalidState, context.Tick.Tick)
        );
    }
}

/// <summary>A zone layout that hands the host the zones a test defines.</summary>
internal sealed class TestServerZoneLayout : IZoneLayout
{
    private readonly Func<ZoneDefinition, int, ZoneDefinition>? _rebuild;
    private readonly Func<ZoneId, MapId, ZoneDefinition>? _copy;

    public TestServerZoneLayout(
        IReadOnlyList<ZoneDefinition> zones,
        Func<ZoneDefinition, int, ZoneDefinition>? rebuild = null,
        Func<ZoneId, MapId, ZoneDefinition>? copy = null
    )
    {
        _copy = copy;
        Zones = zones;
        _rebuild = rebuild;
    }

    /// <inheritdoc />
    public IReadOnlyList<ZoneDefinition> Zones { get; }

    /// <inheritdoc />
    public ZoneDefinition? CreateCopy(ZoneId zone, MapId map) => _copy?.Invoke(zone, map);

    /// <inheritdoc />
    public ZoneDefinition Rebuild(ZoneDefinition definition, int restart) =>
        _rebuild is not null
            ? _rebuild(definition, restart)
            : throw new InvalidOperationException(
                "This test layout declares no rebuild strategy; supply a fresh zone/world factory and a rebuild callback."
            );
}

/// <summary>
/// One composed server graph: real zone, interest, ingress, decoder, host, and persistence boundary.
/// </summary>
/// <remarks>
/// Every layer is the production type. The only fakes are the session manager (the transport accept loop is
/// not what these tests exercise), the persistence worker (it owns a background loop so the test can prove a
/// durable write never runs on the tick thread), and the monotonic clock (the test drives ticks explicitly).
/// </remarks>
internal sealed class RuntimeHarness : IDisposable
{
    private readonly bool _usesSubmittedLayout;
    private readonly ZoneState _initialZone;
    private readonly ZoneState? _initialSecondZone;
    private long _tick;

    public RuntimeHarness(
        int radiusChunks = 2,
        SnapshotBandwidthPolicy? budget = null,
        SnapshotClientFlowPolicy? flowPolicy = null,
        TickPersistenceOptions? persistenceOptions = null,
        IReadOnlyList<ISystem>? systems = null,
        ulong worldSeed = 7,
        bool withSecondZone = false,
        int? aliasCapacity = null,
        ILoggerFactory? loggerFactory = null,
        TickMetrics? tickMetrics = null,
        IZoneLayout? layout = null,
        int? eventBatchCapacity = null,
        ISessionPresenceSink? presence = null,
        PartyRegistry? parties = null,
        int snapshotRate = 30
    )
    {
        Content = ReplicationTestKit.NewContent();
        ZoneId = TestData.Zone;
        _initialZone = ReplicationTestKit.NewZone(Content, zoneId: ZoneId);
        SecondZoneId = new ZoneId(Guid.Parse("12121212-1212-1212-1212-121212121212"));
        _initialSecondZone = withSecondZone ? ReplicationTestKit.NewZone(Content, zoneId: SecondZoneId) : null;
        _usesSubmittedLayout = layout is not null;
        Readiness = new ContentHost();
        Snapshots = new SnapshotService();
        World = new WorldRuntime(Readiness, Snapshots);
        if (!_usesSubmittedLayout)
        {
            _ = World.AdoptZone(_initialZone);
            if (_initialSecondZone is not null)
            {
                _ = World.AdoptZone(_initialSecondZone);
            }
        }

        Metrics = new ServerMetrics();
        Interest = new InterestManager(new InterestPolicy(radiusChunks, budget: budget));
        Queue = new SessionCommandQueue(256);
        Worker = new LoopbackPersistenceWorker();
        Persistence = new TickCharacterPersistence(
            Worker,
            new TickRate(30),
            persistenceOptions ?? new TickPersistenceOptions { DebounceSeconds = 1 }
        );
        Sessions = new TestSessionManager();
        Decoder = new GameplayCommandMessageDecoder(Interest, new ModuleCommandDecoder(RpgServer.CreateDefaultGame()));
        Probe = new MoveCommandProbeSystem();

        var scheduled = systems ?? [Probe];
        var descriptors = new List<SystemDescriptor>(scheduled.Count);
        foreach (var system in scheduled)
        {
            descriptors.Add(SystemDescriptor.FromInstance(system));
        }

        var definitions = new List<ZoneDefinition>(2)
        {
            ZoneDefinition.Create(ZoneId, worldSeed, descriptors, content =>
                World.FindZone(ZoneId) ?? ReplicationTestKit.NewZone(content, zoneId: ZoneId)
            ),
        };

        if (_initialSecondZone is not null)
        {
            definitions.Add(
                ZoneDefinition.Create(SecondZoneId, worldSeed, descriptors, content =>
                    World.FindZone(SecondZoneId) ?? ReplicationTestKit.NewZone(content, zoneId: SecondZoneId)
                )
            );
        }

        var composed = layout ?? new TestServerZoneLayout([.. definitions], (definition, _) => definition);

        Host = TickLoopBuilder.Build(
            Sessions,
            World,
            Readiness,
            composed,
            Interest,
            Queue,
            Decoder,
            Persistence,
            Snapshots,
            new ManualMonotonicClock(),
            Metrics,
            Microsoft.Extensions.Options.Options.Create(
                new ServerOptions { TickRate = 30, SnapshotRate = snapshotRate }
            ),
            loggerFactory ?? NullLoggerFactory.Instance,
            tickMetrics: tickMetrics ?? new TickMetrics(),
            presence: presence,
            spawnRequests: new CharacterSpawnQueue(),
            spawner: new CharacterSpawner(),
            moduleEvents: new ModuleEventDispatcher(RpgServer.CreateDefaultGame()),
            parties: parties,
            adminTeleports: new AdminTeleportQueue(),
            recorder: null,
            gameDay: null,
            claims: null,
            variables: null,
            states: new SavedStates([]),
            game: RpgServer.CreateDefaultGame().Server(),
            deletedCharacters: null,
            online: null,
            staffProfiles: null,
            moderation: null,
            tuning: new TickTuning
            {
                FlowPolicy = flowPolicy,
                AliasCapacity = aliasCapacity ?? InterestManager.DefaultAliasCapacity,
                EventBatchCapacity = eventBatchCapacity ?? TickEventAccumulator.DefaultCapacity,
            }
        );

        Readiness.Publish(Content);
    }

    /// <summary>The zone the host simulates.</summary>
    public ZoneId ZoneId { get; }

    /// <summary>The zone state the layout supplies, resolved to the currently adopted instance.</summary>
    public ZoneState Zone => World.FindZone(ZoneId) ?? _initialZone;

    /// <summary>
    /// The zone the host actually ticks: the harness's own zone, or the first zone the submitted layout built.
    /// </summary>
    /// <remarks>
    /// A production layout builds its zone from its own factory, so a test that submits one has to spawn into
    /// the zone the host adopted. The first tick creates it; calling this before a tick is a test bug and
    /// fails loudly instead of silently using the unused harness zone.
    /// </remarks>
    public ZoneState LiveZone
    {
        get
        {
            if (!_usesSubmittedLayout)
            {
                return Zone;
            }

            if (Host.Directory.Zones.Count == 0)
            {
                throw new InvalidOperationException(
                    "The submitted layout has not built a zone yet; run one tick before spawning into LiveZone."
                );
            }

            return Host.Directory.Zones[0].Zone;
        }
    }

    /// <summary>The optional second zone the layout supplies.</summary>
    public ZoneId SecondZoneId { get; }

    /// <summary>The optional second zone state, or <see langword="null"/> when the harness has one zone.</summary>
    public ZoneState? SecondZone =>
        _initialSecondZone is null ? null : World.FindZone(SecondZoneId) ?? _initialSecondZone;

    /// <summary>The live content snapshot.</summary>
    public ContentSnapshot Content { get; }

    /// <summary>The content readiness seam the agent publishes into.</summary>
    public ContentHost Readiness { get; }

    /// <summary>The entry-gate baseline seam.</summary>
    public SnapshotService Snapshots { get; }

    /// <summary>The zone runtime.</summary>
    public WorldRuntime World { get; }

    /// <summary>The server metrics.</summary>
    public ServerMetrics Metrics { get; }

    /// <summary>The tick-thread interest manager.</summary>
    public InterestManager Interest { get; }

    /// <summary>The ordered command queue the actors write to.</summary>
    public SessionCommandQueue Queue { get; }

    /// <summary>The persistence worker fake that owns a background loop.</summary>
    public LoopbackPersistenceWorker Worker { get; }

    /// <summary>The tick persistence boundary.</summary>
    public TickCharacterPersistence Persistence { get; }

    /// <summary>The session registry fake.</summary>
    public TestSessionManager Sessions { get; }

    /// <summary>The bound gameplay decoder.</summary>
    public GameplayCommandMessageDecoder Decoder { get; }

    /// <summary>The probe system that applies movement commands.</summary>
    public MoveCommandProbeSystem Probe { get; }

    /// <summary>The composed tick host under test.</summary>
    public TickLoop Host { get; }

    /// <summary>The last tick the harness ran.</summary>
    public Tick CurrentTick => new(_tick);

    /// <summary>Spawns the session's character entity and returns its handle.</summary>
    /// <param name="x">The tile column.</param>
    /// <param name="y">The tile row.</param>
    /// <param name="key">The durable key; the session player key when omitted.</param>
    /// <param name="name">The character's display name, which a private chat addressee resolves.</param>
    /// <returns>The zone-local handle.</returns>
    public EntityHandle SpawnPlayer(int x = 10, int y = 10, EntityKey? key = null, string name = "Hero")
    {
        var handle = ReplicationTestKit.NewPlayer(LiveZone, x, y, name, key ?? IngressTestKit.PlayerKey);
        _ = LiveZone.World.Add(handle, default(Gameplay.Shared.Quests.QuestLog));
        return handle;
    }

    /// <summary>Creates an active session and registers it with the manager fake.</summary>
    /// <param name="record">The character record; the shared test character when omitted.</param>
    /// <param name="key">The entity key the spawn binds; the session player key when omitted.</param>
    /// <param name="supportsUnreliableSnapshots">
    /// Whether the fake transport advertises the unreliable snapshot lane.
    /// </param>
    /// <returns>The joined session.</returns>
    public async Task<JoinedSession> JoinAsync(
        Persistence.Records.CharacterRecord? record = null,
        EntityKey? key = null,
        bool supportsUnreliableSnapshots = false
    )
    {
        record ??= TestData.Character();
        var sessionId = new SessionId(Guid.CreateVersion7());
        var transport = new RecordingTransport { SupportsUnreliableSnapshots = supportsUnreliableSnapshots };

        var actor = new SessionActor(
            sessionId,
            new FakeServerClock(),
            new SessionFrames(transport),
            new RecordingDrainSteps(),
            Queue,
            new FakeEntryGate { Baselines = { ZoneId.Value } },
            new SessionTimeoutOptions(),
            inboxCapacity: 32,
            snapshots: transport
        );

        var spawn = TestSpawns.Spawn(record, key ?? IngressTestKit.PlayerKey);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(record.AccountId));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(record.Id));
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        Assert.True(await actor.AttachCharacterAsync(spawn, TestContext.Current.CancellationToken));
        actor.TryEnqueue(new SessionMessage.ContentLoaded());
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        actor.TryEnqueue(
            new SessionMessage.ZoneReadyReceived(new ZoneReady(record.State.Zone.Value, Guid.CreateVersion7()))
        );
        await actor.ProcessAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SessionState.Active, actor.State);
        Sessions.Live.Add(actor);

        return new JoinedSession(actor, transport);
    }

    /// <summary>Runs one authoritative tick.</summary>
    /// <returns>What the tick did.</returns>
    public TickResult Tick()
    {
        _tick++;
        return Host.Execute(new Tick(_tick));
    }

    /// <summary>Encodes and frames one generated command payload.</summary>
    /// <param name="messageId">The declared message id.</param>
    /// <param name="payload">The generated message.</param>
    /// <param name="sequence">The per-channel frame sequence; one when omitted.</param>
    /// <returns>The complete frame bytes.</returns>
    public static ReadOnlyMemory<byte> FrameCommand(ushort messageId, object payload, uint sequence = 1) =>
        Frame(messageId, MessageChannel.Commands, payload, sequence);

    /// <summary>Encodes and frames one generated control payload.</summary>
    /// <param name="messageId">The declared message id.</param>
    /// <param name="payload">The generated message.</param>
    /// <param name="sequence">The per-channel frame sequence; one when omitted.</param>
    /// <returns>The complete frame bytes.</returns>
    public static ReadOnlyMemory<byte> FrameControl(ushort messageId, object payload, uint sequence = 1) =>
        Frame(messageId, MessageChannel.Control, payload, sequence);

    /// <summary>Queues one framed command for a session, as the actor would.</summary>
    /// <param name="session">The joined session.</param>
    /// <param name="frame">The complete frame bytes.</param>
    /// <param name="sequence">The actor's monotonic command sequence.</param>
    /// <param name="channel">The transport channel the payload arrived on.</param>
    /// <returns><see langword="true"/> when the queue accepted it.</returns>
    public bool QueueCommand(
        JoinedSession session,
        ReadOnlyMemory<byte> frame,
        uint sequence,
        ChannelKind channel = ChannelKind.Commands
    ) => Queue.TryEnqueue(new SessionCommand(session.Id, channel, sequence, frame));

    private static ReadOnlyMemory<byte> Frame(ushort messageId, MessageChannel channel, object payload, uint sequence)
    {
        var writer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(messageId, payload, writer));

        var framed = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, channel, sequence, writer.WrittenSpan),
            writer.WrittenSpan
        );

        return framed.WrittenMemory;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Metrics.Dispose();
    }
}

/// <summary>One session joined to the harness zone.</summary>
internal sealed class JoinedSession
{
    public JoinedSession(SessionActor actor, RecordingTransport transport)
    {
        Actor = actor;
        Transport = transport;
    }

    /// <summary>The session actor.</summary>
    public SessionActor Actor { get; }

    /// <summary>The outbound transport that records every queued payload.</summary>
    public RecordingTransport Transport { get; }

    /// <summary>The session identity.</summary>
    public SessionId Id => Actor.Id;

    /// <summary>The snapshot payloads queued on the snapshot channel.</summary>
    public IReadOnlyList<byte[]> Snapshots =>
        [.. Transport.Sent.Where(entry => entry.Channel == ChannelKind.Snapshots).Select(entry => entry.Payload)];

    /// <summary>The framed payloads queued on the control channel.</summary>
    public IReadOnlyList<byte[]> ControlFrames =>
        [.. Transport.Sent.Where(entry => entry.Channel == ChannelKind.Control).Select(entry => entry.Payload)];

    /// <summary>The framed payloads queued on the bulk channel.</summary>
    public IReadOnlyList<byte[]> BulkFrames =>
        [.. Transport.Sent.Where(entry => entry.Channel == ChannelKind.Bulk).Select(entry => entry.Payload)];
}
