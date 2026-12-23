using System.Security.Cryptography;
using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Security;

/// <summary>The outcome of a server token-handshake step.</summary>
public enum ServerTokenHandshakeStatus
{
    /// <summary>A first valid request created the pending owner and a challenge is ready.</summary>
    ChallengeSent = 0,

    /// <summary>The pending owner retransmitted the request; resend the exact cached challenge.</summary>
    RetransmitChallenge = 1,

    /// <summary>The response verified and consumed the token; a connection is ready.</summary>
    Accepted = 2,

    /// <summary>An exact duplicate of the accepted response arrived and is ignored.</summary>
    DuplicateResponse = 3,

    /// <summary>The packet was dropped without a reply; the pending handshake is unchanged.</summary>
    Ignored = 4,

    /// <summary>A fatal violation after acceptance or a changed record at a used sequence.</summary>
    Rejected = 5,
}

/// <summary>The server-side keys and verified claims of an accepted token handshake.</summary>
/// <remarks>
/// The keys belong to the session channel created from them. <see cref="ToString"/> names the type only.
/// </remarks>
public sealed class ServerTokenConnection : IDisposable
{
    private readonly byte[] _clientPacketKey;
    private readonly byte[] _serverPacketKey;
    private bool _disposed;

    internal ServerTokenConnection(byte[] clientPacketKey, byte[] serverPacketKey, SecureSessionClaims claims)
    {
        _clientPacketKey = clientPacketKey;
        _serverPacketKey = serverPacketKey;
        Claims = claims;
    }

    /// <summary>The verified identity the token admitted.</summary>
    public SecureSessionClaims Claims { get; }

    /// <summary>The derived client-to-server packet key.</summary>
    public ReadOnlyMemory<byte> ClientPacketKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _clientPacketKey;
        }
    }

    /// <summary>The derived server-to-client packet key.</summary>
    public ReadOnlyMemory<byte> ServerPacketKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _serverPacketKey;
        }
    }

    /// <summary>Wraps the established transport session in the derived encrypted channel.</summary>
    /// <param name="inner">The transport session after the handshake.</param>
    /// <param name="options">Optional channel limits and clock overrides.</param>
    /// <returns>The encrypted session channel carrying the verified claims.</returns>
    public SecureSessionChannel CreateChannel(ISessionChannel inner, SecureChannelOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new SecureSessionChannel(
            inner,
            _serverPacketKey,
            _clientPacketKey,
            Claims,
            options);
    }

    /// <summary>Zeroes the packet keys.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CryptographicOperations.ZeroMemory(_clientPacketKey);
        CryptographicOperations.ZeroMemory(_serverPacketKey);
    }

    /// <summary>Names the type only so no key material reaches a log.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(ServerTokenConnection);
}

/// <summary>
/// The server half of the connect-token handshake: one pending owner, cached challenge bytes, strict
/// sequences and atomic single-consumer response acceptance.
/// </summary>
public sealed class ServerTokenHandshake : IDisposable
{
    private readonly ConnectTokenAuthority _authority;
    private readonly ISecureRandomSource _random;
    private readonly byte[] _handshakeClientToServer = new byte[32];
    private readonly byte[] _handshakeServerToClient = new byte[32];
    private readonly byte[] _packetClientToServer = new byte[32];
    private readonly byte[] _packetServerToClient = new byte[32];
    private readonly byte[] _serverNonce = new byte[8];

    private byte[]? _clientSalt;
    private byte[]? _rootClientToServer;
    private byte[]? _rootServerToClient;
    private byte[]? _requestBytes;
    private byte[]? _challengeBytes;
    private byte[]? _acceptedResponse;
    private string? _ownerEndpoint;
    private Guid _tokenId;
    private Guid _accountId;
    private long _credentialVersion;
    private CanonicalClientAddress _boundAddress;
    private bool _pending;
    private bool _accepted;
    private bool _disposed;

    /// <summary>Creates a handshake for one inbound secure session.</summary>
    /// <param name="authority">The server token authority.</param>
    /// <param name="random">The random source, or <see langword="null"/> for the system generator.</param>
    public ServerTokenHandshake(ConnectTokenAuthority authority, ISecureRandomSource? random = null)
    {
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _random = random ?? SystemSecureRandomSource.Instance;
    }

