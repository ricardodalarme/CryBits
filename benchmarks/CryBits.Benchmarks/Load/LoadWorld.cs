using System.Buffers;
using System.Globalization;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Persistence.Records;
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
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Modules;
using CryBits.Simulation.State;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CryBits.Benchmarks.Load;

/// <summary>One composed production server tick with its headless players, ready to step.</summary>
internal sealed class LoadWorld : IAsyncDisposable
{
    /// <summary>The chunk grid edge of the benchmark map.</summary>
    private const int ChunksPerSide = 16;

    /// <summary>The edge of one chunk in tiles.</summary>
    private const int ChunkTiles = 32;

    private readonly HeadlessSessionManager _sessions = new();
    private readonly ServerMetrics _metrics = new();
    private readonly SessionCommandQueue _queue;
    private readonly InMemoryPersistenceWorker _worker = new();
    private readonly SessionActor[] _actors;
    private readonly CountingSessionTransport[] _transports;
    private readonly WireEntityId[] _aliases;
    private readonly uint[] _sequences;
    private readonly uint[] _lastAcked;
    private readonly FrameWriter[] _writers;
    private long _tick;

    private LoadWorld(LoadScenario scenario)
    {
        _actors = new SessionActor[scenario.Players];
        _transports = new CountingSessionTransport[scenario.Players];
        _aliases = new WireEntityId[scenario.Players];
        _sequences = new uint[scenario.Players];
        _lastAcked = new uint[scenario.Players];
        _writers = new FrameWriter[scenario.Players];
        _queue = new SessionCommandQueue(Math.Max(1024, scenario.Players * 4));
    }

    /// <summary>The composed tick host.</summary>
    internal TickLoop Host { get; private set; } = null!;

    /// <summary>The benchmark zone.</summary>
    internal ZoneState Zone { get; private set; } = null!;

    /// <summary>The interest manager the host replicates from.</summary>
    internal InterestManager Interest { get; private set; } = null!;

    /// <summary>The session of the first player.</summary>
    internal SessionId FirstSession => _actors[0].Id;

    /// <summary>Snapshot bytes sent since the last reset.</summary>
    internal long SnapshotBytes => _transports.Sum(static transport => transport.SnapshotBytes);

    /// <summary>Snapshots sent since the last reset.</summary>
    internal long SnapshotCount => _transports.Sum(static transport => transport.SnapshotCount);

    /// <summary>Character saves handed to the persistence worker.</summary>
    internal long SavesSubmitted => _worker.Submitted;

    /// <summary>Builds the server, spawns the players and acknowledges their first keyframe.</summary>
    /// <param name="scenario">The players and their layout.</param>
    /// <returns>The ready world.</returns>
    internal static async Task<LoadWorld> CreateAsync(LoadScenario scenario)
    {
        var self = new LoadWorld(scenario);
        await self.BuildAsync(scenario).ConfigureAwait(false);
        return self;
    }

    /// <summary>Runs the next authoritative tick.</summary>
    internal void ExecuteTick() => _ = Host.Execute(new Tick(++_tick));

    /// <summary>Resets the transport counters.</summary>
    internal void ResetCounters()
    {
        foreach (var transport in _transports)
        {
            transport.ResetCounters();
        }
    }

    /// <summary>Queues one move per player, alternating left and right.</summary>
    internal void QueueMoves()
    {
        var heading = (_tick & 1) == 0 ? Heading.Left.Value : Heading.Right.Value;
        for (var index = 0; index < _actors.Length; index++)
        {
            var sequence = ++_sequences[index];
            Queue(
                index,
                MessageIds.Move,
                new Move(_aliases[index].Value, sequence, heading, MovementMode.Walk),
                sequence
            );
        }
    }

    private static readonly ushort AttackContract = ContractOfAttack();

    private static ushort ContractOfAttack()
    {
        var finder = new AttackFinder();
        new GameBuilder().Add<RpgShared>().Build().VisitCommands(finder);
        return finder.Number;
    }

    private sealed class AttackFinder : IContractVisitor
    {
        public ushort Number { get; private set; }

        public void Contract<T>(string name, ushort number)
            where T : struct, IWireContract<T>
        {
            if (typeof(T) == typeof(Attack))
            {
                Number = number;
            }
        }
    }

