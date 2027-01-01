using System.Diagnostics;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Desktop;
using CryBits.Client.Desktop.SinglePlayer;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Server.Setup;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;

namespace CryBits.EndToEnd.Tests;

/// <summary>Single-player starts the real server program and saves to SQLite beside the game.</summary>
public sealed class SinglePlayerTests
{
    [Fact]
    public async Task The_client_starts_a_real_server_and_a_player_moves_in_the_production_world()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-single-player-").FullName;
        try
        {
            var game = Path.Combine(root, "game");
            Directory.CreateDirectory(game);
            BuildStarterGame(game);
            var database = Path.Combine(root, "save.db");
            var options = new LaunchOptions
            {
                Game = game,
                SinglePlayer = true,
                Database = database,
                ServerProgram = LocalServer.ResolveProgram(null),
            };

            await using var server = LocalServer.Start(options, ct);

            Assert.True(server.IsRunning);
            Assert.True(File.Exists(database));
            Assert.True(server.Port > 0);

            var defaults = HostTestKit.OnlineOptions();
            var clientOptions = defaults with { Connection = server.Connect(new ClientConnectionOptions()) };
            var cache = new ContentCache();
            await using var client = HostTestKit.Session(
                clientOptions,
                new UdpClientConnectionFactory(clientOptions.Connection),
                new GameLoader(Path.Combine(game, GameContent.BundleName), cache),
                cache
            );

            Assert.True((await client.Accounts.RegisterAsync("hero", "password-1", ct)).Succeeded);
            Assert.True((await client.Accounts.LoginAsync("hero", "password-1", ct)).Succeeded);
            Assert.True((await client.Characters.CreateCharacterAsync("Alice", ct)).Succeeded);
            var created = Assert.Single((await client.Characters.ListCharactersAsync(ct)).Characters);
            Assert.True((await client.Characters.SelectCharacterAsync(created.Id, ct)).Succeeded);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            while (!client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out _))
            {
                client.Pump();
                await Task.Delay(25, deadline.Token);
            }

            // The production movement system moves the character on the server and replicates the new tile.
            var start = Self(client).Position.Tile;
            using var moving = CancellationTokenSource.CreateLinkedTokenSource(ct);
            moving.CancelAfter(TimeSpan.FromSeconds(10));
            while (Self(client).Position.Tile == start)
            {
                await new MovementSender(client.Commands).SendMoveAsync(
                    Contracts.Movement.Free.Heading.FromVector(0, 1024 * 4),
                    run: false,
                    moving.Token
                );
                await Task.Delay(33, moving.Token);
                client.Pump();
            }

