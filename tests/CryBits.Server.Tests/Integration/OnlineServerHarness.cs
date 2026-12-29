using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Security;
using CryBits.Networking.Versioning;
using CryBits.Persistence.Records;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin;
using CryBits.Server.Metrics;
using CryBits.Server.Moderation;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Sessions.Handshake;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Tests.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.State;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Tests.Integration;

/// <summary>Counts accepted attack requests for the online handshake harness.</summary>
[System(Phase = SystemPhase.Simulation)]
internal sealed class AttackCommandProbeSystem : ISystem
{
    /// <summary>The attacking handles recorded since the system started.</summary>
    public List<EntityHandle> Attacked { get; } = [];

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Commands is null)
        {
            return;
        }

        foreach (var command in context.Commands.Get<PlayerCommand<Attack>>())
        {
            Attacked.Add(command.Actor);
        }
    }
}

/// <summary>
/// Persists enqueued character records through the fake repository and records the stored versions.
/// </summary>
internal sealed class RepositoryWriteWorker : ICharacterPersistenceWorker
{
    private readonly FakeCharacterRepository _repository;
    private readonly List<(CharacterRecord Record, bool DisconnectPriority)> _pending = [];

    public RepositoryWriteWorker(FakeCharacterRepository repository)
    {
        _repository = repository;
    }

    /// <summary>The records handed to the worker before the flush.</summary>
    public List<(CharacterRecord Record, bool DisconnectPriority)> Enqueued { get; } = [];

    /// <summary>The records stored by the last flush, in write order.</summary>
    public List<CharacterRecord> Written { get; } = [];

    /// <inheritdoc />
    public int SavedCount => Written.Count;

    /// <inheritdoc />
    public int FailedCount { get; private set; }

    /// <inheritdoc />
    public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public bool TryEnqueue(CharacterRecord record, bool disconnectPriority)
    {
        Enqueued.Add((record, disconnectPriority));
        lock (_pending)
        {
            _pending.Add((record, disconnectPriority));
        }

        return true;
    }

    public bool HasPending(Guid characterId) => false;

    /// <summary>Whether the worker could accept the supplied number of joint trade saves.</summary>
    public bool CanEnqueueTrades(int count) => true;

    /// <inheritdoc />
    public bool TryEnqueueJointSave(
        CharacterRecord first,
        CharacterRecord second,
        string changeType,
        string changeJson,
        Guid changeId,
        ImmutableArray<ItemHistoryRecord> history = default
    ) => false;

    public bool IsJointSavePending(Guid changeId) => false;

    /// <inheritdoc />
    public async Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        List<(CharacterRecord Record, bool DisconnectPriority)> batch;
        lock (_pending)
        {
            batch = [.. _pending];
            _pending.Clear();
        }

        foreach (var item in batch)
        {
            if (!_repository.Characters.TryGetValue(item.Record.Id, out var current))
            {
                FailedCount++;
                return false;
            }

            var stored = await _repository
                .UpdateAsync(item.Record, current.Version, cancellationToken)
                .ConfigureAwait(false);
            if (stored.IsFailure)
            {
                FailedCount++;
                return false;
            }

            Written.Add(stored.Value);
        }

        return true;
    }
}

internal sealed class StubCharacterService : ICharacterService
{
    private readonly CharacterRecord _record;
    private readonly Error _selectError;

    public StubCharacterService(CharacterRecord record, Error? selectError = null)
    {
        _record = record;
        _selectError = selectError ?? CharacterErrors.MissingStateError("class");
    }

    public Task<Result<ImmutableArray<CharacterListEntry>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            Result<ImmutableArray<CharacterListEntry>>.Ok([
                new CharacterListEntry(_record.Id, _record.NameDisplay, _record.ClassId, _record.State.Level),
            ])
        );

    public Task<Result<CharacterRecord>> CreateAsync(
        Guid accountId,
        CreateCharacterRequest request,
        CancellationToken cancellationToken = default
    ) => Task.FromResult(Result<CharacterRecord>.Fail(CharacterErrors.MissingStateError("unsupported")));

    public Task<Result> DeleteAsync(Guid accountId, Guid characterId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Fail(CharacterErrors.MissingStateError("unsupported")));

    public Task<Result<CharacterSpawnRequest>> SelectAsync(
        Guid accountId,
        Guid characterId,
        byte accessLevel,
        CancellationToken cancellationToken = default
    ) => Task.FromResult(Result<CharacterSpawnRequest>.Fail(_selectError));

    public Task<Result<CharacterRecord>> SaveAsync(
        SessionCharacter snapshot,
        CancellationToken cancellationToken = default
    ) => Task.FromResult(Result<CharacterRecord>.Fail(CharacterErrors.MissingStateError("unsupported")));
}

