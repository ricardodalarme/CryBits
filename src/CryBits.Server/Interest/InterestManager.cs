using CryBits.Core.Ids;
using CryBits.Net.Abstractions;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Zones;
using SimulationWorld = CryBits.Simulation.Ecs.World;

namespace CryBits.Server.Interest;

/// <summary>
/// Owns the per-observer chunk interest of every zone of one server world.
/// </summary>
/// <remarks>
/// <para>
/// The manager is the only entry point of interest management. It maps a zone to its
/// <see cref="ZoneInterest"/> engine and a session to its <see cref="ObserverInterest"/>, and it is
/// the single place that applies the recompute triggers: a chunk boundary crossing, a zone change, a
/// content revision change, and a visibility policy change.
/// </para>
/// <para>
/// It holds no global chunk grid. Each zone keeps its own spatial index, and a query is always
/// narrowed to the observer's zone and map, so two zones can never observe each other's entities.
/// </para>
/// <para>
/// <see cref="Query"/> is the per-tick path. It reuses its scratch buffers, performs no LINQ
/// traversal, and does not allocate once the interest set and alias table have grown; it is the only
/// operation replication should call per tick. The manager is not thread-safe and belongs to the
/// tick thread that owns the zones it registers.
/// </para>
/// </remarks>
public sealed class InterestManager
{
    private readonly Dictionary<ZoneId, ZoneInterest> _zones = [];
    private readonly Dictionary<SessionId, ObserverInterest> _observers = [];
    private readonly List<EntityHandle> _ring = [];
    private InterestPolicy _policy;
    private ContentRevision _contentRevision;

    /// <summary>Creates an interest manager.</summary>
    /// <param name="policy">The default policy; <see cref="InterestPolicy.Default"/> when omitted.</param>
    public InterestManager(InterestPolicy? policy = null) => _policy = policy ?? InterestPolicy.Default;

    /// <summary>The policy applied to observers registered from now on and on the next query.</summary>
    public InterestPolicy Policy => _policy;

    /// <summary>The content revision applied to every observer.</summary>
    public ContentRevision ContentRevision => _contentRevision;

    /// <summary>The number of registered zones.</summary>
    public int ZoneCount => _zones.Count;

    /// <summary>The number of registered observers.</summary>
    public int ObserverCount => _observers.Count;

    /// <summary>Registers a zone and creates its interest engine.</summary>
    /// <param name="zone">The zone to register.</param>
    /// <returns>The zone's interest engine, existing or newly created.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public ZoneInterest RegisterZone(ZoneState zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (_zones.TryGetValue(zone.Id, out var existing))
        {
            return existing;
        }

