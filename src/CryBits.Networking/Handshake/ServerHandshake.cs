using System.Globalization;
using CryBits.Core.Hashing;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using ProtocolRejection = CryBits.Networking.Errors.ProtocolRejection;
using ProtocolErrorCode = CryBits.Networking.Errors.ProtocolErrorCode;

namespace CryBits.Networking.Handshake;

/// <summary>
/// Server side of the handshake, as an explicit state machine.
/// </summary>
/// <remarks>
/// <para>
/// The machine is transport-free and clock-free: every wait has a deadline the
/// caller supplies and every inbound message is already decoded. Authentication
/// runs off-tick between <see cref="AcceptAuthenticate"/> and
/// <see cref="SubmitAuthResult"/>.
/// </para>
/// <para>
/// The server only reaches <see cref="ServerHandshakeState.Active"/> after it
/// accepts <c>ZoneReady</c>. <see cref="CanSendSnapshot"/> stays false until then,
/// so no zone snapshot can be produced for a client that has not confirmed its
/// zone and content.
/// </para>
/// <para>
/// An invalid transition produces a rejection and closes the session. Closing is
/// idempotent and never replaces the first error. A rejection received from the
/// peer is recorded through <see cref="AcceptProtocolError"/> and terminates the
/// session without a reply, in every state including
/// <see cref="ServerHandshakeState.Active"/>: protocol v1 defines no survivable
/// rejection code.
/// </para>
/// </remarks>
public sealed class ServerHandshake
{
    private static readonly Guid[] NoCharacters = Array.Empty<Guid>();

    private readonly ServerHandshakeOptions _options;
    private readonly bool _tokenAuthenticated;
    private Guid[] _characters = NoCharacters;
    private ProtocolRejection? _error;
    private bool _authPending;
    private CloseReason _closeReason;

    /// <summary>Initializes a server handshake in <see cref="ServerHandshakeState.AwaitingClientHello"/>.</summary>
    /// <param name="options">Handshake configuration.</param>
    /// <exception cref="ArgumentException">
    /// The session token is empty, an announced rate is zero, the schema hash is
    /// <see cref="ContentHash.Empty"/>, or the protocol major version is zero.
    /// </exception>
    public ServerHandshake(in ServerHandshakeOptions options)
    {
        if (options.ContractHash == ContentHash.Empty)
        {
            throw new ArgumentException("A non-empty schema hash is required.", nameof(options));
        }

        if (options.Version.Major == 0)
        {
            throw new ArgumentException("The protocol major version must be non-zero.", nameof(options));
        }

        if (options.SessionToken == Guid.Empty)
        {
            throw new ArgumentException("A non-empty session token is required.", nameof(options));
        }

        if (options.TickRate == 0 || options.SnapshotRate == 0)
        {
            throw new ArgumentException("Tick and snapshot rates must be non-zero.", nameof(options));
        }

        _options = options;
        _tokenAuthenticated = options.TokenAuthenticated;
        State = ServerHandshakeState.AwaitingClientHello;
        Deadline = options.Deadline;
    }

    /// <summary>Current state.</summary>
    public ServerHandshakeState State { get; private set; }

    /// <summary>Deadline of the current wait, in caller clock units.</summary>
    public long Deadline { get; private set; }

    /// <summary>First rejection that closed the session, or <see langword="null"/>.</summary>
    public ProtocolRejection? Error => _error;

    /// <summary>Session token sent in <c>ServerHello</c>.</summary>
    public Guid SessionToken => _options.SessionToken;

    /// <summary>Client build string received in <c>ClientHello</c>.</summary>
    public string? ClientVersion { get; private set; }

    /// <summary>Capabilities the client advertised.</summary>
    public ulong ClientCapabilities { get; private set; }

    /// <summary>Content revision the client reported in <c>ClientHello</c>. A mismatch is allowed.</summary>
    public Guid ClientContentRevision { get; private set; }

    /// <summary>Account identity sent in <c>AuthResult</c>.</summary>
    public Guid AccountId { get; private set; }

    /// <summary>Character identities sent in <c>AuthResult</c>, in slot order.</summary>
    public ReadOnlyMemory<Guid> Characters => _characters;

    /// <summary>Character the client chose.</summary>
    public Guid SelectedCharacterId { get; private set; }

    /// <summary>Zone the client reported ready.</summary>
    public Guid ZoneId { get; private set; }

