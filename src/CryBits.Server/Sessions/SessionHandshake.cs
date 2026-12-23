using CryBits.Networking.Versioning;
using System.Buffers;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Security;
using CryBits.Persistence;
using CryBits.Server.Persistence;
using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Characters;
using CryBits.Server.Options;
using CryBits.Server.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WireAuthResult = CryBits.Networking.Messages.AuthResult;
using WireCharacterSummary = CryBits.Networking.Messages.CharacterSummary;
using WireProtocolError = CryBits.Networking.Messages.ProtocolError;

namespace CryBits.Server.Sessions;

/// <summary>
/// The per-session wire handshake seam the actor drives before it becomes
/// <see cref="SessionState.Active"/>.
/// </summary>
/// <remarks>
/// Every member is called on the actor owner's processing path, never from a transport callback. The
/// pipeline decodes framed messages, advances the W5-C server handshake, runs authentication and character
/// loading off-tick, and returns an immutable outcome the actor applies to its own lifecycle and outbound
/// frames.
/// </remarks>
public interface ISessionHandshake
{
    /// <summary>Frees the selected character for another session. Called once the session is closed.</summary>
    void ReleaseClaim()
    {
    }

    /// <summary>Returns whether the handshake completed and the session may accept gameplay traffic.</summary>
    bool IsActive { get; }

    /// <summary>Decodes and routes one inbound frame from the peer.</summary>
    /// <param name="channel">The transport channel the frame arrived on.</param>
    /// <param name="payload">The complete framed payload.</param>
    /// <param name="cancellationToken">Cancels off-tick authentication or character loading.</param>
    /// <returns>The immutable outcome the actor applies.</returns>
    ValueTask<SessionHandshakeOutcome> ReceiveAsync(
        ChannelKind channel,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default);

    /// <summary>Records that the content manifest was handed to the transport.</summary>
    /// <param name="now">The current server clock value.</param>
    /// <returns><see cref="SessionHandshakeOutcome.None"/> when accepted, or a rejection.</returns>
    SessionHandshakeOutcome AcknowledgeContent(long now);

    /// <summary>
    /// Whether an identity the session has just published is banned. A ban stored while the login or the
    /// selection was in flight disconnects only the identities published by then, so the actor asks again.
    /// </summary>
    /// <param name="accountId">The published account.</param>
    /// <param name="characterId">The published character, or <see cref="Guid.Empty"/> before selection.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns><see langword="true"/> when the session must close.</returns>
    ValueTask<bool> IsBannedAsync(Guid accountId, Guid characterId, CancellationToken cancellationToken = default);

    /// <summary>Checks the handshake deadline against the server clock.</summary>
    /// <param name="now">The current server clock value.</param>
    /// <returns>A timeout rejection when expired, otherwise <see cref="SessionHandshakeOutcome.None"/>.</returns>
    SessionHandshakeOutcome CheckDeadline(long now);
}

/// <summary>
/// What the session actor must do after one handshake step.
/// </summary>
/// <remarks>
/// Consumers switch on the outcome type and act on it; they never inspect a recorded rejection to decide
/// whether a message must still be sent. The pipeline already derived every rule from
/// <see cref="HandshakeStep.Action"/> and <see cref="HandshakeStep.CloseAfterSend"/>.
/// </remarks>
public abstract record SessionHandshakeOutcome
{
    private SessionHandshakeOutcome()
    {
    }

    /// <summary>Nothing to do; a valid step was accepted silently.</summary>
    public sealed record None : SessionHandshakeOutcome;

    /// <summary>Send one framed control message, then optionally close.</summary>
    /// <param name="MessageId">The generated wire message id.</param>
    /// <param name="Payload">The generated payload to encode.</param>
    /// <param name="CloseAfterSend">Whether the session must close immediately after the message is written.</param>
    /// <param name="CloseReason">Why the session closes when <paramref name="CloseAfterSend"/> is set.</param>
    public sealed record Send(
        ushort MessageId,
        object Payload,
        bool CloseAfterSend,
        SessionCloseReason CloseReason) : SessionHandshakeOutcome;

    /// <summary>The credentials were accepted and the character list is ready to send.</summary>
    /// <param name="AccountId">The authenticated account.</param>
    /// <param name="CredentialVersion">The account version the credentials were checked against.</param>
    /// <param name="Result">The successful <c>AuthResult</c> to send.</param>
    /// <param name="AccessLevel">The account access level copied for administrative authorization.</param>
    public sealed record Authenticated(
        Guid AccountId,
        long CredentialVersion,
        WireAuthResult Result,
        byte AccessLevel = 0) : SessionHandshakeOutcome;

    /// <summary>
    /// The session was authenticated by a verified connect token. Send <c>ServerHello</c>, then publish
    /// the identity and send <c>AuthResult</c> (or close after a refusal).
    /// </summary>
    public sealed record ServerHelloThenAuthResult(
        ServerHello Hello,
        WireAuthResult Result,
        Guid AccountId,
        long CredentialVersion,
        byte AccessLevel,
        bool CloseAfterSend,
        SessionCloseReason CloseReason) : SessionHandshakeOutcome;

    /// <summary>A character was loaded and validated; the manifest is ready to send.</summary>
    /// <param name="Spawn">The validated spawn request.</param>
    /// <param name="Manifest">The content manifest to send.</param>
    public sealed record CharacterSelected(
        CharacterSpawnRequest Spawn,
        ContentManifest Manifest) : SessionHandshakeOutcome;

    /// <summary>The zone readiness was accepted and the tick may spawn the character.</summary>
    /// <param name="Spawn">The selected character.</param>
    /// <param name="Zone">The zone the client reported ready.</param>
    /// <param name="Content">The content snapshot pinned for the whole handshake.</param>
    public sealed record Completed(
        CharacterSpawnRequest Spawn,
        ZoneId Zone,
        ContentSnapshot Content) : SessionHandshakeOutcome;