            Assert.NotEqual(start, Self(client).Position.Tile);
            Assert.True(Nearest(client, EntityKind.Npc) is not null, "the production world loads its NPCs");
        }
        finally
        {
            TestFolders.Delete(root);
        }
    }

    [Fact]
    public async Task The_client_graph_starts_and_stops_its_own_local_server()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-single-player-").FullName;
        try
        {
            var game = Path.Combine(root, "game");
            Directory.CreateDirectory(game);
            BuildStarterGame(game);
            var options = new LaunchOptions
            {
                Game = game,
                SinglePlayer = true,
                Database = Path.Combine(root, "save.db"),
            };

            var desktop = DesktopClient.Create(options, ct);
            var server = desktop.LocalServer;
            Assert.NotNull(server);
            Assert.True(server!.IsRunning);
            Assert.True(server.Port > 0);

            // The player types no fingerprint and nothing about the certificate is written to the game.
            var accounts = desktop.Client.Session.Accounts;
            var registered = await accounts.RegisterAsync("hero", "password-1", ct);
            Assert.True(registered.Succeeded, registered.Error);
            var signedIn = await accounts.LoginAsync("hero", "password-1", ct);
            Assert.True(signedIn.Succeeded, signedIn.Error);
            Assert.False(Directory.Exists(Path.Combine(game, "server-data")));

            await desktop.DisposeAsync();
            Assert.False(server.IsRunning);
        }
        finally
        {
            TestFolders.Delete(root);
        }
    }

    [Fact]
    public async Task Starting_a_second_single_player_server_on_the_same_save_is_refused_with_a_clear_message()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-single-player-lock-").FullName;
        try
        {
            var game = Path.Combine(root, "game");
            Directory.CreateDirectory(game);
            BuildStarterGame(game);
            var database = Path.Combine(root, "save.db");
            var options = new LaunchOptions
            {
                Game = game,
                SinglePlayer = true,
                Database = database,
                ServerProgram = LocalServer.ResolveProgram(null),
            };

            await using var first = LocalServer.Start(options, ct);
            Assert.True(first.IsRunning);

            var error = Assert.Throws<InvalidOperationException>(() => LocalServer.Start(options, ct));
            Assert.Contains("already using", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(database, error.Message, StringComparison.Ordinal);
        }
        finally
        {
            TestFolders.Delete(root);
        }
    }

    [Fact]
    public async Task Closing_the_client_and_local_server_immediately_keeps_the_saved_position()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("crybits-single-player-save-").FullName;
        try
        {
            var game = Path.Combine(root, "game");
            Directory.CreateDirectory(game);
            BuildStarterGame(game);
            var database = Path.Combine(root, "save.db");
            var options = new LaunchOptions
            {
                Game = game,
                SinglePlayer = true,
                Database = database,
            };

            TilePosition moved;
            var server = LocalServer.Start(options, ct);
            var client = Connect(server, game);
            AssertOk(await client.Accounts.RegisterAsync("hero", "password-1", ct));
            AssertOk(await client.Accounts.LoginAsync("hero", "password-1", ct));
            AssertOk(await client.Characters.CreateCharacterAsync("Alice", ct));
            var created = Assert.Single((await client.Characters.ListCharactersAsync(ct)).Characters);
            AssertOk(await client.Characters.SelectCharacterAsync(created.Id, ct));
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                while (!client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out _))
                {
                    client.Pump();
                    await Task.Delay(25, deadline.Token);
                }

                var start = Self(client).Position.Tile;
                while (Self(client).Position.Tile == start)
                {
                    await new MovementSender(client.Commands).SendMoveAsync(
                        Contracts.Movement.Free.Heading.FromVector(0, 1024 * 4),
                        run: false,
                        deadline.Token
                    );
                    await Task.Delay(33, deadline.Token);
                    client.Pump();
                }

                // Moves already sent still land, so wait until the character stands still.
                var still = Stopwatch.StartNew();
                moved = Self(client).Position.Tile;
                while (still.Elapsed < TimeSpan.FromSeconds(1))
                {
                    await Task.Delay(33, deadline.Token);
                    client.Pump();
                    if (Self(client).Position.Tile != moved)
                    {
                        moved = Self(client).Position.Tile;
                        still.Restart();
                    }
                }

                Assert.NotEqual(start, moved);
            }

            // Close right after moving: the client disconnects and the local server drains and flushes.
            await client.DisposeAsync();
            await server.DisposeAsync();

            await using var reopened = LocalServer.Start(options, ct);
            var returned = Connect(reopened, game);
            await using (returned)
            {
                AssertOk(await returned.Accounts.LoginAsync("hero", "password-1", ct));
                var characters = (await returned.Characters.ListCharactersAsync(ct)).Characters;
                var chosen = Assert.Single(characters);
                AssertOk(await returned.Characters.SelectCharacterAsync(chosen.Id, ct));
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                while (!returned.Runtime.Synchronizer.World.TryGet(returned.LocalPlayer.Key, out _))
                {
                    returned.Pump();
                    await Task.Delay(25, deadline.Token);
                }

                Assert.Equal(moved, Self(returned).Position.Tile);
            }
        }
        finally
        {
            TestFolders.Delete(root);
        }
    }

    private static ServerConnection Connect(LocalServer server, string game)
    {
        var defaults = HostTestKit.OnlineOptions();
        var clientOptions = defaults with { Connection = server.Connect(new ClientConnectionOptions()) };
        var cache = new ContentCache();
        return HostTestKit.Session(
            clientOptions,
            new UdpClientConnectionFactory(clientOptions.Connection),
            new GameLoader(Path.Combine(game, GameContent.BundleName), cache),
            cache
        );
    }

    private static void AssertOk(ClientCommandResult result) => Assert.True(result.Succeeded, result.Error);

    [Fact]
    public void The_product_has_one_gameplay_zone_layout()
    {
        Type[] layouts =
        [
            .. typeof(ProductionServerZoneLayout)
                .Assembly.GetTypes()
                .Where(type =>
                    typeof(IZoneLayout).IsAssignableFrom(type) && type is { IsClass: true, IsAbstract: false }
                ),
        ];

        Assert.Equal([typeof(ProductionServerZoneLayout)], layouts);
    }

    private static ReplicaEntity Self(ServerConnection client)
    {
        Assert.True(client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out var self));
        return self;
    }

    private static ReplicaEntity? Nearest(ServerConnection client, EntityKind kind)
    {
        var self = Self(client);
        return client
            .Runtime.Synchronizer.World.Entities.Where(entity => entity.Kind == kind && entity.Vitals.Hp > 0)
            .OrderBy(entity => self.Position.World.DistanceSquared(entity.Position.World))
            .FirstOrDefault();
    }

    private static void BuildStarterGame(string output)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CryBits.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var source = Path.Combine(root.FullName, "samples", "StarterGame");
        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                source,
                Path.Combine(source, "assets"),
                ContentRevision.New(),
                ContentSchemaVersion.Current,
                Strict: true,
                Path.Combine(output, GameContent.BundleName),
                Effects: RpgShared.Model.Effects
            )
        );
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
    }

    private sealed class GameLoader(string bundlePath, ContentCache cache) : IContentSnapshotLoader
    {
        public async Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            var bundle = await File.ReadAllBytesAsync(bundlePath, ct);
            var hash = ContentHash.From(bundle);
            Assert.True(cache.Store(revision, hash, bundle).Success);
            var decoded = ContentBundleSnapshotReader.Read(
                bundle,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                revision
            );
            Assert.True(decoded.Success, decoded.Error?.Message);
            return ContentSnapshotLoadResult.Ok(decoded.Snapshot!, hash);
        }
    }
}
