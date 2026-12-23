using System.Globalization;
using CryBits.Core.Hashing;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using ProtocolRejection = CryBits.Networking.Errors.ProtocolRejection;
using ProtocolErrorCode = CryBits.Networking.Errors.ProtocolErrorCode;

namespace CryBits.Networking.Handshake;

/// <summary>
/// Client side of the handshake, as an explicit state machine.
/// </summary>
/// <remarks>
/// <para>
/// The machine is transport-free and clock-free: every wait has a deadline the
/// caller supplies, every inbound message is already decoded, and every outbound
/// message is built by the caller from a <see cref="HandshakeStep"/>. That keeps
/// authentication, character loading, and content loading off the simulation
/// tick.
/// </para>
/// <para>
/// An invalid transition produces a <see cref="HandshakeStep"/> with
/// <see cref="HandshakeAction.Reject"/> and a <see cref="ProtocolRejection"/>, and
/// moves the machine to <see cref="ClientHandshakeState.Closed"/>. Closing is
/// idempotent and never replaces the first error.
/// </para>
/// <para>
/// A rejection received from the peer goes through <see cref="AcceptProtocolError"/>
/// instead: it is recorded and terminates the session without sending a reply,
/// because a peer rejection is a fact rather than a local violation. A peer
/// rejection is session-fatal in every state, including
/// <see cref="ClientHandshakeState.Active"/>; protocol v1 defines no survivable
/// rejection code.
/// </para>
/// </remarks>
public sealed class ClientHandshake
{
    private static readonly Guid[] NoCharacters = Array.Empty<Guid>();

    private readonly ClientHandshakeOptions _options;
    private Guid[] _characters = NoCharacters;
    private ProtocolRejection? _error;
    private CloseReason _closeReason;

    /// <summary>Initializes a client handshake in <see cref="ClientHandshakeState.Connecting"/>.</summary>
    /// <param name="options">Handshake configuration.</param>
    /// <exception cref="ArgumentException">
    /// <see cref="ClientHandshakeOptions.ClientVersion"/> is empty, the schema hash
    /// is <see cref="ContentHash.Empty"/>, or the protocol major version is zero.
    /// </exception>
    public ClientHandshake(in ClientHandshakeOptions options)
    {
        if (string.IsNullOrEmpty(options.ClientVersion))
        {
            throw new ArgumentException("A client build string is required.", nameof(options));
        }

        if (options.ContractHash == ContentHash.Empty)
        {
            throw new ArgumentException("A non-empty schema hash is required.", nameof(options));
        }

        if (options.Version.Major == 0)
        {
            throw new ArgumentException("The protocol major version must be non-zero.", nameof(options));
        }

        _options = options;
        State = ClientHandshakeState.Connecting;
        Deadline = options.Deadline;
    }

    /// <summary>Current state.</summary>
    public ClientHandshakeState State { get; private set; }

    /// <summary>Deadline of the current wait, in caller clock units.</summary>
    public long Deadline { get; private set; }

    /// <summary>First rejection that closed the session, or <see langword="null"/>.</summary>
    public ProtocolRejection? Error => _error;

    /// <summary>Session token received in <c>ServerHello</c>.</summary>
    public Guid SessionToken { get; private set; }

    /// <summary>Capabilities the server advertised.</summary>
    public ulong ServerCapabilities { get; private set; }

    /// <summary>Account identity received in <c>AuthResult</c>.</summary>
    public Guid AccountId { get; private set; }

    /// <summary>Character identities received in <c>AuthResult</c>, in slot order.</summary>
    public ReadOnlyMemory<Guid> Characters => _characters;

    /// <summary>Live content revision announced by the server.</summary>
    public Guid ContentRevision { get; private set; }

    /// <summary>Manifest identity announced by the server.</summary>
    public ContentHash ManifestHash { get; private set; }

    /// <summary>Asset count announced by the server.</summary>
    public uint AssetCount { get; private set; }

    /// <summary>Zone the client reported ready.</summary>
    public Guid ZoneId { get; private set; }

    /// <summary>Returns whether the session is closed.</summary>
    public bool IsClosed => State == ClientHandshakeState.Closed;

    /// <summary>Returns whether commands may be sent. True only in <see cref="ClientHandshakeState.Active"/>.</summary>
    public bool CanSendCommand => State == ClientHandshakeState.Active;