    /// <summary>Returns whether the session is closed.</summary>
    public bool IsClosed => State == ServerHandshakeState.Closed;

    /// <summary>Returns whether zone snapshots may be produced. True only in <see cref="ServerHandshakeState.Active"/>.</summary>
    public bool CanSendSnapshot => State == ServerHandshakeState.Active;

    /// <summary>Returns whether client commands may be applied. True only in <see cref="ServerHandshakeState.Active"/>.</summary>
    public bool CanAcceptCommand => State == ServerHandshakeState.Active;

    /// <summary>Builds the <c>ServerHello</c> this handshake describes.</summary>
    /// <returns>The hello payload to send on the control channel.</returns>
    public ServerHello CreateServerHello()
    {
        return new ServerHello(
            _options.SessionToken,
            _options.TickRate,
            _options.SnapshotRate,
            _options.ContentManifestHash,
            _options.ServerTick,
            _options.Capabilities,
            _options.ClockOffset);
    }

    /// <summary>Accepts the client's opening message.</summary>
    /// <param name="hello">Decoded <c>ClientHello</c>.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.SendServerHello"/> when the client is
    /// compatible; a rejection on version, schema, or capability mismatch,
    /// invalid transition, or deadline expiry.
    /// </returns>
    /// <remarks>A content revision mismatch is recorded and allowed.</remarks>
    public HandshakeStep AcceptClientHello(in ClientHello hello, long now, long nextDeadline)
    {
        if (!TryAccept(now, ServerHandshakeState.AwaitingClientHello, "ClientHello", out HandshakeStep step))
        {
            return step;
        }

        CompatibilityResult compatibility = ProtocolCompatibility.Check(
            hello.Version,
            _options.Version,
            hello.ContractHash,
            _options.ContractHash,
            _options.RequiredCapabilities,
            hello.Capabilities);

        if (compatibility != CompatibilityResult.Compatible)
        {
            var rejection = ProtocolCompatibility.ToRejection(compatibility);
            if (compatibility == CompatibilityResult.SchemaMismatch
                && NetworkContract.DescribeDifference(_options.Contract, hello.Contract) is { } difference)
            {
                rejection = new ProtocolRejection(rejection.Code, rejection.Detail + " " + difference);
            }

            return Fail(rejection);
        }

        ClientVersion = hello.ClientVersion;
        ClientCapabilities = hello.Capabilities;
        ClientContentRevision = hello.ContentRevision;
        State = ServerHandshakeState.AwaitingAuthenticate;
        Deadline = nextDeadline;
        return new HandshakeStep(HandshakeAction.SendServerHello, null);
    }

    /// <summary>Accepts credentials and asks the caller to authenticate off-tick.</summary>
    /// <param name="authenticate">Decoded <c>Authenticate</c> payload. It is never retained or logged.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the authentication wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.ProcessAuthentication"/> when the request is
    /// plausible; a rejection otherwise. The state stays
    /// <see cref="ServerHandshakeState.AwaitingAuthenticate"/> until
    /// <see cref="SubmitAuthResult"/> is called, so a second credential message is
    /// rejected.
    /// </returns>
    public HandshakeStep AcceptAuthenticate(in Authenticate authenticate, long now, long nextDeadline)
    {
        if (!TryAccept(now, ServerHandshakeState.AwaitingAuthenticate, "Authenticate", out HandshakeStep step))
        {
            return step;
        }

        if (_authPending)
        {
            return Fail(
                ProtocolErrorCode.InvalidState,
                "An authentication is already in progress for this session.");
        }

        if (string.IsNullOrEmpty(authenticate.Username) || string.IsNullOrEmpty(authenticate.Password))
        {
            return Fail(ProtocolErrorCode.AuthFailed, "A username and password are required.");
        }

        if (authenticate.ClientNonce == Guid.Empty)
        {
            return Fail(ProtocolErrorCode.AuthFailed, "A client nonce is required.");
        }

        _authPending = true;
        Deadline = nextDeadline;
        return new HandshakeStep(HandshakeAction.ProcessAuthentication, null);
    }

