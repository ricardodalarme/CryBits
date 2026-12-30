using System.Buffers;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Server.Accounts;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Options;
using CryBits.Server.Saving;
using CryBits.Server.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Sessions.Handshake;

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
    void ReleaseClaim() { }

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
        CancellationToken cancellationToken = default
    );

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
public readonly union SessionHandshakeOutcome(
    SessionHandshakeOutcome.None,
    SessionHandshakeOutcome.Send,
    SessionHandshakeOutcome.ServerHelloThenAuthResult,
    SessionHandshakeOutcome.CharacterSelected,
    SessionHandshakeOutcome.Completed,
    SessionHandshakeOutcome.Reject,
    SessionHandshakeOutcome.Terminate,
    SessionHandshakeOutcome.LocalClose
)
{
    /// <summary>Nothing to do; a valid step was accepted silently.</summary>
    public sealed record None;

    /// <summary>Send one framed control message, then optionally close.</summary>
    /// <param name="MessageId">The generated wire message id.</param>
    /// <param name="Payload">The generated payload to encode.</param>
    /// <param name="CloseAfterSend">Whether the session must close immediately after the message is written.</param>
    /// <param name="CloseReason">Why the session closes when <paramref name="CloseAfterSend"/> is set.</param>
    public sealed record Send(ushort MessageId, object Payload, bool CloseAfterSend, SessionCloseReason CloseReason);

    /// <summary>
    /// The session was authenticated by a verified connect token. Send <c>ServerHello</c>, then publish
    /// the identity and send <c>AuthResult</c> (or close after a refusal).
    /// </summary>
    public sealed record ServerHelloThenAuthResult(
        ServerHello Hello,
        AuthResult Result,
        Guid AccountId,
        long CredentialVersion,
        byte AccessLevel,
        bool CloseAfterSend,
        SessionCloseReason CloseReason
    );

    /// <summary>A character was loaded and validated; the manifest is ready to send.</summary>
    /// <param name="Spawn">The validated spawn request.</param>
    /// <param name="Manifest">The content manifest to send.</param>
    public sealed record CharacterSelected(CharacterSpawnRequest Spawn, ContentManifest Manifest);

    /// <summary>The zone readiness was accepted and the tick may spawn the character.</summary>
    /// <param name="Spawn">The selected character.</param>
    /// <param name="Zone">The zone the client reported ready.</param>
    /// <param name="Content">The content snapshot pinned for the whole handshake.</param>
    public sealed record Completed(CharacterSpawnRequest Spawn, ZoneId Zone, ContentSnapshot Content);

    /// <summary>A local rejection that must be sent as a framed <c>ProtocolError</c> before closing.</summary>
    /// <param name="Rejection">The rejection payload.</param>
    public sealed record Reject(ProtocolRejection Rejection);

    /// <summary>The peer ended the session; close without a reply.</summary>
    /// <param name="Reason">Why the session ends.</param>
    public sealed record Terminate(SessionCloseReason Reason);

    /// <summary>The server cannot admit the session yet; close locally without a protocol error.</summary>
    /// <param name="Reason">Why the session ends.</param>
    public sealed record LocalClose(SessionCloseReason Reason);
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
    private readonly HandshakeState _state;
    private readonly TokenLogin _login;
    private readonly CharacterChanges _changes;
    private readonly EnteringWorld _entering;
    private readonly ICharacterService _characters;
    private readonly ISessionBans? _bans;
    private readonly CharacterClaims? _claims;
    private readonly ILogger<SessionHandshakePipeline> _logger;
    private IDisposable? _claim;

    /// <summary>Creates a pipeline for one accepted session.</summary>
    /// <param name="sessionId">The transport session identity; its value is the handshake session token.</param>
    /// <param name="clock">The monotonic server clock.</param>
    /// <param name="timeouts">The lifecycle timeouts used to stamp the handshake deadline.</param>
    /// <param name="options">The server options supplying the announced rates.</param>
    /// <param name="characters">The off-tick character lifecycle service.</param>
    /// <param name="world">The zone runtime the selected character enters.</param>
    /// <param name="entryGate">The content and baseline entry gate.</param>
    /// <param name="content">The live content readiness source.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="claims">The registry that keeps a character to one session, or <see langword="null"/>.</param>
    /// <param name="remoteAddress">The peer's address for attempt limits, or <see langword="null"/>.</param>
    /// <param name="game">
    /// The frozen game model whose module contract is part of the handshake identity, or <see langword="null"/>
    /// for the engine contract alone.
    /// </param>
    /// <param name="bans">The persistent ban checker, or <see langword="null"/> when bans are not enforced.</param>
    /// <param name="secureClaims">The verified connect-token claims; a connection without them is refused.</param>
    /// <param name="stores">The persistence seam used to validate token claims, or <see langword="null"/> in tests.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    // The pipeline receives every per-session handshake service once; the token, character and entry
    // steps are separate classes that hold only what each one uses.
    public SessionHandshakePipeline(
        SessionId sessionId,
        IServerClock clock,
        SessionTimeoutOptions timeouts,
        ServerOptions options,
        ICharacterService characters,
        IWorldRuntime world,
        IWorldEntryGate entryGate,
        IContentReadiness content,
        ILogger<SessionHandshakePipeline>? logger,
        CharacterClaims? claims,
        string? remoteAddress,
        GameModel? game,
        ISessionBans? bans,
        SecureSessionClaims? secureClaims,
        IPersistenceStoreFactory? stores
    )
    {
        if (sessionId.IsEmpty)
        {
            throw new ArgumentException(
                "A session handshake requires a non-empty session identity.",
                nameof(sessionId)
            );
        }

        _state = new HandshakeState(
            sessionId,
            clock ?? throw new ArgumentNullException(nameof(clock)),
            timeouts ?? throw new ArgumentNullException(nameof(timeouts)),
            options ?? throw new ArgumentNullException(nameof(options)),
            content ?? throw new ArgumentNullException(nameof(content)),
            game
        );
        _characters = characters ?? throw new ArgumentNullException(nameof(characters));
        _login = new TokenLogin(bans, stores, _characters, remoteAddress, secureClaims);
        _changes = new CharacterChanges(_characters);
        _entering = new EnteringWorld(world, entryGate);
        _bans = bans;
        _claims = claims;
        _logger = logger ?? NullLogger<SessionHandshakePipeline>.Instance;
    }

    /// <inheritdoc />
    public bool IsActive => _state.Handshake.State == ServerHandshakeState.Active;

    /// <inheritdoc />
    public async ValueTask<SessionHandshakeOutcome> ReceiveAsync(
        ChannelKind channel,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default
    )
    {
        if (channel != ChannelKind.Control)
        {
            return Reject(ProtocolErrorCode.BadFrame, "Handshake messages must arrive on the control channel.");
        }

        var encoded = FrameCodec.Read(new ReadOnlySequence<byte>(payload));
        if (!encoded.Success)
        {
            var code =
                encoded.Error?.Code == FrameErrorCode.UnknownMessage
                    ? ProtocolErrorCode.UnknownMessage
                    : ProtocolErrorCode.BadFrame;
            return new SessionHandshakeOutcome.Reject(
                new ProtocolRejection(code, encoded.Error?.Detail ?? "The handshake frame could not be decoded.")
            );
        }

        if (encoded.Header.Channel != MessageChannel.Control)
        {
            return Reject(ProtocolErrorCode.BadFrame, "Handshake messages must be framed on the control channel.");
        }

        var body = encoded.Payload.IsSingleSegment ? encoded.Payload.FirstSpan : encoded.Payload.ToArray();

        if (!MessageRegistry.TryRead(encoded.Header.MessageId, body, out var decoded, out var decodeError))
        {
            var code =
                decodeError.Code == ProtocolDecodeErrorCode.UnknownMessageId
                    ? ProtocolErrorCode.UnknownMessage
                    : ProtocolErrorCode.BadFrame;
            return new SessionHandshakeOutcome.Reject(
                new ProtocolRejection(code, decodeError.Detail ?? "The handshake payload could not be decoded.")
            );
        }

        return encoded.Header.MessageId switch
        {
            MessageIds.ClientHello when decoded is ClientHello hello => await _login
                .AcceptAsync(hello, _state, cancellationToken)
                .ConfigureAwait(false),
            MessageIds.CreateCharacter when decoded is CreateCharacter create => await AcceptCreateCharacterAsync(
                    create,
                    cancellationToken
                )
                .ConfigureAwait(false),
            MessageIds.DeleteCharacter when decoded is DeleteCharacter delete => await AcceptDeleteCharacterAsync(
                    delete,
                    cancellationToken
                )
                .ConfigureAwait(false),
            MessageIds.SelectCharacter when decoded is SelectCharacter selection => await AcceptSelectCharacterAsync(
                    selection,
                    cancellationToken
                )
                .ConfigureAwait(false),
            MessageIds.StaffLoginConfirm when decoded is StaffLoginConfirm confirm => AcceptStaffLoginConfirm(confirm),
            MessageIds.ZoneReady when decoded is ZoneReady ready => _entering.AcceptZoneReady(in ready, _state),
            MessageIds.ProtocolError when decoded is ProtocolError protocolError => AcceptProtocolError(
                in protocolError
            ),
            _ => Reject(
                ProtocolErrorCode.InvalidState,
                "The message is not a client handshake message the server accepts."
            ),
        };
    }

    /// <inheritdoc />
    public async ValueTask<bool> IsBannedAsync(
        Guid accountId,
        Guid characterId,
        CancellationToken cancellationToken = default
    ) =>
        _bans is not null
        && (
            await _bans.IsAccountBannedAsync(accountId, cancellationToken).ConfigureAwait(false)
            || await _bans.IsCharacterBannedAsync(characterId, cancellationToken).ConfigureAwait(false)
        );

    /// <inheritdoc />
    public void ReleaseClaim() => Interlocked.Exchange(ref _claim, null)?.Dispose();

    /// <inheritdoc />
    public SessionHandshakeOutcome AcknowledgeContent(long now)
    {
        var step = _state.Handshake.AcknowledgeContent(
            now,
            _state.NextDeadline(now, ServerHandshakeState.AwaitingZoneReady)
        );
        return HandshakeOutcomes.ToRejectionOrTermination(in step);
    }

    /// <inheritdoc />
    public SessionHandshakeOutcome CheckDeadline(long now)
    {
        var step = _state.Handshake.CheckDeadline(now);
        return HandshakeOutcomes.ToRejectionOrTermination(in step);
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptSelectCharacterAsync(
        SelectCharacter selection,
        CancellationToken cancellationToken
    )
    {
        var now = _state.Clock.NowMilliseconds;
        var step = _state.Handshake.AcceptSelectCharacter(
            in selection,
            now,
            _state.NextDeadline(now, ServerHandshakeState.AwaitingContentAck)
        );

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
            _state.Handshake.Close();
            return Reject(ProtocolErrorCode.InvalidState, CharacterErrors.InUseError().Message);
        }

        Interlocked.Exchange(ref _claim, claim)?.Dispose();

        var loaded = await _characters
            .SelectAsync(_state.AccountId, selection.CharacterId, _state.AccessLevel, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            ReleaseClaim();
            _state.Handshake.Close();
            return new SessionHandshakeOutcome.Reject(MapCharacterError(loaded.Error));
        }

        if (
            _bans is not null
            && await _bans.IsCharacterBannedAsync(selection.CharacterId, cancellationToken).ConfigureAwait(false)
        )
        {
            ReleaseClaim();
            _state.Handshake.Close();
            return new SessionHandshakeOutcome.Reject(
                new ProtocolRejection(ProtocolErrorCode.AuthFailed, "The character is banned.")
            );
        }

        _state.Selected = loaded.Value;
        if (ExtraLoginRole(_state.Selected) is { } role)
        {
            _state.StaffConfirmationPending = true;
            var content = _state.PinnedContent ?? _state.Content.Snapshot;
            var roleName =
                content is not null
                && content.Localization.TryGet(role.Name, out var localized)
                && !string.IsNullOrWhiteSpace(localized)
                    ? localized
                    : role.Name.Value;
            return new SessionHandshakeOutcome.Send(
                MessageIds.StaffLoginChallenge,
                new StaffLoginChallenge(roleName),
                CloseAfterSend: false,
                SessionCloseReason.None
            );
        }

        return new SessionHandshakeOutcome.CharacterSelected(
            _state.Selected,
            _state.Handshake.CreateContentManifest(EntryZoneOf(_state.Selected).Value)
        );
    }

    private StaffRoleDefinition? ExtraLoginRole(CharacterSpawnRequest spawn)
    {
        if (spawn.StaffRoleId == Guid.Empty)
        {
            return null;
        }

        var content = _state.PinnedContent ?? _state.Content.Snapshot;
        if (content is null)
        {
            return null;
        }

        foreach (var role in content.Definitions.StaffRoles.All)
        {
            if (role.Id.Value == spawn.StaffRoleId && role.ExtraLoginStep)
            {
                return role;
            }
        }

        return null;
    }

    private SessionHandshakeOutcome AcceptStaffLoginConfirm(in StaffLoginConfirm confirm)
    {
        if (
            !_state.StaffConfirmationPending
            || _state.Selected is null
            || _state.Handshake.State != ServerHandshakeState.AwaitingContentAck
        )
        {
            return Reject(ProtocolErrorCode.InvalidState, "There is no staff login confirmation to accept.");
        }

        if (confirm.CharacterId != _state.Selected.CharacterId)
        {
            return Reject(ProtocolErrorCode.InvalidState, "The staff login confirmation names another character.");
        }

        _state.StaffConfirmationPending = false;
        return new SessionHandshakeOutcome.CharacterSelected(
            _state.Selected,
            _state.Handshake.CreateContentManifest(EntryZoneOf(_state.Selected).Value)
        );
    }

    private ZoneId EntryZoneOf(CharacterSpawnRequest selected) =>
        EnteringWorld.EntryZone(selected, _state.PinnedContent ?? _state.Content.Snapshot);

    private async ValueTask<SessionHandshakeOutcome> AcceptCreateCharacterAsync(
        CreateCharacter create,
        CancellationToken cancellationToken
    )
    {
        if (_state.Handshake.State != ServerHandshakeState.AwaitingSelectCharacter)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Characters are created at character selection.");
        }

        var changed = await _changes
            .CreateAsync(
                _state.AccountId,
                create,
                _state.Content.Snapshot,
                _state.PinnedContent ?? _state.Content.Snapshot,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (changed.IsFailure)
        {
            return Reject(ProtocolErrorCode.Internal, "The character list could not be read.");
        }

        return SendCharacterList(changed.Value);
    }

    private async ValueTask<SessionHandshakeOutcome> AcceptDeleteCharacterAsync(
        DeleteCharacter delete,
        CancellationToken cancellationToken
    )
    {
        if (_state.Handshake.State != ServerHandshakeState.AwaitingSelectCharacter)
        {
            return Reject(ProtocolErrorCode.InvalidState, "Characters are deleted at character selection.");
        }

        var changed = await _changes
            .DeleteAsync(
                _state.AccountId,
                delete.CharacterId,
                _state.PinnedContent ?? _state.Content.Snapshot,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (changed.IsFailure)
        {
            return Reject(ProtocolErrorCode.Internal, "The character list could not be read.");
        }

        return SendCharacterList(changed.Value);
    }

    private SessionHandshakeOutcome.Send SendCharacterList(CharacterListSnapshot snapshot)
    {
        var now = _state.Clock.NowMilliseconds;
        _state.Handshake.ReplaceCharacters(
            [.. snapshot.Summaries.Select(static summary => summary.CharacterId)],
            _state.NextDeadline(now, ServerHandshakeState.AwaitingSelectCharacter)
        );

        return new SessionHandshakeOutcome.Send(
            MessageIds.CharacterList,
            new CharacterList((ushort)snapshot.Error, [.. snapshot.Summaries]),
            CloseAfterSend: false,
            SessionCloseReason.None
        );
    }

    private SessionHandshakeOutcome.Terminate AcceptProtocolError(in ProtocolError message)
    {
        var rejection = ProtocolRejection.FromMessage(in message);
        _ = _state.Handshake.AcceptProtocolError(in message);
        _logger.LogWarning(
            "Session {SessionId} received a peer protocol error with code {Code}.",
            _state.SessionId,
            (ushort)rejection.Code
        );
        return new(SessionCloseReason.PeerProtocolError);
    }

    private static SessionHandshakeOutcome Reject(ProtocolErrorCode code, string detail) =>
        HandshakeOutcomes.Reject(code, detail);

    private static ProtocolRejection MapCharacterError(Core.Results.Error error)
    {
        var code = error.Code is CharacterErrors.NotFound or CharacterErrors.NotOwned
            ? ProtocolErrorCode.CharacterNotFound
            : ProtocolErrorCode.Internal;
        return new ProtocolRejection(code, error.Message);
    }
}
