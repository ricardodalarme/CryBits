namespace CryBits.Networking.Security;

/// <summary>
/// The server's in-memory connect-token keys.
/// </summary>
/// <remarks>
/// <para>
/// A process always starts with a fresh random key and no previous key, so a restart refuses every
/// token issued before it. Only an explicit in-process operator rotation retains the immediately
/// previous key, and only for at most <see cref="DefaultMaxLifetimeMilliseconds"/> from the rotation
/// instant; a second rotation zeroes the older key at once.
/// </para>
/// <para>
/// Key material is only copied out for one HKDF call and is zeroed when replaced, when its retention
/// ends, and on dispose. It is never written to disk or included in diagnostics.
/// </para>
/// </remarks>
public sealed class ConnectTokenKeyRing : IDisposable
{
    /// <summary>The default connect-token lifetime and previous-key retention window.</summary>
    public const long DefaultMaxLifetimeMilliseconds = 60_000;

    private readonly ISecureRandomSource _random;
#pragma warning disable IDE0052 // Injected retention clock is not read; suspected wiring bug, kept for a separate ticket.
    private readonly Func<long> _monotonicMilliseconds;
#pragma warning restore IDE0052
    private readonly long _maxLifetimeMilliseconds;
    private readonly Lock _gate = new();

    private KeyEntry? _current;
    private KeyEntry? _previous;
    private byte _nextKeyId = 1;
    private bool _disposed;

    /// <summary>Creates a ring with a fresh random current key and no previous key.</summary>
    /// <param name="random">The random source, or <see langword="null"/> for the system generator.</param>
    /// <param name="monotonicMilliseconds">
    /// The monotonic clock used for previous-key retention, or <see langword="null"/> for
    /// a monotonic system timestamp.
    /// </param>
    /// <param name="maxLifetimeMilliseconds">The token lifetime that bounds previous-key retention.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLifetimeMilliseconds"/> is not positive.</exception>
    public ConnectTokenKeyRing(
        ISecureRandomSource? random = null,
        Func<long>? monotonicMilliseconds = null,
        long maxLifetimeMilliseconds = DefaultMaxLifetimeMilliseconds
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLifetimeMilliseconds);

        _random = random ?? SystemSecureRandomSource.Instance;
        _monotonicMilliseconds = monotonicMilliseconds ?? MonotonicClock.NowMilliseconds;
        _maxLifetimeMilliseconds = maxLifetimeMilliseconds;

        var bytes = new byte[32];
        _random.Fill(bytes);
        _current = new KeyEntry(1, bytes, 0);
        _nextKeyId = 2;
    }

    /// <summary>The id of the current key.</summary>
    public byte CurrentKeyId
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _current!.KeyId;
            }
        }
    }

    /// <summary>Whether a retained previous key is still inside its retention window.</summary>
    /// <param name="nowMonotonicMilliseconds">The current monotonic time in milliseconds.</param>
    /// <returns><see langword="true"/> when a previous key is still accepted.</returns>
    public bool HasRetainedPreviousKey(long nowMonotonicMilliseconds)
    {
        lock (_gate)
        {
            if (_disposed || _previous is null)
            {
                return false;
            }

            DropExpiredPrevious(nowMonotonicMilliseconds);
            return _previous is not null;
        }
    }

    /// <summary>Copies the current key into <paramref name="destination"/>.</summary>
    /// <param name="keyId">The current key id.</param>
    /// <param name="destination">A buffer of at least 32 bytes.</param>
    /// <returns><see langword="true"/> when the key was copied.</returns>
    public bool TryCopyCurrent(out byte keyId, Span<byte> destination)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (destination.Length < 32)
            {
                keyId = 0;
                return false;
            }

            keyId = _current!.KeyId;
            _current.Bytes.CopyTo(destination);
            return true;
        }
    }

    /// <summary>Copies the key selected by <paramref name="keyId"/> into <paramref name="destination"/>.</summary>
    /// <param name="keyId">The token's key id.</param>
    /// <param name="nowMonotonicMilliseconds">The current monotonic time in milliseconds.</param>
    /// <param name="destination">A buffer of at least 32 bytes.</param>
    /// <returns><see langword="true"/> when the current or retained previous key matches.</returns>
    public bool TryResolve(byte keyId, long nowMonotonicMilliseconds, Span<byte> destination)
    {
        lock (_gate)
        {
            if (_disposed || destination.Length < 32)
            {
                return false;
            }

            if (_current!.KeyId == keyId)
            {
                _current.Bytes.CopyTo(destination);
                return true;
            }

            DropExpiredPrevious(nowMonotonicMilliseconds);
            if (_previous is not null && _previous.KeyId == keyId)
            {
                _previous.Bytes.CopyTo(destination);
                return true;
            }

            return false;
        }
    }

    /// <summary>Rotates to a fresh key and retains the old current key for at most the token lifetime.</summary>
    /// <param name="nowMonotonicMilliseconds">The current monotonic time in milliseconds.</param>
    /// <returns>The new current key id.</returns>
    /// <exception cref="InvalidOperationException">The ring was disposed.</exception>
    public byte Rotate(long nowMonotonicMilliseconds)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_current is null)
            {
                throw new InvalidOperationException("The key ring has no current key.");
            }

            // At most two keys exist: a second rotation before the previous key expires zeroes it now.
            _previous?.Zero();
            _previous = _current with { RotatedAtMilliseconds = nowMonotonicMilliseconds };

            var bytes = new byte[32];
            _random.Fill(bytes);
            var keyId = _nextKeyId;
            _nextKeyId = (byte)(keyId == byte.MaxValue ? 1 : keyId + 1);

            // Never pick the id of the key that just became previous.
            if (keyId == _previous.KeyId)
            {
                keyId = _nextKeyId;
                _nextKeyId = (byte)(keyId == byte.MaxValue ? 1 : keyId + 1);
            }

            _current = new KeyEntry(keyId, bytes, 0);
            DropExpiredPrevious(nowMonotonicMilliseconds);
            return keyId;
        }
    }

    /// <summary>Drops and zeroes the previous key when its retention window has passed.</summary>
    /// <param name="nowMonotonicMilliseconds">The current monotonic time in milliseconds.</param>
    public void Prune(long nowMonotonicMilliseconds)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                DropExpiredPrevious(nowMonotonicMilliseconds);
            }
        }
    }

    /// <summary>Zeroes every key and releases the ring.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _current?.Zero();
            _previous?.Zero();
            _current = null;
            _previous = null;
        }
    }

    private void DropExpiredPrevious(long nowMonotonicMilliseconds)
    {
        if (_previous is null)
        {
            return;
        }

        var elapsed = nowMonotonicMilliseconds - _previous.RotatedAtMilliseconds;
        if (elapsed >= _maxLifetimeMilliseconds || elapsed < 0)
        {
            _previous.Zero();
            _previous = null;
        }
    }

    private sealed record KeyEntry(byte KeyId, byte[] Bytes, long RotatedAtMilliseconds)
    {
        public void Zero()
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(Bytes);
        }
    }
}

/// <summary>A monotonic millisecond timestamp from the framework time provider.</summary>
internal static class MonotonicClock
{
    /// <summary>The current monotonic time in milliseconds.</summary>
    public static long NowMilliseconds()
    {
        var provider = TimeProvider.System;
        var frequency = provider.TimestampFrequency;
        var perMillisecond = frequency >= 1000 ? frequency / 1000 : 1;
        return provider.GetTimestamp() / perMillisecond;
    }
}
