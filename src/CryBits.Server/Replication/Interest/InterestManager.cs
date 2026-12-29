using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Sessions.Drain;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Replication.Interest;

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
/// It holds no global chunk grid. Each zone keeps its own spatial index and its own
/// <see cref="InterestPolicy"/>, and a query is always narrowed to the observer's zone and map, so two
/// zones can never observe each other's entities and may run different radii.
/// </para>
/// <para>
/// <see cref="Query"/> is the per-tick path. It reuses its scratch buffers, performs no LINQ
/// traversal, and does not allocate once the interest set, the alias table, and the party key index
/// have grown; it is the only operation replication should call per tick. The manager is not
/// thread-safe and belongs to the tick thread that owns the zones it registers.
/// </para>
/// </remarks>
public sealed class InterestManager
{
    /// <summary>The default lifetime alias budget of an observer.</summary>
    public const int DefaultAliasCapacity = 4096;

    private readonly Dictionary<ZoneId, ZoneInterest> _zones = [];
    private readonly Dictionary<SessionId, ObserverInterest> _observers = [];
    private readonly GameModel _game;
    private readonly ImmutableArray<IEntityVisibilityRule> _visibility;
    private readonly IGroupMembership? _groups;
    private readonly EntityKey[] _groupMembers;

    /// <summary>Creates an interest manager.</summary>
    /// <param name="policy">
    /// The default policy for zones registered afterwards; <see cref="InterestPolicy.Default"/> when
    /// omitted.
    /// </param>
    /// <param name="game">The server game whose entity-kind table and visibility rules apply; the engine alone when omitted.</param>
    /// <param name="groups">The groups that widen interest, or <see langword="null"/> when there are none.</param>
    public InterestManager(InterestPolicy? policy = null, ServerModel? game = null, IGroupMembership? groups = null)
    {
        Policy = policy ?? InterestPolicy.Default;
        _game = game?.Game ?? RpgShared.Model;
        _visibility = game?.VisibilityRules ?? [];
        _groups = groups;
        _groupMembers = groups is null ? [] : new EntityKey[groups.MaxMembers];
    }

    /// <summary>The default policy applied to zones registered from now on.</summary>
    public InterestPolicy Policy { get; private set; }

    /// <summary>The number of registered zones.</summary>
    public int ZoneCount => _zones.Count;

    /// <summary>The number of registered observers.</summary>
    public int ObserverCount => _observers.Count;

    /// <summary>Registers a zone and creates its interest engine.</summary>
    /// <param name="zone">The zone to register.</param>
    /// <returns>The zone's interest engine, existing or newly created.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// A zone with the same identity is already registered against a different world or spatial index.
    /// </exception>
    public ZoneInterest RegisterZone(ZoneState zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (_zones.TryGetValue(zone.Id, out var existing))
        {
            if (!ReferenceEquals(existing.World, zone.World) || !ReferenceEquals(existing.Spatial, zone.Spatial))
            {
                throw new ArgumentException(
                    $"The zone {zone.Id} is already registered against a different world.",
                    nameof(zone)
                );
            }

            return existing;
        }

        var interest = new ZoneInterest(zone, Policy);
        _zones.Add(zone.Id, interest);
        return interest;
    }

    /// <summary>Registers a zone around loose parts.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="world">The world the zone owns.</param>
    /// <param name="spatial">The spatial index of the same zone.</param>
    /// <returns>The zone's interest engine, existing or newly created.</returns>
    /// <exception cref="ArgumentException">
    /// The zone identity is empty, or the zone is already registered against another world.
    /// </exception>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ZoneInterest RegisterZone(ZoneId zone, Simulation.Ecs.World world, ZoneSpatialIndex spatial)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(spatial);

        if (_zones.TryGetValue(zone, out var existing))
        {
            if (!ReferenceEquals(existing.World, world) || !ReferenceEquals(existing.Spatial, spatial))
            {
                throw new ArgumentException(
                    $"The zone {zone} is already registered against a different world.",
                    nameof(zone)
                );
            }

            return existing;
        }

