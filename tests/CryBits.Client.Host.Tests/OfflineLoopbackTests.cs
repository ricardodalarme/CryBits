using System.Buffers;
using CryBits.Client.Composition;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Client.UI.Ports;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Net.Loopback;
using CryBits.Offline.Host;
using CryBits.Persistence.Repositories;
using CryBits.Presentation.Views;
using CryBits.Protocol.Framing;
using CryBits.Protocol.Messages;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CryBits.Client.Host.Tests;

/// <summary>Runs the embedded server over the real loopback transport.</summary>
public sealed class OfflineLoopbackTests
{
    [Fact(Timeout = 120_000)]
    public async Task Offline_session_reaches_active_and_persists_a_move()
    {
        string root = Path.Combine(Path.GetTempPath(), "crybits-offline-loopback", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        string database = "Data Source=" + Path.Combine(root, "offline.db");
        var network = new LoopbackNetwork(LoopbackNetworkOptions.Default);
        var address = new TransportAddress("127.0.0.1", 0);

        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Server:ConnectionString"] = database,
            ["Server:Persistence:Provider"] = "Sqlite",
            ["Server:Persistence:SnapshotDebounceSeconds"] = "1",
            ["Server:ContentServiceEndpoint"] = "",
            ["Server:Network:ListenPort"] = "0",
            ["Server:TickRate"] = "30",
            ["Server:SnapshotRate"] = "30",
            ["Client:Offline"] = "true",
            ["Client:Connection:Host"] = "127.0.0.1",
            ["Client:Connection:Port"] = "1",
            ["Client:Connection:ZoneId"] = OfflineDefaults.Zone.Value.ToString("D"),
            ["Client:Content:CacheDirectory"] = Path.Combine(root, "content"),
            ["Client:Content:Revision"] = OfflineDefaults.ContentRevision.Value.ToString("D"),
            ["Client:Audio:Enabled"] = "false",
            ["Client:Host:Headless"] = "true",
        };

        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(network);
        services.AddCryBitsServer(configuration);
        services.RemoveAll<IServerTransportFactory>();
        services.AddSingleton<IServerTransportFactory>(_ => new LoopbackServerTransportFactory(network, address));
        services.AddSingleton<OfflineZoneLayout>();
        services.RemoveAll<IServerZoneLayout>();
        services.AddSingleton<IServerZoneLayout>(provider => provider.GetRequiredService<OfflineZoneLayout>());
        services.AddCryBitsClient(configuration);
        services.AddCryBitsOfflineTransport(network, address);
        services.AddSingleton<OfflineBootstrapService>();
        services.AddHostedService(provider => provider.GetRequiredService<OfflineBootstrapService>());

        await using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        ServerOptions serverOptions = provider.GetRequiredService<IOptions<ServerOptions>>().Value;
        await PersistenceBootstrapper.ApplyMigrationsAsync(
            serverOptions,
            TestContext.Current.CancellationToken);

        ServerRuntime runtime = provider.GetRequiredService<ServerRuntime>();
        await runtime.StartAsync(TestContext.Current.CancellationToken);

        var pump = new LegalPump(network);
        pump.Start(TestContext.Current.CancellationToken);

        var bootstrap = provider.GetRequiredService<OfflineBootstrapService>();
        await bootstrap.StartAsync(TestContext.Current.CancellationToken);

        LiveClientSession client = provider.GetRequiredService<LiveClientSession>();
        Assert.True(client.IsActive);
        Assert.NotEqual(EntityHandle.None, bootstrap.PlayerHandle);

        IWorldRuntime world = provider.GetRequiredService<IWorldRuntime>();
        ZoneState zone = Assert.IsType<ZoneState>(world.FindZone(OfflineDefaults.Zone));

        TilePosition before = zone.World.Read<Position>(bootstrap.PlayerHandle).Tile;

        var alias = await WaitForLocalAliasAsync(
            client,
            bootstrap,
            runtime,
            TestContext.Current.CancellationToken);

        uint sequence = 1;
        var movePayload = new ArrayBufferWriter<byte>();
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.Move,
                new Move(alias, sequence, WireDirection.Right, WireMovementMode.Walk),
                movePayload));

        var moveFrame = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            moveFrame,
            FrameCodec.CreateHeader(
                MessageIds.Move,
                FrameFlags.None,
                MessageChannel.Commands,
                sequence,
                movePayload.WrittenSpan),
            movePayload.WrittenSpan);

        await client.SendCommandFrameAsync(moveFrame.WrittenMemory, TestContext.Current.CancellationToken);

        await WaitUntilAsync(
            () =>
            {
                client.Pump();
                TilePosition current = zone.World.Read<Position>(bootstrap.PlayerHandle).Tile;
                return current.X != before.X || current.Y != before.Y;
            },
            "The authoritative position did not move after the command was accepted.");

        TilePosition after = zone.World.Read<Position>(bootstrap.PlayerHandle).Tile;

        // The replica must converge on the exact tile the server holds, not merely receive some snapshot.
        await WaitUntilAsync(
            () =>
            {
                client.Pump();
                return client.Runtime.Synchronizer.World.TryGet(bootstrap.PlayerKey, out ReplicaEntity? replicated)
                    && replicated.Position.Tile == after;
            },
            "The client replica never matched the authoritative tile.");

        Assert.True(
            client.Runtime.Synchronizer.World.TryGet(bootstrap.PlayerKey, out ReplicaEntity? entity));
        Assert.Equal(after, entity!.Position.Tile);

        uint attackSequence = ++sequence;
        var attackPayload = new ArrayBufferWriter<byte>();
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.Attack,
                new Attack(alias, attackSequence, alias),
                attackPayload));

        var attackFrame = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            attackFrame,
            FrameCodec.CreateHeader(
                MessageIds.Attack,
                FrameFlags.None,
                MessageChannel.Commands,
                attackSequence,
                attackPayload.WrittenSpan),
            attackPayload.WrittenSpan);

        OfflineZoneLayout layout = provider.GetRequiredService<OfflineZoneLayout>();
        await client.SendCommandFrameAsync(attackFrame.WrittenMemory, TestContext.Current.CancellationToken);

        await WaitUntilAsync(
            () => layout.Attacker.Accepted > 0,
            "The attack command never reached the simulation.");

        // Disconnect the client and wait for the server's drain completion signal instead of relying on a
        // shutdown timeout: the drain enqueues the disconnect-priority snapshot deterministically.
        ISessionManager sessions = provider.GetRequiredService<ISessionManager>();
        SessionActor actor = Assert.Single(sessions.Sessions);
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        actor.Disconnected += (_, _) => drained.TrySetResult();

        ClientCommandResult disconnected = await client.DisconnectAsync(TestContext.Current.CancellationToken);
        Assert.True(disconnected.Succeeded, disconnected.Error);
        await drained.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Equal(SessionState.Closed, actor.State);

        await runtime.StopAsync(TestContext.Current.CancellationToken);

        ICharacterPersistenceWorker worker = provider.GetRequiredService<ICharacterPersistenceWorker>();
        TickCharacterPersistence persistence = provider.GetRequiredService<TickCharacterPersistence>();

        Assert.Equal(0, runtime.Status.PersistenceFailures);
        Assert.Equal(0, runtime.Status.FailedCharacters);
        Assert.True(runtime.Status.SavedCharacters > 0, "The persistence worker never reported a save.");
        Assert.Equal(0, worker.FailedCount);
        Assert.True(worker.SavedCount > 0, "The persistence worker saved no character.");
        Assert.False(persistence.IsDegraded, "The persistence boundary reported a degraded flush.");
        Assert.Equal(0, persistence.Queue.Count);

        IPersistenceStoreFactory storeFactory = provider.GetRequiredService<IPersistenceStoreFactory>();
        await using IPersistenceScope scope = await storeFactory.OpenScopeAsync(
            TestContext.Current.CancellationToken);
        var stored = await scope.Characters.GetAsync(
            bootstrap.CharacterId,
            TestContext.Current.CancellationToken);

        Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Code : string.Empty);
        Assert.True(
            stored.Value.Version > 0,
            "The character row was never advanced by a persisted snapshot.");
        Assert.Equal(after, stored.Value.State.Tile);

        pump.Stop();
    }

    private static async Task<uint> WaitForLocalAliasAsync(
        LiveClientSession client,
        OfflineBootstrapService bootstrap,
        ServerRuntime runtime,
        CancellationToken ct)
    {
        var deadline = TimeProvider.System.GetTimestamp() + (long)(TimeProvider.System.TimestampFrequency * 20);

        while (TimeProvider.System.GetTimestamp() < deadline)
        {
            client.Pump();

            if (client.Runtime.Synchronizer.World.TryGet(bootstrap.PlayerKey, out var entity))
            {
                return entity.WireId.Value;
            }

            await Task.Delay(20, ct);
        }

        throw new TimeoutException(
            $"The player never appeared in the replica (snapshots={client.SnapshotCount}, decodeFailures={client.DecodeFailures}, events={client.EventCount}, tickFaults={runtime.Status.TickFaults}, running={runtime.Status.IsRunning}).");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string detail)
    {
        var deadline = TimeProvider.System.GetTimestamp()
            + (long)(TimeProvider.System.TimestampFrequency * 20);

        while (TimeProvider.System.GetTimestamp() < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException(detail);
    }

    /// <summary>
    /// The loopback pump as a hosted service, started explicitly by the test.
    /// </summary>
    public sealed class LegalPump : BackgroundService
    {
        private readonly LoopbackNetwork _network;
        private CancellationTokenSource? _lifetime;

        public LegalPump(LoopbackNetwork network) => _network = network;

        public void Start(CancellationToken ct)
        {
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _ = ExecuteAsync(_lifetime.Token);
        }

        public void Stop()
        {
            _lifetime?.Cancel();
            _lifetime?.Dispose();
            _lifetime = null;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                _network.Pump(TimeSpan.FromMilliseconds(1));
                await Task.Delay(1, stoppingToken).ConfigureAwait(false);
            }
        }
    }
}
