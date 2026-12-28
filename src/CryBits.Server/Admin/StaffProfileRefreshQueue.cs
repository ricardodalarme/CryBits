namespace CryBits.Server.Admin;

/// <summary>One queued request to refresh the online profile of an account after a staff role change.</summary>
/// <param name="AccountId">The account whose characters need the new role look.</param>
/// <param name="RoleId">The content role identity, or <see cref="Guid.Empty"/> when the role was revoked.</param>
public readonly record struct StaffProfileRefreshRequest(Guid AccountId, Guid RoleId);

/// <summary>The bounded tick-boundary queue of staff profile refreshes.</summary>
/// <remarks>
/// Role assignment changes durable state off the tick, while the profile component belongs to the zone
/// world and may only be written on the tick thread. The command queues the account here and the next
/// tick boundary updates every active character of that account. The queue is bounded and never grows
/// without limit.
/// </remarks>
public sealed class StaffProfileRefreshQueue
{
    /// <summary>The default capacity.</summary>
    public const int DefaultCapacity = 128;

    private readonly Lock _gate = new();
    private readonly Queue<StaffProfileRefreshRequest> _requests = new();
    private readonly int _capacity;

    /// <summary>Creates the queue.</summary>
    /// <param name="capacity">The bounded capacity, or <see cref="DefaultCapacity"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public StaffProfileRefreshQueue(int capacity = DefaultCapacity)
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

    /// <summary>Queues one refresh request.</summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="false"/> when the account is empty or the bounded queue is full.</returns>
    public bool TryEnqueue(in StaffProfileRefreshRequest request)
    {
        if (request.AccountId == Guid.Empty)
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
    public StaffProfileRefreshRequest[] Drain()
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