/// <summary>
/// A full online server-facing harness over a real in-memory channel, session manager, handshake pipeline,
/// tick host, and character persistence boundary.
/// </summary>
internal sealed class OnlineServerHarness : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SessionTimeoutOptions _timeouts;
    private readonly ServerOptions _options;
    private readonly ZoneState _initialZone;
    private readonly ZoneState? _initialSecondZone;
    private readonly SessionDrainer _drainer;
    private readonly ILoggerFactory _loggerFactory;
    private readonly List<SessionActor> _created = [];
    private Task? _runTask;
    private bool _managerStarted;
    private long _tick;
    private uint _handshakeSequence;
    private readonly Dictionary<SessionId, int> _controlCursors = [];

    public OnlineServerHarness(
        bool publishContent = true,
        ICharacterService? characters = null,
        IAuthenticationService? authentication = null,
        SessionTimeoutOptions? timeouts = null,
        bool startSessionManager = true,
        Func<PartyRegistry, ICharacterSpawner>? spawnerFactory = null,
        ContentSnapshot? contentSnapshot = null,
        bool withSecondZone = false,
        IReadOnlyList<ISystem>? systems = null,
        ILoggerFactory? loggerFactory = null,
        bool withBans = false,
        string? remoteAddress = null,
        int maxMapCopies = 64,
        IZoneLayout? layout = null
    )
    {
        Clock = new FakeServerClock();
        Content = contentSnapshot ?? BuildContent();
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _initialZone = ReplicationTestKit.NewZone(Content, zoneId: TestData.Zone);
        SecondZoneId = new ZoneId(Guid.Parse("12121212-1212-1212-1212-121212121212"));
        _initialSecondZone = withSecondZone ? ReplicationTestKit.NewZone(Content, zoneId: SecondZoneId) : null;
        Readiness = new ContentHost();
        Snapshots = new SnapshotService();
        World = new WorldRuntime(Readiness, Snapshots);
        // A given layout builds its own zones, with what its systems need.
        if (layout is null)
        {
            _ = World.AdoptZone(_initialZone);
        }

        if (_initialSecondZone is not null && layout is null)
        {
            _ = World.AdoptZone(_initialSecondZone);
        }

        Parties = new PartyRegistry(PartyRules.Default);

        Accounts = new FakeAccountRepository();
        CharactersRepository = new FakeCharacterRepository();
        StoreFactory = new FakePersistenceStoreFactory(Accounts, CharactersRepository);

        var hasher = new Argon2IdPasswordHasher(new Argon2Parameters(MemorySizeKb: 8, Iterations: 1, Parallelism: 1));
        PasswordHasher = hasher;
        var account = TestData.Account(
            username: Username,
            passwordHash: hasher.HashAsync(Password).GetAwaiter().GetResult()
        );
        Accounts.Accounts[account.Id] = account;
        Account = account;

        Character = TestData.Character("Alice", accountId: account.Id) with { Version = 0 };
        CharactersRepository.Characters[Character.Id] = Character;

        Bans = withBans ? new BanService(StoreFactory) : null;
        RemoteAddress = remoteAddress;
        Authentication = authentication ?? new AuthenticationService(StoreFactory, hasher, bans: Bans);
        Claims = new CharacterClaims(
            id => Persistence!.HasPendingSave(id),
            TimeSpan.FromSeconds(1),
            id => Persistence!.Roster.IsLingering(id)
        );
        Characters = characters
            ?? new CharacterService(StoreFactory, claims: Claims, moderation: Moderation, deletedCharacters: Deleted);
        Spawner = spawnerFactory?.Invoke(Parties) ?? new CharacterSpawner(CharacterSpawnHooks.Create(Parties));
        Worker = new RepositoryWriteWorker(CharactersRepository);
        Persistence = new TickCharacterPersistence(
            Worker,
            new TickRate(30),
            new TickPersistenceOptions { Capacity = 16, DebounceSeconds = 1 }
        );

        Queue = new SessionCommandQueue(256);
        SpawnRequests = new CharacterSpawnQueue(256);
        // Integration scenarios spawn several entities and assert all of them in one view; the ADR-075
        // default packet budget is exercised by the dedicated replication tests.
        Interest = new InterestManager(
            new InterestPolicy(2, budget: new Networking.Snapshots.SnapshotBandwidthPolicy(24 * 1024, 8 * 1024))
        );
        Decoder = new GameplayCommandMessageDecoder(Interest);
        Metrics = new ServerMetrics();
        MoveProbe = new MoveCommandProbeSystem();
        AttackProbe = new AttackCommandProbeSystem();

        _timeouts = timeouts ?? new SessionTimeoutOptions();
        _options = new ServerOptions
        {
            TickRate = 30,
            SnapshotRate = 30,
            MaxSessions = 8,
            MaxMapCopies = maxMapCopies,
            SessionInboxCapacity = 32,
            SessionTimeouts = _timeouts,
            ZoneIds = withSecondZone
                ?
                [
                    TestData.Zone.Value.ToString("D", CultureInfo.InvariantCulture),
                    SecondZoneId.Value.ToString("D", CultureInfo.InvariantCulture),
                ]
                : [TestData.Zone.Value.ToString("D", CultureInfo.InvariantCulture)],
        };

        _drainer = new SessionDrainer(
            new TickCharacterSessionPersistence(Persistence),
            NullLogger<SessionDrainer>.Instance,
            Metrics
        );

        Listener = new ScriptedTransportListener();
        Manager = new SessionManager(
            new DelegateSessionActorFactory(CreateActor),
            _options.MaxSessions,
            NullLogger<SessionManager>.Instance,
            TimeSpan.FromMilliseconds(10),
            Metrics,
            AccountGate
        );

        var descriptors = new List<SystemDescriptor>
        {
            SystemDescriptor.FromInstance(MoveProbe),
            SystemDescriptor.FromInstance(AttackProbe),
            SystemDescriptor.FromInstance(new CharacterSaveSystem(Persistence)),
        };

        if (systems is not null)
        {
            for (var index = 0; index < systems.Count; index++)
            {
                descriptors.Add(SystemDescriptor.FromInstance(systems[index]));
            }
        }

        var definitions = new List<ZoneDefinition>
        {
            ZoneDefinition.Create(TestData.Zone, 7, descriptors, content =>
                World.FindZone(TestData.Zone) ?? ReplicationTestKit.NewZone(content, zoneId: TestData.Zone)
            ),
        };

        if (_initialSecondZone is not null)
        {
            definitions.Add(
                ZoneDefinition.Create(SecondZoneId, 7, descriptors, content =>
                    World.FindZone(SecondZoneId) ?? ReplicationTestKit.NewZone(content, zoneId: SecondZoneId)
                )
            );
        }

        Layout = layout
            ?? new TestServerZoneLayout(
                definitions,
                (definition, _) => definition,
                (id, map) =>
                    ZoneDefinition.Create(id, 7, descriptors, content =>
                        ReplicationTestKit.NewZone(content, zoneId: id, copyOf: map)
                    )
            );

        Host = TickLoopBuilder.Build(
            Manager,
            World,
            Readiness,
            Layout,
            Interest,
            Queue,
            Decoder,
            Persistence,
            Snapshots,
            new ManualMonotonicClock(),
            Metrics,
            Microsoft.Extensions.Options.Options.Create(_options),
            _loggerFactory,
            tickMetrics: new TickMetrics(),
            presence: new PartySessionPresence(Parties),
            spawnRequests: SpawnRequests,
            spawner: Spawner,
            moduleEvents: new ModuleEventDispatcher(RpgServer.CreateDefaultGame()),
            parties: Parties,
            adminTeleports: AdminTeleports,
            recorder: null,
            gameDay: null,
            claims: Claims,
            variables: null,
            states: new SavedStates([]),
            game: RpgServer.CreateDefaultGame().Server(),
            deletedCharacters: Deleted,
            online: null,
            staffProfiles: StaffProfiles,
            moderation: Moderation
        );

        if (publishContent)
        {
            Readiness.Publish(Content);
            Snapshots.MarkBaseline(TestData.Zone);
        }
        else
        {
            Snapshots.MarkBaseline(TestData.Zone);
        }

        if (_initialSecondZone is not null)
        {
            Snapshots.MarkBaseline(SecondZoneId);
        }

        StartManager = startSessionManager;
    }

    public FakeServerClock Clock { get; }

    public ContentSnapshot Content { get; }

    public ZoneState Zone => World.FindZone(TestData.Zone) ?? _initialZone;

    public ZoneId SecondZoneId { get; }

    public ZoneState? SecondZone =>
        _initialSecondZone is null ? null : World.FindZone(SecondZoneId) ?? _initialSecondZone;

    public ContentHost Readiness { get; }

    public SnapshotService Snapshots { get; }

    public WorldRuntime World { get; }

    public PartyRegistry Parties { get; }

    public FakeAccountRepository Accounts { get; }

    public FakeCharacterRepository CharactersRepository { get; }

    public FakePersistenceStoreFactory StoreFactory { get; }

    public AccountRecord Account { get; }

    public Argon2IdPasswordHasher PasswordHasher { get; }

    /// <summary>The persistent ban service when the harness enforces bans.</summary>
    public IBanService? Bans { get; }

    /// <summary>The mute view selection reports to.</summary>
    public ModerationCache Moderation { get; } = new();

    /// <summary>The tick-boundary administrative teleport queue the mounted host consumes.</summary>
    public AdminTeleportQueue AdminTeleports { get; } = new();

    /// <summary>The tick-boundary staff profile refresh queue the mounted host consumes.</summary>
    public StaffProfileRefreshQueue StaffProfiles { get; } = new();

    /// <summary>The administrative service wired into created actors when set before connecting.</summary>
    public IAdminService? Admin { get; set; }

    /// <summary>The normalized peer address the handshake and sessions carry.</summary>
    public string? RemoteAddress { get; }

    public CharacterRecord Character { get; }

    /// <summary>Restores a party the way a server start does: every member offline.</summary>
    public void SeedParty(Guid leader, Guid other)
    {
        EntityKey[] members = [new EntityKey(leader), new EntityKey(other)];
        Assert.True(Parties.Restore(new PartyId(1), members[0], members));
        foreach (var member in members)
        {
            _ = Parties.SetOffline(member, default);
        }
    }

    public CharacterClaims Claims { get; }

    public DeletedCharacters Deleted { get; } = new();

    public IAuthenticationService Authentication { get; }

    public ICharacterService Characters { get; }

    public ICharacterSpawner Spawner { get; }

    public RepositoryWriteWorker Worker { get; }

    public TickCharacterPersistence Persistence { get; }

    public SessionCommandQueue Queue { get; }

    public CharacterSpawnQueue SpawnRequests { get; }

    public InterestManager Interest { get; }

    public GameplayCommandMessageDecoder Decoder { get; }

    public ServerMetrics Metrics { get; }

    public MoveCommandProbeSystem MoveProbe { get; }

    public AttackCommandProbeSystem AttackProbe { get; }

    public ScriptedTransportListener Listener { get; }

    public SessionManager Manager { get; }

    public AccountSessionGate AccountGate { get; } = new();

    public IZoneLayout Layout { get; }

    public TickLoop Host { get; }

    public FakeSessionChannel? Channel { get; private set; }

    public SessionActor? Actor { get; private set; }

    public bool StartManager { get; }

    public static string Username => "alice";

    public static string Password => "secret";

    public static readonly Guid FirstLookId = Guid.Parse("c1000000-0000-4000-8000-000000000001");
    public static readonly Guid SecondLookId = Guid.Parse("c1000000-0000-4000-8000-000000000002");
    private static readonly AssetId OnlineSprite = new(Guid.Parse("88888888-8888-8888-8888-888888888888"));

    public static ContentSnapshot BuildContent(IEnumerable<TilePosition>? blockedTiles = null)
    {
        var basic = ReplicationTestKit.NewContent();
        var classDefinition = new ClassDefinition
        {
            Id = TestData.ClassId,
            Name = new LocalizationKey("class.online.test"),
            Sprite = OnlineSprite,
            AllowedGenders = Gender.Unisex,
            BaseStats = new StatBlock(2, 3, 4, 5, 6),
            BaseVitals = new Vitals(100, 30, 100, 30),
            StartMap = TestData.Map,
            StartPosition = new TilePosition(4, 5),
            StartDirection = Direction.Down,
            Looks =
            [
                new LookDefinition
                {
                    Id = new ContentId<LookDefinition>(FirstLookId),
                    Name = new LocalizationKey("look.online.first"),
                    Layers =
                    [
                        new LookLayer
                        {
                            Role = LookLayerRole.Body,
                            Sheet = OnlineSprite,
                            Order = 0,
                        },
                    ],
                },
                new LookDefinition
                {
                    Id = new ContentId<LookDefinition>(SecondLookId),
                    Name = new LocalizationKey("look.online.second"),
                    Layers =
                    [
                        new LookLayer
                        {
                            Role = LookLayerRole.Body,
                            Sheet = OnlineSprite,
                            Order = 0,
                        },
                        new LookLayer
                        {
                            Role = LookLayerRole.Hair,
                            Sheet = OnlineSprite,
                            Order = 10,
                            Tint = new LookTint(200, 120, 80),
                            DirectionOrder = [-1, 10, 10, 10],
                        },
                    ],
                },
            ],
        };
        var definitions = new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>([classDefinition]),
            basic.Definitions.Items,
            basic.Definitions.Npcs,
            basic.Definitions.Shops,
            basic.Definitions.Tilesets
        );

        var collisionMask = CollisionMask.Empty;
        if (blockedTiles is not null)
        {
            foreach (var blocked in blockedTiles)
            {
                collisionMask = collisionMask.WithBlocked(blocked.X, blocked.Y, true);
            }
        }

        var chunk = new MapChunk(
            new ChunkCoord(0, 0),
            1,
            ContentHash.FromUtf8("w7k.chunk.0.0"),
            TileLayer.Empty,
            TileLayer.Empty,
            collisionMask
        );

        var mapDefinition = new MapDefinition
        {
            Id = TestData.Map,
            Zone = TestData.Zone,
            Name = new LocalizationKey("map.w7k.test"),
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = MapEnvironment.Default,
            Revision = 1,
        };

        var map = new MapContent(
            mapDefinition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(new ChunkCoord(0, 0), chunk)
        );

        return new ContentSnapshot(
            TestData.Revision,
            basic.SchemaVersion,
            definitions,
            new MapCatalog([map]),
            basic.Assets,
            basic.Rules,
            basic.Localization
        );
    }

    public sealed record OnlineClient(SessionActor Actor, FakeSessionChannel Channel);

    public async Task<SessionActor> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var client = await ConnectClientAsync(cancellationToken);
        Actor = client.Actor;
        Channel = client.Channel;
        return client.Actor;
    }

    /// <summary>Connects with the connect token the login endpoint would give the account.</summary>
    public Task<OnlineClient> ConnectClientAsync(CancellationToken cancellationToken = default) =>
        ConnectAsync(TokenClaims(), cancellationToken);

    private SecureSessionClaims TokenClaims() =>
        new(
            Account.Id,
            Accounts.Accounts[Account.Id].Version,
            Guid.CreateVersion7(),
            CanonicalClientAddress.From(System.Net.IPAddress.Loopback)
        );

    /// <summary>Connects without a connect token, which the server refuses.</summary>
    public Task<OnlineClient> ConnectAnonymousClientAsync(CancellationToken cancellationToken = default) =>
        ConnectAsync(null, cancellationToken);

    /// <summary>The hello of a client built from the same game.</summary>
    public ClientHello Hello(Guid? contentRevision = null) =>
        new(
            ProtocolVersion.Current,
            NetworkContract.HashFor(RpgShared.Model),
            "crybits-test-client",
            contentRevision ?? Content.Revision.Value,
            (ulong)ProtocolCapabilities.Snapshots
        );

    /// <summary>
    /// Says hello and reads the identity the connect token carries. Every test that needs a signed-in session
    /// goes through here.
    /// </summary>