    /// <summary>Whether a pending token owner exists and a response is expected.</summary>
    public bool IsPending => _pending;

    /// <summary>Whether the token was consumed and the handshake accepted.</summary>
    public bool IsAccepted => _accepted;

    /// <summary>The accepted token's verified claims, when accepted.</summary>
    public SecureSessionClaims? Claims { get; private set; }

    /// <summary>Handles a clear token request.</summary>
    /// <param name="request">The token bytes followed by the 8-byte client salt.</param>
    /// <param name="sourceAddress">The canonical source address that sent the request.</param>
    /// <param name="endpointKey">The canonical UDP source endpoint and port.</param>
    /// <param name="nowUtcMs">The current wall clock in Unix milliseconds.</param>
    /// <param name="monotonicMs">The current monotonic time in milliseconds.</param>
    /// <param name="challenge">The exact challenge bytes to send on a new pending or retransmit.</param>
    /// <returns>The step outcome.</returns>
    public ServerTokenHandshakeStatus ReceiveRequest(
        ReadOnlySpan<byte> request,
        CanonicalClientAddress sourceAddress,
        string endpointKey,
        long nowUtcMs,
        long monotonicMs,
        out byte[]? challenge)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        challenge = null;

        if (_accepted)
        {
            // A consumed token admits nothing; a late request is ignored silently.
            return ServerTokenHandshakeStatus.Ignored;
        }

        if (_pending)
        {
            if (_requestBytes is not null
                && CryptographicOperations.FixedTimeEquals(_requestBytes, request)
                && _ownerEndpoint == endpointKey)
            {
                challenge = _challengeBytes!.ToArray();
                return ServerTokenHandshakeStatus.RetransmitChallenge;
            }

            return ServerTokenHandshakeStatus.Ignored;
        }

        if (request.Length is not (ConnectTokenCodec.IpV4TokenSize + 8 or ConnectTokenCodec.IpV6TokenSize + 8))
        {
            return ServerTokenHandshakeStatus.Ignored;
        }

        byte[] clientSalt = request[^8..].ToArray();
        byte[] token = request[..^8].ToArray();

        if (!_authority.TryOpen(token, monotonicMs, out ConnectTokenContents? contents, out ConnectTokenHeader header)
            || contents is null)
        {
            return ServerTokenHandshakeStatus.Ignored;
        }

        try
        {
            if (contents.BoundClientAddress != sourceAddress)
            {
                return ServerTokenHandshakeStatus.Ignored;
            }

            Guid tokenId = header.TokenId;
            byte[] rootC2s = contents.ClientToServerRootKey.ToArray();
            byte[] rootS2c = contents.ServerToClientRootKey.ToArray();
            try
            {
                TokenRequestAdmission admission = _authority.History.BeginOrRetransmit(
                    header.TokenId,
                    contents.AccountId,
                    header.ExpiresAtUtcMs,
                    endpointKey,
                    clientSalt,
                    nowUtcMs,
                    monotonicMs,
                    () =>
                    {
                        _random.Fill(_serverNonce);
                        TokenKeySchedule.DeriveConnectionKeys(
                            rootC2s,
                            rootS2c,
                            clientSalt,
                            _serverNonce,
                            _handshakeClientToServer,
                            _handshakeServerToClient,
                            _packetClientToServer,
                            _packetServerToClient);
                        return TokenHandshakeRecords.CreateChallenge(
                            _handshakeServerToClient,
                            tokenId.ToByteArray(),
                            _serverNonce);
                    },
                    out byte[] historyChallenge);

                switch (admission)
                {
                    case TokenRequestAdmission.NewPending:
                        _tokenId = tokenId;
                        _accountId = contents.AccountId;
                        _credentialVersion = contents.CredentialVersion;
                        _boundAddress = contents.BoundClientAddress;
                        _clientSalt = clientSalt;
                        _rootClientToServer = rootC2s;
                        _rootServerToClient = rootS2c;
                        rootC2s = [];
                        rootS2c = [];
                        _requestBytes = request.ToArray();
                        _challengeBytes = historyChallenge;
                        _ownerEndpoint = endpointKey;
                        _pending = true;
                        challenge = historyChallenge.ToArray();
                        return ServerTokenHandshakeStatus.ChallengeSent;

                    case TokenRequestAdmission.Retransmit:
                        challenge = historyChallenge.ToArray();
                        return ServerTokenHandshakeStatus.RetransmitChallenge;

                    default:
                        return ServerTokenHandshakeStatus.Ignored;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(rootC2s);
                CryptographicOperations.ZeroMemory(rootS2c);
            }
        }
        finally
        {
            contents.Dispose();
        }
    }

