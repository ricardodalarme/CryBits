using CryBits.Client.Content;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Testing;

namespace CryBits.Client.Tests;

/// <summary>A live client session with the local player, optional friend, inventory and options file.</summary>
internal sealed class SocialScreenFixture : IAsyncDisposable
{
    internal static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    internal static readonly EntityKey Other = new(Guid.Parse("33333333-3333-4333-8333-333333333333"));
    internal const uint LocalAlias = 7;
    internal const uint OtherAlias = 9;
    private readonly DirectoryInfo _directory;

    private SocialScreenFixture(
        LiveClientSession session,
        ScriptedConnectionFactory factory,
        FakeClientConnection connection,
        ReplicaWorld world,
        ClientRuntime runtime,
        ClientUiLocalPlayer player,
        ScreenList screens,
        ClientOptionsStore optionsStore,
        DirectoryInfo directory
    )
    {
        Session = session;
        Factory = factory;
        Connection = connection;
        World = world;
        Runtime = runtime;
        Player = player;
        Screens = screens;
        OptionsStore = optionsStore;
        _directory = directory;
    }

    public LiveClientSession Session { get; }

    public ScriptedConnectionFactory Factory { get; }

    public FakeClientConnection Connection { get; }

    public ReplicaWorld World { get; }

    public ClientRuntime Runtime { get; }

    public ClientUiLocalPlayer Player { get; }

    public ScreenList Screens { get; }

    public ClientOptionsStore OptionsStore { get; }

    public string OptionsPath => OptionsStore.Path;

