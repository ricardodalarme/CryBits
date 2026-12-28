using System.Security.Cryptography;
using CryBits.Networking.Abstractions;

namespace CryBits.Networking.Security;

/// <summary>The outcome of a client token-handshake step.</summary>
public enum ClientTokenHandshakeStatus
{
    /// <summary>The challenge verified and a response was produced.</summary>
    ChallengeAccepted = 0,

    /// <summary>An exact duplicate of the accepted challenge arrived; the cached response is resent.</summary>
    DuplicateChallenge = 1,

    /// <summary>The challenge was malformed, replayed, from another token or failed authentication.</summary>
    Rejected = 2,
}

/// <summary>
/// The client half of the connect-token handshake.
/// </summary>
/// <remarks>
/// <para>
/// The client presents the token and a fresh 8-byte salt, verifies the server challenge with the
/// handshake server-to-client key, derives all four keys with HKDF-SHA256, and answers with the
/// handshake client-to-server response at sequence zero. It caches the exact request and response
/// bytes: a retransmitted request or an exact duplicate challenge resends those bytes verbatim and never
/// encrypts new plaintext under a used key and nonce.
/// </para>
/// <para>
/// The root keys are zeroed as soon as the packet keys are derived; the packet keys are zeroed by
/// <see cref="Dispose"/> or when the created channel closes.
/// </para>
/// </remarks>
public sealed class ClientTokenHandshake : IDisposable
{
    private readonly byte[] _token;
    private readonly byte[] _clientSalt = new byte[8];
    private readonly byte[] _serverNonce = new byte[8];
    private readonly byte[] _request;
    private readonly byte[] _handshakeClientToServer = new byte[32];
    private readonly byte[] _handshakeServerToClient = new byte[32];
    private readonly byte[] _packetClientToServer = new byte[32];
    private readonly byte[] _packetServerToClient = new byte[32];

    private byte[]? _rootClientToServer;
    private byte[]? _rootServerToClient;
    private byte[]? _acceptedChallenge;
    private byte[]? _response;
    private bool _disposed;

    /// <summary>Creates the client handshake for one login credential.</summary>
    /// <param name="credential">The token and root keys received over TLS.</param>
    /// <param name="random">The random source, or <see langword="null"/> for the system generator.</param>
    /// <exception cref="ArgumentException">The credential lengths are not the exact protocol sizes.</exception>
    public ClientTokenHandshake(ConnectTokenCredential credential, ISecureRandomSource? random = null)
    {
        if (
            !ConnectTokenCodec.IsExactTokenLength(credential.Token.Length)
            || !ConnectTokenCodec.TryParseHeader(credential.Token.Span, out var header)
        )
        {
            throw new ArgumentException("The connect token is not a valid version 1 token.", nameof(credential));
        }

        if (credential.ClientToServerRootKey.Length != 32 || credential.ServerToClientRootKey.Length != 32)
        {
            throw new ArgumentException("Both root keys must be 32 bytes.", nameof(credential));
        }

        _token = credential.Token.ToArray();
        TokenId = header.TokenId;
        _rootClientToServer = credential.ClientToServerRootKey.ToArray();
        _rootServerToClient = credential.ServerToClientRootKey.ToArray();

        var source = random ?? SystemSecureRandomSource.Instance;
        source.Fill(_clientSalt);

        _request = new byte[_token.Length + 8];
        _token.CopyTo(_request, 0);
        _clientSalt.CopyTo(_request, _token.Length);
    }

    /// <summary>The token identifier the client expects the challenge to name.</summary>
    public Guid TokenId { get; }

    /// <summary>The exact token-request payload, including the 8-byte client salt.</summary>
    public ReadOnlyMemory<byte> Request => _request;

    /// <summary>Whether the packet keys are derived and a response was produced.</summary>
    public bool KeysReady { get; private set; }

    /// <summary>Creates the token-request bytes for the first transmission or a retransmission.</summary>
    /// <returns>The exact cached request bytes.</returns>
    public byte[] CreateRequest() => [.. _request];