    /// <summary>
    /// Returns whether a zone snapshot may be applied. True only after
    /// <c>ZoneReady</c> was sent.
    /// </summary>
    public bool CanReceiveSnapshot =>
        State is ClientHandshakeState.AwaitingZoneReady or ClientHandshakeState.Active;

    /// <summary>Builds the <c>ClientHello</c> this handshake describes.</summary>
    /// <returns>The hello payload to send on the control channel.</returns>
    public ClientHello CreateHello()
    {
        return new ClientHello(
            _options.Version,
            _options.ContractHash,
            _options.ClientVersion,
            _options.ContentRevision,
            _options.Capabilities,
            _options.Contract);
    }

    /// <summary>Moves the machine from connecting to awaiting the server hello.</summary>
    /// <returns>
    /// <see cref="HandshakeAction.SendClientHello"/> when the transition is legal;
    /// a rejection otherwise.
    /// </returns>
    public HandshakeStep Begin()
    {
        if (State == ClientHandshakeState.Closed)
        {
            return AlreadyClosed();
        }

        if (State != ClientHandshakeState.Connecting)
        {
            return Fail(
                ProtocolErrorCode.InvalidState,
                "Begin is not valid while the client handshake is in state " + State + ".");
        }

        State = ClientHandshakeState.AwaitingServerHello;
        return new HandshakeStep(HandshakeAction.SendClientHello, null);
    }

    /// <summary>Accepts the server's answer to <c>ClientHello</c>.</summary>
    /// <param name="hello">Decoded <c>ServerHello</c>.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.None"/> when the server offers the required
    /// capabilities and the client may start authenticating; a rejection on
    /// capability mismatch, invalid transition, or deadline expiry.
    /// </returns>
    /// <remarks>
    /// <c>ServerHello</c> does not repeat the protocol version or schema hash:
    /// the server validates <c>ClientHello</c> against its own build and rejects a
    /// mismatch with <c>ProtocolError</c> before sending a hello. The client
    /// therefore only has to verify the capabilities it requires from the server.
    /// </remarks>
    public HandshakeStep AcceptServerHello(in ServerHello hello, long now, long nextDeadline)
    {
        if (!TryAccept(now, ClientHandshakeState.AwaitingServerHello, "ServerHello", out HandshakeStep step))
        {
            return step;
        }

        if (hello.SessionToken == Guid.Empty)
        {
            return Fail(
                ProtocolErrorCode.BadFrame,
                "ServerHello did not carry a session token.");
        }

        if (hello.TickRate == 0 || hello.SnapshotRate == 0)
        {
            return Fail(
                ProtocolErrorCode.BadFrame,
                "ServerHello announced a zero tick or snapshot rate.");
        }

        CompatibilityResult compatibility = ProtocolCompatibility.CheckCapabilities(
            _options.RequiredCapabilities,
            hello.Capabilities);

        if (compatibility != CompatibilityResult.Compatible)
        {
            return Fail(ProtocolCompatibility.ToRejection(compatibility));
        }

        SessionToken = hello.SessionToken;
        ServerCapabilities = hello.Capabilities;
        State = _options.AuthenticatedByToken
            ? ClientHandshakeState.AwaitingAuthResult
            : ClientHandshakeState.Authenticating;
        Deadline = nextDeadline;
        return HandshakeStep.Continue;
    }

    /// <summary>Submits credentials produced off-tick.</summary>
    /// <param name="authenticate">Decoded <c>Authenticate</c> payload. It is never retained or logged.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.SendAuthenticate"/> when credentials are
    /// present; a rejection otherwise.
    /// </returns>
    public HandshakeStep SubmitAuthenticate(in Authenticate authenticate, long now, long nextDeadline)
    {
        if (!TryAccept(now, ClientHandshakeState.Authenticating, "Authenticate", out HandshakeStep step))
        {
            return step;
        }

        if (string.IsNullOrEmpty(authenticate.Username) || string.IsNullOrEmpty(authenticate.Password))
        {
            return Fail(ProtocolErrorCode.AuthFailed, "A username and password are required.");
        }

        if (authenticate.ClientNonce == Guid.Empty)
        {
            return Fail(ProtocolErrorCode.AuthFailed, "A client nonce is required.");
        }

        State = ClientHandshakeState.AwaitingAuthResult;
        Deadline = nextDeadline;
        return new HandshakeStep(HandshakeAction.SendAuthenticate, null);
    }