#pragma warning disable CA1068 // Test call sites pass the token in this position.
    public async Task<AuthResult> SignInAsync(
        FakeSessionChannel channel,
        CancellationToken cancellationToken = default,
        ClientHello? hello = null
    )
    {
        await SendHandshakeAsync(channel, MessageIds.ClientHello, hello ?? Hello(), cancellationToken);
        Assert.Equal(MessageIds.ServerHello, (await ReadControlAsync(channel, cancellationToken)).MessageId);
        var reply = await ReadControlAsync(channel, cancellationToken);
        Assert.Equal(MessageIds.AuthResult, reply.MessageId);
        return Assert.IsType<AuthResult>(reply.Payload);
    }
#pragma warning restore CA1068

#pragma warning disable IDE0060 // The harness waits synchronously; the token keeps call sites production-shaped.
    private async Task<OnlineClient> ConnectAsync(SecureSessionClaims? claims, CancellationToken cancellationToken)
    {
        if (!_managerStarted)
        {
            _runTask = Manager.RunAsync(Listener, _lifetime.Token);
            _managerStarted = true;
        }

        var channel = new FakeSessionChannel { SecureClaims = claims };
        Listener.Enqueue(channel);

        await Wait.UntilAsync(() => Manager.TryGet(channel.Id, out _), "the session to be accepted");
        var actor = Manager.Sessions.Single(candidate => candidate.Id == channel.Id);
        await Wait.UntilAsync(() => actor.State == SessionState.Authenticating, "the session to accept the transport");
        return new OnlineClient(actor, channel);
    }