    /// <summary>Handles an encrypted token response.</summary>
    /// <param name="response">The complete response record.</param>
    /// <param name="endpointKey">The canonical UDP source endpoint and port.</param>
    /// <param name="nowUtcMs">The current wall clock in Unix milliseconds.</param>
    /// <param name="monotonicMs">The current monotonic time in milliseconds.</param>
    /// <param name="connection">The accepted connection when the status is accepted.</param>
    /// <returns>The step outcome.</returns>
    public ServerTokenHandshakeStatus ReceiveResponse(
        ReadOnlySpan<byte> response,
        string endpointKey,
        long nowUtcMs,
        long monotonicMs,
        out ServerTokenConnection? connection)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        connection = null;

        if (_accepted)
        {
            return _acceptedResponse is not null
                && CryptographicOperations.FixedTimeEquals(_acceptedResponse, response)
                ? ServerTokenHandshakeStatus.DuplicateResponse
                : ServerTokenHandshakeStatus.Rejected;
        }

        if (!_pending
            || !TokenHandshakeRecords.TryReadHeader(
                response,
                out byte type,
                out ulong sequence,
                out Guid tokenId,
                out byte[] serverNonce)
            || type != TokenHandshakeRecords.ResponseType
            || sequence != 0
            || tokenId != _tokenId
            || !serverNonce.AsSpan().SequenceEqual(_serverNonce))
        {
            return ServerTokenHandshakeStatus.Ignored;
        }

        if (!TokenHandshakeRecords.TryOpen(
                response,
                _handshakeClientToServer,
                TokenHandshakeRecords.ResponseType,
                0,
                _tokenId))
        {
            return ServerTokenHandshakeStatus.Ignored;
        }

        TokenConsumeResult consumed = _authority.History.TryConsume(
            _tokenId,
            endpointKey,
            _clientSalt!,
            nowUtcMs,
            monotonicMs);
        if (consumed != TokenConsumeResult.Consumed)
        {
            return consumed == TokenConsumeResult.AlreadyConsumed
                && _authority.History.IsExactAcceptedResponse(_tokenId, response)
                ? ServerTokenHandshakeStatus.DuplicateResponse
                : ServerTokenHandshakeStatus.Ignored;
        }

        _authority.History.RememberAcceptedResponse(_tokenId, response);
        _acceptedResponse = response.ToArray();
        Claims = new SecureSessionClaims(_accountId, _credentialVersion, _tokenId, _boundAddress);
        _accepted = true;
        _pending = false;

        connection = new ServerTokenConnection(
            _packetClientToServer.ToArray(),
            _packetServerToClient.ToArray(),
            Claims.Value);
        ZeroSecrets(keepResponse: true);
        return ServerTokenHandshakeStatus.Accepted;
    }

    /// <summary>Zeroes every retained key and buffer.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ZeroSecrets(keepResponse: false);
    }

    /// <summary>Names the type only so no token or key material reaches a log.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(ServerTokenHandshake);

    private void ZeroSecrets(bool keepResponse)
    {
        CryptographicOperations.ZeroMemory(_handshakeClientToServer);
        CryptographicOperations.ZeroMemory(_handshakeServerToClient);
        CryptographicOperations.ZeroMemory(_packetClientToServer);
        CryptographicOperations.ZeroMemory(_packetServerToClient);
        CryptographicOperations.ZeroMemory(_serverNonce);
        ZeroAndClear(ref _rootClientToServer);
        ZeroAndClear(ref _rootServerToClient);
        ZeroAndClear(ref _clientSalt);
        if (keepResponse)
        {
            if (_challengeBytes is { } challenge)
            {
                CryptographicOperations.ZeroMemory(challenge);
                _challengeBytes = null;
            }

            return;
        }

        ZeroAndClear(ref _challengeBytes);
        ZeroAndClear(ref _acceptedResponse);
    }

    private static void ZeroAndClear(ref byte[]? bytes)
    {
        if (bytes is { } value)
        {
            CryptographicOperations.ZeroMemory(value);
            bytes = null;
        }
    }
}