        var interest = new ZoneInterest(zone);
        _zones.Add(zone.Id, interest);
        return interest;
    }

    /// <summary>Registers a zone around its spatial index.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="world">The world the zone owns.</param>
    /// <param name="spatial">The spatial index of the same zone.</param>
    /// <returns>The zone's interest engine, existing or newly created.</returns>
    /// <exception cref="ArgumentException">The zone identity is empty.</exception>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ZoneInterest RegisterZone(ZoneId zone, SimulationWorld world, ZoneSpatialIndex spatial)
    {
        if (_zones.TryGetValue(zone, out var existing))
        {
            return existing;
        }

        var interest = new ZoneInterest(zone, world, spatial);
        _zones.Add(zone, interest);
        return interest;
    }

    /// <summary>Unregisters a zone and every observer still in it.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns><see langword="true"/> when the zone was registered.</returns>
    public bool UnregisterZone(ZoneId zone)
    {
        if (!_zones.Remove(zone))
        {
            return false;
        }

        List<SessionId>? removed = null;
        foreach (var pair in _observers)
        {
            if (pair.Value.Zone == zone)
            {
                removed ??= [];
                removed.Add(pair.Key);
            }
        }

        if (removed is not null)
        {
            for (var i = 0; i < removed.Count; i++)
            {
                _ = UnregisterObserver(removed[i]);
            }
        }

        return true;
    }

    /// <summary>Gets the interest engine of a zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="interest">The registered engine when the zone is registered.</param>
    /// <returns><see langword="true"/> when the zone is registered.</returns>
    public bool TryGetZone(ZoneId zone, out ZoneInterest interest) => _zones.TryGetValue(zone, out interest!);

    /// <summary>Registers an observer in a zone.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="zone">The zone the session observes; it must already be registered.</param>
    /// <param name="localPlayer">The session's own entity handle, or <see cref="EntityHandle.None"/>.</param>
    /// <param name="position">The session's authoritative placement.</param>
    /// <param name="aliasCapacity">
    /// The alias capacity; <see cref="InterestPolicy.AliasCapacity"/> when omitted.
    /// </param>
    /// <returns>The observer's interest state.</returns>
    /// <exception cref="ArgumentException">
    /// The session is already registered, or the zone is not registered.
    /// </exception>
    public ObserverInterest RegisterObserver(
        SessionId session,
        ZoneId zone,
        EntityHandle localPlayer,
        Position position,
        int? aliasCapacity = null)
    {
        if (_observers.ContainsKey(session))
        {
            throw new ArgumentException($"The session {session} already has an observer.", nameof(session));
        }

        if (!_zones.TryGetValue(zone, out var interest))
        {
            throw new ArgumentException($"The zone {zone} is not registered.", nameof(zone));
        }

        var observer = new ObserverInterest(
            session,
            interest,
            localPlayer,
            position,
            _policy,
            aliasCapacity ?? _policy.AliasCapacity);

        observer.SetContentRevision(_contentRevision);
        _observers.Add(session, observer);
        return observer;
    }

    /// <summary>Unregisters an observer and releases every alias it held.</summary>
    /// <param name="session">The session identity.</param>
    /// <returns><see langword="true"/> when an observer was removed.</returns>
    public bool UnregisterObserver(SessionId session)
    {
        if (!_observers.Remove(session, out var observer))
        {
            return false;
        }

        observer.Aliases.Clear();
        return true;
    }

    /// <summary>Gets an observer's interest state.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="observer">The registered observer when the session is known.</param>
    /// <returns><see langword="true"/> when the session is registered.</returns>
    public bool TryGetObserver(SessionId session, out ObserverInterest observer) =>
        _observers.TryGetValue(session, out observer!);

    /// <summary>Moves an observer to another zone, releasing its interest and every alias.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="zone">The zone the session now observes; it must already be registered.</param>
    /// <exception cref="ArgumentException">The session or the zone is not registered.</exception>
    /// <remarks>
    /// The release is immediate: the client's next snapshot must be a keyframe, because every alias
    /// it knew refers to the previous zone.
    /// </remarks>
    public void SetZone(SessionId session, ZoneId zone)
    {
        var observer = GetObserver(session);
        if (observer.Zone == zone)
        {
            return;
        }

        if (!_zones.TryGetValue(zone, out var interest))
        {
            throw new ArgumentException($"The zone {zone} is not registered.", nameof(zone));
        }

        observer.Reset(interest);
    }

    /// <summary>Replaces an observer's placement.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="position">The new authoritative placement.</param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    public void SetPosition(SessionId session, in Position position) => GetObserver(session).SetPosition(position);

    /// <summary>Replaces an observer's own entity handle.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="handle">The new handle.</param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    public void SetLocalPlayer(SessionId session, EntityHandle handle) =>
        GetObserver(session).SetLocalPlayer(handle);

    /// <summary>Replaces an observer's party membership.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="party">The party member handles; duplicates are ignored.</param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    public void SetParty(SessionId session, ReadOnlySpan<EntityHandle> party) =>
        GetObserver(session).SetParty(party);

    /// <summary>Replaces the policy of every registered observer.</summary>
    /// <param name="policy">The new policy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    public void SetPolicy(InterestPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        _policy = policy;
        foreach (var observer in _observers.Values)
        {
            observer.SetPolicy(policy);
        }
    }

    /// <summary>Replaces the policy of one observer.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="policy">The new policy.</param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    public void SetPolicy(SessionId session, InterestPolicy policy) => GetObserver(session).SetPolicy(policy);

    /// <summary>Records the content revision whose activation invalidates every chunk set.</summary>
    /// <param name="revision">The live content revision.</param>
    public void SetContentRevision(ContentRevision revision)
    {
        _contentRevision = revision;
        foreach (var observer in _observers.Values)
        {
            observer.SetContentRevision(revision);
        }
    }

    /// <summary>Records whether an observer is on the reduced snapshot budget.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="slowClient">Whether the client is slow.</param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    public void SetSlowClient(SessionId session, bool slowClient) =>
        GetObserver(session).SetSlowClient(slowClient);

    /// <summary>Recomputes and returns the current interest set of one observer.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="results">
    /// The list that receives the visible handles, ascending by entity index. Its previous content is
    /// replaced.
    /// </param>
    /// <returns>The number of visible entities.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// This is the per-tick path. It reuses the observer's and the manager's buffers, so it does not
    /// allocate once the sets have grown, and it never returns an entity outside the cached chunk
    /// square, outside the party extension ring, or on another map.
    /// </remarks>
    public int Query(SessionId session, List<EntityHandle> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        if (!_observers.TryGetValue(session, out var observer)
            || !_zones.TryGetValue(observer.Zone, out var zone))
        {
            results.Clear();
            return 0;
        }

        observer.RecomputeChunks(zone);

        var next = observer.NextEntities;
        zone.QueryChunks(observer.Position.Map, observer.VisibleChunks, next);

        if (observer.PartyChunkCount > 0)
        {
            zone.QueryChunks(observer.Position.Map, observer.PartyChunks, _ring);
            var before = next.Count;
            for (var i = 0; i < _ring.Count; i++)
            {
                if (observer.IsPartyMember(_ring[i]))
                {
                    next.Add(_ring[i]);
                }
            }

            if (next.Count != before)
            {
                next.Sort();
            }
        }

        observer.CommitView();

        var current = observer.CurrentEntities;
        results.Clear();
        for (var i = 0; i < current.Count; i++)
        {
            results.Add(current[i]);
        }

        return results.Count;
    }

    /// <summary>Gets a registered observer or throws.</summary>
    private ObserverInterest GetObserver(SessionId session) =>
        _observers.TryGetValue(session, out var observer)
            ? observer
            : throw new ArgumentException($"The session {session} has no observer.", nameof(session));
}