    public static async Task<SocialScreenFixture> StartAsync(
        ClientOptions? initialOptions = null,
        bool secondPlayer = true,
        (Guid? Item, int Amount)[]? inventory = null
    )
    {
        inventory ??= Slots((0, ClientContentFixture.Potion.Value, 5));
        var directory = Directory.CreateTempSubdirectory("crybits-social-");
        var optionsStore = new ClientOptionsStore(Path.Combine(directory.FullName, "user-options.txt"));
        if (initialOptions is not null)
        {
            optionsStore.Save(initialOptions);
        }

        var factory = new ScriptedConnectionFactory();
        var connection = factory.Enqueue();
        connection.Enqueue(
            MessageIds.ServerHello,
            MessageChannel.Control,
            new ServerHello(
                Guid.Parse("66666666-6666-6666-6666-666666666666"),
                30,
                30,
                ContentHash.FromUtf8("manifest"),
                0,
                (ulong)ProtocolCapabilities.Snapshots
            )
        );
        var characters = new CharacterSummary[8];
        characters[0] = new CharacterSummary(
            Local.Value,
            "Hero",
            Guid.Parse("77777777-7777-7777-7777-777777777777"),
            1
        );
        for (var index = 1; index < characters.Length; index++)
        {
            characters[index] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        connection.Enqueue(
            MessageIds.AuthResult,
            MessageChannel.Control,
            new AuthResult(Guid.Parse("33333333-3333-3333-3333-333333333333"), [.. characters], 0)
        );
        connection.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(
                ClientContentFixture.Revision.Value,
                1,
                ContentHash.FromUtf8("manifest"),
                HostTestKit.Zone
            )
        );

        var content = ClientContentFixture.ItemSnapshot();
        var cache = new ContentCache();
        var active = new ActiveContent();
        var loader = new FixtureLoader(cache, content);
        var world = new ReplicaWorld();
        var runtime = new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty), content: () =>
            active.Snapshot ?? content
        );
        var player = new ClientUiLocalPlayer();
        var session = new LiveClientSession(
            factory,
            loader,
            runtime,
            player,
            HostTestKit.OnlineOptions(),
            cache: cache,
            activeContent: active
        );

        Assert.True(
            (await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken)).Succeeded
        );
        var selected = await session.Characters.SelectCharacterAsync(
            Local.Value.ToString("D"),
            TestContext.Current.CancellationToken
        );
        Assert.True(selected.Succeeded, selected.Error);

        var screens = new ScreenList(session, runtime, world, player, () => active.Snapshot ?? content, optionsStore);
        var fixture = new SocialScreenFixture(
            session,
            factory,
            connection,
            world,
            runtime,
            player,
            screens,
            optionsStore,
            directory
        );
        var classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var localProfile = SnapshotFactory.Profile(classId, "Hero");
        var localComponents = SnapshotFactory.Set(
            (
                SnapshotComponentId.Position,
                SnapshotFactory.Position(
                    4,
                    6,
                    (4 * Core.Math.WorldUnits.PerTile) + 512,
                    (6 * Core.Math.WorldUnits.PerTile) + 512,
                    Core.Math.Direction.Down
                )
            ),
            (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
            (
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                SnapshotFactory.Vitals(100, 50, 100, 50)
            ),
            (
                SnapshotComponentId.Appearance,
                SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
            ),
            (
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Characters.PlayerProfile>(),
                localProfile
            ),
            (SnapshotComponentId.Inventory, SnapshotFactory.Inventory(inventory))
        );
        var spawns = new List<EntitySpawnSnapshot>
        {
            SnapshotFactory.Spawn(LocalAlias, Local, EntityKind.Player, localComponents),
        };
        if (secondPlayer)
        {
            var otherProfile = SnapshotFactory.Profile(classId, "Friend");
            var otherComponents = SnapshotFactory.Set(
                (
                    SnapshotComponentId.Position,
                    SnapshotFactory.Position(
                        5,
                        6,
                        (5 * Core.Math.WorldUnits.PerTile) + 512,
                        (6 * Core.Math.WorldUnits.PerTile) + 512,
                        Core.Math.Direction.Left
                    )
                ),
                (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                (
                    Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(80, 30, 100, 50)
                ),
                (
                    SnapshotComponentId.Appearance,
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                ),
                (
                    Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Characters.PlayerProfile>(),
                    otherProfile
                )
            );
            spawns.Add(SnapshotFactory.Spawn(OtherAlias, Other, EntityKind.Player, otherComponents));
        }

        fixture.EnqueueSnapshot(
            SnapshotFactory.Encode(
                1,
                keyframe: true,
                serverTick: 100,
                spawns: [.. spawns],
                map: ClientContentFixture.Map
            )
        );
        await fixture.PumpUntilAsync(
            () =>
                fixture.Screens.Player is not null
                && (!secondPlayer || fixture.World.TryGet(Other, out _))
                && fixture.World.Count == (secondPlayer ? 2 : 1),
            "the players never spawned"
        );
        return fixture;
    }

    public async Task<FakeClientConnection.SentFrame> SingleSentAsync<T>()
        where T : struct, IWireContract<T>
    {
        await PumpUntilAsync(
            () => Connection.Sends.Any(frame => ModuleFrames.IsCommand<T>(frame.Payload)),
            $"no {typeof(T).Name} command was sent"
        );
        return Connection.Sends.First(frame => ModuleFrames.IsCommand<T>(frame.Payload));
    }

    public async Task PumpUntilAsync(Func<bool> condition, string detail, double seconds = 10)
    {
        var deadline = TimeProvider.System.GetTimestamp() + (long)(TimeProvider.System.TimestampFrequency * seconds);
        while (TimeProvider.System.GetTimestamp() < deadline)
        {
            Session.Pump();
            Screens.Update();
            if (condition())
            {
                return;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException(detail);
    }

    public void EnqueueRejection(CommandRejectionReason reason)
    {
        Connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(new CommandRejectedEvent(new EntityHandle(OtherAlias, 1), 1, reason, new Tick(200)))
        );
    }

    public async ValueTask DisposeAsync()
    {
        await Session.DisposeAsync();
        try
        {
            _directory.Delete(recursive: true);
        }
        catch (IOException) { }
    }

    internal static (Guid? Item, int Amount)[] Slots(params (int Index, Guid Item, int Amount)[] entries)
    {
        var slots = new (Guid? Item, int Amount)[InventoryState.Capacity];
        foreach ((var index, var item, var amount) in entries)
        {
            slots[index] = (item, amount);
        }

        return slots;
    }

    /// <summary>Sends a delta that changes only the other player's health.</summary>
    public void EnqueueOtherHealth(uint sequence, int health) =>
        EnqueueSnapshot(
            SnapshotFactory.Encode(
                sequence,
                baselineSequence: sequence - 1,
                serverTick: 101,
                updates: [SnapshotFactory.Update(OtherAlias, ReplicaComponentMask.Vitals(health, 30, 100, 50))],
                map: ClientContentFixture.Map
            )
        );

    private void EnqueueSnapshot(byte[] payload) =>
        Connection.EnqueueRaw(ChannelKind.Snapshots, 0, MessageChannel.Snapshots, payload);

    private sealed class FixtureLoader : IContentSnapshotLoader
    {
        private readonly ContentCache _cache;
        private readonly ContentSnapshot _content;
        private readonly byte[] _bundle = "client-social-content-fixture"u8.ToArray();

        public FixtureLoader(ContentCache cache, ContentSnapshot content)
        {
            _cache = cache;
            _content = content;
        }

        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            var hash = ContentHash.From(_bundle);
            Assert.True(_cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(_content, hash));
        }
    }
}
