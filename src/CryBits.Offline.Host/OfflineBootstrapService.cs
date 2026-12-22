using CryBits.Client.Composition;
using CryBits.Client.Composition.Assets;
using CryBits.Client.Composition.Content;
using CryBits.Client.Composition.Session;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;
using CryBits.Server.World;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CryBits.Offline.Host;

/// <summary>
/// Brings the embedded server and the local client to a live session.
/// </summary>
/// <remarks>
/// <para>
/// The offline host is the one project that composes both sides. This service seeds a local account and
/// character, publishes the local content revision, opens the loopback session, drives the server session
/// actor through its lifecycle, spawns the player entity, and finally marks the local client session active.
/// </para>
/// <para>
/// <b>Documented seam.</b> The server package does not expose the wire control-plane handshake yet
/// (ClientHello/Authenticate/SelectCharacter/ZoneReady are decoded only as later-package work). The embedded
/// session therefore enqueues the lifecycle messages the actor already accepts; commands and snapshots then
/// travel over the real loopback transport, the real ingress, and the real snapshot sender. Replacing this
/// bootstrap with the wire handshake is a server-lane change and does not alter the client host.
/// </para>
/// </remarks>
public sealed class OfflineBootstrapService : IHostedService
{
    private const string DemoUsername = "offline";
    private const string DemoPassword = "offline-password";
    private const string DemoCharacter = "Hero";

    private readonly IContentSnapshotLoader _content;
    private readonly ContentReadinessState _readiness;
    private readonly ActiveContent _activeContent;
    private readonly IWorldRuntime _world;
    private readonly IWorldEntryGate _entryGate;
    private readonly ISessionManager _sessions;
    private readonly ICharacterService _characters;
    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly IPasswordHasher _hasher;
    private readonly LiveClientSession _client;
    private readonly OfflineZoneLayout _layout;
    private readonly TimeProvider _time;
    private readonly ILogger<OfflineBootstrapService> _logger;