    /// <summary>Queues one attack per player on the player next to it.</summary>
    internal void QueueAttacks()
    {
        for (var index = 0; index < _actors.Length; index++)
        {
            var sequence = ++_sequences[index];
            var target = _aliases[index ^ 1];
            var attack = WireContract.ToBytes(new Attack(new EntityHandle(target.Value, 1)));
            Queue(
                index,
                MessageIds.ModuleCommand,
                new ModuleCommand(_aliases[index].Value, sequence, AttackContract, attack),
                sequence
            );
        }
    }

    /// <summary>Acknowledges the newest snapshot of every player so deltas follow.</summary>
    internal void Acknowledge()
    {
        if (!Host.Replicator.TryGetBuilder(BenchmarkContent.ZoneId, out var builder))
        {
            return;
        }

        for (var index = 0; index < _actors.Length; index++)
        {
            if (!builder.TryGetLedger(_actors[index].Id, out var ledger) || ledger.NextSequence <= 1)
            {
                continue;
            }

            var latest = ledger.NextSequence - 1;
            if (latest > _lastAcked[index])
            {
                _actors[index].Observer.AcknowledgeSnapshot(latest);
                _lastAcked[index] = latest;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync().ConfigureAwait(false);
        foreach (var actor in _sessions.Live)
        {
            await actor.DisposeAsync().ConfigureAwait(false);
        }

        _metrics.Dispose();
        _queue.Dispose();
    }

    private void Queue<TMessage>(int index, ushort messageId, TMessage message, uint sequence)
        where TMessage : struct
    {
        var writer = _writers[index];
        writer.Payload.Clear();
        if (!MessageRegistry.TryWrite(messageId, message, writer.Payload))
        {
            throw new InvalidOperationException($"Message {messageId} is not registered.");
        }

        writer.Frame.Clear();
        FrameCodec.Write(
            writer.Frame,
            FrameCodec.CreateHeader(
                messageId,
                FrameFlags.None,
                MessageChannel.Commands,
                sequence,
                writer.Payload.WrittenSpan
            ),
            writer.Payload.WrittenSpan
        );

        if (
            !_queue.TryEnqueue(
                new SessionCommand(_actors[index].Id, ChannelKind.Commands, sequence, writer.Frame.WrittenMemory)
            )
        )
        {
            throw new InvalidOperationException($"The command queue refused player {index} at tick {_tick}.");
        }
    }

    private async Task BuildAsync(LoadScenario scenario)
    {
        var content = BenchmarkContent.Create(ChunksPerSide);
        var options = new ServerOptions
        {
            TickRate = 30,
            SnapshotRate = 30,
            MaxSessions = Math.Max(1000, scenario.Players * 2),
            InterestRadiusChunks = 2,
            ZoneIds = [BenchmarkContent.ZoneId.Value.ToString("D", CultureInfo.InvariantCulture)],
        };

        var rate = new TickRate(options.TickRate);
        var persistence = new TickCharacterPersistence(
            _worker,
            rate,
            new TickPersistenceOptions { Capacity = Math.Max(1024, scenario.Players * 2), DebounceSeconds = 1 }
        );
        var readiness = new ContentHost();
        var snapshots = new SnapshotService();
        var world = new WorldRuntime(readiness, snapshots);
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = ProductionServerZoneLayout.Create(
            options,
            persistence,
            tradeJournal: persistence.Trades,
            partyRegistry: parties,
            content: content,
            itemCustody: persistence.Ledger
        );
        readiness.Publish(content);

        var interest = Interest = new InterestManager(new InterestPolicy(options.InterestRadiusChunks));
        var decoder = new GameplayCommandMessageDecoder(interest);
        var spawnRequests = new CharacterSpawnQueue(Math.Max(512, scenario.Players * 2));
        var spawner = new CharacterSpawner(CharacterSpawnHooks.Create(parties));
        Host = TickLoopBuilder.Build(
            _sessions,
            world,
            readiness,
            layout,
            interest,
            _queue,
            decoder,
            persistence,
            snapshots,
            new ManualMonotonicClock(),
            _metrics,
            Options.Create(options),
            NullLoggerFactory.Instance,
            tickMetrics: new TickMetrics(),
            presence: null,
            spawnRequests: spawnRequests,
            spawner: spawner,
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
            moderation: null
        );

        // The first tick builds the production zone before any session or character exists.
        ExecuteTick();
        Zone = world.FindZone(BenchmarkContent.ZoneId)
            ?? throw new InvalidOperationException("The production layout did not build the benchmark zone.");

        var handles = new EntityHandle[scenario.Players];
        for (var index = 0; index < scenario.Players; index++)
        {
            var tile = Placement(index, scenario.Clustered);
            var record = BenchmarkContent.CreateRecord(index, tile);
            var spawn = new CharacterSpawnRequest(record, new EntityKey(record.Id), AccessLevel: 0);

            var spawned = spawner.Spawn(Zone, content, spawn, new Tick(_tick));
            if (spawned.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Player {index} could not spawn: {spawned.Error.Code} {spawned.Error.Message}"
                );
            }

            handles[index] = spawned.Value;
            _transports[index] = new CountingSessionTransport();
            _actors[index] = await CreateActiveActorAsync(index, record, _queue, _transports[index])
                .ConfigureAwait(false);
            _sessions.Add(_actors[index]);
            _writers[index] = new FrameWriter();
        }

        // The second tick sends each observer its baseline keyframe.
        ExecuteTick();
        Acknowledge();

        for (var index = 0; index < scenario.Players; index++)
        {
            if (
                !Interest.TryGetObserver(_actors[index].Id, out var observer)
                || !observer.Aliases.TryGetAlias(handles[index], out var alias)
                || alias.IsNone
            )
            {
                throw new InvalidOperationException($"Player {index} received no wire alias after its keyframe.");
            }

            _aliases[index] = alias;
        }
    }

    private static TilePosition Placement(int index, bool clustered)
    {
        if (clustered)
        {
            // One 32x32-tile chunk fits all 500 players, so every observer sees every entity.
            const int ClusterChunk = 7;
            var x = (ClusterChunk * ChunkTiles) + (index % ChunkTiles);
            var y = (ClusterChunk * ChunkTiles) + (index / ChunkTiles % ChunkTiles);
            return new TilePosition(x, y);
        }

        var slots = ChunksPerSide * ChunksPerSide;
        var chunk = index % slots;
        var layer = index / slots;
        var chunkX = chunk % ChunksPerSide;
        var chunkY = chunk / ChunksPerSide;
        return new TilePosition(
            (chunkX * ChunkTiles) + (ChunkTiles / 2) + (layer * 4),
            (chunkY * ChunkTiles) + (ChunkTiles / 2)
        );
    }

    private static async Task<SessionActor> CreateActiveActorAsync(
        int index,
        CharacterRecord record,
        SessionCommandQueue queue,
        CountingSessionTransport transport
    )
    {
        var actor = new SessionActor(
            new SessionId(BenchmarkContent.DeterministicGuid(3, index)),
            new BenchmarkServerClock(),
            new SessionFrames(transport),
            new NoopDrainSteps(),
            queue,
            new AlwaysEntryGate(),
            new SessionTimeoutOptions(),
            inboxCapacity: 32,
            snapshots: transport
        );

        var spawn = new CharacterSpawnRequest(record, new EntityKey(record.Id), AccessLevel: 0);

        actor.TryEnqueue(new SessionMessage.TransportAccepted());
        actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(record.AccountId));
        actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        actor.TryEnqueue(new SessionMessage.CharacterSelected(record.Id));
        await actor.ProcessAllAsync().ConfigureAwait(false);
        if (!await actor.AttachCharacterAsync(spawn).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"The session of {record.NameDisplay} did not attach its character.");
        }

        actor.TryEnqueue(new SessionMessage.ContentLoaded());
        await actor.ProcessAllAsync().ConfigureAwait(false);
        actor.TryEnqueue(
            new SessionMessage.ZoneReadyReceived(
                new ZoneReady(BenchmarkContent.ZoneId.Value, BenchmarkContent.Revision.Value)
            )
        );
        await actor.ProcessAllAsync().ConfigureAwait(false);
        if (actor.State != SessionState.Active)
        {
            throw new InvalidOperationException($"The session of {record.NameDisplay} stayed in {actor.State}.");
        }

        return actor;
    }

    /// <summary>Reusable frame and payload buffers for one headless client.</summary>
    private sealed class FrameWriter
    {
        internal ArrayBufferWriter<byte> Payload { get; } = new(64);

        internal ArrayBufferWriter<byte> Frame { get; } = new(128);
    }
}
