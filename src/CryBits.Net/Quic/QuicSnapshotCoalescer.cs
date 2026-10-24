namespace CryBits.Net.Quic;

/// <summary>
/// The single-slot buffer a QUIC session uses for outbound snapshots instead of a message queue.
/// </summary>
/// <remarks>
/// <para>
/// A snapshot is state, not an event: only the newest one matters. The buffer therefore holds at most
/// one pending payload. Storing a newer payload replaces the pending one and increments
/// <see cref="ReplacedCount"/>, so a slow peer costs latency rather than an ever-growing backlog.
/// </para>
/// <para>
/// The payload is copied on store, matching the transport contract: the caller may reuse its buffer as
/// soon as <see cref="Abstractions.ISessionChannel.SendAsync"/> returns.
/// </para>
/// <para>
/// At most one payload is held here and at most one is already being written to the stream; a newer
/// snapshot replaces the pending payload but cannot recall the one in flight. That is the intended
/// policy: the peer still receives a monotonically newer sequence of snapshots.
/// </para>
/// </remarks>
public sealed class QuicSnapshotCoalescer
{
    private readonly Lock _gate = new();
    private byte[]? _pending;
    private long _replaced;

    /// <summary>How many pending snapshot payloads a newer snapshot has replaced.</summary>
    public long ReplacedCount => Volatile.Read(ref _replaced);

    /// <summary>Whether a snapshot payload is waiting to be written.</summary>
    public bool HasPending
    {
        get
        {
            lock (_gate)
            {
                return _pending is not null;
            }
        }
    }

    /// <summary>Stores a copy of <paramref name="payload"/>, replacing any pending payload.</summary>
    /// <param name="payload">The newest snapshot payload.</param>
    /// <returns><see langword="true"/> when an older pending payload was replaced.</returns>
    public bool TryStore(ReadOnlyMemory<byte> payload)
    {
        var copy = payload.ToArray();

        lock (_gate)
        {
            var replaced = _pending is not null;
            _pending = copy;

            if (replaced)
            {
                _replaced++;
            }

            return replaced;
        }
    }

    /// <summary>Takes the pending payload, if any.</summary>
    /// <param name="payload">The pending payload when one exists.</param>
    /// <returns><see langword="true"/> when a payload was taken.</returns>
    public bool TryTake(out byte[] payload)
    {
        lock (_gate)
        {
            payload = _pending!;

            if (payload is null)
            {
                return false;
            }

            _pending = null;
            return true;
        }
    }

    /// <summary>Discards the pending payload without counting it as replaced.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _pending = null;
        }
    }
}
