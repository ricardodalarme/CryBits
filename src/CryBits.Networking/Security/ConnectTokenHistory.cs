using System.Security.Cryptography;

namespace CryBits.Networking.Security;

/// <summary>The admission decision for a token request.</summary>
public enum TokenRequestAdmission
{
    /// <summary>The first valid request created a pending owner and a challenge must be sent.</summary>
    NewPending = 0,

    /// <summary>The pending owner retransmitted the request; the exact cached challenge must be resent.</summary>
    Retransmit = 1,

    /// <summary>The token was consumed, expired or otherwise refused; no reply is sent.</summary>
    Refused = 2,

    /// <summary>Another source won the pending slot; the request is ignored without a reply.</summary>
    Ignored = 3,
}

/// <summary>The outcome of consuming a token response.</summary>
public enum TokenConsumeResult
{
    /// <summary>The pending token was atomically consumed by this response.</summary>
    Consumed = 0,

    /// <summary>The token was already consumed; a byte-identical duplicate response is ignored.</summary>
    AlreadyConsumed = 1,

    /// <summary>The token is unknown, expired, or the responder is not the pending owner.</summary>
    Refused = 2,
}

/// <summary>
/// Single-use connect-token state with a single pending owner per token.
/// </summary>
/// <remarks>
/// <para>
/// History entries move atomically under one lock between <see cref="TokenState.Pending"/>,
/// <see cref="TokenState.Consumed"/> and expiry. A first valid request from a canonical bound address
/// establishes the one pending owner bound to the UDP source endpoint and 8-byte client salt; retransmits
/// from that owner receive the exact cached challenge bytes and never encrypt new plaintext. Another
/// source is ignored and cannot displace the owner.
/// </para>
/// <para>
/// Expiry checks against a wall-clock high-water value, so a clock rollback can only refuse tokens, never
/// extend one. Entries are removed by monotonic deadline once expired. The history never evicts an
/// unexpired entry: when full it refuses new tokens. A token whose expiry predates the server start
/// window (the restart floor) is refused regardless of keys.
/// </para>
/// </remarks>
public sealed class ConnectTokenHistory
{
    /// <summary>The default maximum number of unexpired history entries.</summary>
    public const int DefaultCapacity = 4096;

    /// <summary>The default maximum pending tokens per account.</summary>
    public const int DefaultMaxPendingPerAccount = 8;

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Entry> _entries = [];
    private readonly int _capacity;
    private readonly int _maxPendingPerAccount;
    private readonly long _lifetimeMilliseconds;
    private readonly long _serverStartUtcMs;
    private long _highWaterUtcMs;

    /// <summary>Creates an empty history.</summary>
    /// <param name="capacity">The maximum number of unexpired entries.</param>
    /// <param name="maxPendingPerAccount">The maximum pending tokens one account may hold.</param>
    /// <param name="lifetimeMilliseconds">The configured token lifetime.</param>
    /// <param name="serverStartUtcMs">The server start wall-clock time in Unix milliseconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">A limit is not positive.</exception>
    public ConnectTokenHistory(
        int capacity = DefaultCapacity,
        int maxPendingPerAccount = DefaultMaxPendingPerAccount,
        long lifetimeMilliseconds = ConnectTokenKeyRing.DefaultMaxLifetimeMilliseconds,
        long serverStartUtcMs = 0
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPendingPerAccount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lifetimeMilliseconds);