    /// <summary>Submits the authentication outcome computed off-tick.</summary>
    /// <param name="result">Decoded <c>AuthResult</c> to send to the client.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.SendAuthResult"/> when the outcome was accepted.
    /// A non-zero <see cref="AuthResult.ErrorCode"/> closes the session after the
    /// payload is written and sets <see cref="HandshakeStep.CloseAfterSend"/>, so
    /// the client sees the reason instead of a bare close.
    /// </returns>
    /// <remarks>
    /// The refused step has no <see cref="HandshakeStep.Error"/>: the verdict is the
    /// <c>AuthResult</c> payload, and consumers must branch on
    /// <see cref="HandshakeAction"/>, not on <see cref="HandshakeStep.Error"/>.
    /// <see cref="Error"/> is still recorded on the machine so close logging is not
    /// silent.
    /// </remarks>
    public HandshakeStep SubmitAuthResult(in AuthResult result, long now, long nextDeadline)
    {
        if (!TryAccept(now, ServerHandshakeState.AwaitingAuthenticate, "AuthResult", out HandshakeStep step))
        {
            return step;
        }

        if (!_authPending && !_tokenAuthenticated)
        {
            return Fail(
                ProtocolErrorCode.InvalidState,
                "No Authenticate message was accepted for this session.");
        }

        if (result.ErrorCode != 0)
        {
            // The payload still goes out so the client sees the refusal, but the
            // machine records why it closed: a silent close would make the server
            // log useless.
            _authPending = false;
            _error = new ProtocolRejection(
                ProtocolErrorCode.AuthFailed,
                "Authentication was refused with server error code "
                    + result.ErrorCode.ToString(CultureInfo.InvariantCulture) + ".");
            _closeReason = CloseReason.Local;
            State = ServerHandshakeState.Closed;
            Deadline = long.MaxValue;
            return new HandshakeStep(HandshakeAction.SendAuthResult, null) { CloseAfterSend = true };
        }

        if (result.Characters.IsDefault || result.Characters.Length != 8)
        {
            return Fail(ProtocolErrorCode.Internal, "AuthResult must carry the eight character slots the schema declares.");
        }

        var characters = new Guid[result.Characters.Length];
        for (int i = 0; i < result.Characters.Length; i++)
        {
            characters[i] = result.Characters[i].CharacterId;
        }

        _characters = characters;
        AccountId = result.AccountId;
        _authPending = false;
        State = ServerHandshakeState.AwaitingSelectCharacter;
        Deadline = nextDeadline;
        return new HandshakeStep(HandshakeAction.SendAuthResult, null);
    }

    /// <summary>Accepts the character the client selected.</summary>
    /// <param name="selection">Decoded <c>SelectCharacter</c>.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.SendContentManifest"/> when the character
    /// belongs to the authenticated account; a rejection otherwise.
    /// </returns>
    public HandshakeStep AcceptSelectCharacter(in SelectCharacter selection, long now, long nextDeadline)
    {
        if (!TryAccept(now, ServerHandshakeState.AwaitingSelectCharacter, "SelectCharacter", out HandshakeStep step))
        {
            return step;
        }

        if (!ContainsCharacter(selection.CharacterId))
        {
            return Fail(
                ProtocolErrorCode.CharacterNotFound,
                "The selected character is not one of the characters sent in AuthResult.");
        }

        SelectedCharacterId = selection.CharacterId;
        State = ServerHandshakeState.AwaitingContentAck;
        Deadline = nextDeadline;
        return new HandshakeStep(HandshakeAction.SendContentManifest, null);
    }

    /// <summary>
    /// Replaces the selectable characters after a create or delete, and restarts the selection deadline.
    /// </summary>
    /// <param name="characterIds">The account's characters now.</param>
    /// <param name="nextDeadline">The new selection deadline.</param>
    /// <returns><see langword="false"/> when the session is not at character selection.</returns>
    public bool ReplaceCharacters(Guid[] characterIds, long nextDeadline)
    {
        ArgumentNullException.ThrowIfNull(characterIds);
        if (State != ServerHandshakeState.AwaitingSelectCharacter)
        {
            return false;
        }

        _characters = characterIds;
        Deadline = nextDeadline;
        return true;
    }

    /// <summary>Builds the <c>ContentManifest</c> this server describes.</summary>
    /// <returns>The manifest payload to send on the control channel.</returns>
    public ContentManifest CreateContentManifest(Guid zoneId = default)
    {
        return new ContentManifest(_options.ContentRevision, _options.AssetCount, _options.ContentManifestHash, zoneId);
    }