    /// <summary>A local rejection that must be sent as a framed <c>ProtocolError</c> before closing.</summary>
    /// <param name="Rejection">The rejection payload.</param>
    public sealed record Reject(ProtocolRejection Rejection) : SessionHandshakeOutcome;

    /// <summary>The peer ended the session; close without a reply.</summary>
    /// <param name="Reason">Why the session ends.</param>
    public sealed record Terminate(SessionCloseReason Reason) : SessionHandshakeOutcome;

    /// <summary>The server cannot admit the session yet; close locally without a protocol error.</summary>
    /// <param name="Reason">Why the session ends.</param>
    public sealed record LocalClose(SessionCloseReason Reason) : SessionHandshakeOutcome;
}

/// <summary>
/// The production per-session handshake pipeline over the W5-C state machine and W7-C services.
/// </summary>
/// <remarks>
/// <para>
/// The generated handshake messages are decoded only here, so a frame received before the session is active
/// can never reach the gameplay command decoder. Every refusal is derived from
/// <see cref="HandshakeStep.Action"/> and <see cref="HandshakeStep.CloseAfterSend"/>; the recorded error is
/// logged and reported, never used as the branch condition that decides whether the session closes.
/// </para>
/// <para>
/// Time is always read from <see cref="IServerClock"/>. Each accepted step stamps the handshake deadline for
/// the wait that follows from <see cref="SessionTimeoutOptions"/>, so a stalled peer is closed once at the
/// same boundary the actor's supervisor polls.
/// </para>
/// </remarks>
public sealed class SessionHandshakePipeline : ISessionHandshake
{
    private const int CharacterSlotCount = CharacterService.MaxPerAccount;
    private const int MaxRegistrationsPerSession = 5;
    private const int MaxRecoveryActionsPerSession = 10;

    private readonly SessionId _sessionId;
    private readonly IServerClock _clock;
    private readonly SessionTimeoutOptions _timeouts;
    private readonly ServerOptions _options;
    private readonly IAuthenticationService _authentication;
    private readonly IRegistrationService? _registration;
    private readonly IAccountRecoveryService? _recovery;
    private readonly IBanService? _bans;
    private readonly CharacterClaims? _claims;
    private readonly string? _remoteAddress;
    private readonly SecureSessionClaims? _secureClaims;
    private readonly IPersistenceStoreFactory? _stores;
    private IDisposable? _claim;
    private readonly ICharacterService _characters;
    private readonly IWorldRuntime _world;
    private readonly IWorldEntryGate _entryGate;
    private readonly IContentReadiness _content;
    private readonly ILogger<SessionHandshakePipeline> _logger;
    private readonly long _initialDeadline;
    private readonly ContentHash _contractHash;
    private readonly System.Collections.Immutable.ImmutableArray<string> _contractSummary;

    private ServerHandshake _handshake;
    private ContentSnapshot? _handshakeContent;
    private Guid _accountId;
    private byte _accessLevel;
    private CharacterSpawnRequest? _selected;
    private int _registrations;
    private int _recoveryActions;