    /// <summary>Accepts the authentication outcome.</summary>
    /// <param name="result">Decoded <c>AuthResult</c>.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.None"/> when authentication succeeded; a
    /// rejection when the server refused the credentials or the payload is
    /// malformed.
    /// </returns>
    public HandshakeStep AcceptAuthResult(in AuthResult result, long now, long nextDeadline)
    {
        if (!TryAccept(now, ClientHandshakeState.AwaitingAuthResult, "AuthResult", out HandshakeStep step))
        {
            return step;
        }

        if (result.ErrorCode != 0)
        {
            return Fail(
                ProtocolErrorCode.AuthFailed,
                "Authentication failed with server error code "
                    + result.ErrorCode.ToString(CultureInfo.InvariantCulture) + ".");
        }

        if (result.Characters.IsDefault || result.Characters.Length != 8)
        {
            return Fail(ProtocolErrorCode.Internal, "AuthResult did not carry the eight character slots the schema declares.");
        }

        var characters = new Guid[result.Characters.Length];
        for (int i = 0; i < result.Characters.Length; i++)
        {
            characters[i] = result.Characters[i].CharacterId;
        }

        _characters = characters;
        AccountId = result.AccountId;
        State = ClientHandshakeState.SelectingCharacter;
        Deadline = nextDeadline;
        return HandshakeStep.Continue;
    }

    /// <summary>Replaces the selectable characters after a create or delete.</summary>
    /// <param name="characterIds">The account's characters now.</param>
    public void ReplaceCharacters(Guid[] characterIds)
    {
        ArgumentNullException.ThrowIfNull(characterIds);
        _characters = characterIds;
    }

    /// <summary>Submits the character the player chose off-tick.</summary>
    /// <param name="selection">Decoded <c>SelectCharacter</c> payload.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.SendSelectCharacter"/> when the character was
    /// offered by <c>AuthResult</c>; a rejection otherwise.
    /// </returns>
    public HandshakeStep SubmitSelectCharacter(in SelectCharacter selection, long now, long nextDeadline)
    {
        if (!TryAccept(now, ClientHandshakeState.SelectingCharacter, "SelectCharacter", out HandshakeStep step))
        {
            return step;
        }

        if (!ContainsCharacter(selection.CharacterId))
        {
            return Fail(
                ProtocolErrorCode.CharacterNotFound,
                "The selected character is not one of the characters returned by the server.");
        }

        State = ClientHandshakeState.AwaitingContentManifest;
        Deadline = nextDeadline;
        return new HandshakeStep(HandshakeAction.SendSelectCharacter, null);
    }

    /// <summary>Accepts the live content manifest.</summary>
    /// <param name="manifest">Decoded <c>ContentManifest</c>.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.None"/>; the application now loads content
    /// off-tick and then submits <c>ZoneReady</c>.
    /// </returns>
    public HandshakeStep AcceptContentManifest(in ContentManifest manifest, long now, long nextDeadline)
    {
        if (!TryAccept(now, ClientHandshakeState.AwaitingContentManifest, "ContentManifest", out HandshakeStep step))
        {
            return step;
        }

        ContentRevision = manifest.ContentRevision;
        ManifestHash = manifest.ManifestHash;
        AssetCount = manifest.AssetCount;
        State = ClientHandshakeState.LoadingContent;
        Deadline = nextDeadline;
        return HandshakeStep.Continue;
    }

    /// <summary>Submits the zone readiness produced by the off-tick content load.</summary>
    /// <param name="ready">Decoded <c>ZoneReady</c>.</param>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <param name="nextDeadline">Caller clock value at which the next wait expires.</param>
    /// <returns>
    /// <see cref="HandshakeAction.SendZoneReady"/> when the zone was prepared from
    /// the announced content revision; a rejection otherwise.
    /// </returns>
    public HandshakeStep SubmitZoneReady(in ZoneReady ready, long now, long nextDeadline)
    {
        if (!TryAccept(now, ClientHandshakeState.LoadingContent, "ZoneReady", out HandshakeStep step))
        {
            return step;
        }

        if (ready.ZoneId == Guid.Empty)
        {
            return Fail(
                ProtocolErrorCode.BadFrame,
                "ZoneReady did not name a zone.");
        }

        if (ready.ContentRevision != ContentRevision)
        {
            return Fail(
                ProtocolErrorCode.ContentMismatch,
                "The zone was prepared from a different content revision than the one the server announced.");
        }

        ZoneId = ready.ZoneId;
        State = ClientHandshakeState.AwaitingZoneReady;
        Deadline = nextDeadline;
        return new HandshakeStep(HandshakeAction.SendZoneReady, null);
    }