#pragma warning restore IDE0060

#pragma warning disable CA1068 // Test call sites pass the token in this position.
    public async Task<SessionActor> CompleteHandshakeAsync(
        CancellationToken cancellationToken = default,
        Guid? contentRevision = null,
        ProtocolVersion? version = null,
        ContentHash? schemaHash = null,
        bool tickAfterReady = true,
        bool waitForSpawnTicket = true,
        Action? whileLoading = null
    )
    {
        var client = await ConnectClientAsync(cancellationToken);
        Actor = client.Actor;
        Channel = client.Channel;
        return await CompleteHandshakeOnAsync(
            client,
            cancellationToken,
            contentRevision,
            version,
            schemaHash,
            tickAfterReady,
            waitForSpawnTicket,
            whileLoading
        );
    }
#pragma warning restore CA1068

#pragma warning disable CA1068 // Test call sites pass the token in this position.
    public async Task<SessionActor> CompleteHandshakeOnAsync(
        OnlineClient client,
        CancellationToken cancellationToken = default,
        Guid? contentRevision = null,
        ProtocolVersion? version = null,
        ContentHash? schemaHash = null,
        bool tickAfterReady = true,
        bool waitForSpawnTicket = true,
        Action? whileLoading = null
    )
    {
        var actor = client.Actor;
        Channel = client.Channel;
        Actor = actor;
        var revision = contentRevision ?? (Readiness.IsContentReady ? Content.Revision.Value : Guid.Empty);

        await SendHandshakeAsync(
            client.Channel,
            MessageIds.ClientHello,
            new ClientHello(
                version ?? ProtocolVersion.Current,
                schemaHash ?? NetworkContract.HashFor(RpgShared.Model),
                "crybits-test-client",
                revision,
                (ulong)ProtocolCapabilities.Snapshots
            ),
            cancellationToken
        );

        var hello = await ReadControlAsync(client.Channel, cancellationToken);
        Assert.Equal(MessageIds.ServerHello, hello.MessageId);
        var serverHello = Assert.IsType<ServerHello>(hello.Payload);
        Assert.NotEqual(Guid.Empty, serverHello.SessionToken);
        Assert.Equal((ushort)30, serverHello.TickRate);
        Assert.Equal((ushort)30, serverHello.SnapshotRate);
        Assert.Equal((ushort)ProtocolCapabilities.Snapshots, (ushort)serverHello.Capabilities);

        var auth = await ReadControlAsync(client.Channel, cancellationToken);
        Assert.Equal(MessageIds.AuthResult, auth.MessageId);
        var authResult = Assert.IsType<AuthResult>(auth.Payload);
        Assert.Equal(0, authResult.ErrorCode);
        Assert.Equal(Account.Id, authResult.AccountId);
        Assert.Equal(8, authResult.Characters.Length);
        Assert.Equal(Character.Id, authResult.Characters[0].CharacterId);

        await SendHandshakeAsync(
            client.Channel,
            MessageIds.SelectCharacter,
            new SelectCharacter(Character.Id),
            cancellationToken
        );
        var manifest = await ReadControlAsync(client.Channel, cancellationToken);
        Assert.Equal(MessageIds.ContentManifest, manifest.MessageId);
        var contentManifest = Assert.IsType<ContentManifest>(manifest.Payload);
        Assert.Equal(Content.Revision, new ContentRevision(contentManifest.ContentRevision));
        Assert.Equal((uint)Content.Assets.Count, contentManifest.AssetCount);

        // The server holds the loaded character; the client is still loading content.
        whileLoading?.Invoke();

        await SendHandshakeAsync(
            client.Channel,
            MessageIds.ZoneReady,
            new ZoneReady(TestData.Zone.Value, contentManifest.ContentRevision),
            cancellationToken
        );

        await Wait.UntilAsync(
            () => actor.State is SessionState.EnteringZone or SessionState.Active or SessionState.Closed,
            "the session to await the tick-boundary spawn"
        );

        // The actor reads EnteringZone before it queues the ticket, so a tick run on the state alone can
        // find nothing to spawn.
        if (waitForSpawnTicket)
        {
            await Wait.UntilAsync(
                () =>
                    actor.State is SessionState.Active or SessionState.Closed
                    || (actor.State == SessionState.EnteringZone && SpawnRequests.Count > 0),
                "the session to enqueue its spawn ticket"
            );
        }

        if (tickAfterReady && actor.State == SessionState.EnteringZone)
        {
            Tick();
        }

        if (tickAfterReady)
        {
            await Wait.UntilAsync(
                () => actor.State is SessionState.Active or SessionState.Closed,
                "the session to confirm the spawn result"
            );
        }

        return actor;
    }
