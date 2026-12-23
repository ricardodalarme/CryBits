using System.Security.Cryptography;

namespace CryBits.Networking.Security;

/// <summary>A freshly issued connect token and its direction root keys.</summary>
/// <remarks>
/// The token bytes travel inside TLS only. The root keys also travel inside TLS with <c>LoginResult</c>
/// and are zeroed when this object is disposed; diagnostics name the type only.
/// </remarks>
public sealed class IssuedConnectToken : IDisposable
{
    private readonly byte[] _clientToServerRootKey;
    private readonly byte[] _serverToClientRootKey;
    private bool _disposed;

    internal IssuedConnectToken(
        byte[] token,
        ulong expiresAtUtcMs,
        Guid tokenId,
        byte[] clientToServerRootKey,
        byte[] serverToClientRootKey)
    {
        Token = token;
        ExpiresAtUtcMs = expiresAtUtcMs;
        TokenId = tokenId;
        _clientToServerRootKey = clientToServerRootKey;
        _serverToClientRootKey = serverToClientRootKey;
    }

    /// <summary>The exact token bytes to hand to the client over TLS.</summary>
    public ReadOnlyMemory<byte> Token { get; }

    /// <summary>The expiry written into the token, in Unix milliseconds.</summary>
    public ulong ExpiresAtUtcMs { get; }

    /// <summary>The single-use token identifier.</summary>
    public Guid TokenId { get; }

    /// <summary>The client-to-server root key (32 bytes).</summary>
    public ReadOnlyMemory<byte> ClientToServerRootKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _clientToServerRootKey;
        }
    }

    /// <summary>The server-to-client root key (32 bytes).</summary>
    public ReadOnlyMemory<byte> ServerToClientRootKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _serverToClientRootKey;
        }
    }

    /// <summary>Zeroes the root keys.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CryptographicOperations.ZeroMemory(_clientToServerRootKey);
        CryptographicOperations.ZeroMemory(_serverToClientRootKey);
    }

    /// <summary>Names the type only so no token material reaches a log.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(IssuedConnectToken);
}

/// <summary>Issues single-use, address-bound connect tokens for one server process.</summary>
public sealed class ConnectTokenIssuer
{
    /// <summary>The smallest supported configured token lifetime.</summary>
    public const int MinLifetimeSeconds = 5;

    /// <summary>The largest supported configured token lifetime.</summary>
    public const int MaxLifetimeSeconds = 300;

    private readonly ConnectTokenKeyRing _keys;
    private readonly ISecureRandomSource _random;
    private readonly long _lifetimeMilliseconds;

    /// <summary>Creates an issuer.</summary>
    /// <param name="keys">The process token key ring.</param>
    /// <param name="random">The random source, or <see langword="null"/> for the system generator.</param>
    /// <param name="lifetimeMilliseconds">The configured token lifetime, in milliseconds.</param>
    /// <exception cref="ArgumentNullException"><paramref name="keys"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lifetimeMilliseconds"/> is out of range.</exception>
    public ConnectTokenIssuer(
        ConnectTokenKeyRing keys,
        ISecureRandomSource? random = null,
        long lifetimeMilliseconds = ConnectTokenKeyRing.DefaultMaxLifetimeMilliseconds)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _random = random ?? SystemSecureRandomSource.Instance;
        if (lifetimeMilliseconds < MinLifetimeSeconds * 1000L
            || lifetimeMilliseconds > MaxLifetimeSeconds * 1000L)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lifetimeMilliseconds),
                lifetimeMilliseconds,
                $"The connect-token lifetime must be between {MinLifetimeSeconds} and {MaxLifetimeSeconds} seconds.");
        }

        _lifetimeMilliseconds = lifetimeMilliseconds;
    }

    /// <summary>The configured token lifetime in milliseconds.</summary>
    public long LifetimeMilliseconds => _lifetimeMilliseconds;

    /// <summary>Issues a token for an authenticated account and canonical bound client address.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="credentialVersion">The account version after rehash and status check.</param>
    /// <param name="boundClientAddress">The canonical client address observed by the login listener.</param>
    /// <param name="issuedAtUtcMs">The wall-clock issue time in Unix milliseconds.</param>
    /// <returns>The issued token and its root keys.</returns>
    /// <exception cref="ArgumentException"><paramref name="accountId"/> is empty.</exception>
    public IssuedConnectToken Issue(
        Guid accountId,
        long credentialVersion,
        CanonicalClientAddress boundClientAddress,
        long issuedAtUtcMs)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("A connect token names an account.", nameof(accountId));
        }

        ulong expiresAt = unchecked((ulong)issuedAtUtcMs + (ulong)_lifetimeMilliseconds);
        var nonce = new byte[ConnectTokenCodec.NonceSize];
        _random.Fill(nonce);
        var tokenIdBytes = new byte[16];
        _random.Fill(tokenIdBytes);
        var tokenId = new Guid(tokenIdBytes);
        var clientToServerRootKey = new byte[32];
        var serverToClientRootKey = new byte[32];
        _random.Fill(clientToServerRootKey);
        _random.Fill(serverToClientRootKey);

        Span<byte> keyBytes = stackalloc byte[32];
        if (!_keys.TryCopyCurrent(out byte keyId, keyBytes))
        {
            throw new InvalidOperationException("The token key ring has no current key.");
        }

        byte[] token;
        try
        {
            token = ConnectTokenCodec.Encode(
                keyBytes,
                keyId,
                expiresAt,
                nonce,
                tokenIdBytes,
                accountId,
                credentialVersion,
                boundClientAddress,
                clientToServerRootKey,
                serverToClientRootKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }

        return new IssuedConnectToken(
            token,
            expiresAt,
            tokenId,
            clientToServerRootKey,
            serverToClientRootKey);
    }

    /// <summary>Random salts and nonces for tests and transport handshakes.</summary>
    /// <param name="destination">The buffer to fill from the issuer's random source.</param>
    public void FillRandom(Span<byte> destination) => _random.Fill(destination);
}
