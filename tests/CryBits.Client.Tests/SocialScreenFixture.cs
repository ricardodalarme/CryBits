using CryBits.Client;
using CryBits.Client.Commands;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Reading;
using CryBits.Contracts.Components;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Networking.Versioning;
using CryBits.Rendering.Views;
using System.Buffers;

namespace CryBits.Client.Tests;

/// <summary>A live client session with the local player, optional friend, inventory and options file.</summary>
internal sealed class SocialScreenFixture : IAsyncDisposable
{
    internal static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    internal static readonly EntityKey Other = new(Guid.Parse("33333333-3333-4333-8333-333333333333"));
    internal const uint LocalAlias = 7;
    internal const uint OtherAlias = 9;

    private readonly LiveClientSession _session;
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
        DirectoryInfo directory)
    {
        _session = session;
        Factory = factory;
        Connection = connection;
        World = world;
        Runtime = runtime;
        Player = player;
        Screens = screens;
        OptionsStore = optionsStore;
        _directory = directory;
    }

    public LiveClientSession Session => _session;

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
        (Guid? Item, int Amount)[]? inventory = null)
    {
        inventory ??= Slots((0, ClientContentFixture.Potion.Value, 5));
        DirectoryInfo directory = Directory.CreateTempSubdirectory("crybits-social-");
        var optionsStore = new ClientOptionsStore(Path.Combine(directory.FullName, "user-options.txt"));
        if (initialOptions is not null)
        {
            optionsStore.Save(initialOptions);
        }

        var factory = new ScriptedConnectionFactory();
        FakeClientConnection connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, new ServerHello(
            Guid.Parse("66666666-6666-6666-6666-666666666666"),
            30,
            30,
            ContentHash.FromUtf8("manifest"),
            0,
            (ulong)ProtocolCapabilities.Snapshots));
        var characters = new CryBits.Networking.Messages.CharacterSummary[8];
        characters[0] = new CryBits.Networking.Messages.CharacterSummary(
            Local.Value,
            "Hero",
            Guid.Parse("77777777-7777-7777-7777-777777777777"),
            1);
        for (var index = 1; index < characters.Length; index++)
        {
            characters[index] = new CryBits.Networking.Messages.CharacterSummary(
                Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, new AuthResult(
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            [.. characters],
            0));
        connection.Enqueue(
            MessageIds.ContentManifest,
            MessageChannel.Control,
            new ContentManifest(ClientContentFixture.Revision.Value, 1, ContentHash.FromUtf8("manifest"), HostTestKit.Zone));

        ContentSnapshot content = ClientContentFixture.ItemSnapshot();
        var cache = new ContentCache();
        var active = new ActiveContent();
        var loader = new FixtureLoader(cache, content);
        var world = new ReplicaWorld();
        var runtime = new ClientRuntime(
            new ReplicaSynchronizer(world, ZoneId.Empty),
            content: () => active.Snapshot ?? content);
        var player = new ClientUiLocalPlayer();
        var session = new LiveClientSession(
            factory,
            loader,
            runtime,
            player,
            HostTestKit.OnlineOptions(),
            cache: cache,
            activeContent: active);

        Assert.True((await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken)).Succeeded);
        ClientCommandResult selected = await session.Characters.SelectCharacterAsync(
            Local.Value.ToString("D"),
            TestContext.Current.CancellationToken);
        Assert.True(selected.Succeeded, selected.Error);

        var screens = new ScreenList(
            session,
            runtime,
            world,
            player,
            () => active.Snapshot ?? content,
            optionsStore);
        var fixture = new SocialScreenFixture(
            session,
            factory,
            connection,
            world,
            runtime,
            player,
            screens,
            optionsStore,
            directory);
        var classId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        byte[] localProfile = Profile(classId, "Hero");
        byte[] localComponents = SnapshotFactory.Set(
            (SnapshotComponentId.Position, SnapshotFactory.Position(
                4,
                6,
                (4 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                (6 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                CryBits.Core.Math.Direction.Down)),
            (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
            (SnapshotComponentId.Vitals, SnapshotFactory.Vitals(100, 50, 100, 50)),
            (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(
                Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
            (SnapshotComponentId.PlayerProfile, localProfile),
            (SnapshotComponentId.Inventory, SnapshotFactory.Inventory(inventory)));
        var spawns = new List<EntitySpawnSnapshot>
        {
            SnapshotFactory.Spawn(LocalAlias, Local, CryBits.Contracts.Events.EntityKind.Player, localComponents),
        };
        if (secondPlayer)
        {
            byte[] otherProfile = Profile(classId, "Friend");
            byte[] otherComponents = SnapshotFactory.Set(
                (SnapshotComponentId.Position, SnapshotFactory.Position(
                    5,
                    6,
                    (5 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                    (6 * CryBits.Core.Math.WorldUnits.PerTile) + 512,
                    CryBits.Core.Math.Direction.Left)),
                (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                (SnapshotComponentId.Vitals, SnapshotFactory.Vitals(80, 30, 100, 50)),
                (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(
                    Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
                (SnapshotComponentId.PlayerProfile, otherProfile));
            spawns.Add(SnapshotFactory.Spawn(
                OtherAlias,
                Other,
                CryBits.Contracts.Events.EntityKind.Player,
                otherComponents));
        }

        fixture.EnqueueSnapshot(SnapshotFactory.Encode(
            1,
            keyframe: true,
            serverTick: 100,
            spawns: [.. spawns],
            map: ClientContentFixture.Map));
        await fixture.PumpUntilAsync(
            () => fixture.Screens.Player is not null
                && (!secondPlayer || fixture.World.TryGet(Other, out _))
                && fixture.World.Count == (secondPlayer ? 2 : 1),
            "the players never spawned");
        return fixture;
    }

    public async Task<FakeClientConnection.SentFrame> SingleSentAsync(ushort messageId, int skip = 0)
    {
        await PumpUntilAsync(
            () => Connection.Sends.Count(frame => frame.MessageId == messageId) > skip,
            $"no {messageId} command was sent");
        return Connection.Sends.Where(frame => frame.MessageId == messageId).Skip(skip).First();
    }

    public async Task PumpUntilAsync(Func<bool> condition, string detail, double seconds = 10)
    {
        long deadline = TimeProvider.System.GetTimestamp()
            + (long)(TimeProvider.System.TimestampFrequency * seconds);
        while (TimeProvider.System.GetTimestamp() < deadline)
        {
            _session.Pump();
            Screens.Update();
            if (condition())
            {
                return;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException(detail);
    }

    public void EnqueueRejection(CryBits.Contracts.Commands.CommandRejectionReason reason)
    {
        var payload = new ArrayBufferWriter<byte>(32);
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.CommandRejected,
            new CommandRejected(OtherAlias, 1, reason, 200),
            payload));
        Connection.EnqueueRaw(
            ChannelKind.Control,
            MessageIds.CommandRejected,
            MessageChannel.Control,
            payload.WrittenSpan.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
        try
        {
            _directory.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static byte[] Profile(Guid classId, string name) =>
        [.. classId.ToByteArray(), 0, (byte)name.Length, .. System.Text.Encoding.UTF8.GetBytes(name)];

    internal static (Guid? Item, int Amount)[] Slots(params (int Index, Guid Item, int Amount)[] entries)
    {
        var slots = new (Guid? Item, int Amount)[InventoryState.Capacity];
        foreach ((int index, Guid item, int amount) in entries)
        {
            slots[index] = (item, amount);
        }

        return slots;
    }

    /// <summary>Sends a delta that changes only the other player's health.</summary>
    public void EnqueueOtherHealth(uint sequence, int health) =>
        EnqueueSnapshot(SnapshotFactory.Encode(
            sequence,
            baselineSequence: sequence - 1,
            serverTick: 101,
            updates: [SnapshotFactory.Update(OtherAlias, ReplicaComponentMask.Vitals(health, 30, 100, 50))],
            map: ClientContentFixture.Map));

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
            ContentHash hash = ContentHash.From(_bundle);
            Assert.True(_cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(_content, hash));
        }
    }
}