#pragma warning restore CA1068

    public Task SendHandshakeAsync(ushort messageId, object payload, CancellationToken cancellationToken = default) =>
        SendHandshakeAsync(
            Channel ?? throw new InvalidOperationException("Connect before sending handshake frames."),
            messageId,
            payload,
            cancellationToken
        );

#pragma warning disable IDE0060 // The harness sends synchronously; the token keeps call sites production-shaped.
    public async Task SendHandshakeAsync(
        FakeSessionChannel channel,
        ushort messageId,
        object payload,
        CancellationToken cancellationToken = default
    )
    {
        var sequence = _handshakeSequence++;
        channel.Push(ChannelKind.Control, Frame(messageId, payload, MessageChannel.Control, sequence));
        await Task.CompletedTask;
    }
#pragma warning restore IDE0060

#pragma warning disable IDE0060 // The harness sends synchronously; the token keeps call sites production-shaped.
    public static async Task SendRawAsync(
        FakeSessionChannel channel,
        ChannelKind kind,
        byte[] payload,
        CancellationToken cancellationToken = default
    )
    {
        channel.Push(kind, payload);
        await Task.CompletedTask;
    }
#pragma warning restore IDE0060

#pragma warning disable IDE0060 // The harness sends synchronously; the token keeps call sites production-shaped.
    public async Task SendCommandAsync(
        ushort messageId,
        object payload,
        uint sequence,
        CancellationToken cancellationToken = default
    )
    {
        var channel = Channel ?? throw new InvalidOperationException("Connect before sending commands.");
        channel.Push(ChannelKind.Commands, Frame(messageId, payload, MessageChannel.Commands, sequence));
        await Task.CompletedTask;
    }
