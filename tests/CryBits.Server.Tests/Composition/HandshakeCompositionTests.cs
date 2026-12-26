using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using CryBits.Persistence.Models;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using CryBits.Simulation.Game;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Buffers;
using System.Collections.Immutable;

namespace CryBits.Server.Tests.Composition;

/// <summary>Verifies the composed server graph binds the handshake and spawn seams.</summary>
public sealed class HandshakeCompositionTests
{
    [Fact]
    public async Task Composition_resolves_the_handshake_factory_and_character_spawner()
    {
        await using var provider = ServerCompositionTests.BuildProvider();

        Assert.IsType<ServerSessionActorFactory>(provider.GetRequiredService<ISessionActorFactory>());
        Assert.IsType<CharacterSpawner>(provider.GetRequiredService<ICharacterSpawner>());
        Assert.Same(
            provider.GetRequiredService<CharacterSpawnQueue>(),
            provider.GetRequiredService<ICharacterSpawnRequestSink>());
    }

    [Fact]
    public async Task Composition_shares_one_explicit_party_registry_across_layout_presence_and_spawner()
    {
        await using ServiceProvider provider = ServerCompositionTests.BuildProvider();

        PartyRegistry parties = provider.GetRequiredService<PartyRegistry>();
        var layout = Assert.IsType<ProductionServerZoneLayout>(provider.GetRequiredService<IZoneLayout>());
        var presence = Assert.IsType<PartySessionPresence>(provider.GetRequiredService<ISessionPresenceSink>());

        Assert.Same(parties, layout.Parties);
        Assert.Same(parties, presence.Parties);
        Assert.NotNull(provider.GetRequiredService<ICharacterSpawner>());
    }