    /// <summary>Creates the bootstrap.</summary>
    /// <param name="content">The content loader.</param>
    /// <param name="readiness">The server content readiness seam.</param>
    /// <param name="activeContent">The client active content catalog.</param>
    /// <param name="world">The server world.</param>
    /// <param name="entryGate">The zone entry gate.</param>
    /// <param name="sessions">The session registry.</param>
    /// <param name="characters">The character service.</param>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="hasher">The password hasher used to seed the local account.</param>
    /// <param name="client">The local client session.</param>
    /// <param name="layout">The offline zone layout.</param>
    /// <param name="time">The clock used for durable timestamps.</param>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public OfflineBootstrapService(
        IContentSnapshotLoader content,
        ContentReadinessState readiness,
        ActiveContent activeContent,
        IWorldRuntime world,
        IWorldEntryGate entryGate,
        ISessionManager sessions,
        ICharacterService characters,
        IPersistenceStoreFactory storeFactory,
        IPasswordHasher hasher,
        LiveClientSession client,
        OfflineZoneLayout layout,
        TimeProvider time,
        ILogger<OfflineBootstrapService> logger)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _readiness = readiness ?? throw new ArgumentNullException(nameof(readiness));
        _activeContent = activeContent ?? throw new ArgumentNullException(nameof(activeContent));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _entryGate = entryGate ?? throw new ArgumentNullException(nameof(entryGate));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _characters = characters ?? throw new ArgumentNullException(nameof(characters));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Returns whether the local session reached the active state.</summary>
    public bool IsActive => _client.IsActive;

    /// <summary>The zone-local handle of the spawned player, or <see cref="EntityHandle.None"/>.</summary>
    public EntityHandle PlayerHandle { get; private set; } = EntityHandle.None;

    /// <summary>The durable key of the spawned player.</summary>
    public EntityKey PlayerKey { get; private set; }

    /// <summary>The seeded character identity.</summary>
    public Guid CharacterId { get; private set; }

    /// <summary>The seeded account identity.</summary>
    public Guid AccountId { get; private set; }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ContentSnapshotLoadResult loaded = await _content.LoadAsync(OfflineDefaults.ContentRevision, cancellationToken)
            .ConfigureAwait(false);

        if (!loaded.Success || loaded.Snapshot is null)
        {
            throw new InvalidOperationException(
                "The offline host has no content revision: " + loaded.Error);
        }

        ContentSnapshot snapshot = loaded.Snapshot;
        _readiness.Publish(snapshot);
        _activeContent.Activate(snapshot);

        (AccountId, CharacterId) = await SeedAsync(cancellationToken).ConfigureAwait(false);

        ZoneId zoneId = _layout.Zone;
        await WaitAsync(
            () => _entryGate.CanEnter(zoneId),
            "the content baseline and zone did not become ready",
            cancellationToken).ConfigureAwait(false);

        await _client.ConnectTransportAsync(cancellationToken).ConfigureAwait(false);

        SessionActor actor = await WaitForActorAsync(cancellationToken).ConfigureAwait(false);

        // The accept loop enqueues TransportAccepted after adding the session to the registry, so the
        // bootstrap must wait for the actor to leave Connecting before enqueueing any lifecycle fact:
        // a trigger delivered one state early is a protocol violation that closes the session.
        await WaitForStateAsync(
            actor,
            SessionState.Authenticating,
            "the loopback session did not accept the transport",
            cancellationToken).ConfigureAwait(false);

        _ = actor.TryEnqueue(new SessionMessage.AuthenticationSucceeded(AccountId));
        await WaitForStateAsync(
            actor,
            SessionState.Authenticated,
            "the offline authentication did not complete",
            cancellationToken).ConfigureAwait(false);

        _ = actor.TryEnqueue(new SessionMessage.CharacterSelectionStarted());
        await WaitForStateAsync(
            actor,
            SessionState.SelectingCharacter,
            "the offline session did not enter character selection",
            cancellationToken).ConfigureAwait(false);

        _ = actor.TryEnqueue(new SessionMessage.CharacterSelected(CharacterId));
        await WaitForStateAsync(
            actor,
            SessionState.LoadingContent,
            "the session did not enter character loading",
            cancellationToken).ConfigureAwait(false);

        Result<CharacterSpawnRequest> selected = await _characters
            .SelectAsync(AccountId, CharacterId, accessLevel: 0, cancellationToken)
            .ConfigureAwait(false);
        if (selected.IsFailure)
        {
            throw new InvalidOperationException(
                "The offline character could not be selected: " + selected.Error.Code);
        }

        CharacterSpawnRequest spawn = selected.Value;

        await AttachWithRetryAsync(actor, spawn, cancellationToken).ConfigureAwait(false);

        ZoneState zone = _world.FindZone(zoneId)
            ?? throw new InvalidOperationException("The offline zone disappeared before the player spawned.");

        PlayerHandle = OfflinePlayerSpawner.Spawn(zone, spawn);
        PlayerKey = spawn.Key;

        _ = actor.TryEnqueue(new SessionMessage.ContentLoaded());
        await WaitForStateAsync(
            actor,
            SessionState.EnteringZone,
            "the offline session did not enter the zone",
            cancellationToken).ConfigureAwait(false);

        _ = actor.TryEnqueue(
            new SessionMessage.ZoneReadyReceived(
                new CryBits.Protocol.Messages.ZoneReady(zoneId.Value, snapshot.Revision.Value)));
        await WaitForStateAsync(
            actor,
            SessionState.Active,
            "the offline session did not reach Active",
            cancellationToken).ConfigureAwait(false);

        await _client.CompleteOfflineEntryAsync(
            zoneId.Value,
            snapshot.Revision,
            spawn.Record.NameDisplay,
            spawn.State.Level,
            spawn.Key).ConfigureAwait(false);

        _logger.LogInformation(
            "Offline session is active in zone {Zone} as {Character} at {Tile}.",
            zoneId,
            spawn.Record.NameDisplay,
            spawn.Components.Position.Tile);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task<(Guid AccountId, Guid CharacterId)> SeedAsync(CancellationToken ct)
    {
        await using IPersistenceScope scope = await _storeFactory.OpenScopeAsync(ct).ConfigureAwait(false);

        DateTimeOffset now = _time.GetUtcNow();
        string normalized = DemoUsername.ToUpperInvariant();

        Result<AccountRecord> existing = await scope.Accounts
            .FindByNormalizedUsernameAsync(normalized, ct)
            .ConfigureAwait(false);

        AccountRecord account;
        if (existing.IsSuccess)
        {
            account = existing.Value;
        }
        else
        {
            account = new AccountRecord(
                Guid.CreateVersion7(),
                normalized,
                DemoUsername,
                _hasher.Hash(DemoPassword),
                _hasher.Scheme,
                Access: 0,
                AccountStatusPolicy.Active,
                Version: 0,
                now,
                now);

            Result<AccountRecord> created = await scope.Accounts.CreateAsync(account, ct).ConfigureAwait(false);
            if (created.IsFailure)
            {
                throw new InvalidOperationException(
                    "The offline account could not be created: " + created.Error.Code);
            }

            account = created.Value;
        }

        Result<System.Collections.Immutable.ImmutableArray<CharacterRecord>> characters =
            await scope.Characters.ListByAccountAsync(account.Id, ct).ConfigureAwait(false);
        if (characters.IsFailure)
        {
            throw new InvalidOperationException(
                "The offline character list could not be read: " + characters.Error.Code);
        }

        CharacterRecord record;
        if (characters.Value.Length > 0)
        {
            record = characters.Value[0];
        }
        else
        {
            var tile = new TilePosition(10, 10);
            var request = new CreateCharacterRequest(
                DemoCharacter,
                OfflineDefaults.Class,
                OfflineDefaults.Zone,
                OfflineDefaults.Map,
                tile,
                WorldPosition.FromTile(tile),
                Direction.Down,
                OfflineDefaults.ContentRevision);

            Result<CharacterRecord> created = await _characters
                .CreateAsync(account.Id, request, ct)
                .ConfigureAwait(false);
            if (created.IsFailure)
            {
                throw new InvalidOperationException(
                    "The offline character could not be created: " + created.Error.Code);
            }

            record = created.Value;
        }

        return (account.Id, record.Id);
    }

    private async Task<SessionActor> WaitForActorAsync(CancellationToken ct)
    {
        SessionActor? actor = null;

        await WaitAsync(
            () =>
            {
                actor = _sessions.Sessions.FirstOrDefault();
                return actor is not null;
            },
            "the loopback session was not accepted",
            ct).ConfigureAwait(false);

        return actor!;
    }

    private static async Task AttachWithRetryAsync(
        SessionActor actor,
        CharacterSpawnRequest spawn,
        CancellationToken ct)
    {
        var deadline = TimeProvider.System.GetTimestamp() + (long)(TimeProvider.System.TimestampFrequency * 20);

        while (true)
        {
            if (actor.State == SessionState.LoadingContent
                && await actor.AttachCharacterAsync(spawn, ct).ConfigureAwait(false))
            {
                return;
            }

            if (TimeProvider.System.GetTimestamp() > deadline)
            {
                throw new TimeoutException(
                    "The offline session refused the character binding while in state " + actor.State + ".");
            }

            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }

    private static async Task WaitForStateAsync(
        SessionActor actor,
        SessionState expected,
        string detail,
        CancellationToken ct)
    {
        var deadline = TimeProvider.System.GetTimestamp() + (long)(TimeProvider.System.TimestampFrequency * 20);

        while (actor.State != expected)
        {
            if (actor.State is SessionState.Draining or SessionState.Closed)
            {
                throw new InvalidOperationException(
                    $"{detail}: the session is {actor.State} ({actor.CloseReason}).");
            }

            if (TimeProvider.System.GetTimestamp() > deadline)
            {
                throw new TimeoutException($"{detail} (state={actor.State}).");
            }

            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }

    private static async Task WaitAsync(Func<bool> condition, string detail, CancellationToken ct)
    {
        var deadline = TimeProvider.System.GetTimestamp() + (long)(TimeProvider.System.TimestampFrequency * 20);

        while (!condition())
        {
            if (TimeProvider.System.GetTimestamp() > deadline)
            {
                throw new TimeoutException(detail);
            }

            await Task.Delay(10, ct).ConfigureAwait(false);
        }
    }
}
