using System.Buffers;
using CryBits.Client.Composition;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Net.Loopback;
using CryBits.Offline.Host;
using CryBits.Persistence.Repositories;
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
            ["Server:Quic:ListenPort"] = "0",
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
        uint sequence = 0;
        TilePosition after = before;

        for (var attempt = 0; attempt < 40 && after == before; attempt++)
        {
            sequence++;

            var payload = new ArrayBufferWriter<byte>();
            Assert.True(
                MessageRegistry.TryWrite(
                    MessageIds.Move,
                    new Move(alias, sequence, WireDirection.Right, WireMovementMode.Walk),
                    payload));

            var framed = new ArrayBufferWriter<byte>();
            FrameCodec.Write(
                framed,
                FrameCodec.CreateHeader(
                    MessageIds.Move,
                    FrameFlags.None,
                    MessageChannel.Commands,
                    sequence,
                    payload.WrittenSpan),
                payload.WrittenSpan);

            await client.SendCommandFrameAsync(framed.WrittenMemory, TestContext.Current.CancellationToken);
            await Task.Delay(150, TestContext.Current.CancellationToken);
            client.Pump();
            after = zone.World.Read<Position>(bootstrap.PlayerHandle).Tile;
        }

        Assert.True(
            after.X != before.X || after.Y != before.Y,
            "The authoritative position did not move after the command was accepted.");

        var attackPayload = new ArrayBufferWriter<byte>();
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.Attack,
                new Attack(alias, ++sequence, alias),
                attackPayload));

        var attackFrame = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            attackFrame,
            FrameCodec.CreateHeader(
                MessageIds.Attack,
                FrameFlags.None,
                MessageChannel.Commands,
                sequence,
                attackPayload.WrittenSpan),
            attackPayload.WrittenSpan);

        OfflineZoneLayout layout = provider.GetRequiredService<OfflineZoneLayout>();
        await client.SendCommandFrameAsync(attackFrame.WrittenMemory, TestContext.Current.CancellationToken);

        var attackDeadline = TimeProvider.System.GetTimestamp() + (long)(TimeProvider.System.TimestampFrequency * 20);
        while (layout.Attacker.Accepted == 0 && TimeProvider.System.GetTimestamp() < attackDeadline)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.True(layout.Attacker.Accepted > 0, "The attack command never reached the simulation.");

        await runtime.StopAsync(TestContext.Current.CancellationToken);

        IPersistenceStoreFactory storeFactory = provider.GetRequiredService<IPersistenceStoreFactory>();
        await using IPersistenceScope scope = await storeFactory.OpenScopeAsync(
            TestContext.Current.CancellationToken);
        var stored = await scope.Characters.GetAsync(
            bootstrap.CharacterId,
            TestContext.Current.CancellationToken);

        Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Code : string.Empty);
        // The drain flush is cooperative; on a loaded machine it can complete just after StopAsync.
        var persistDeadline = TimeProvider.System.GetTimestamp()
            + (long)(TimeProvider.System.TimestampFrequency * 10);
        while ((stored.IsFailure || stored.Value.Version == 0)
            && TimeProvider.System.GetTimestamp() < persistDeadline)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            await using var reread = await storeFactory.OpenScopeAsync(TestContext.Current.CancellationToken);
            stored = await reread.Characters.GetAsync(
                bootstrap.CharacterId,
                TestContext.Current.CancellationToken);
        }

        Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Code : string.Empty);
        Assert.True(
            stored.Value.Version > 0,
            "The character row was never advanced by a persisted snapshot.");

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

    /// <summary>
    /// The loopback pump as a hosted service, started explicitly by the test.
    /// </summary>
    public sealed class LegalPump : BackgroundService
    {
        private readonly LoopbackNetwork _network;

        public LegalPump(LoopbackNetwork network) => _network = network;

        public void Start(CancellationToken ct) => _ = ExecuteAsync(ct);

        public void Stop()
        {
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