#pragma warning restore IDE0060

    public Task<(ushort MessageId, object? Payload, byte[] Raw)> ReadControlAsync(
        CancellationToken cancellationToken = default
    ) =>
        ReadControlAsync(
            Channel ?? throw new InvalidOperationException("Connect before reading frames."),
            cancellationToken
        );

#pragma warning disable IDE0060 // The harness reads synchronously; the token keeps call sites production-shaped.
    public async Task<(ushort MessageId, object? Payload, byte[] Raw)> ReadControlAsync(
        FakeSessionChannel channel,
        CancellationToken cancellationToken = default
    )
    {
        var cursor = _controlCursors.GetValueOrDefault(channel.Id);
        await Wait.UntilAsync(() => ControlFrameCount(channel) > cursor, "a control frame from the server");

        byte[] raw;
        lock (channel.Sent)
        {
            raw = channel.Sent.Where(static entry => entry.Channel == ChannelKind.Control).ElementAt(cursor).Payload;
        }

        _controlCursors[channel.Id] = cursor + 1;
        var frame = FrameCodec.Read(new ReadOnlySequence<byte>(raw));
        Assert.True(frame.Success, frame.Error?.Detail);
        var body = frame.Payload.IsSingleSegment ? frame.Payload.FirstSpan.ToArray() : frame.Payload.ToArray();
        Assert.True(
            MessageRegistry.TryRead(frame.Header.MessageId, body, out var message, out var error),
            error.Detail
        );
        return (frame.Header.MessageId, message, raw);
    }
