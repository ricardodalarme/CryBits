using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Admin;
using CryBits.Server.Characters;
using CryBits.Server.Ingress;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Buffers;

namespace CryBits.Server.Sessions;

/// <summary>
/// The way of one session into the world: login, identity, bans, character selection and spawn.
/// </summary>
internal sealed class SessionEntry
{
    private readonly IServerClock _clock;
    private readonly ISessionFrames _frames;
    private readonly IWorldEntryGate _entryGate;
    private readonly ILogger<SessionActor> _logger;
    private readonly ISessionHandshake? _handshake;
    private readonly ICharacterSpawnRequestSink? _spawnRequests;
    private readonly AccountSessionGate? _accountGate;
    private readonly SessionStateMachine _machine;
    private readonly SessionCloser _closer;
    private readonly ObserverState _observer;
    private int _authRefusalSent;
    private EntityHandle _spawnHandle = EntityHandle.None;
    private AuthenticatedIdentity? _identity;
    private Guid _characterId;
    private CharacterSnapshot? _character;
    private EntityKey _pendingSpawnKey = EntityKey.Empty;

    public SessionEntry(
        SessionId id,
        IServerClock clock,
        ISessionFrames frames,
        IWorldEntryGate entryGate,
        ILogger<SessionActor> logger,
        ISessionHandshake? handshake,
        ICharacterSpawnRequestSink? spawnRequests,
        AccountSessionGate? accountGate,
        SessionStateMachine machine,
        SessionCloser closer,
        ObserverState observer)
    {
        Id = id;
        _clock = clock;
        _frames = frames;
        _entryGate = entryGate;
        _logger = logger;
        _handshake = handshake;
        _spawnRequests = spawnRequests;
        _accountGate = accountGate;
        _machine = machine;
        _closer = closer;
        _observer = observer;
    }

    private SessionId Id { get; }

    private SessionState State => _machine.State;

    public Guid AccountId => Volatile.Read(ref _identity)?.AccountId ?? Guid.Empty;

    public long CredentialVersion => Volatile.Read(ref _identity)?.CredentialVersion ?? -1;

    public byte AccessLevel => Volatile.Read(ref _identity)?.AccessLevel ?? 0;

    public Guid CharacterId
    {
        get => _characterId;
        set => _characterId = value;
    }

    public EntityHandle SpawnHandle => _spawnHandle;

    public CharacterSnapshot? Character
    {
        get => Volatile.Read(ref _character);
        set => Volatile.Write(ref _character, value);
    }