    /// <summary>Records that the manifest has been handed to the transport.</summary>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the zone-ready wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.None"/>; the server now waits for
    /// <c>ZoneReady</c>.
    /// </returns>
    public HandshakeStep AcknowledgeContent(long now, long nextDeadline)
    {
        if (!TryAccept(now, ServerHandshakeState.AwaitingContentAck, "content acknowledgement", out HandshakeStep step))
        {
            return step;
        }

        State = ServerHandshakeState.AwaitingZoneReady;
        Deadline = nextDeadline;
        return HandshakeStep.Continue;
    }

    /// <summary>Accepts the client's zone readiness confirmation.</summary>
    /// <param name="ready">Decoded <c>ZoneReady</c>.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <returns>
    /// <see cref="HandshakeAction.Completed"/> when the zone was prepared from the
    /// live content revision; a rejection otherwise. Only after this step may the
    /// server send snapshots or apply commands.
    /// </returns>
    public HandshakeStep AcceptZoneReady(in ZoneReady ready, long now)
    {
        if (!TryAccept(now, ServerHandshakeState.AwaitingZoneReady, "ZoneReady", out HandshakeStep step))
        {
            return step;
        }

        if (ready.ZoneId == Guid.Empty)
        {
            return Fail(
                ProtocolErrorCode.BadFrame,
                "ZoneReady did not name a zone.");
        }

        if (ready.ContentRevision != _options.ContentRevision)
        {
            return Fail(
                ProtocolErrorCode.ContentMismatch,
                "The client is ready for a different content revision than the one this server runs.");
        }

        ZoneId = ready.ZoneId;
        State = ServerHandshakeState.Active;
        Deadline = long.MaxValue;
        return new HandshakeStep(HandshakeAction.Completed, null);
    }

    /// <summary>
    /// Records a rejection received from the peer and terminates the session.
    /// </summary>
    /// <param name="message">Decoded <c>ProtocolError</c> received from the peer.</param>
    /// <returns>
    /// A terminal <see cref="HandshakeAction.Terminated"/> step carrying the first
    /// recorded reason. The step never uses <see cref="HandshakeAction.Reject"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// This call is legal in every state, including
    /// <see cref="ServerHandshakeState.Active"/> and an already closed session: a
    /// peer rejection is always session-fatal in protocol v1. It never returns
    /// <see cref="HandshakeAction.Reject"/>, because a receiver must never answer
    /// a peer <c>ProtocolError</c> with another one. That includes an echoed
    /// failed-login verdict: the refusal is sent as <c>AuthResult</c>, and a
    /// peer error that echoes it is only recorded.
    /// </para>
    /// <para>
    /// The reason is preserved through <see cref="ProtocolRejection.FromMessage"/>,
    /// but the first recorded reason always wins: a local refusal, violation, or
    /// timeout that closed the session first is not reclassified as a peer reply.
    /// An unknown wire code becomes <see cref="ProtocolErrorCode.Internal"/> with
    /// the raw code kept in <see cref="ProtocolRejection.Detail"/>.
    /// </para>
    /// <para>
    /// Peer detail is untrusted: it is sanitized and bounded by
    /// <see cref="ProtocolRejection.FromMessage"/> and must never be logged
    /// verbatim.
    /// </para>
    /// </remarks>
    public HandshakeStep AcceptProtocolError(in Messages.ProtocolError message)
    {
        _error ??= ProtocolRejection.FromMessage(message);
        _authPending = false;
        _closeReason = CloseReason.Peer;

        if (State != ServerHandshakeState.Closed)
        {
            State = ServerHandshakeState.Closed;
            Deadline = long.MaxValue;
        }

        return new HandshakeStep(HandshakeAction.Terminated, _error);
    }

    /// <summary>Checks that a zone snapshot may be produced right now.</summary>
    /// <returns>
    /// <see cref="HandshakeStep.Continue"/> only in
    /// <see cref="ServerHandshakeState.Active"/>.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// <c>ZoneReady</c> has not been accepted. This is a local caller defect, not a
    /// peer violation, so it never fabricates a peer-facing rejection nor closes
    /// the session.
    /// </exception>
    public HandshakeStep RequestSnapshot()
    {
        if (State == ServerHandshakeState.Active)
        {
            return HandshakeStep.Continue;
        }

        throw new InvalidOperationException(
            "A zone snapshot cannot be sent while the handshake is in state " + State
                + "; this is a local guard, not a peer protocol error.");
    }