#pragma warning restore IDE0060

    public static byte[] Frame(ushort messageId, object payload, MessageChannel channel, uint sequence)
    {
        var bodyWriter = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(messageId, payload, bodyWriter));
        var framed = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, channel, sequence, bodyWriter.WrittenSpan),
            bodyWriter.WrittenSpan
        );
        return framed.WrittenMemory.ToArray();
    }

    public static byte[] RawFrame(ushort messageId, MessageChannel channel, uint sequence, ReadOnlySpan<byte> payload)
    {
        var raw = new byte[FrameCodec.StreamHeaderLength + payload.Length];
        var header = raw.AsSpan(0, FrameCodec.StreamHeaderLength);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)payload.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(header[4..], messageId);
        header[6] = 0;
        header[7] = (byte)channel;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header[8..], sequence);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header[12..], Crc32C.Compute(payload));
        payload.CopyTo(raw.AsSpan(FrameCodec.StreamHeaderLength));
        return raw;
    }

    public static IReadOnlyList<ushort> SentControlMessageIds(FakeSessionChannel channel)
    {
        var ids = new List<ushort>();
        lock (channel.Sent)
        {
            foreach (var entry in channel.Sent)
            {
                if (entry.Channel != ChannelKind.Control)
                {
                    continue;
                }

                var frame = FrameCodec.Read(new ReadOnlySequence<byte>(entry.Payload));
                if (frame.Success)
                {
                    ids.Add(frame.Header.MessageId);
                }
            }
        }

        return ids;
    }

    public IReadOnlyList<ushort> SentControlMessageIds()
    {
        var channel = Channel ?? throw new InvalidOperationException("Connect before reading frames.");
        var ids = new List<ushort>();
        lock (channel.Sent)
        {
            foreach (var entry in channel.Sent)
            {
                if (entry.Channel != ChannelKind.Control)
                {
                    continue;
                }

                var frame = FrameCodec.Read(new ReadOnlySequence<byte>(entry.Payload));
                if (frame.Success)
                {
                    ids.Add(frame.Header.MessageId);
                }
            }
        }

        return ids;
    }

    public TickResult Tick()
    {
        _tick++;
        return Host.Execute(new Tick(_tick));
    }

    public SessionActor CreateDetachedActor(RecordingTransport transport)
    {
        var sessionId = new SessionId(Guid.CreateVersion7());
        var frames = new SessionFrames(transport);
        var pipeline = CreateHandshakePipeline(sessionId, TokenClaims());
        var actor = new SessionActor(
            sessionId,
            Clock,
            frames,
            _drainer,
            Queue,
            World,
            _timeouts,
            _options.SessionInboxCapacity,
            NullLogger<SessionActor>.Instance,
            Metrics,
            transport,
            pipeline,
            SpawnRequests,
            AccountGate,
            AttemptLimiter.AddressKey(RemoteAddress),
            Admin
        );
        _created.Add(actor);
        return actor;
    }

    private static int ControlFrameCount(FakeSessionChannel channel)
    {
        lock (channel.Sent)
        {
            var count = 0;
            foreach (var entry in channel.Sent)
            {
                if (entry.Channel == ChannelKind.Control)
                {
                    count++;
                }
            }

            return count;
        }
    }

    private SessionActor CreateActor(ISessionChannel channel)
    {
        var transport = new SessionChannelTransport(channel);
        var frames = new SessionFrames(transport);
        var pipeline = CreateHandshakePipeline(channel.Id, channel.SecureClaims);
        var actor = new SessionActor(
            channel.Id,
            Clock,
            frames,
            _drainer,
            Queue,
            World,
            _timeouts,
            _options.SessionInboxCapacity,
            NullLogger<SessionActor>.Instance,
            Metrics,
            transport,
            pipeline,
            SpawnRequests,
            AccountGate,
            AttemptLimiter.AddressKey(RemoteAddress),
            Admin
        );
        _created.Add(actor);
        Actor = actor;
        return actor;
    }

    private SessionHandshakePipeline CreateHandshakePipeline(SessionId sessionId, SecureSessionClaims? claims) =>
        new(
            sessionId,
            Clock,
            _timeouts,
            _options,
            Characters,
            World,
            World,
            Readiness,
            NullLogger<SessionHandshakePipeline>.Instance,
            Claims,
            remoteAddress: AttemptLimiter.AddressKey(RemoteAddress),
            game: RpgShared.Model,
            bans: Bans,
            secureClaims: claims,
            stores: StoreFactory
        );

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (StartManager)
        {
            await Manager.StopAcceptingAsync().ConfigureAwait(false);
            await Manager.StopIngressAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false);
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_runTask is not null)
        {
            try
            {
                await _runTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }

        await Listener.DisposeAsync().ConfigureAwait(false);
        await Host.DisposeAsync().ConfigureAwait(false);
        Metrics.Dispose();
        _lifetime.Dispose();
    }

    private sealed class DelegateSessionActorFactory : ISessionActorFactory
    {
        private readonly Func<ISessionChannel, SessionActor> _create;

        public DelegateSessionActorFactory(Func<ISessionChannel, SessionActor> create)
        {
            _create = create;
        }

        public SessionActor Create(ISessionChannel channel) => _create(channel);
    }
}