        var interest = new ZoneInterest(zone, world, spatial, Policy);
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
    /// The lifetime alias budget; <see cref="DefaultAliasCapacity"/> when omitted. The capacity is
    /// fixed for the observer's lifetime and is not part of any policy, because resizing it would
    /// silently change which aliases the client is expected to hold.
    /// </param>
    /// <returns>The observer's interest state.</returns>
    /// <exception cref="ArgumentException">
    /// The session is already registered, the zone is not registered, or the capacity is not positive.
    /// </exception>
    public ObserverInterest RegisterObserver(
        SessionId session,
        ZoneId zone,
        EntityHandle localPlayer,
        Position position,
        int aliasCapacity = DefaultAliasCapacity
    )
    {
        if (_observers.ContainsKey(session))
        {
            throw new ArgumentException($"The session {session} already has an observer.", nameof(session));
        }

        if (!_zones.TryGetValue(zone, out var interest))
        {
            throw new ArgumentException($"The zone {zone} is not registered.", nameof(zone));
        }

        var observer = new ObserverInterest(session, interest, localPlayer, position, interest.Policy, aliasCapacity);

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

        observer.Detach();
        return true;
    }

    /// <summary>Gets an observer's interest state.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="observer">The registered observer when the session is known.</param>
    /// <returns><see langword="true"/> when the session is registered.</returns>
    public bool TryGetObserver(SessionId session, out ObserverInterest observer) =>
        _observers.TryGetValue(session, out observer!);

    /// <summary>
    /// Copies the session actor's facts into the tick-thread observer: the only state handoff.
    /// </summary>
    /// <param name="session">The session identity.</param>
    /// <param name="state">The session actor's observer state.</param>
    /// <param name="position">The session's authoritative placement for this tick.</param>
    /// <returns><see langword="true"/> when the next snapshot must be a keyframe.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The session has no observer, or the state has no zone.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Call this once per session at tick start, after the session actor entered its zone. The copy is
    /// one-way: zone, placement, and acknowledgement watermarks flow from <see cref="ObserverState"/>
    /// into <see cref="ObserverInterest"/>. The reverse is never allowed, so the two cannot drift: the
    /// actor owns the ack facts and the tick owns the interest facts.
    /// </para>
    /// <para>
    /// A zone change clears the tick-side aliases, baseline, and slow-client flag and sets
    /// <see cref="ObserverInterest.RequiresKeyframe"/>. The actor's <see cref="ObserverState"/> clears
    /// its watermarks in <see cref="ObserverState.EnterZone"/>, so a stale baseline cannot survive.
    /// </para>
    /// </remarks>
    public bool SyncFrom(SessionId session, ObserverState state, in Position position)
    {
        ArgumentNullException.ThrowIfNull(state);

        var observer = GetObserver(session);
        if (state.Zone.IsEmpty)
        {
            throw new ArgumentException("The session actor has not entered a zone.", nameof(state));
        }

        if (observer.Zone != state.Zone)
        {
            if (!_zones.TryGetValue(state.Zone, out var interest))
            {
                throw new ArgumentException($"The zone {state.Zone} is not registered.", nameof(state));
            }

            observer.Reset(interest, position);
        }
        else
        {
            observer.SetPosition(position);
        }

        observer.SyncBaseline(state.LastAckedSnapshot, state.LastAckedInput);
        return observer.RequiresKeyframe;
    }

    /// <summary>Moves an observer to another zone, releasing its interest and every alias.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="zone">The zone the session now observes; it must already be registered.</param>
    /// <param name="position">The session's placement in the new zone.</param>
    /// <exception cref="ArgumentException">The session or the zone is not registered.</exception>
    /// <remarks>
    /// The release is immediate and the next snapshot must be a keyframe, because every alias the
    /// client knew refers to the previous zone.
    /// </remarks>
    public void SetZone(SessionId session, ZoneId zone, in Position position)
    {
        var observer = GetObserver(session);
        if (observer.Zone == zone)
        {
            observer.SetPosition(position);
            return;
        }

        if (!_zones.TryGetValue(zone, out var interest))
        {
            throw new ArgumentException($"The zone {zone} is not registered.", nameof(zone));
        }

        observer.Reset(interest, position);
    }

    private void UpdateGroup(ZoneInterest zone, ObserverInterest observer)
    {
        if (_groups is null || observer.GroupRevision == _groups.Revision)
        {
            return;
        }

        var local = observer.LocalPlayerHandle;
        var count = 0;
        if (zone.World.Entities.IsAlive(local))
        {
            count = _groups.CopyMembers(zone.World.Entities.Key(local), _groupMembers);
        }

        observer.SetParty(_groupMembers.AsSpan(0, count));
        observer.GroupRevision = _groups.Revision;
    }

