using CryBits.Core.Hashing;

namespace CryBits.Networking.Security;

/// <summary>
/// The server's shared connect-token authority: key ring, issuer, validator and single-use history.
/// </summary>
/// <remarks>
/// The login endpoint and game listener of one server process share one authority. A restart constructs
/// a fresh ring (and so refuses every pre-restart token) while the history enforces expiry, the restart
/// floor, single use and pending ownership. The authority performs no wall-clock reads itself; callers
/// pass the injected time provider value and the monotonic server clock value.
/// </remarks>
public sealed class ConnectTokenAuthority : IDisposable
{
    private readonly Lock _gate = new();
    private readonly ConnectTokenKeyRing _keys;
    private readonly ConnectTokenIssuer _issuer;
    private readonly ConnectTokenHistory _history;
    private readonly long _serverStartUtcMs;
    private bool _disposed;

    /// <summary>Creates the authority for one server process.</summary>
    /// <param name="serverStartUtcMs">The server start wall-clock value in Unix milliseconds.</param>
    /// <param name="lifetimeMilliseconds">The configured token lifetime.</param>
    /// <param name="historyCapacity">The token history capacity.</param>
    /// <param name="maxPendingPerAccount">The maximum pending tokens per account.</param>
    /// <param name="random">The random source, or <see langword="null"/> for the system generator.</param>
    /// <param name="monotonicMilliseconds">The monotonic clock, or <see langword="null"/> for the system clock.</param>
    public ConnectTokenAuthority(
        long serverStartUtcMs,
        long lifetimeMilliseconds = ConnectTokenKeyRing.DefaultMaxLifetimeMilliseconds,
        int historyCapacity = ConnectTokenHistory.DefaultCapacity,
        int maxPendingPerAccount = ConnectTokenHistory.DefaultMaxPendingPerAccount,
        ISecureRandomSource? random = null,
        Func<long>? monotonicMilliseconds = null)
    {
        _serverStartUtcMs = serverStartUtcMs;
        _keys = new ConnectTokenKeyRing(random, monotonicMilliseconds, lifetimeMilliseconds);
        _issuer = new ConnectTokenIssuer(_keys, random, lifetimeMilliseconds);
        _history = new ConnectTokenHistory(
            historyCapacity,
            maxPendingPerAccount,
            lifetimeMilliseconds,
            serverStartUtcMs);
    }

    /// <summary>The server start wall-clock value in Unix milliseconds.</summary>
    public long ServerStartUtcMs => _serverStartUtcMs;

    /// <summary>The configured token lifetime in milliseconds.</summary>
    public long LifetimeMilliseconds => _issuer.LifetimeMilliseconds;

    /// <summary>The underlying key ring, for operator rotation and tests.</summary>
    public ConnectTokenKeyRing Keys => _keys;

    /// <summary>The single-use history, for tests and diagnostics.</summary>
    public ConnectTokenHistory History => _history;

    /// <summary>Issues a single-use token for an account and its canonical bound address.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="credentialVersion">The post-authentication account version.</param>
    /// <param name="boundClientAddress">The canonical login client address.</param>
    /// <param name="nowUtcMs">The current wall clock in Unix milliseconds.</param>
    /// <returns>The issued token and its root keys.</returns>
    public IssuedConnectToken Issue(
        Guid accountId,
        long credentialVersion,
        CanonicalClientAddress boundClientAddress,
        long nowUtcMs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            return _issuer.Issue(accountId, credentialVersion, boundClientAddress, nowUtcMs);
        }
    }

    /// <summary>Rotates the token key in process and retains the previous key for the lifetime window.</summary>
    /// <param name="monotonicMs">The current monotonic time in milliseconds.</param>
    /// <returns>The new current key id.</returns>
    public byte Rotate(long monotonicMs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            return _keys.Rotate(monotonicMs);
        }
    }

    /// <summary>Decrypts a token with the current or retained previous key.</summary>
    /// <param name="token">The complete token bytes.</param>
    /// <param name="monotonicMs">The current monotonic time in milliseconds.</param>
    /// <param name="contents">The decrypted contents on success.</param>
    /// <param name="header">The parsed clear header.</param>
    /// <returns><see langword="true"/> when the header and AEAD tag verify.</returns>
    public bool TryOpen(
        ReadOnlySpan<byte> token,
        long monotonicMs,
        out ConnectTokenContents? contents,
        out ConnectTokenHeader header)
    {
        contents = null;
        header = default;
        if (_disposed || !ConnectTokenCodec.TryParseHeader(token, out header))
        {
            return false;
        }

        Span<byte> key = stackalloc byte[32];
        try
        {
            if (!_keys.TryResolve(header.KeyId, monotonicMs, key))
            {
                return false;
            }

            return ConnectTokenCodec.TryOpen(token, key, out contents);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Disposes the key ring and zeroes its keys.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _keys.Dispose();
    }
}