    /// <summary>Processes one token challenge and returns the exact response bytes to send.</summary>
    /// <param name="challenge">The complete server challenge record.</param>
    /// <param name="response">The cached response bytes when the status is accepted or duplicate.</param>
    /// <returns>The step outcome.</returns>
    public ClientTokenHandshakeStatus HandleChallenge(ReadOnlySpan<byte> challenge, out byte[]? response)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        response = null;

        if (_acceptedChallenge is not null)
        {
            if (CryptographicOperations.FixedTimeEquals(_acceptedChallenge, challenge))
            {
                response = [.. _response!];
                return ClientTokenHandshakeStatus.DuplicateChallenge;
            }

            return ClientTokenHandshakeStatus.Rejected;
        }

        if (
            !TokenHandshakeRecords.TryReadHeader(
                challenge,
                out var type,
                out var sequence,
                out var tokenId,
                out var serverNonce
            )
            || type != TokenHandshakeRecords.ChallengeType
            || sequence != 0
            || tokenId != TokenId
            || serverNonce.Length != 8
        )
        {
            return ClientTokenHandshakeStatus.Rejected;
        }

        var rootC2s = _rootClientToServer!;
        var rootS2c = _rootServerToClient!;
        try
        {
            TokenKeySchedule.DeriveConnectionKeys(
                rootC2s,
                rootS2c,
                _clientSalt,
                serverNonce,
                _handshakeClientToServer,
                _handshakeServerToClient,
                _packetClientToServer,
                _packetServerToClient
            );
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootC2s);
            CryptographicOperations.ZeroMemory(rootS2c);
            _rootClientToServer = null;
            _rootServerToClient = null;
        }

        if (
            !TokenHandshakeRecords.TryOpen(
                challenge,
                _handshakeServerToClient,
                TokenHandshakeRecords.ChallengeType,
                0,
                TokenId
            )
        )
        {
            CryptographicOperations.ZeroMemory(_handshakeClientToServer);
            CryptographicOperations.ZeroMemory(_handshakeServerToClient);
            CryptographicOperations.ZeroMemory(_packetClientToServer);
            CryptographicOperations.ZeroMemory(_packetServerToClient);
            return ClientTokenHandshakeStatus.Rejected;
        }

        serverNonce.CopyTo(_serverNonce);
        _response = TokenHandshakeRecords.CreateResponse(_handshakeClientToServer, TokenId.ToByteArray(), _serverNonce);
        _acceptedChallenge = challenge.ToArray();
        KeysReady = true;
        response = [.. _response];
        return ClientTokenHandshakeStatus.ChallengeAccepted;
    }

    /// <summary>Wraps an established transport session in the derived encrypted channel.</summary>
    /// <param name="inner">The transport session after the handshake.</param>
    /// <param name="options">Optional channel limits and clock overrides.</param>
    /// <returns>The encrypted session channel.</returns>
    /// <exception cref="InvalidOperationException">The challenge has not been accepted yet.</exception>
    public SecureSessionChannel CreateChannel(ISessionChannel inner, SecureChannelOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!KeysReady)
        {
            throw new InvalidOperationException("The token challenge has not been accepted yet.");
        }

        return new SecureSessionChannel(
            inner,
            _packetClientToServer,
            _packetServerToClient,
            claims: null,
            options: options
        );
    }

    /// <summary>Zeroes every retained key and response buffer.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_rootClientToServer is { } c2s)
        {
            CryptographicOperations.ZeroMemory(c2s);
        }

        if (_rootServerToClient is { } s2c)
        {
            CryptographicOperations.ZeroMemory(s2c);
        }

        CryptographicOperations.ZeroMemory(_handshakeClientToServer);
        CryptographicOperations.ZeroMemory(_handshakeServerToClient);
        CryptographicOperations.ZeroMemory(_packetClientToServer);
        CryptographicOperations.ZeroMemory(_packetServerToClient);
        CryptographicOperations.ZeroMemory(_clientSalt);
        CryptographicOperations.ZeroMemory(_serverNonce);
    }

    /// <summary>Names the type only so no token or key material reaches a log.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(ClientTokenHandshake);
}