    internal async ValueTask HandleAuthenticationFailedAsync(CancellationToken cancellationToken)
    {
        if (SessionStateMachine.IsLegal(State, SessionTrigger.AuthenticationFailed))
        {
            _closer.RecordCloseReason(SessionCloseReason.AuthenticationRejected);
        }

        var refusal = _machine.Apply(SessionTrigger.AuthenticationFailed, _clock.NowMilliseconds);
        if (!refusal.Success)
        {
            await _closer.CloseLocalAsync(
                    SessionCloseReason.ProtocolViolation,
                    sendProtocolError: true,
                    refusal.ErrorCode,
                    refusal.Detail,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (Interlocked.Exchange(ref _authRefusalSent, 1) == 0)
        {
            try
            {
                await _frames
                    .SendAuthResultRefusalAsync((ushort)ProtocolErrorCode.AuthFailed, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogDebug(
                    exception,
                    "Sending the authentication refusal for session {SessionId} failed.",
                    Id);
            }
        }

        await _closer.FinishCloseAsync(SessionCloseReason.AuthenticationRejected, cancellationToken)
            .ConfigureAwait(false);
    }

    internal async ValueTask HandleZoneReadyAsync(Guid zone, CancellationToken cancellationToken)
    {
        if (State != SessionState.EnteringZone)
        {
            await _closer.ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (zone == Guid.Empty || !_entryGate.CanEnter(new CryBits.Core.Ids.ZoneId(zone)))
        {
            _logger.LogWarning(
                "Session {SessionId} attempted to enter zone {ZoneId} before content or a baseline was ready.",
                Id,
                zone);

            await _closer.CloseLocalAsync(
                    SessionCloseReason.NotReady,
                    sendProtocolError: false,
                    ProtocolErrorCode.Internal,
                    "",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        _observer.EnterZone(new CryBits.Core.Ids.ZoneId(zone));
        await _closer.ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
    }

    internal async ValueTask HandleCharacterSpawnedAsync(
        SessionMessage.CharacterSpawned spawned,
        CancellationToken cancellationToken)
    {
        if (State == SessionState.Closed)
        {
            return;
        }

        if (State != SessionState.EnteringZone
            || _character is null
            || !_pendingSpawnKey.Equals(spawned.Key)
            || !_pendingSpawnKey.Equals(_character.Key))
        {
            await _closer.CloseLocalAsync(
                    SessionCloseReason.ProtocolViolation,
                    sendProtocolError: true,
                    ProtocolErrorCode.InvalidState,
                    "The spawn confirmation did not match the pending zone entry.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        _pendingSpawnKey = EntityKey.Empty;
        _spawnHandle = spawned.Handle;
        _observer.EnterZone(spawned.Zone);
        await _closer.ApplyAsync(SessionTrigger.ZoneEntered, cancellationToken).ConfigureAwait(false);
    }

    internal async ValueTask HandleCharacterSpawnFailedAsync(
        SessionMessage.CharacterSpawnFailed failed,
        CancellationToken cancellationToken)
    {
        if (State == SessionState.Closed)
        {
            return;
        }

        _pendingSpawnKey = EntityKey.Empty;
        ProtocolErrorCode code = failed.Code == CharacterErrors.AlreadyOnline
            ? ProtocolErrorCode.InvalidState
            : ProtocolErrorCode.Internal;
        _logger.LogWarning(
            "Session {SessionId} character spawn in zone {ZoneId} failed with {ErrorCode}.",
            Id,
            failed.Zone,
            failed.Code);
        await _closer.CloseLocalAsync(
                SessionCloseReason.NotReady,
                sendProtocolError: true,
                code,
                failed.Detail,
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async ValueTask ApplyHandshakeOutcomeAsync(
        SessionHandshakeOutcome outcome,
        CancellationToken cancellationToken)
    {
        switch (outcome)
        {
            case SessionHandshakeOutcome.None:
                return;

            case SessionHandshakeOutcome.Send send:
                await SendHandshakeMessageAsync(send.MessageId, send.Payload, cancellationToken).ConfigureAwait(false);
                if (send.CloseAfterSend)
                {
                    await _closer.CloseLocalAsync(
                            send.CloseReason,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                return;

            case SessionHandshakeOutcome.ServerHelloThenAuthResult tokenAuthenticated:
                await SendHandshakeMessageAsync(MessageIds.ServerHello, tokenAuthenticated.Hello, cancellationToken)
                    .ConfigureAwait(false);
                if (tokenAuthenticated.CloseAfterSend)
                {
                    await SendHandshakeMessageAsync(
                            MessageIds.AuthResult,
                            tokenAuthenticated.Result,
                            cancellationToken)
                        .ConfigureAwait(false);
                    await _closer.CloseLocalAsync(
                            tokenAuthenticated.CloseReason,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (State == SessionState.Closed)
                {
                    return;
                }

                if (!TryPublishIdentity(
                        tokenAuthenticated.AccountId,
                        tokenAuthenticated.CredentialVersion,
                        tokenAuthenticated.AccessLevel))
                {
                    await _closer.CloseLocalAsync(
                            SessionCloseReason.AccountSecurityChanged,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (await CloseIfBannedAsync(tokenAuthenticated.AccountId, Guid.Empty, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }

                await _closer.ApplyAsync(SessionTrigger.AuthenticationSucceeded, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                await SendHandshakeMessageAsync(
                        MessageIds.AuthResult,
                        tokenAuthenticated.Result,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.Authenticated authenticated:
                if (State == SessionState.Closed)
                {
                    return;
                }

                if (!TryPublishIdentity(
                        authenticated.AccountId,
                        authenticated.CredentialVersion,
                        authenticated.AccessLevel))
                {
                    // A credential change superseded this login while it was authenticating. Closing here
                    // without publishing the identity means no live session survives the race.
                    await _closer.CloseLocalAsync(
                            SessionCloseReason.AccountSecurityChanged,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                if (await CloseIfBannedAsync(authenticated.AccountId, Guid.Empty, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return;
                }

                await _closer.ApplyAsync(SessionTrigger.AuthenticationSucceeded, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                await SendHandshakeMessageAsync(MessageIds.AuthResult, authenticated.Result, cancellationToken)
                    .ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.CharacterSelected selected:
                if (State == SessionState.Closed)
                {
                    return;
                }

                await _closer.ApplyAsync(SessionTrigger.CharacterSelectionStarted, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                _characterId = selected.Spawn.CharacterId;
                Volatile.Write(ref _character, CharacterStateMapper.ToSnapshot(selected.Spawn));
                if (await CloseIfBannedAsync(AccountId, _characterId, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                await _closer.ApplyAsync(SessionTrigger.CharacterSelected, cancellationToken).ConfigureAwait(false);
                if (State == SessionState.Closed)
                {
                    return;
                }

                await SendHandshakeMessageAsync(MessageIds.ContentManifest, selected.Manifest, cancellationToken)
                    .ConfigureAwait(false);
                SessionHandshakeOutcome acknowledged =
                    _handshake!.AcknowledgeContent(_clock.NowMilliseconds);
                await ApplyHandshakeOutcomeAsync(acknowledged, cancellationToken).ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.Completed completed:
                if (State == SessionState.Closed)
                {
                    return;
                }

                _characterId = completed.Spawn.CharacterId;
                if (Volatile.Read(ref _character) is null)
                {
                    Volatile.Write(ref _character, CharacterStateMapper.ToSnapshot(completed.Spawn));
                }

                if (State == SessionState.LoadingContent)
                {
                    await _closer.ApplyAsync(SessionTrigger.ContentLoadCompleted, cancellationToken).ConfigureAwait(false);
                }

                if (State != SessionState.EnteringZone)
                {
                    if (State != SessionState.Closed)
                    {
                        await _closer.CloseLocalAsync(
                                SessionCloseReason.ProtocolViolation,
                                sendProtocolError: true,
                                ProtocolErrorCode.InvalidState,
                                "ZoneReady arrived while the session was not loading content.",
                                cancellationToken)
                            .ConfigureAwait(false);
                    }

                    return;
                }

                var ticket = new CharacterSpawnTicket(Id, completed.Zone, completed.Content, completed.Spawn);
                if (_spawnRequests is null || !_spawnRequests.TryEnqueue(ticket))
                {
                    _logger.LogWarning(
                        "Session {SessionId} could not enqueue its character spawn request for zone {ZoneId}.",
                        Id,
                        completed.Zone);
                    await _closer.CloseLocalAsync(
                            SessionCloseReason.NotReady,
                            sendProtocolError: false,
                            ProtocolErrorCode.None,
                            string.Empty,
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                _pendingSpawnKey = completed.Spawn.Key;
                return;

            case SessionHandshakeOutcome.Reject reject:
                SessionCloseReason reason = reject.Rejection.Code == ProtocolErrorCode.Timeout
                    ? SessionCloseReason.Timeout
                    : SessionCloseReason.ProtocolViolation;
                await _closer.CloseLocalAsync(
                        reason,
                        sendProtocolError: true,
                        reject.Rejection.Code,
                        reject.Rejection.Detail,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            case SessionHandshakeOutcome.Terminate terminate:
                _logger.LogWarning(
                    "Session {SessionId} is closing because the peer ended the handshake.",
                    Id);
                _closer.RequestPendingDrain(
                    terminate.Reason == SessionCloseReason.None
                        ? SessionCloseReason.PeerProtocolError
                        : terminate.Reason);
                return;

            case SessionHandshakeOutcome.LocalClose close:
                await _closer.CloseLocalAsync(
                        close.Reason,
                        sendProtocolError: false,
                        ProtocolErrorCode.None,
                        string.Empty,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;

            default:
                await _closer.CloseLocalAsync(
                        SessionCloseReason.InternalError,
                        sendProtocolError: false,
                        ProtocolErrorCode.None,
                        string.Empty,
                        cancellationToken)
                    .ConfigureAwait(false);
                return;
        }
    }

    private async ValueTask SendHandshakeMessageAsync(
        ushort messageId,
        object payload,
        CancellationToken cancellationToken)
    {
        var encoded = new ArrayBufferWriter<byte>(128);
        if (!MessageRegistry.TryWrite(messageId, payload, encoded))
        {
            _logger.LogWarning(
                "Session {SessionId} could not encode handshake message {MessageId}.",
                Id,
                messageId);
            return;
        }

        try
        {
            await _frames
                .SendAsync(messageId, MessageChannel.Control, encoded.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(
                exception,
                "Sending handshake message {MessageId} for session {SessionId} failed.",
                messageId,
                Id);
        }
    }

    private async ValueTask<bool> CloseIfBannedAsync(
        Guid accountId,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        if (!await _handshake!.IsBannedAsync(accountId, characterId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await _closer.CloseLocalAsync(
                SessionCloseReason.Banned,
                sendProtocolError: false,
                ProtocolErrorCode.None,
                string.Empty,
                cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    internal bool TryPublishIdentity(Guid accountId, long credentialVersion, byte accessLevel = 0)
    {
        if (accountId == Guid.Empty)
        {
            return true;
        }

        var identity = new AuthenticatedIdentity(accountId, credentialVersion, accessLevel);
        var gate = _accountGate;
        if (gate is null)
        {
            Volatile.Write(ref _identity, identity);
            return true;
        }

        return gate.TryEstablish(
            accountId,
            credentialVersion,
            () => Volatile.Write(ref _identity, identity));
    }

    private sealed record AuthenticatedIdentity(Guid AccountId, long CredentialVersion, byte AccessLevel);
}
