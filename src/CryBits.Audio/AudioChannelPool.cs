using CryBits.Core.Ids;

namespace CryBits.Audio;

/// <summary>
/// The outcome of asking <see cref="AudioChannelPool"/> for a channel.
/// </summary>
/// <param name="Channel">The acquired channel, or <c>-1</c> when the request was refused.</param>
/// <param name="EvictedChannel">
/// The channel whose previous sound must be stopped before reuse, or <c>-1</c> when a free channel was
/// used. The pool has already reassigned that channel; the backend must stop the old voice only, never
/// release the channel.
/// </param>
/// <param name="Token">
/// The acquisition token of this assignment, or zero when the request was refused. A guarded release
/// only frees the channel when the token still matches, so a stale release cannot free a reassigned
/// channel.
/// </param>
public readonly record struct AudioChannelAcquisition(int Channel, int EvictedChannel, long Token)
{
    /// <summary>Returns whether a channel was acquired.</summary>
    public bool Success => Channel >= 0;

    /// <summary>Returns whether acquiring the channel evicted another sound.</summary>
    public bool Evicted => EvictedChannel >= 0;
}

/// <summary>
/// A fixed-budget allocator of playback channels.
/// </summary>
/// <remarks>
/// <para>
/// A backend owns one pool sized to its device channel budget and asks it for a channel before every
/// play. The policy is deliberately small and deterministic:
/// </para>
/// <list type="number">
/// <item><description>a request for an asset already at its instance cap is refused;</description></item>
/// <item><description>the lowest free channel is reused;</description></item>
/// <item><description>otherwise the oldest non-looping channel is evicted; looping sounds are never
/// evicted, and when every channel loops the request is refused.</description></item>
/// </list>
/// <para>
/// Allocation order is a monotonic acquisition counter, not a clock, so the pool behaves identically on
/// every machine and in a test. Channels outside <c>0..Capacity-1</c> are ignored rather than throwing,
/// because a backend that lost a device must not crash the game loop.
/// </para>
/// </remarks>
public sealed class AudioChannelPool
{
    private readonly Slot[] _slots;
    private long _sequence;

    /// <summary>Creates a pool with a fixed channel budget.</summary>
    /// <param name="capacity">The number of channels; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public AudioChannelPool(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _slots = new Slot[capacity];
    }

    /// <summary>The number of channels the pool can hand out.</summary>
    public int Capacity => _slots.Length;

    /// <summary>The number of channels currently in use.</summary>
    public int ActiveCount { get; private set; }

    /// <summary>Returns whether one channel currently carries a sound.</summary>
    /// <param name="channel">The channel index.</param>
    /// <returns><see langword="false"/> for an out-of-range or free channel.</returns>
    public bool IsActive(int channel) => InRange(channel) && _slots[channel].Active;

    /// <summary>Gets the asset on one channel, or <see cref="AssetId.Empty"/> when it is free.</summary>
    /// <param name="channel">The channel index.</param>
    /// <returns>The playing asset, or <see cref="AssetId.Empty"/>.</returns>
    public AssetId AssetAt(int channel) => InRange(channel) ? _slots[channel].Asset : AssetId.Empty;

    /// <summary>Returns whether one channel is playing a looping sound.</summary>
    /// <param name="channel">The channel index.</param>
    /// <returns><see langword="false"/> for an out-of-range or free channel.</returns>
    public bool IsLooping(int channel) => InRange(channel) && _slots[channel].Active && _slots[channel].Loop;

    /// <summary>Gets the acquisition token of one channel.</summary>
    /// <param name="channel">The channel index.</param>
    /// <returns>The token of the current assignment, or zero when the channel is free or out of range.</returns>
    public long TokenAt(int channel) => InRange(channel) && _slots[channel].Active ? _slots[channel].Token : 0;

    /// <summary>Acquires a channel for one play request.</summary>
    /// <param name="asset">The asset to play; must not be empty.</param>
    /// <param name="loop">Whether the new sound loops.</param>
    /// <param name="maxInstances">The per-asset instance cap; must be at least one.</param>
    /// <returns>
    /// The acquired channel, the channel to stop first, and the assignment token, or a failed
    /// acquisition when the asset is at its instance cap or every channel loops.
    /// </returns>
    /// <remarks>
    /// An eviction reassigns the channel here. The caller must stop the evicted voice but must not
    /// release the channel: it already belongs to the new request.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="asset"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxInstances"/> is not positive.</exception>
    public AudioChannelAcquisition Acquire(AssetId asset, bool loop, int maxInstances)
    {
        if (asset.IsEmpty)
        {
            throw new ArgumentException("A channel request needs a real asset identity.", nameof(asset));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInstances);

        var sameAsset = 0;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].Asset == asset)
            {
                sameAsset++;
            }
        }

        if (sameAsset >= maxInstances)
        {
            return new AudioChannelAcquisition(-1, -1, 0);
        }

        var channel = -1;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                channel = i;
                break;
            }
        }

        var evicted = -1;
        if (channel >= 0)
        {
            ActiveCount++;
        }
        else
        {
            var oldest = long.MaxValue;
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Loop && _slots[i].Sequence < oldest)
                {
                    oldest = _slots[i].Sequence;
                    channel = i;
                }
            }

            if (channel < 0)
            {
                return new AudioChannelAcquisition(-1, -1, 0);
            }

            evicted = channel;
        }

        long token = ++_sequence;
        _slots[channel] = new Slot
        {
            Asset = asset,
            Loop = loop,
            Sequence = token,
            Token = token,
            Active = true,
        };

        return new AudioChannelAcquisition(channel, evicted, token);
    }

    /// <summary>Marks one channel free.</summary>
    /// <param name="channel">The channel index; an out-of-range or already free channel is ignored.</param>
    /// <remarks>
    /// This is the administrative release used by <see cref="ReleaseAll"/> callers. A backend that may
    /// hold a stale channel index uses <see cref="Release(int, long)"/> so it cannot free a channel that
    /// was reassigned in the meantime.
    /// </remarks>
    public void Release(int channel)
    {
        if (!InRange(channel) || !_slots[channel].Active)
        {
            return;
        }

        _slots[channel] = default;
        ActiveCount--;
    }

    /// <summary>Marks one channel free only when the caller still owns its assignment.</summary>
    /// <param name="channel">The channel index.</param>
    /// <param name="token">The acquisition token the caller received.</param>
    /// <returns><see langword="true"/> when the channel was freed; <see langword="false"/> for a stale
    /// token, a free channel, or an out-of-range index.</returns>
    public bool Release(int channel, long token)
    {
        if (!InRange(channel) || !_slots[channel].Active || _slots[channel].Token != token)
        {
            return false;
        }

        _slots[channel] = default;
        ActiveCount--;
        return true;
    }

    /// <summary>Marks every channel free.</summary>
    public void ReleaseAll()
    {
        Array.Clear(_slots);
        ActiveCount = 0;
    }

    private bool InRange(int channel) => (uint)channel < (uint)_slots.Length;

    private struct Slot
    {
        public AssetId Asset;
        public bool Loop;
        public long Sequence;
        public long Token;
        public bool Active;
    }
}