    /// <summary>Checks that a client command may be applied right now.</summary>
    /// <returns>
    /// <see cref="HandshakeStep.Continue"/> only in
    /// <see cref="ServerHandshakeState.Active"/>.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The handshake is not active. This is a local caller defect, not a peer
    /// violation, so it never fabricates a peer-facing rejection nor closes the
    /// session.
    /// </exception>
    public HandshakeStep RequestCommand()
    {
        if (State == ServerHandshakeState.Active)
        {
            return HandshakeStep.Continue;
        }

        throw new InvalidOperationException(
            "A client command cannot be applied while the handshake is in state " + State
                + "; this is a local guard, not a peer protocol error.");
    }

    /// <summary>Checks the current deadline against a caller clock value.</summary>
    /// <param name="now">Caller clock value.</param>
    /// <returns>
    /// <see cref="HandshakeAction.None"/> when the wait is still valid; a timeout
    /// rejection that closes the session when the deadline has passed.
    /// </returns>
    public HandshakeStep CheckDeadline(long now)
    {
        if (State == ServerHandshakeState.Closed)
        {
            return AlreadyClosed();
        }

        if (!IsExpired(now))
        {
            return HandshakeStep.Continue;
        }

        return Fail(
            ProtocolErrorCode.Timeout,
            "The server handshake deadline expired while in state " + State + ".");
    }

    /// <summary>Closes the session exactly once.</summary>
    /// <returns>
    /// <see cref="HandshakeAction.None"/> always; a second call changes nothing
    /// and preserves any error that closed the session first.
    /// </returns>
    public HandshakeStep Close()
    {
        if (State != ServerHandshakeState.Closed)
        {
            State = ServerHandshakeState.Closed;
            Deadline = long.MaxValue;
            _closeReason = CloseReason.Local;
        }

        return HandshakeStep.Continue;
    }

    /// <summary>Returns whether <paramref name="now"/> is at or past the current deadline.</summary>
    /// <param name="now">Caller clock value.</param>
    /// <returns><see langword="true"/> when the current wait has expired.</returns>
    public bool IsExpired(long now)
    {
        return Deadline != long.MaxValue && now >= Deadline;
    }

    private bool ContainsCharacter(Guid characterId)
    {
        if (characterId == Guid.Empty)
        {
            return false;
        }

        Guid[] characters = _characters;
        for (int i = 0; i < characters.Length; i++)
        {
            if (characters[i] == characterId)
            {
                return true;
            }
        }

        return false;
    }

    private bool TryAccept(long now, ServerHandshakeState expected, string operation, out HandshakeStep step)
    {
        if (State == ServerHandshakeState.Closed)
        {
            step = AlreadyClosed();
            return false;
        }

        if (State != expected)
        {
            step = Fail(
                ProtocolErrorCode.InvalidState,
                operation + " is not valid while the server handshake is in state " + State
                    + "; expected " + expected + ".");
            return false;
        }

        if (IsExpired(now))
        {
            step = Fail(
                ProtocolErrorCode.Timeout,
                "The server handshake deadline expired while waiting for " + operation + ".");
            return false;
        }

        step = default;
        return true;
    }

    private HandshakeStep AlreadyClosed()
    {
        if (_closeReason == CloseReason.Peer)
        {
            // A peer-terminated session stays terminated: the caller must never
            // answer the peer's rejection with a rejection of its own.
            return new HandshakeStep(HandshakeAction.Terminated, _error);
        }

        if (_error is null)
        {
            // A clean local Close() left nothing to report and nothing to send;
            // returning Reject here would fabricate an InvalidState the peer
            // never caused.
            return HandshakeStep.Continue;
        }

        return new HandshakeStep(HandshakeAction.Reject, _error);
    }

    private HandshakeStep Fail(ProtocolErrorCode code, string detail)
    {
        return Fail(new ProtocolRejection(code, detail));
    }

    private HandshakeStep Fail(ProtocolRejection error)
    {
        _error = error;
        _closeReason = CloseReason.Local;
        State = ServerHandshakeState.Closed;
        Deadline = long.MaxValue;
        return new HandshakeStep(HandshakeAction.Reject, error);
    }

    /// <summary>Why the machine is closed; decides what a late call may answer.</summary>
    private enum CloseReason : byte
    {
        /// <summary>The session is open.</summary>
        None = 0,

        /// <summary>A local decision closed the session; a recorded violation is answered.</summary>
        Local = 1,

        /// <summary>The peer rejected the session; it is never answered.</summary>
        Peer = 2,
    }
}