    private bool CanSee(
        ContentSnapshot? content,
        Simulation.Ecs.World world,
        EntityHandle local,
        EntityHandle candidate,
        ReadOnlySpan<EntityKey> partyKeys
    )
    {
        for (var index = 0; index < _visibility.Length; index++)
        {
            if (!_visibility[index].CanSee(content, world, local, candidate, partyKeys))
            {
                return false;
            }
        }

        return true;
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
    public void SetLocalPlayer(SessionId session, EntityHandle handle) => GetObserver(session).SetLocalPlayer(handle);

    /// <summary>Replaces an observer's party membership.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="partyKeys">
    /// The durable keys of the party members. Membership is world-scoped, so the keys are kept across
    /// zone changes and resolved in the observer's current zone.
    /// </param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    public void SetParty(SessionId session, ReadOnlySpan<EntityKey> partyKeys) =>
        GetObserver(session).SetParty(partyKeys);

    /// <summary>Replaces the default policy and applies it to every zone and observer.</summary>
    /// <param name="policy">The new policy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Use <see cref="SetZonePolicy"/> to keep per-zone radii. This call overrides every zone,
    /// including zones that had their own policy.
    /// </remarks>
    public void SetPolicy(InterestPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        Policy = policy;
        foreach (var zone in _zones.Values)
        {
            zone.SetPolicy(policy);
        }

        foreach (var observer in _observers.Values)
        {
            observer.SetPolicy(policy);
        }
    }

    /// <summary>Replaces the policy of one zone and its current observers.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="policy">The new policy.</param>
    /// <exception cref="ArgumentException">The zone is not registered.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// New observers registered in the zone inherit this policy. Other zones are untouched, so two
    /// zones can run different radii in the same manager.
    /// </remarks>
    public void SetZonePolicy(ZoneId zone, InterestPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (!_zones.TryGetValue(zone, out var interest))
        {
            throw new ArgumentException($"The zone {zone} is not registered.", nameof(zone));
        }

        interest.SetPolicy(policy);
        foreach (var observer in _observers.Values)
        {
            if (observer.Zone == zone)
            {
                observer.SetPolicy(policy);
            }
        }
    }

    /// <summary>Replaces the policy of one observer.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="policy">The new policy.</param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    public void SetPolicy(SessionId session, InterestPolicy policy) => GetObserver(session).SetPolicy(policy);

    /// <summary>Records whether an observer is on the reduced snapshot budget.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="slowClient">Whether the client is slow.</param>
    /// <exception cref="ArgumentException">The session is not registered.</exception>
    public void SetSlowClient(SessionId session, bool slowClient) => GetObserver(session).SetSlowClient(slowClient);

    /// <summary>Recomputes and returns the current interest set of one observer.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="results">
    /// The list that receives the visible handles, ascending by entity index. Its previous content is
    /// replaced.
    /// </param>
    /// <returns>The number of visible entities.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// This is the per-tick path. The visible set is the base chunk square union the party members
    /// resolved inside the extension ring, restricted to the observer's map and to entities that carry
    /// a replication marker component. Entities that only exist on the server, such as persistent
    /// ground areas, stay out of the alias table and the snapshot builder until they have a wire kind.
    /// It reuses the observer's and the manager's buffers, so it does not allocate once the sets have
    /// grown, and it never returns an entity outside the base square, outside the party ring, or on
    /// another map.
    /// </remarks>
#pragma warning disable CA1002 // The query reuses the caller's list buffer; no allocation per tick.
    public int Query(SessionId session, List<EntityHandle> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        if (!_observers.TryGetValue(session, out var observer) || !_zones.TryGetValue(observer.Zone, out var zone))
        {
            results.Clear();
            return 0;
        }

        zone.BeginQuery();
        observer.RecomputeChunks(zone);
        UpdateGroup(zone, observer);
        observer.ResolveParty(zone);

        var next = observer.NextEntities;
        zone.QueryChunks(observer.Position.Map, observer.BaseChunks, next);

        if (observer.PartyHandles.Count > 0)
        {
            var party = observer.PartyHandles;
            for (var i = 0; i < party.Count; i++)
            {
                next.Add(party[i]);
            }

            // A party member may also sit in the base square; CommitView compacts the merged set.
            next.Sort();
        }

        for (var i = next.Count - 1; i >= 0; i--)
        {
            if (!SnapshotProjection.TryClassify(_game, zone.World, next[i], out _))
            {
                next.RemoveAt(i);
            }
        }

        var local = observer.LocalPlayerHandle;
        var partyKeys = observer.PartyKeys;
        for (var i = next.Count - 1; i >= 0; i--)
        {
            if (!CanSee(zone.PinnedContent, zone.World, local, next[i], partyKeys))
            {
                next.RemoveAt(i);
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
#pragma warning restore CA1002

    /// <summary>Gets a registered observer or throws.</summary>
    private ObserverInterest GetObserver(SessionId session) =>
        _observers.TryGetValue(session, out var observer)
            ? observer
            : throw new ArgumentException($"The session {session} has no observer.", nameof(session));
}
