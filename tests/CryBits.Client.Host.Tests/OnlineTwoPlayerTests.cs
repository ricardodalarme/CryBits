using System.Collections.Immutable;
using CryBits.Client.Composition;
using CryBits.Client.Composition.Connection;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.Runtime.Content;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using CryBits.Server.World;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Client.Host.Tests;

/// <summary>Two real clients join a real server over UDP on this computer.</summary>
public sealed class OnlineTwoPlayerTests
{
    private static readonly ContentSnapshot Game = BuildGame();

    [Fact]
    public async Task Two_new_players_register_create_characters_join_and_see_each_other()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();

        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);

        await WaitUntilAsync(
            () => Sees(first, second) && Sees(second, first),
            () => first.Pump() + second.Pump(),
            ct);
    }

    [Fact]
    public async Task Accounts_and_characters_are_refused_with_a_reason_and_can_be_deleted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();

        AssertOk(await first.RegisterAsync("hero", "password-1", ct));
        Assert.Contains("taken", (await second.RegisterAsync("HERO", "password-2", ct)).Error, StringComparison.Ordinal);
        Assert.Contains("password", (await second.RegisterAsync("other", "short", ct)).Error, StringComparison.Ordinal);

        // A wrong password must not leave the client unable to try again.
        Assert.False((await first.LoginAsync("hero", "password-9", ct)).Succeeded);
        AssertOk(await first.LoginAsync("hero", "password-1", ct));

        AssertOk(await second.RegisterAsync("other", "password-2", ct));
        AssertOk(await second.LoginAsync("other", "password-2", ct));

        AssertOk(await first.CreateCharacterAsync("Alice", ct));
        Assert.Contains("taken", (await second.CreateCharacterAsync("alice", ct)).Error, StringComparison.Ordinal);

        var created = Assert.Single((await first.ListCharactersAsync(ct)).Characters);
        AssertOk(await first.DeleteCharacterAsync(created.Id, ct));
        Assert.Empty((await first.ListCharactersAsync(ct)).Characters);
        AssertOk(await second.CreateCharacterAsync("alice", ct));
    }

    private static bool Sees(LiveClientSession viewer, LiveClientSession other) =>
        !other.LocalPlayer.Key.IsEmpty
        && viewer.Runtime.Synchronizer.World.TryGet(other.LocalPlayer.Key, out _);

    private static async Task JoinAsync(LiveClientSession client, string account, string character, CancellationToken ct)
    {
        AssertOk(await client.RegisterAsync(account, "password-1", ct));
        AssertOk(await client.LoginAsync(account, "password-1", ct));
        AssertOk(await client.CreateCharacterAsync(character, ct));
        var created = Assert.Single((await client.ListCharactersAsync(ct)).Characters);
        AssertOk(await client.SelectCharacterAsync(created.Id, ct));
    }

    private static void AssertOk(CryBits.Client.UI.Ports.ClientCommandResult result) =>
        Assert.True(result.Succeeded, result.Error);

    private static async Task WaitUntilAsync(Func<bool> done, Func<int> pump, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        while (!done())
        {
            pump();
            await Task.Delay(16, deadline.Token);
        }
    }

    private static ContentSnapshot BuildGame()
    {
        var map = new MapId(Guid.Parse("70000000-0000-4000-8000-000000000001"));
        var zone = new ZoneId(Guid.Parse("70000000-0000-4000-8000-000000000002"));
        var adventurer = new ClassDefinition
        {
            Id = new ContentId<ClassDefinition>(Guid.Parse("70000000-0000-4000-8000-000000000003")),
            Name = new LocalizationKey("class.adventurer"),
            Sprite = new AssetId(Guid.Parse("70000000-0000-4000-8000-000000000004")),
            AllowedGenders = Gender.Unisex,
            BaseStats = StatBlock.Zero,
            BaseVitals = new CryBits.Content.Definitions.Vitals(100, 30, 100, 30),
            StartMap = map,
            StartPosition = new TilePosition(4, 5),
            StartDirection = Direction.Down,
        };

        var content = new MapContent(
            new MapDefinition
            {
                Id = map,
                Zone = zone,
                Name = new LocalizationKey("map.village"),
                Bounds = new TileRect(0, 0, 32, 32),
                Environment = MapEnvironment.Default,
                Revision = 1,
            },
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(
                new ChunkCoord(0, 0),
                new MapChunk(
                    new ChunkCoord(0, 0),
                    1,
                    ContentHash.FromUtf8("chunk"),
                    TileLayer.Empty,
                    TileLayer.Empty,
                    CollisionMask.Empty)));

        return new ContentSnapshot(
            OfflineDefaults.ContentRevision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                new DefinitionCatalog<ClassDefinition>([adventurer]),
                DefinitionSet.Empty.Items,
                DefinitionSet.Empty.Npcs,
                DefinitionSet.Empty.Shops,
                DefinitionSet.Empty.Tilesets),
            new MapCatalog([content]),
            AssetCatalog.Empty,
            GameRules.Default,
            LocalizationSet.Empty);
    }

    private sealed class Server : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly DirectoryInfo _folder;
        private readonly TransportAddress _address;

        private Server(ServiceProvider services, DirectoryInfo folder, TransportAddress address)
        {
            _services = services;
            _folder = folder;
            _address = address;
        }

        public static async Task<Server> StartAsync(CancellationToken ct)
        {
            DirectoryInfo folder = Directory.CreateTempSubdirectory("crybits-online-");
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Server:ConnectionString"] = "Data Source=" + Path.Combine(folder.FullName, "server.db") + ";Pooling=False",
                    ["Server:Network:ListenPort"] = "0",
                    ["Server:PasswordHashing:MemorySizeKb"] = "8",
                    ["Server:PasswordHashing:Iterations"] = "1",
                    ["Server:PasswordHashing:Parallelism"] = "1",
                })
                .Build();

            var readiness = new ContentReadinessState();
            readiness.Publish(Game);
            var transport = new RecordingTransportFactory();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(readiness);
            services.AddSingleton<IServerTransportFactory>(transport);
            services.AddCryBitsServer(configuration);
            ServiceProvider provider = services.BuildServiceProvider();

            await PersistenceBootstrapper.CreateIfMissingAsync(
                provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServerOptions>>().Value,
                ct);
            await provider.GetRequiredService<ServerRuntime>().StartAsync(ct);
            return new Server(provider, folder, transport.Address);
        }

        public LiveClientSession Client()
        {
            ClientCompositionOptions defaults = HostTestKit.OnlineOptions();
            ClientCompositionOptions options = defaults with
            {
                Connection = new ClientConnectionOptions { Host = _address.Host, Port = _address.Port },
            };
            var cache = new ContentCache();
            return HostTestKit.Session(
                options,
                new UdpClientConnectionFactory(options.Connection),
                new GameLoader(cache),
                cache);
        }

        public async ValueTask DisposeAsync()
        {
            await _services.GetRequiredService<ServerRuntime>().StopAsync(CancellationToken.None);
            await _services.DisposeAsync();
            _folder.Delete(recursive: true);
        }
    }

    private sealed class RecordingTransportFactory : IServerTransportFactory
    {
        public TransportAddress Address { get; private set; }

        public async ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken)
        {
            ITransportListener listener = await new UdpServerTransportFactory(
                new ServerNetworkOptions { ListenPort = 0 },
                maxSessions: 8).CreateAsync(cancellationToken);
            Address = listener.LocalAddress;
            return listener;
        }
    }

    private sealed class GameLoader(ContentCache cache) : IContentSnapshotLoader
    {
        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            byte[] bundle = "game"u8.ToArray();
            ContentHash hash = ContentHash.From(bundle);
            Assert.True(cache.Store(revision, hash, bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(Game, hash));
        }
    }
}