    [Fact]
    public async Task Composed_factory_and_tick_host_complete_an_online_zone_entry()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [$"{ServerOptions.SectionName}:ConnectionString"] = "Data Source=:memory:",
                    [$"{ServerOptions.SectionName}:MaxSessions"] = "8",
                    [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
                    [$"{ServerOptions.SectionName}:Network:ListenPort"] = "0",
                    [$"{ServerOptions.SectionName}:ZoneIds:0"] = TestData.Zone.Value.ToString("D"),
                })
            .Build();
        services.AddCryBitsServer(configuration);

        var account = TestData.Account(username: "alice", passwordHash: "unused");
        var record = TestData.Character("Alice", accountId: account.Id) with { Version = 0 };
        var authentication = new FixedAuthenticationService(account);
        var characters = new FixedCharacterService(record);
        services.RemoveAll<IAuthenticationService>();
        services.AddSingleton<IAuthenticationService>(authentication);
        services.RemoveAll<ICharacterService>();
        services.AddSingleton<ICharacterService>(characters);
        services.RemoveAll<CryBits.Server.Admin.IBanService>();
        services.AddSingleton<CryBits.Server.Admin.IBanService>(new NoBans());

        await using ServiceProvider provider = services.BuildServiceProvider();
        EntityKey[] members = [new EntityKey(record.Id), new EntityKey(Guid.Parse("c4000000-0000-4000-8000-000000000001"))];
        Assert.True(provider.GetRequiredService<PartyRegistry>().Restore(new PartyId(1), members[0], members));
        var content = OnlineServerHarness.BuildContent();
        var readiness = provider.GetRequiredService<ContentReadinessState>();
        readiness.Publish(content);

        var snapshots = provider.GetRequiredService<Snapshots.ISnapshotService>();
        snapshots.MarkBaseline(TestData.Zone);
        var host = provider.GetRequiredService<TickLoop>();
        host.Execute(new Tick(1));

        var world = provider.GetRequiredService<IWorldRuntime>();
        Assert.NotNull(world.FindZone(TestData.Zone));

        var manager = provider.GetRequiredService<ISessionManager>();
        var listener = new ScriptedTransportListener();
        using var lifetime = new CancellationTokenSource();
        _ = manager.RunAsync(listener, lifetime.Token);
        var channel = new FakeSessionChannel();
        listener.Enqueue(channel);

        try
        {
            await Wait.UntilAsync(() => manager.TryGet(channel.Id, out _), "the composed session to be accepted");
            SessionActor actor = manager.Sessions.Single(candidate => candidate.Id == channel.Id);
            await Wait.UntilAsync(
                () => actor.State == SessionState.Authenticating,
                "the composed session to accept the transport");

            await SendControlAsync(
                channel,
                MessageIds.ClientHello,
                new ClientHello(
                    ProtocolVersion.Current,
                    NetworkContract.HashFor(RpgShared.Model),
                    "crybits-test-client",
                    content.Revision.Value,
                    (ulong)ProtocolCapabilities.Snapshots));
            await SendControlAsync(
                channel,
                MessageIds.Authenticate,
                new Authenticate("alice", "secret", Guid.Parse("a0000000-0000-4000-8000-000000000001")));
            await SendControlAsync(
                channel,
                MessageIds.SelectCharacter,
                new SelectCharacter(record.Id));
            await SendControlAsync(
                channel,
                MessageIds.ZoneReady,
                new ZoneReady(TestData.Zone.Value, content.Revision.Value));

            var spawnRequests = provider.GetRequiredService<CharacterSpawnQueue>();
            await Wait.UntilAsync(
                () => actor.State == SessionState.EnteringZone && spawnRequests.Count > 0,
                "the composed session to queue its tick-boundary spawn");
            host.Execute(new Tick(2));
            await Wait.UntilAsync(
                () => actor.State == SessionState.Active,
                "the composed tick to spawn and activate the character");

            ZoneState? zone = world.FindZone(TestData.Zone);
            Assert.NotNull(zone);
            Assert.NotEqual(EntityHandle.None, actor.SpawnHandle);
            Assert.True(zone.World.Entities.IsAlive(actor.SpawnHandle));
            Assert.Equal("Alice", zone.World.Read<PlayerProfile>(actor.SpawnHandle).Name.ToString());
            PartyRegistry parties = provider.GetRequiredService<PartyRegistry>();
            Assert.True(parties.TryGetParty(new EntityKey(record.Id), out PartyView view));
            Assert.Equal(2, view.MemberCount);
        }
        finally
        {
            await manager.StopAcceptingAsync();
            await manager.StopIngressAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            lifetime.Cancel();
            await listener.DisposeAsync();
        }
    }

    private static async Task SendControlAsync<T>(FakeSessionChannel channel, ushort messageId, T payload)
        where T : struct
    {
        var body = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(messageId, payload, body));
        var framed = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(messageId, FrameFlags.None, MessageChannel.Control, 0, body.WrittenSpan),
            body.WrittenSpan);
        channel.Push(ChannelKind.Control, framed.WrittenMemory.ToArray());
        await Task.CompletedTask;
    }

    private sealed class NoBans : CryBits.Server.Admin.IBanService
    {
        public Task<bool> IsAddressBannedAsync(string? address, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> IsAccountBannedAsync(Guid accountId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> IsCharacterBannedAsync(Guid characterId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<Result<BanRecord>> BanAsync(
            BanKind kind,
            string target,
            string? reason,
            string bannedBy,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<BanRecord>.Fail(CryBits.Server.Admin.BanErrors.PersistenceFailedError(
                CryBits.Persistence.PersistenceErrors.InvalidStateError("bans disabled"))));

        public Task<Result> UnbanAsync(
            BanKind kind,
            string target,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Fail(CryBits.Server.Admin.BanErrors.PersistenceFailedError(
                CryBits.Persistence.PersistenceErrors.InvalidStateError("bans disabled"))));

        public Task<Result<System.Collections.Generic.IReadOnlyList<BanRecord>>> ListAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<System.Collections.Generic.IReadOnlyList<BanRecord>>.Ok([]));
    }

    private sealed class FixedAuthenticationService : IAuthenticationService
    {
        private readonly AccountRecord _account;

        public FixedAuthenticationService(AccountRecord account) => _account = account;

        public Task<Result<AuthenticatedAccount>> AuthenticateAsync(
            string username,
            string password,
            string? address = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<AuthenticatedAccount>.Ok(new AuthenticatedAccount(_account, Rehashed: false)));
    }

    private sealed class FixedCharacterService : ICharacterService
    {
        private readonly CharacterRecord _record;

        public FixedCharacterService(CharacterRecord record)
        {
            _record = record;
        }

        public Task<Result<ImmutableArray<CharacterListEntry>>> ListAsync(
            Guid accountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                Result<ImmutableArray<CharacterListEntry>>.Ok(
                    ImmutableArray.Create(
                        new CharacterListEntry(_record.Id, _record.NameDisplay, _record.ClassId, _record.State.Level))));

        public Task<Result<CharacterRecord>> CreateAsync(
            Guid accountId,
            CreateCharacterRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<CharacterRecord>.Fail(CharacterErrors.MissingStateError("unsupported")));

        public Task<Result> DeleteAsync(
        Guid accountId,
        Guid characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result.Fail(CharacterErrors.MissingStateError("unsupported")));

        public Task<Result<CharacterSpawnRequest>> SelectAsync(
                Guid accountId,
                Guid characterId,
                byte accessLevel,
                CancellationToken cancellationToken = default) =>
                Task.FromResult(
                    Result<CharacterSpawnRequest>.Ok(new CharacterSpawnRequest(_record, new EntityKey(_record.Id), accessLevel)));

        public Task<Result<CharacterRecord>> SaveAsync(
            CryBits.Server.Characters.SessionCharacter snapshot,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<CharacterRecord>.Fail(CharacterErrors.MissingStateError("unsupported")));
    }
}
