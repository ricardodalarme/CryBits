using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Server.Characters;

namespace CryBits.Server.World;

/// <summary>
/// One immutable request to spawn a session's character at the authoritative tick boundary.
/// </summary>
/// <remarks>
/// The session actor only constructs and enqueues this value from its processing loop. The tick thread
/// drains the queue and is the only thread that mutates the zone world, spatial index, and party registry.
/// </remarks>
/// <param name="SessionId">The session that requested the spawn.</param>
/// <param name="Zone">The zone the session is entering.</param>
/// <param name="Content">The content snapshot pinned for the whole handshake.</param>
/// <param name="Spawn">The validated character spawn request.</param>
public sealed record CharacterSpawnTicket(
    SessionId SessionId,
    ZoneId Zone,
    ContentSnapshot Content,
    CharacterSpawnRequest Spawn);

/// <summary>
/// The bounded sink a session actor uses to request a tick-boundary character spawn.
/// </summary>
/// <remarks>
/// A transport callback never reaches this sink. The session actor calls it on its owner processing loop
/// when the zone-entry gate accepted <c>ZoneReady</c>; it only enqueues an immutable ticket and returns.
/// </remarks>
public interface ICharacterSpawnRequestSink
{
    /// <summary>Enqueues one spawn request without blocking.</summary>
    /// <param name="ticket">The immutable spawn request.</param>
    /// <returns><see langword="false"/> when the bounded queue is full or closed.</returns>
    bool TryEnqueue(CharacterSpawnTicket ticket);
}

/// <summary>
/// The tick step that drains character spawn requests on the tick thread.
/// </summary>
/// <remarks>
/// The pipeline calls this at the start of a tick, after the persistence boundary has advanced to the tick
/// and before command ingress and any zone system runs. The tick thread creates entities, updates the
/// spatial index and party registry, and delivers an immutable result to the session inbox.
/// </remarks>
public interface ICharacterSpawnTickStep
{
    /// <summary>Drains pending spawn requests and refreshes released characters for one tick.</summary>
    /// <param name="tick">The tick that is starting.</param>
    void ExecuteSpawnRequests(Tick tick);
}

/// <summary>
/// The bounded, thread-safe queue of pending character spawn requests.
/// </summary>
/// <remarks>
/// The session actor is the producer; only the tick thread drains. The queue is bounded so a burst of
/// simultaneous zone entries cannot grow memory without limit, and a refused enqueue is reported to the
/// caller instead of silently dropping the character.
/// </remarks>
public sealed class CharacterSpawnQueue : ICharacterSpawnRequestSink
{
    private readonly object _sync = new();
    private readonly Queue<CharacterSpawnTicket> _queue;
    private readonly int _capacity;

    /// <summary>Creates the queue.</summary>
    /// <param name="capacity">The maximum number of pending spawn requests; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public CharacterSpawnQueue(int capacity = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _queue = new Queue<CharacterSpawnTicket>(capacity);
    }

    /// <summary>The maximum number of pending spawn requests.</summary>
    public int Capacity => _capacity;

    /// <summary>The number of spawn requests currently waiting for a tick.</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _queue.Count;
            }
        }
    }

    /// <inheritdoc />
    public bool TryEnqueue(CharacterSpawnTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        lock (_sync)
        {
            if (_queue.Count >= _capacity)
            {
                return false;
            }

            _queue.Enqueue(ticket);
            return true;
        }
    }

    /// <summary>Copies and removes every pending request.</summary>
    /// <param name="destination">The list that receives the requests; its previous content is replaced.</param>
    /// <returns>The number of requests copied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is <see langword="null"/>.</exception>
    public int Drain(List<CharacterSpawnTicket> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();

        lock (_sync)
        {
            while (_queue.Count > 0)
            {
                destination.Add(_queue.Dequeue());
            }

            return destination.Count;
        }
    }
}