        _capacity = capacity;
        _maxPendingPerAccount = maxPendingPerAccount;
        _lifetimeMilliseconds = lifetimeMilliseconds;
        _serverStartUtcMs = serverStartUtcMs;
        _highWaterUtcMs = serverStartUtcMs;
    }

    /// <summary>The number of retained unexpired entries.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>The highest wall-clock value observed since start.</summary>
    public long HighWaterUtcMs
    {
        get
        {
            lock (_gate)
            {
                return _highWaterUtcMs;
            }
        }
    }

    /// <summary>Advances the wall-clock high-water mark used for expiry decisions.</summary>
    /// <param name="nowUtcMs">The current wall clock in Unix milliseconds.</param>
    /// <returns>The effective time: the higher of the current value and the high-water mark.</returns>
    public long AdvanceClock(long nowUtcMs)
    {
        lock (_gate)
        {
            if (nowUtcMs > _highWaterUtcMs)
            {
                _highWaterUtcMs = nowUtcMs;
            }

            return _highWaterUtcMs;
        }
    }

    /// <summary>
    /// Checks a decoded token against expiry, the restart floor and the pending-owner rules, creating the
    /// pending entry with a caller-built challenge on the first valid request.
    /// </summary>
    /// <param name="tokenId">The token's single-use identifier.</param>
    /// <param name="accountId">The token's account.</param>
    /// <param name="expiresAtUtcMs">The token's encoded expiry.</param>
    /// <param name="endpointKey">The canonical source endpoint of the request.</param>
    /// <param name="clientSalt">The 8-byte request salt.</param>
    /// <param name="nowUtcMs">The current wall clock in Unix milliseconds.</param>
    /// <param name="monotonicMs">The current monotonic time in milliseconds.</param>
    /// <param name="createChallenge">Builds the exact challenge bytes for a new pending entry.</param>
    /// <param name="challenge">The challenge bytes to send, cached or freshly built.</param>
    /// <returns>The admission decision.</returns>
    public TokenRequestAdmission BeginOrRetransmit(
        Guid tokenId,
        Guid accountId,
        ulong expiresAtUtcMs,
        string endpointKey,
        ReadOnlySpan<byte> clientSalt,
        long nowUtcMs,
        long monotonicMs,
        Func<byte[]> createChallenge,
        out byte[] challenge
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(endpointKey);
        ArgumentNullException.ThrowIfNull(createChallenge);
        if (clientSalt.Length != 8)
        {
            throw new ArgumentOutOfRangeException(nameof(clientSalt), clientSalt.Length, "A client salt is 8 bytes.");
        }

        challenge = [];
        lock (_gate)
        {
            var effectiveNow = AdvanceAndGet(nowUtcMs);
            PruneExpiredLocked(effectiveNow, monotonicMs);

            if (!IsExpiryPlausible(expiresAtUtcMs, effectiveNow))
            {
                return TokenRequestAdmission.Refused;
            }

            if (expiresAtUtcMs <= unchecked((ulong)effectiveNow))
            {
                if (_entries.TryGetValue(tokenId, out var expired))
                {
                    Clear(expired);
                    _entries.Remove(tokenId);
                }

                return TokenRequestAdmission.Refused;
            }

            if (_entries.TryGetValue(tokenId, out var existing))
            {
                if (existing.State == TokenState.Consumed)
                {
                    return TokenRequestAdmission.Refused;
                }

                if (existing.IsPending)
                {
                    if (
                        existing.OwnerEndpoint == endpointKey
                        && existing.OwnerSalt.AsSpan().SequenceEqual(clientSalt)
                        && existing.CachedChallenge is { } cachedChallenge
                    )
                    {
                        challenge = cachedChallenge;
                        return TokenRequestAdmission.Retransmit;
                    }

                    return TokenRequestAdmission.Ignored;
                }
            }

            if (CountPending(accountId) >= _maxPendingPerAccount)
            {
                return TokenRequestAdmission.Refused;
            }

            if (_entries.Count >= _capacity)
            {
                return TokenRequestAdmission.Refused;
            }

            var built = createChallenge();
            var entry = new Entry
            {
                TokenId = tokenId,
                AccountId = accountId,
                ExpiresAtUtcMs = expiresAtUtcMs,
                State = TokenState.Pending,
                OwnerEndpoint = endpointKey,
                OwnerSalt = clientSalt.ToArray(),
                CachedChallenge = built,
                MonotonicDeadlineMs = monotonicMs + _lifetimeMilliseconds,
            };
            _entries[tokenId] = entry;
            challenge = built;
            return TokenRequestAdmission.NewPending;
        }
    }

    /// <summary>Atomically consumes the single pending entry for a token response.</summary>
    /// <param name="tokenId">The token the response names.</param>
    /// <param name="endpointKey">The responding source endpoint.</param>
    /// <param name="clientSalt">The 8-byte request salt.</param>
    /// <param name="nowUtcMs">The current wall clock in Unix milliseconds.</param>
    /// <param name="monotonicMs">The current monotonic time in milliseconds.</param>
    /// <returns>Whether this response is the single consumer.</returns>
    public TokenConsumeResult TryConsume(
        Guid tokenId,
        string endpointKey,
        ReadOnlySpan<byte> clientSalt,
        long nowUtcMs,
        long monotonicMs
    )
    {
        lock (_gate)
        {
            var effectiveNow = AdvanceAndGet(nowUtcMs);
            PruneExpiredLocked(effectiveNow, monotonicMs);

            if (!_entries.TryGetValue(tokenId, out var entry))
            {
                return TokenConsumeResult.Refused;
            }

            if (entry.State == TokenState.Consumed)
            {
                return TokenConsumeResult.AlreadyConsumed;
            }

            if (
                entry.State == TokenState.Expired
                || entry.MonotonicDeadlineMs <= monotonicMs
                || entry.ExpiresAtUtcMs <= unchecked((ulong)effectiveNow)
            )
            {
                Clear(entry);
                _entries.Remove(tokenId);
                return TokenConsumeResult.Refused;
            }

            if (entry.OwnerEndpoint != endpointKey || !entry.OwnerSalt.AsSpan().SequenceEqual(clientSalt))
            {
                return TokenConsumeResult.Refused;
            }

            entry.State = TokenState.Consumed;
            entry.CachedChallenge = null;
            CryptographicOperations.ZeroMemory(entry.OwnerSalt);
            entry.OwnerSalt = [];
            return TokenConsumeResult.Consumed;
        }
    }

    /// <summary>Records the exact accepted response bytes for duplicate recognition.</summary>
    /// <param name="tokenId">The consumed token.</param>
    /// <param name="responseBytes">The exact accepted response bytes.</param>
    public void RememberAcceptedResponse(Guid tokenId, ReadOnlySpan<byte> responseBytes)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(tokenId, out var entry) && entry.State == TokenState.Consumed)
            {
                entry.AcceptedResponse = responseBytes.ToArray();
            }
        }
    }

    /// <summary>Returns whether bytes equal the exact accepted response for a consumed token.</summary>
    /// <param name="tokenId">The token named by the response.</param>
    /// <param name="responseBytes">The response bytes to compare.</param>
    /// <returns><see langword="true"/> for the exact retransmitted response.</returns>
    public bool IsExactAcceptedResponse(Guid tokenId, ReadOnlySpan<byte> responseBytes)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(tokenId, out var entry)
                && entry.State == TokenState.Consumed
                && entry.AcceptedResponse is { } accepted
                && CryptographicOperations.FixedTimeEquals(accepted, responseBytes);
        }
    }

    /// <summary>Removes entries whose wall or monotonic lifetime ended.</summary>
    /// <param name="nowUtcMs">The current wall clock in Unix milliseconds.</param>
    /// <param name="monotonicMs">The current monotonic time in milliseconds.</param>
    public void PruneExpired(long nowUtcMs, long monotonicMs)
    {
        lock (_gate)
        {
            var effectiveNow = AdvanceAndGet(nowUtcMs);
            PruneExpiredLocked(effectiveNow, monotonicMs);
        }
    }

    private bool IsExpiryPlausible(ulong expiresAtUtcMs, long effectiveNow)
    {
        if (expiresAtUtcMs > long.MaxValue)
        {
            return false;
        }

        var expiry = (long)expiresAtUtcMs;
        if (expiry - _lifetimeMilliseconds <= _serverStartUtcMs)
        {
            return false;
        }

        return expiry <= effectiveNow + _lifetimeMilliseconds;
    }

    private void PruneExpiredLocked(long effectiveNowUtcMs, long monotonicMs)
    {
        List<Guid>? remove = null;
        foreach (var pair in _entries)
        {
            var entry = pair.Value;
            if (entry.MonotonicDeadlineMs <= monotonicMs || entry.ExpiresAtUtcMs <= unchecked((ulong)effectiveNowUtcMs))
            {
                (remove ??= []).Add(pair.Key);
            }
        }

        if (remove is null)
        {
            return;
        }

        foreach (var key in remove)
        {
            if (_entries.Remove(key, out var entry))
            {
                entry.State = TokenState.Expired;
                Clear(entry);
            }
        }
    }

    private int CountPending(Guid accountId)
    {
        var count = 0;
        foreach (var entry in _entries.Values)
        {
            if (entry.AccountId == accountId && entry.State == TokenState.Pending)
            {
                count++;
            }
        }

        return count;
    }

    private long AdvanceAndGet(long nowUtcMs)
    {
        if (nowUtcMs > _highWaterUtcMs)
        {
            _highWaterUtcMs = nowUtcMs;
        }

        return _highWaterUtcMs;
    }

    private static void Clear(Entry entry)
    {
        if (entry.CachedChallenge is { } cached)
        {
            CryptographicOperations.ZeroMemory(cached);
            entry.CachedChallenge = null;
        }

        if (entry.OwnerSalt.Length > 0)
        {
            CryptographicOperations.ZeroMemory(entry.OwnerSalt);
            entry.OwnerSalt = [];
        }

        entry.AcceptedResponse = null;
    }

    private enum TokenState : byte
    {
        Pending = 0,
        Consumed = 1,
        Expired = 2,
    }

    private sealed class Entry
    {
        public Guid TokenId { get; init; }

        public Guid AccountId { get; init; }

        public ulong ExpiresAtUtcMs { get; init; }

        public TokenState State { get; set; }

        public string OwnerEndpoint { get; set; } = string.Empty;

        public byte[] OwnerSalt { get; set; } = [];

        public byte[]? CachedChallenge { get; set; }

        public long MonotonicDeadlineMs { get; init; }

        public byte[]? AcceptedResponse { get; set; }

        public bool IsPending => State == TokenState.Pending;
    }
}