    /// <summary>Creates a pipeline for one accepted session.</summary>
    /// <param name="sessionId">The transport session identity; its value is the handshake session token.</param>
    /// <param name="clock">The monotonic server clock.</param>
    /// <param name="timeouts">The lifecycle timeouts used to stamp the handshake deadline.</param>
    /// <param name="options">The server options supplying the announced rates.</param>
    /// <param name="authentication">The off-tick authentication service.</param>
    /// <param name="characters">The off-tick character lifecycle service.</param>
    /// <param name="world">The zone runtime the selected character enters.</param>
    /// <param name="entryGate">The content and baseline entry gate.</param>
    /// <param name="content">The live content readiness source.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="registration">The account creation service, or <see langword="null"/> to refuse sign-up.</param>
    /// <param name="claims">The registry that keeps a character to one session, or <see langword="null"/>.</param>
    /// <param name="remoteAddress">The peer's address for attempt limits, or <see langword="null"/>.</param>
    /// <param name="game">
    /// The frozen game model whose module contract is part of the handshake identity, or <see langword="null"/>
    /// for the engine contract alone.
    /// </param>
    /// <param name="recovery">The account recovery service, or <see langword="null"/> to refuse recovery.</param>
    /// <param name="bans">The persistent ban checker, or <see langword="null"/> when bans are not enforced.</param>
    /// <param name="secureClaims">The verified connect-token claims, or <see langword="null"/> on the loopback trusted path.</param>
    /// <param name="stores">The persistence seam used to validate token claims, or <see langword="null"/> in tests.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public SessionHandshakePipeline(
        SessionId sessionId,
        IServerClock clock,
        SessionTimeoutOptions timeouts,
        ServerOptions options,
        IAuthenticationService authentication,
        ICharacterService characters,
        IWorldRuntime world,
        IWorldEntryGate entryGate,
        IContentReadiness content,
        ILogger<SessionHandshakePipeline>? logger = null,
        IRegistrationService? registration = null,
        CharacterClaims? claims = null,
        string? remoteAddress = null,
        GameModel? game = null,
        IAccountRecoveryService? recovery = null,
        IBanService? bans = null,
        SecureSessionClaims? secureClaims = null,
        IPersistenceStoreFactory? stores = null)
    {
        if (sessionId.IsEmpty)
        {
            throw new ArgumentException("A session handshake requires a non-empty session identity.", nameof(sessionId));
        }

        _sessionId = sessionId;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _timeouts = timeouts ?? throw new ArgumentNullException(nameof(timeouts));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _authentication = authentication ?? throw new ArgumentNullException(nameof(authentication));
        _characters = characters ?? throw new ArgumentNullException(nameof(characters));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _entryGate = entryGate ?? throw new ArgumentNullException(nameof(entryGate));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _logger = logger ?? NullLogger<SessionHandshakePipeline>.Instance;
        _registration = registration;
        _recovery = recovery;
        _bans = bans;
        _claims = claims;
        _remoteAddress = remoteAddress;
        _secureClaims = secureClaims;
        _stores = stores;
        _contractHash = game is null ? NetworkContract.Hash : NetworkContract.HashFor(game);
        _contractSummary = game is null ? NetworkContract.DevelopmentSummary : NetworkContract.SummaryFor(game);

        _initialDeadline = NextDeadline(_clock.NowMilliseconds, ServerHandshakeState.AwaitingClientHello);
        _handshakeContent = _content.Snapshot;
        _handshake = BuildHandshake(_handshakeContent, _initialDeadline);
    }

    /// <inheritdoc />
    public bool IsActive => _handshake.State == ServerHandshakeState.Active;

    /// <inheritdoc />
    public async ValueTask<SessionHandshakeOutcome> ReceiveAsync(
        ChannelKind channel,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        if (channel != ChannelKind.Control)
        {
            return Reject(ProtocolErrorCode.BadFrame, "Handshake messages must arrive on the control channel.");
        }

        var encoded = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
        if (!encoded.Success)
        {
            ProtocolErrorCode code = encoded.Error?.Code == FrameErrorCode.UnknownMessage
                ? ProtocolErrorCode.UnknownMessage
                : ProtocolErrorCode.BadFrame;
            return new SessionHandshakeOutcome.Reject(
                new ProtocolRejection(code, encoded.Error?.Detail ?? "The handshake frame could not be decoded."));
        }

        if (encoded.Header.Channel != MessageChannel.Control)
        {
            return Reject(ProtocolErrorCode.BadFrame, "Handshake messages must be framed on the control channel.");
        }

        ReadOnlySpan<byte> body = encoded.Payload.IsSingleSegment
            ? encoded.Payload.FirstSpan
            : encoded.Payload.ToArray();

        if (!MessageRegistry.TryRead(
                encoded.Header.MessageId,
                body,
                out object? decoded,
                out ProtocolDecodeError decodeError))
        {
            ProtocolErrorCode code = decodeError.Code == ProtocolDecodeErrorCode.UnknownMessageId
                ? ProtocolErrorCode.UnknownMessage
                : ProtocolErrorCode.BadFrame;
            return new SessionHandshakeOutcome.Reject(
                new ProtocolRejection(code, decodeError.Detail ?? "The handshake payload could not be decoded."));
        }

        if (_secureClaims is not null
            && encoded.Header.MessageId is MessageIds.Authenticate
                or MessageIds.Register
                or MessageIds.RequestPasswordReset
                or MessageIds.ResetPassword
                or MessageIds.ChangePassword
                or MessageIds.DeleteAccount
                or MessageIds.DeleteAccountWithToken
                or MessageIds.AccountActionAuthenticate
                or MessageIds.AccountActionAuthenticated
                or MessageIds.LoginHello
                or MessageIds.LoginResult)
        {
            return Reject(
                ProtocolErrorCode.InvalidState,
                "Credentials and account actions use the TLS login endpoint, not the game connection.");
        }

        return encoded.Header.MessageId switch
        {
            MessageIds.ClientHello when decoded is ClientHello hello =>
                await AcceptClientHelloAsync(hello, cancellationToken).ConfigureAwait(false),
            MessageIds.Authenticate when decoded is Authenticate authenticate =>
                await AcceptAuthenticateAsync(authenticate, cancellationToken).ConfigureAwait(false),
            MessageIds.Register when decoded is Register register =>
                await AcceptRegisterAsync(register, cancellationToken).ConfigureAwait(false),
            MessageIds.CreateCharacter when decoded is CreateCharacter create =>
                await AcceptCreateCharacterAsync(create, cancellationToken).ConfigureAwait(false),
            MessageIds.DeleteCharacter when decoded is DeleteCharacter delete =>
                await AcceptDeleteCharacterAsync(delete, cancellationToken).ConfigureAwait(false),
            MessageIds.RequestPasswordReset when decoded is RequestPasswordReset request =>
                await AcceptRequestPasswordResetAsync(request, cancellationToken).ConfigureAwait(false),
            MessageIds.ResetPassword when decoded is ResetPassword reset =>
                await AcceptResetPasswordAsync(reset, cancellationToken).ConfigureAwait(false),
            MessageIds.ChangePassword when decoded is ChangePassword change =>
                await AcceptChangePasswordAsync(change, cancellationToken).ConfigureAwait(false),
            MessageIds.DeleteAccount when decoded is DeleteAccount deleteAccount =>
                await AcceptDeleteAccountAsync(deleteAccount, cancellationToken).ConfigureAwait(false),
            MessageIds.DeleteAccountWithToken when decoded is DeleteAccountWithToken deleteToken =>
                await AcceptDeleteAccountWithTokenAsync(deleteToken, cancellationToken).ConfigureAwait(false),
            MessageIds.SelectCharacter when decoded is SelectCharacter selection =>
                await AcceptSelectCharacterAsync(selection, cancellationToken).ConfigureAwait(false),
            MessageIds.ZoneReady when decoded is ZoneReady ready =>
                AcceptZoneReady(in ready),
            MessageIds.ProtocolError when decoded is WireProtocolError protocolError =>
                AcceptProtocolError(in protocolError),
            _ => Reject(
                ProtocolErrorCode.InvalidState,
                "The message is not a client handshake message the server accepts."),
        };
    }

    /// <inheritdoc />
    public async ValueTask<bool> IsBannedAsync(
        Guid accountId,
        Guid characterId,
        CancellationToken cancellationToken = default) =>
        _bans is not null
        && (await _bans.IsAccountBannedAsync(accountId, cancellationToken).ConfigureAwait(false)
            || await _bans.IsCharacterBannedAsync(characterId, cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    public void ReleaseClaim() => Interlocked.Exchange(ref _claim, null)?.Dispose();

    /// <inheritdoc />
    public SessionHandshakeOutcome AcknowledgeContent(long now)
    {
        HandshakeStep step = _handshake.AcknowledgeContent(
            now,
            NextDeadline(now, ServerHandshakeState.AwaitingZoneReady));
        return step.Action switch
        {
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(step.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(
                SessionCloseReason.PeerProtocolError),
            _ => new SessionHandshakeOutcome.None(),
        };
    }

    /// <inheritdoc />
    public SessionHandshakeOutcome CheckDeadline(long now)
    {
        HandshakeStep step = _handshake.CheckDeadline(now);
        return step.Action switch
        {
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(step.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(
                SessionCloseReason.PeerProtocolError),
            _ => new SessionHandshakeOutcome.None(),
        };
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptClientHelloAsync(
        ClientHello hello,
        CancellationToken cancellationToken)
    {
        long now = _clock.NowMilliseconds;

        if (_handshake.State == ServerHandshakeState.AwaitingClientHello)
        {
            ContentSnapshot? latest = _content.Snapshot;
            if (!ReferenceEquals(latest, _handshakeContent))
            {
                _handshakeContent = latest;
                _handshake = BuildHandshake(latest, _initialDeadline);
            }
        }

        HandshakeStep step = _handshake.AcceptClientHello(
            in hello,
            now,
            NextDeadline(now, ServerHandshakeState.AwaitingAuthenticate));
        if (step.Action == HandshakeAction.Reject)
        {
            return new SessionHandshakeOutcome.Reject(step.Error!.Value);
        }

        if (step.Action == HandshakeAction.Terminated)
        {
            return new SessionHandshakeOutcome.Terminate(SessionCloseReason.PeerProtocolError);
        }

        if (step.Action != HandshakeAction.SendServerHello)
        {
            return Reject(ProtocolErrorCode.Internal, "The handshake machine did not answer the client hello.");
        }

        ServerHello serverHello = _handshake.CreateServerHello();
        if (_secureClaims is not { } claims)
        {
            return new SessionHandshakeOutcome.Send(
                MessageIds.ServerHello,
                serverHello,
                CloseAfterSend: false,
                SessionCloseReason.None);
        }

        return await AuthenticateTokenClaimsAsync(serverHello, claims, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<SessionHandshakeOutcome> AuthenticateTokenClaimsAsync(
        ServerHello serverHello,
        SecureSessionClaims claims,
        CancellationToken cancellationToken)
    {
        long now = _clock.NowMilliseconds;
        byte accessLevel = 0;

        if (_stores is not null)
        {
            await using var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var found = await scope.Accounts.GetAsync(claims.AccountId, cancellationToken).ConfigureAwait(false);
            if (found.IsFailure
                || found.Value.Version != claims.CredentialVersion
                || !CryBits.Server.Auth.AccountStatusPolicy.IsActive(found.Value.Status))
            {
                return await RefuseTokenAuthenticationAsync(serverHello, cancellationToken).ConfigureAwait(false);
            }

            accessLevel = found.Value.Access <= 0
                ? (byte)0
                : (byte)Math.Min(found.Value.Access, byte.MaxValue);
        }

        if (_bans is not null
            && (await _bans.IsAccountBannedAsync(claims.AccountId, cancellationToken).ConfigureAwait(false)
                || (_remoteAddress is not null
                    && await _bans.IsAddressBannedAsync(_remoteAddress, cancellationToken).ConfigureAwait(false))))
        {
            return await RefuseTokenAuthenticationAsync(serverHello, cancellationToken).ConfigureAwait(false);
        }

        var listed = await _characters.ListAsync(claims.AccountId, cancellationToken).ConfigureAwait(false);
        if (listed.IsFailure)
        {
            return await RefuseTokenAuthenticationAsync(serverHello, cancellationToken).ConfigureAwait(false);
        }

        var summaries = BuildCharacterSummaries(listed.Value);
        var result = new WireAuthResult(claims.AccountId, [.. summaries], 0);
        HandshakeStep submitted = _handshake.SubmitAuthResult(
            in result,
            now,
            NextDeadline(now, ServerHandshakeState.AwaitingSelectCharacter));
        if (submitted.Action == HandshakeAction.Reject)
        {
            return new SessionHandshakeOutcome.Reject(submitted.Error!.Value);
        }

        if (submitted.Action != HandshakeAction.SendAuthResult)
        {
            return Reject(ProtocolErrorCode.Internal, "The handshake machine did not accept the token identity.");
        }

        _accountId = claims.AccountId;
        _accessLevel = accessLevel;
        return new SessionHandshakeOutcome.ServerHelloThenAuthResult(
            serverHello,
            result,
            claims.AccountId,
            claims.CredentialVersion,
            accessLevel,
            CloseAfterSend: false,
            SessionCloseReason.None);
    }

    private async ValueTask<SessionHandshakeOutcome> RefuseTokenAuthenticationAsync(
        ServerHello serverHello,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var refused = new WireAuthResult(Guid.Empty, [.. EmptyCharacterSlots()], (ushort)AccountError.InvalidCredentials);
        long now = _clock.NowMilliseconds;
        HandshakeStep submitted = _handshake.SubmitAuthResult(
            in refused,
            now,
            NextDeadline(now, ServerHandshakeState.AwaitingSelectCharacter));
        if (submitted.Action == HandshakeAction.Reject)
        {
            return new SessionHandshakeOutcome.Reject(submitted.Error!.Value);
        }

        return new SessionHandshakeOutcome.ServerHelloThenAuthResult(
            serverHello,
            refused,
            Guid.Empty,
            -1,
            0,
            CloseAfterSend: true,
            SessionCloseReason.AuthenticationRejected);
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptAuthenticateAsync(
        Authenticate authenticate,
        CancellationToken cancellationToken)
    {
        long now = _clock.NowMilliseconds;
        HandshakeStep step = _handshake.AcceptAuthenticate(
            in authenticate,
            now,
            NextDeadline(now, ServerHandshakeState.AwaitingAuthenticate));

        if (step.Action == HandshakeAction.Reject)
        {
            return new SessionHandshakeOutcome.Reject(step.Error!.Value);
        }

        if (step.Action == HandshakeAction.Terminated)
        {
            return new SessionHandshakeOutcome.Terminate(SessionCloseReason.PeerProtocolError);
        }

        if (step.Action != HandshakeAction.ProcessAuthentication)
        {
            return Reject(ProtocolErrorCode.Internal, "The handshake machine did not accept the credentials.");
        }

        var authenticated = await _authentication
            .AuthenticateAsync(authenticate.Username, authenticate.Password, _remoteAddress, cancellationToken)
            .ConfigureAwait(false);
        if (authenticated.IsFailure)
        {
            return RefuseAuthentication((ushort)ProtocolErrorCode.AuthFailed);
        }

        var account = authenticated.Value.Account;
        if (_bans is not null
            && (await _bans.IsAddressBannedAsync(_remoteAddress, cancellationToken).ConfigureAwait(false)
                || await _bans.IsAccountBannedAsync(account.Id, cancellationToken).ConfigureAwait(false)))
        {
            return RefuseAuthentication((ushort)ProtocolErrorCode.AuthFailed);
        }

        var listed = await _characters.ListAsync(account.Id, cancellationToken).ConfigureAwait(false);
        if (listed.IsFailure)
        {
            return RefuseAuthentication((ushort)ProtocolErrorCode.Internal);
        }

        var summaries = BuildCharacterSummaries(listed.Value);
        var result = new WireAuthResult(account.Id, [.. summaries], 0);
        long submitNow = _clock.NowMilliseconds;
        HandshakeStep submitted = _handshake.SubmitAuthResult(
            in result,
            submitNow,
            NextDeadline(submitNow, ServerHandshakeState.AwaitingSelectCharacter));

        return submitted.Action switch
        {
            HandshakeAction.SendAuthResult when !submitted.CloseAfterSend => AcceptAccount(account, result),
            HandshakeAction.SendAuthResult => new SessionHandshakeOutcome.Send(
                MessageIds.AuthResult,
                result,
                submitted.CloseAfterSend,
                SessionCloseReason.AuthenticationRejected),
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(submitted.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(
                SessionCloseReason.PeerProtocolError),
            _ => Reject(ProtocolErrorCode.Internal, "The handshake machine did not accept the authentication result."),
        };
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptSelectCharacterAsync(
        SelectCharacter selection,
        CancellationToken cancellationToken)
    {
        long now = _clock.NowMilliseconds;
        HandshakeStep step = _handshake.AcceptSelectCharacter(
            in selection,
            now,
            NextDeadline(now, ServerHandshakeState.AwaitingContentAck));

        if (step.Action == HandshakeAction.Reject)
        {
            return new SessionHandshakeOutcome.Reject(step.Error!.Value);
        }

        if (step.Action == HandshakeAction.Terminated)
        {
            return new SessionHandshakeOutcome.Terminate(SessionCloseReason.PeerProtocolError);
        }

        if (step.Action != HandshakeAction.SendContentManifest)
        {
            return Reject(ProtocolErrorCode.Internal, "The handshake machine did not accept the character selection.");
        }

        var claim = _claims is null
            ? null
            : await _claims.TryClaimAsync(selection.CharacterId, cancellationToken).ConfigureAwait(false);
        if (_claims is not null && claim is null)
        {
            _handshake.Close();
            return Reject(ProtocolErrorCode.InvalidState, CharacterErrors.InUseError().Message);
        }

        Interlocked.Exchange(ref _claim, claim)?.Dispose();

        var loaded = await _characters
            .SelectAsync(_accountId, selection.CharacterId, _accessLevel, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            ReleaseClaim();
            _handshake.Close();
            return new SessionHandshakeOutcome.Reject(MapCharacterError(loaded.Error));
        }

        if (_bans is not null
            && await _bans.IsCharacterBannedAsync(selection.CharacterId, cancellationToken).ConfigureAwait(false))
        {
            ReleaseClaim();
            _handshake.Close();
            return new SessionHandshakeOutcome.Reject(
                new ProtocolRejection(ProtocolErrorCode.AuthFailed, "The character is banned."));
        }

        _selected = loaded.Value;
        return new SessionHandshakeOutcome.CharacterSelected(
            _selected,
            _handshake.CreateContentManifest(EntryZone(_selected).Value));
    }

    /// <summary>
    /// The zone that runs the character's saved map, or the class start map when content no longer has it.
    /// </summary>
    /// <remarks>
    /// The pinned handshake content is preferred so the entry zone is decided against the revision the client
    /// was handed; a live content change during the handshake is refused by <see cref="Complete"/>.
    /// </remarks>
    private ZoneId EntryZone(CharacterSpawnRequest selected)
    {
        var state = selected.State;
        if ((_handshakeContent ?? _content.Snapshot) is { } content)
        {
            if (content.Maps.TryGet(state.Map, out var saved))
            {
                return saved.Definition.Zone;
            }

            if (content.Definitions.Classes.TryGet(state.ClassId, out var definition)
                && content.Maps.TryGet(definition.StartMap, out var start))
            {
                return start.Definition.Zone;
            }
        }

        return state.Zone;
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptRegisterAsync(
        Register register,
        CancellationToken cancellationToken)
    {
        if (_handshake.State != ServerHandshakeState.AwaitingAuthenticate)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Register is only accepted before login.");
        }

        var result = _registration is null
            ? RegistrationResult.Failed(AccountError.RegistrationClosed)
            : ++_registrations > MaxRegistrationsPerSession
                ? RegistrationResult.Failed(AccountError.TooManyAttempts)
                : await _registration
                    .RegisterAsync(
                        register.Username,
                        register.Password,
                        _remoteAddress,
                        register.Email,
                        cancellationToken)
                    .ConfigureAwait(false);

        return new SessionHandshakeOutcome.Send(
            MessageIds.RegisterResult,
            new RegisterResult((ushort)result.Error, result.RecoveryCode ?? string.Empty),
            CloseAfterSend: false,
            SessionCloseReason.None);
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptCreateCharacterAsync(
        CreateCharacter create,
        CancellationToken cancellationToken)
    {
        if (_handshake.State != ServerHandshakeState.AwaitingSelectCharacter)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Characters are created at character selection.");
        }

        CreateCharacterRequest? request = null;
        var refusal = AccountError.UnknownClass;
        if (_content.Snapshot is { } content)
        {
            refusal = NewCharacter.TryCreate(content, create.ClassId, create.Name, create.LookId, out request);
        }

        if (refusal != AccountError.None || request is null)
        {
            return await SendCharacterListAsync(
                refusal == AccountError.None ? AccountError.UnknownClass : refusal,
                cancellationToken).ConfigureAwait(false);
        }

        var created = await _characters.CreateAsync(_accountId, request, cancellationToken).ConfigureAwait(false);
        var error = created.IsSuccess
            ? AccountError.None
            : created.Error.Code switch
            {
                CharacterErrors.InvalidName => AccountError.InvalidName,
                CharacterErrors.NameTaken => AccountError.NameTaken,
                CharacterErrors.TooMany => AccountError.TooManyCharacters,
                _ => AccountError.Internal,
            };
        return await SendCharacterListAsync(error, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptDeleteCharacterAsync(
        DeleteCharacter delete,
        CancellationToken cancellationToken)
    {
        if (_handshake.State != ServerHandshakeState.AwaitingSelectCharacter)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Characters are deleted at character selection.");
        }

        var deleted = await _characters
            .DeleteAsync(_accountId, delete.CharacterId, cancellationToken)
            .ConfigureAwait(false);
        var error = deleted.IsSuccess
            ? AccountError.None
            : deleted.Error.Code switch
            {
                CharacterErrors.NotFound or CharacterErrors.NotOwned => AccountError.CharacterNotFound,
                CharacterErrors.InUse => AccountError.CharacterInUse,
                _ => AccountError.Internal,
            };
        return await SendCharacterListAsync(error, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptRequestPasswordResetAsync(
        RequestPasswordReset request,
        CancellationToken cancellationToken)
    {
        if (_handshake.State != ServerHandshakeState.AwaitingAuthenticate)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Recovery is only accepted before login.");
        }

        if (_recovery is null)
        {
            return SendPasswordResetRequested(AccountError.Internal, null, null);
        }

        if (!TryTakeRecoveryAction())
        {
            return SendPasswordResetRequested(AccountError.TooManyAttempts, null, null);
        }

        var result = await _recovery
            .RequestPasswordResetAsync(
                request.Username,
                request.RecoveryCode,
                _remoteAddress,
                cancellationToken)
            .ConfigureAwait(false);
        return result.IsSuccess
            ? SendPasswordResetRequested(
                AccountError.None,
                result.Value.ResetToken,
                result.Value.NewRecoveryCode)
            : SendPasswordResetRequested(RecoveryErrorMapping.ToAccountError(result.Error), null, null);
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptResetPasswordAsync(
        ResetPassword reset,
        CancellationToken cancellationToken)
    {
        if (_handshake.State != ServerHandshakeState.AwaitingAuthenticate)
        {
            return Reject(ProtocolErrorCode.InvalidState, "A password reset is only accepted before login.");
        }

        if (_recovery is null)
        {
            return SendAccountActionResult(AccountError.Internal);
        }

        if (!TryTakeRecoveryAction())
        {
            return SendAccountActionResult(AccountError.TooManyAttempts);
        }

        var result = await _recovery
            .ResetPasswordAsync(
                reset.Username,
                reset.ResetToken,
                reset.NewPassword,
                _remoteAddress,
                cancellationToken)
            .ConfigureAwait(false);
        return SendAccountActionResult(
            result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error));
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptChangePasswordAsync(
        ChangePassword change,
        CancellationToken cancellationToken)
    {
        if (_accountId == Guid.Empty)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Log in before changing the password.");
        }

        if (_recovery is null)
        {
            return SendAccountActionResult(AccountError.Internal);
        }

        if (!TryTakeRecoveryAction())
        {
            return SendAccountActionResult(AccountError.TooManyAttempts);
        }

        var result = await _recovery
            .ChangePasswordAsync(
                _accountId,
                change.CurrentPassword,
                change.NewPassword,
                _remoteAddress,
                cancellationToken)
            .ConfigureAwait(false);
        return SendAccountActionResult(
            result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error));
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptDeleteAccountAsync(
        DeleteAccount delete,
        CancellationToken cancellationToken)
    {
        if (_accountId == Guid.Empty)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Log in before deleting the account.");
        }

        if (_recovery is null)
        {
            return SendAccountActionResult(AccountError.Internal);
        }

        if (!TryTakeRecoveryAction())
        {
            return SendAccountActionResult(AccountError.TooManyAttempts);
        }

        var result = await _recovery
            .DeleteAccountAsync(_accountId, delete.Password, _remoteAddress, cancellationToken)
            .ConfigureAwait(false);
        return SendAccountActionResult(
            result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error));
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptDeleteAccountWithTokenAsync(
        DeleteAccountWithToken delete,
        CancellationToken cancellationToken)
    {
        if (_handshake.State != ServerHandshakeState.AwaitingAuthenticate)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Token account deletion is only accepted before login.");
        }

        if (_recovery is null)
        {
            return SendAccountActionResult(AccountError.Internal);
        }

        if (!TryTakeRecoveryAction())
        {
            return SendAccountActionResult(AccountError.TooManyAttempts);
        }

        var result = await _recovery
            .DeleteAccountWithTokenAsync(
                delete.Username,
                delete.ResetToken,
                _remoteAddress,
                cancellationToken)
            .ConfigureAwait(false);
        return SendAccountActionResult(
            result.IsSuccess ? AccountError.None : RecoveryErrorMapping.ToAccountError(result.Error));
    }

    private bool TryTakeRecoveryAction() => ++_recoveryActions <= MaxRecoveryActionsPerSession;

    private static SessionHandshakeOutcome SendPasswordResetRequested(
        AccountError error,
        string? resetToken,
        string? newRecoveryCode) =>
        new SessionHandshakeOutcome.Send(
            MessageIds.PasswordResetRequested,
            new PasswordResetRequested(
                (ushort)error,
                resetToken ?? string.Empty,
                newRecoveryCode ?? string.Empty),
            CloseAfterSend: false,
            SessionCloseReason.None);

    private static SessionHandshakeOutcome SendAccountActionResult(AccountError error) =>
        new SessionHandshakeOutcome.Send(
            MessageIds.AccountActionResult,
            new AccountActionResult((ushort)error),
            CloseAfterSend: false,
            SessionCloseReason.None);

    private async ValueTask<SessionHandshakeOutcome> SendCharacterListAsync(
        AccountError error,
        CancellationToken cancellationToken)
    {
        var listed = await _characters.ListAsync(_accountId, cancellationToken).ConfigureAwait(false);
        if (listed.IsFailure)
        {
            return Reject(ProtocolErrorCode.Internal, "The character list could not be read.");
        }

        var summaries = BuildCharacterSummaries(listed.Value);
        long now = _clock.NowMilliseconds;
        _handshake.ReplaceCharacters(
            [.. summaries.Select(static summary => summary.CharacterId)],
            NextDeadline(now, ServerHandshakeState.AwaitingSelectCharacter));

        return new SessionHandshakeOutcome.Send(
            MessageIds.CharacterList,
            new CharacterList((ushort)error, [.. summaries]),
            CloseAfterSend: false,
            SessionCloseReason.None);
    }

    private SessionHandshakeOutcome AcceptZoneReady(in ZoneReady ready)
    {
        long now = _clock.NowMilliseconds;

        if (_handshake.State != ServerHandshakeState.AwaitingZoneReady)
        {
            HandshakeStep invalid = _handshake.AcceptZoneReady(in ready, now);
            return ToRejectionOrTermination(in invalid);
        }

        if (ready.ZoneId == Guid.Empty)
        {
            return Reject(ProtocolErrorCode.BadFrame, "ZoneReady did not name a zone.");
        }

        var selected = _selected;
        if (selected is null)
        {
            _handshake.Close();
            return Reject(ProtocolErrorCode.InvalidState, "ZoneReady arrived before a character was selected.");
        }

        // The client never chooses the zone: the selected character's saved map decides it. Naming another
        // ready zone must not move the character there or admit a session the character has no place in.
        var zone = new ZoneId(ready.ZoneId);
        var expected = EntryZone(selected);
        if (zone != expected)
        {
            _handshake.Close();
            return Reject(
                ProtocolErrorCode.InvalidState,
                "ZoneReady named a zone other than the character's entry zone.");
        }

        if (!_entryGate.CanEnter(expected) || _content.Snapshot is null)
        {
            _handshake.Close();
            return new SessionHandshakeOutcome.LocalClose(SessionCloseReason.NotReady);
        }

        HandshakeStep step = _handshake.AcceptZoneReady(in ready, now);
        return step.Action switch
        {
            HandshakeAction.Completed => Complete(expected),
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(step.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(
                SessionCloseReason.PeerProtocolError),
            _ => Reject(ProtocolErrorCode.Internal, "The handshake machine did not accept the zone readiness."),
        };
    }

    private SessionHandshakeOutcome Complete(ZoneId zone)
    {
        var selected = _selected;
        if (selected is null)
        {
            _handshake.Close();
            return Reject(ProtocolErrorCode.InvalidState, "ZoneReady arrived before a character was selected.");
        }

        ContentSnapshot? pinned = _handshakeContent;
        ContentSnapshot? live = _content.Snapshot;
        if (pinned is null || live is null || live.Revision != pinned.Revision)
        {
            _handshake.Close();
            return Reject(
                ProtocolErrorCode.ContentMismatch,
                "Live content changed while the handshake was in progress; open a new session.");
        }

        if (_world.FindZone(zone) is null)
        {
            _handshake.Close();
            return new SessionHandshakeOutcome.LocalClose(SessionCloseReason.NotReady);
        }

        return new SessionHandshakeOutcome.Completed(selected, zone, pinned);
    }

    private SessionHandshakeOutcome AcceptProtocolError(in WireProtocolError message)
    {
        ProtocolRejection rejection = ProtocolRejection.FromMessage(in message);
        _ = _handshake.AcceptProtocolError(in message);
        _logger.LogWarning(
            "Session {SessionId} received a peer protocol error with code {Code}.",
            _sessionId,
            (ushort)rejection.Code);
        return new SessionHandshakeOutcome.Terminate(SessionCloseReason.PeerProtocolError);
    }

    private SessionHandshakeOutcome RefuseAuthentication(ushort errorCode)
    {
        var empty = new WireCharacterSummary[CharacterSlotCount];
        for (var slot = 0; slot < empty.Length; slot++)
        {
            empty[slot] = new WireCharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        var refused = new WireAuthResult(Guid.Empty, [.. empty], errorCode);
        long now = _clock.NowMilliseconds;
        HandshakeStep step = _handshake.SubmitAuthResult(
            in refused,
            now,
            NextDeadline(now, ServerHandshakeState.AwaitingSelectCharacter));

        return step.Action switch
        {
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(step.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(
                SessionCloseReason.PeerProtocolError),
            HandshakeAction.SendAuthResult => new SessionHandshakeOutcome.Send(
                MessageIds.AuthResult,
                refused,
                step.CloseAfterSend,
                SessionCloseReason.AuthenticationRejected),
            _ => Reject(ProtocolErrorCode.Internal, "The handshake machine did not accept the authentication refusal."),
        };
    }

    private SessionHandshakeOutcome AcceptAccount(
        CryBits.Persistence.Models.AccountRecord account,
        WireAuthResult result)
    {
        _accountId = account.Id;
        _accessLevel = account.Access <= 0
            ? (byte)0
            : (byte)Math.Min(account.Access, byte.MaxValue);
        return new SessionHandshakeOutcome.Authenticated(account.Id, account.Version, result, _accessLevel);
    }

    private SessionHandshakeOutcome ToRejectionOrTermination(in HandshakeStep step) =>
        step.Action switch
        {
            HandshakeAction.Reject => new SessionHandshakeOutcome.Reject(step.Error!.Value),
            HandshakeAction.Terminated => new SessionHandshakeOutcome.Terminate(
                SessionCloseReason.PeerProtocolError),
            _ => new SessionHandshakeOutcome.None(),
        };

    private static SessionHandshakeOutcome.Reject Reject(ProtocolErrorCode code, string detail) =>
        new(new ProtocolRejection(code, detail));

    private static ProtocolRejection MapCharacterError(CryBits.Core.Results.Error error)
    {
        ProtocolErrorCode code = error.Code is CharacterErrors.NotFound or CharacterErrors.NotOwned
            ? ProtocolErrorCode.CharacterNotFound
            : ProtocolErrorCode.Internal;
        return new ProtocolRejection(code, error.Message);
    }

    private static WireCharacterSummary[] EmptyCharacterSlots()
    {
        var empty = new WireCharacterSummary[CharacterSlotCount];
        for (var slot = 0; slot < empty.Length; slot++)
        {
            empty[slot] = new WireCharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        return empty;
    }

    private static WireCharacterSummary[] BuildCharacterSummaries(
        System.Collections.Immutable.ImmutableArray<CharacterListEntry> entries)
    {
        var summaries = new WireCharacterSummary[CharacterSlotCount];

        for (var slot = 0; slot < summaries.Length; slot++)
        {
            if (slot < entries.Length)
            {
                var entry = entries[slot];
                summaries[slot] = new WireCharacterSummary(
                    entry.CharacterId,
                    entry.Name,
                    entry.ClassId.Value,
                    (ushort)Math.Clamp(entry.Level, 0, ushort.MaxValue));
            }
            else
            {
                summaries[slot] = new WireCharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
            }
        }

        return summaries;
    }

    private ServerHandshake BuildHandshake(ContentSnapshot? content, long deadline)
    {
        Guid revision = content?.Revision.Value ?? Guid.Empty;
        // The protocol carries a manifest hash, while the content snapshot exposes no bundle hash today.
        // Derive a deterministic identity from the pinned revision and schema so the field is stable for
        // one pinned handshake; this fabricated value is recorded for the orchestrator as a follow-up.
        ContentHash manifestHash = content is null
            ? ContentHash.FromUtf8("crybits-content:none")
            : ContentHash.FromUtf8(
                "crybits-content:" + revision.ToString("D", CultureInfo.InvariantCulture)
                + ":" + content.SchemaVersion.Value.ToString(CultureInfo.InvariantCulture));
        var assetCount = content is null ? 0u : (uint)content.Assets.Count;

        return new ServerHandshake(new ServerHandshakeOptions(
            new ProtocolVersion(1, 0),
            _contractHash,
            _sessionId.Value,
            (ushort)_options.TickRate,
            (ushort)_options.SnapshotRate,
            revision,
            manifestHash,
            assetCount,
            ServerTick: 0,
            Capabilities: (ulong)ProtocolCapabilities.Snapshots,
            RequiredCapabilities: (ulong)ProtocolCapabilities.Snapshots,
            Deadline: deadline,
            Contract: _contractSummary,
            TokenAuthenticated: _secureClaims is not null,
            ClockOffset: _options.ClockOffset));
    }

    private long NextDeadline(long now, ServerHandshakeState next)
    {
        int timeout = next switch
        {
            ServerHandshakeState.AwaitingClientHello => _timeouts.ConnectingMilliseconds,
            ServerHandshakeState.AwaitingAuthenticate => _timeouts.AuthenticatingMilliseconds,
            ServerHandshakeState.AwaitingSelectCharacter => _timeouts.SelectingCharacterMilliseconds,
            ServerHandshakeState.AwaitingContentAck => _timeouts.LoadingContentMilliseconds,
            ServerHandshakeState.AwaitingZoneReady => _timeouts.EnteringZoneMilliseconds,
            _ => 0,
        };

        if (timeout <= 0)
        {
            return long.MaxValue;
        }

        long deadline = now + timeout;
        return deadline < now ? long.MaxValue : deadline;
    }
}
