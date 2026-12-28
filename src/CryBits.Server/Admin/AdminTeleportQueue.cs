using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Server.Admin;

/// <summary>One queued administrative teleport request.</summary>
/// <param name="AccountId">The account that owns the character.</param>
/// <param name="CharacterId">The character to move.</param>
/// <param name="Map">The destination map.</param>
/// <param name="Tile">The destination tile.</param>
public readonly record struct AdminTeleportRequest(Guid AccountId, Guid CharacterId, MapId Map, TilePosition Tile);

/// <summary>The bounded tick-boundary queue of administrative teleports.</summary>
/// <remarks>
/// Administrative commands run off the tick, so a teleport is requested here and the authoritative tick
/// applies it before any zone system runs. The queue is bounded; a full queue refuses the request instead
/// of growing memory.
/// </remarks>
public sealed class AdminTeleportQueue
{
    /// <summary>The default capacity.</summary>
    public const int DefaultCapacity = 128;

    private readonly Lock _gate = new();
    private readonly Queue<AdminTeleportRequest> _requests = new();
    private readonly int _capacity;

    /// <summary>Creates the queue.</summary>
    /// <param name="capacity">The bounded capacity, or <see cref="DefaultCapacity"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public AdminTeleportQueue(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
    }

    /// <summary>The number of pending requests.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _requests.Count;
            }
        }
    }

    /// <summary>Queues one teleport request.</summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="false"/> when the bounded queue is full.</returns>
    public bool TryEnqueue(in AdminTeleportRequest request)
    {
        if (
            request.AccountId == Guid.Empty
            || request.CharacterId == Guid.Empty
            || request.Map.IsEmpty
            || request.Tile.X < 0
            || request.Tile.Y < 0
        )
        {
            return false;
        }

        lock (_gate)
        {
            if (_requests.Count >= _capacity)
            {
                return false;
            }

            _requests.Enqueue(request);
            return true;
        }
    }

    /// <summary>Copies and clears every pending request in arrival order.</summary>
    /// <returns>The pending requests.</returns>
    public AdminTeleportRequest[] Drain()
    {
        lock (_gate)
        {
            if (_requests.Count == 0)
            {
                return [];
            }

            var drained = _requests.ToArray();
            _requests.Clear();
            return drained;
        }
    }
}