    /// <summary>Signals that the first frame of the ready zone arrived.</summary>
    /// <param name="now">Caller clock value used to check the current deadline.</param>
    /// <returns>
    /// <see cref="HandshakeAction.Completed"/>; the session is
    /// <see cref="ClientHandshakeState.Active"/> and may send commands.
    /// </returns>
    /// <remarks>
    /// The server never sends zone data before it receives <c>ZoneReady</c>, so
    /// the first zone frame is the confirmation that ends this wait. The framing
    /// never reaches the application before this call.
    /// </remarks>
    public HandshakeStep AcceptZoneData(long now)
    {
        if (!TryAccept(now, ClientHandshakeState.AwaitingZoneReady, "zone data", out HandshakeStep step))
        {
            return step;
        }

        State = ClientHandshakeState.Active;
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
    /// <see cref="ClientHandshakeState.Active"/> and an already closed session: a
    /// peer rejection is always session-fatal in protocol v1. It never returns
    /// <see cref="HandshakeAction.Reject"/>, because a receiver must never answer
    /// a peer <c>ProtocolError</c> with another one.
    /// </para>
    /// <para>
    /// The reason is preserved through <see cref="ProtocolRejection.FromMessage"/>,
    /// but the first recorded reason always wins: a local violation or timeout
    /// that closed the session first is not reclassified as a peer reply. An
    /// unknown wire code becomes <see cref="ProtocolErrorCode.Internal"/> with the
    /// raw code kept in <see cref="ProtocolRejection.Detail"/>.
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
        _closeReason = CloseReason.Peer;

        if (State != ClientHandshakeState.Closed)
        {
            State = ClientHandshakeState.Closed;
            Deadline = long.MaxValue;
        }

        return new HandshakeStep(HandshakeAction.Terminated, _error);
    }

    /// <summary>Checks that a command may be sent right now.</summary>
    /// <returns>
    /// <see cref="HandshakeStep.Continue"/> when the session is active.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The handshake has not finished. This is a local caller defect, not a peer
    /// violation, so it never fabricates a peer-facing rejection nor closes the
    /// session.
    /// </exception>
    public HandshakeStep RequestCommand()
    {
        if (State == ClientHandshakeState.Active)
        {
            return HandshakeStep.Continue;
        }

        throw new InvalidOperationException(
            "A client command cannot be sent while the handshake is in state " + State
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
        if (State == ClientHandshakeState.Closed)
        {
            return AlreadyClosed();
        }

        if (!IsExpired(now))
        {
            return HandshakeStep.Continue;
        }

        return Fail(
            ProtocolErrorCode.Timeout,
            "The client handshake deadline expired while in state " + State + ".");
    }

    /// <summary>Closes the session exactly once.</summary>
    /// <returns>
    /// <see cref="HandshakeAction.None"/> always; a second call changes nothing
    /// and preserves any error that closed the session first.
    /// </returns>
    public HandshakeStep Close()
    {
        if (State != ClientHandshakeState.Closed)
        {
            State = ClientHandshakeState.Closed;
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

    private bool TryAccept(long now, ClientHandshakeState expected, string operation, out HandshakeStep step)
    {
        if (State == ClientHandshakeState.Closed)
        {
            step = AlreadyClosed();
            return false;
        }

        if (State != expected)
        {
            step = Fail(
                ProtocolErrorCode.InvalidState,
                operation + " is not valid while the client handshake is in state " + State
                    + "; expected " + expected + ".");
            return false;
        }

        if (IsExpired(now))
        {
            step = Fail(
                ProtocolErrorCode.Timeout,
                "The client handshake deadline expired while waiting for " + operation + ".");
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
        State = ClientHandshakeState.Closed;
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
