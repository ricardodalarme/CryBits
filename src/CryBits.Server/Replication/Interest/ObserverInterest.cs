using System.Runtime.InteropServices;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Sessions.Drain;

namespace CryBits.Server.Replication.Interest;

/// <summary>
/// Everything one observer sees, the aliases it holds, and the diff the next snapshot must carry.
/// </summary>
/// <remarks>
/// <para>
/// This type is the <b>single owner</b> of the tick thread's interest state: the zone being observed,
/// the visible chunk geometry, the visible entity set, and the wire aliases. The session actor's
/// <c>ObserverState</c> owns only session facts (zone, acknowledgement watermarks, round-trip and
/// bandwidth). The two meet at exactly one point per tick,
/// <see cref="InterestManager.SyncFrom(SessionId, ObserverState, in Position)"/>, which is a
/// one-way handoff: the actor's zone and watermarks are copied into this instance, never the reverse.
/// No API here lets a caller set an acknowledgement independently of that handoff.
/// </para>
/// <para>
/// The visible set is the base chunk square <see cref="BaseChunks"/> <b>union</b> the party members
/// that resolve inside <see cref="PartyChunks"/> (the extension ring), restricted to entities that
/// carry a replication marker component. Every classified entity in that union is reported by
/// <see cref="InterestManager.Query"/>; <see cref="IsVisible"/> is the authoritative membership test.
/// Server-only entities without a wire kind stay out of the alias table. Party membership is keyed by
/// <see cref="EntityKey"/> and resolved inside the observer's current zone, so a member of another zone
/// can never widen visibility or lend its handle to a local entity.
/// </para>
/// <para>
/// <see cref="Entered"/> and <see cref="Left"/> are a <b>one-shot diff</b> of the last query: the next
/// query clears them. They describe transitions, not pending work. Pending work is
/// <see cref="PendingSpawns"/>: an entity stays there until the replication step reports that it
/// encoded the spawn with <see cref="MarkSpawned"/>, so a deferred spawn is never re-reported as
/// entered. W7-F owns the pending spawn and despawn queues built on top of this.
/// </para>
/// <para>
/// The instance is not thread-safe. It is mutated only by the tick thread that owns the observer.
/// </para>
/// </remarks>
public sealed class ObserverInterest
{
    private readonly List<EntityHandle> _entered = [];
    private readonly List<EntityHandle> _left = [];
    private readonly List<EntityHandle> _unaliased = [];
    private readonly List<EntityHandle> _pendingSpawns = [];
    private readonly List<EntityKey> _partyKeys = [];
    private readonly List<WireEntityId> _partyAliases = [];
    private ChunkCoord[] _baseChunks;
    private ChunkCoord[] _partyChunks;
    private InterestRecomputeReason _pending = InterestRecomputeReason.Initial;
    private ZoneInterest? _zone;

    /// <summary>Creates the interest state of one observer.</summary>
    /// <param name="session">The session the observer belongs to.</param>
    /// <param name="zone">The zone engine the observer starts in.</param>
    /// <param name="localPlayer">The observer's own entity handle.</param>
    /// <param name="position">The observer's authoritative placement.</param>
    /// <param name="policy">The visibility policy.</param>
    /// <param name="aliasCapacity">The lifetime alias budget.</param>
    internal ObserverInterest(
        SessionId session,
        ZoneInterest zone,
        EntityHandle localPlayer,
        Position position,
        InterestPolicy policy,
        int aliasCapacity
    )
    {
        ArgumentNullException.ThrowIfNull(zone);

        Session = session;
        LocalPlayerHandle = localPlayer;
        Position = position;
        Policy = policy;
        CenterChunk = ChunkCoord.FromTile(position.Tile);
        Zone = zone.Zone;
        _zone = zone;
        ContentRevision = zone.ContentRevision;
        Aliases = new ObserverAliasTable(aliasCapacity);
        _baseChunks = new ChunkCoord[policy.VisibleChunkCount];
        _partyChunks = new ChunkCoord[policy.PartyRingCount];
    }

    /// <summary>The session the observer belongs to.</summary>
    public SessionId Session { get; }

    /// <summary>The zone the observer currently observes, or <see cref="ZoneId.Empty"/> when detached.</summary>
    public ZoneId Zone { get; private set; }

    /// <summary>The observer's authoritative placement.</summary>
    public Position Position { get; private set; }

    /// <summary>The chunk containing the observer; updated by the last recompute.</summary>
    public ChunkCoord CenterChunk { get; private set; }

    /// <summary>The policy used for the current chunk set.</summary>
    public InterestPolicy Policy { get; private set; }

    /// <summary>The content revision the current chunk set was computed against.</summary>
    public ContentRevision ContentRevision { get; private set; }

    /// <summary>The session-scoped alias bindings of this observer.</summary>
    public ObserverAliasTable Aliases { get; }

    /// <summary>The observer's own entity handle.</summary>
    public EntityHandle LocalPlayerHandle { get; private set; }

    /// <summary>The base chunk square around the observer, ascending on Y then X.</summary>
    public ReadOnlySpan<ChunkCoord> BaseChunks => _baseChunks.AsSpan(0, BaseChunkCount);

    /// <summary>The number of chunks in the base square.</summary>
    public int BaseChunkCount { get; private set; }

    /// <summary>The party extension ring, ascending on Y then X; empty when party visibility is off.</summary>
    /// <remarks>
    /// The ring is the geometry party members may occupy beyond <see cref="BaseChunks"/>. It is not
    /// scanned: each party member is resolved by key and its own chunk is tested against the ring, so
    /// the entity set is always the base square union the members actually inside the ring.
    /// </remarks>
    public ReadOnlySpan<ChunkCoord> PartyChunks => _partyChunks.AsSpan(0, PartyChunkCount);

    /// <summary>The number of chunks in the party extension ring.</summary>
    public int PartyChunkCount { get; private set; }

    /// <summary>The number of entities in the current interest set.</summary>
    public int VisibleEntityCount => CurrentEntities.Count;

    /// <summary>
    /// Entities that entered the interest set in the last query, ascending by entity index.
    /// </summary>
    /// <remarks>
    /// One-shot: the next query clears the diff. This is a transition report, not a pending queue; use
    /// <see cref="PendingSpawns"/> for spawns the replication step still has to encode.
    /// </remarks>
    public ReadOnlySpan<EntityHandle> Entered => CollectionsMarshal.AsSpan(_entered);

    /// <summary>Entities that left the interest set in the last query, ascending by entity index.</summary>
    /// <remarks>One-shot: the next query clears the diff. W7-F owns the pending despawn queue.</remarks>
    public ReadOnlySpan<EntityHandle> Left => CollectionsMarshal.AsSpan(_left);

    /// <summary>Visible entities whose spawn has not been reported yet, ascending by entity index.</summary>
    /// <remarks>
    /// An entity enters this list when it becomes visible with an alias and leaves it when
    /// <see cref="MarkSpawned"/> confirms the spawn was encoded, or when the entity leaves interest.
    /// A deferred spawn therefore stays pending instead of being reported as entered again.
    /// </remarks>
    public ReadOnlySpan<EntityHandle> PendingSpawns => CollectionsMarshal.AsSpan(_pendingSpawns);

    /// <summary>Visible entities with no alias because the lifetime alias budget is spent.</summary>
    /// <remarks>
    /// Aliases are never reused, so an entity here can never be aliased later in the session. The
    /// replication step must meter this set; it is not encoded.
    /// </remarks>
    public ReadOnlySpan<EntityHandle> UnaliasedEntities => CollectionsMarshal.AsSpan(_unaliased);

    /// <summary>The number of visible entities with no alias.</summary>
    public int UnaliasedCount => _unaliased.Count;

    /// <summary>The reason the chunk set was recomputed by the last query, or <see cref="InterestRecomputeReason.None"/>.</summary>
    public InterestRecomputeReason LastRecompute { get; private set; } = InterestRecomputeReason.Initial;

    /// <summary>The last snapshot sequence the session acknowledged, or zero when none.</summary>
    /// <remarks>This is a mirror. The session actor's observer state is the authority.</remarks>
    public uint LastAckedSnapshot { get; private set; }

    /// <summary>The last input sequence the session acknowledged, or zero when none.</summary>
    /// <remarks>This is a mirror. The session actor's observer state is the authority.</remarks>
    public uint LastAckedInput { get; private set; }

    /// <summary>Returns whether the session acknowledged a snapshot.</summary>
    public bool HasAckedSnapshot => LastAckedSnapshot != 0;

    /// <summary>Whether the next snapshot must be a keyframe.</summary>
    /// <remarks>
    /// Set by a zone change (or detach), because the new zone shares no aliases with the old one.
    /// The replication step clears it with <see cref="ClearKeyframeRequirement"/> once it sends the
    /// keyframe.
    /// </remarks>
    public bool RequiresKeyframe { get; private set; }

    /// <summary>The snapshot bandwidth budget of this observer.</summary>
    public SnapshotBandwidthPolicy Budget => Policy.Budget;

    /// <summary>The budget actually available: the slow-client budget when the client lags.</summary>
    public int EffectiveBudgetBytes => IsSlowClient ? Budget.SlowClientBytes : Budget.MaxSnapshotBytes;

    /// <summary>Whether the observer is on the reduced snapshot budget.</summary>
    public bool IsSlowClient { get; private set; }

    /// <summary>The alias of the observer's own player, or <see cref="WireEntityId.None"/> when not visible.</summary>
    public WireEntityId LocalPlayer =>
        Aliases.TryGetAlias(LocalPlayerHandle, out var alias) ? alias : WireEntityId.None;

    /// <summary>The aliases of the visible party members, ascending.</summary>
    public IReadOnlyCollection<WireEntityId> Party => _partyAliases;

    /// <summary>The aliases assigned to visible entities, ascending.</summary>
    /// <remarks>
    /// "Assigned" is not "known by the client": an alias is assigned here when the entity becomes
    /// visible, and the client only learns it from the spawn record the replication step encodes.
    /// </remarks>
    public IReadOnlyCollection<WireEntityId> AssignedAliases => Aliases.LiveAliases;

    /// <summary>Records whether the observer is on the reduced snapshot budget.</summary>
    /// <param name="slowClient">Whether the client is slow.</param>
    public void SetSlowClient(bool slowClient) => IsSlowClient = slowClient;

    /// <summary>Reports that the replication step encoded the spawn of an entity.</summary>
    /// <param name="handle">The entity handle that was spawned on the client.</param>
    /// <returns><see langword="true"/> when the spawn was pending.</returns>
    public bool MarkSpawned(EntityHandle handle)
    {
        var index = _pendingSpawns.BinarySearch(handle);
        if (index < 0)
        {
            return false;
        }

        _pendingSpawns.RemoveAt(index);
        return true;
    }

    /// <summary>Clears the one-shot entered and left diff.</summary>
    /// <remarks>
    /// The diff is also cleared by the next query. Call this when the replication step encodes both
    /// sets before the tick advances so the intent is explicit.
    /// </remarks>
    public void ClearDiff()
    {
        _entered.Clear();
        _left.Clear();
    }

    /// <summary>Clears the keyframe requirement after the keyframe was sent.</summary>
    public void ClearKeyframeRequirement() => RequiresKeyframe = false;

    /// <summary>Returns whether an entity is in the current interest set.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <returns><see langword="true"/> when the entity is visible.</returns>
    /// <remarks>
    /// The visible set is the base chunk square union the party members inside the extension ring.
    /// This is the authoritative membership test; chunk coordinates alone are not.
    /// </remarks>
    public bool IsVisible(EntityHandle handle) => CurrentEntities.BinarySearch(handle) >= 0;

    /// <summary>Returns whether a handle belongs to the observer's party.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <returns><see langword="true"/> when the handle was resolved from a party key in this zone.</returns>
    public bool IsPartyMember(EntityHandle handle) => PartyHandles.BinarySearch(handle) >= 0;

    /// <summary>The durable keys of the observer's party members, sorted ascending.</summary>
    /// <remarks>Meant for world-scoped checks such as trap visibility, where the owner's handle may not be in this zone or interest set.</remarks>
    public ReadOnlySpan<EntityKey> PartyKeys => CollectionsMarshal.AsSpan(_partyKeys);

    /// <summary>Returns the chunk distance between the observer and an alias's entity.</summary>
    /// <param name="id">The session-scoped alias.</param>
    /// <returns>
    /// The Chebyshev chunk distance, zero for the observer's own chunk, or <see cref="int.MaxValue"/>
    /// when the alias is unknown, the entity is dead or positionless, or it is on another map.
    /// </returns>
    public int DistanceChunks(WireEntityId id)
    {
        if (!Aliases.TryResolve(id, out var handle) || _zone is null)
        {
            return int.MaxValue;
        }

        if (!_zone.TryGetPosition(handle, out var position) || position.Map != Position.Map)
        {
            return int.MaxValue;
        }

        return InterestChunks.Distance(CenterChunk, ChunkCoord.FromTile(position.Tile));
    }

    /// <summary>Replaces the observer's placement.</summary>
    /// <param name="position">The new authoritative placement.</param>
    internal void SetPosition(in Position position)
    {
        var previousChunk = ChunkCoord.FromTile(Position.Tile);
        var changedMap = Position.Map != position.Map;
        Position = position;

        if (changedMap || ChunkCoord.FromTile(position.Tile) != previousChunk)
        {
            _pending |= InterestRecomputeReason.ChunkBoundary;
        }
    }

    /// <summary>Replaces the observer's own entity handle.</summary>
    /// <param name="handle">The new handle.</param>
    internal void SetLocalPlayer(EntityHandle handle) => LocalPlayerHandle = handle;

    /// <summary>Replaces the visibility policy without a partial update on failure.</summary>
    /// <param name="policy">The new policy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="policy"/> is <see langword="null"/>.</exception>
    internal void SetPolicy(InterestPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (Policy == policy)
        {
            return;
        }

        // Size the buffers before mutating anything, so a failed allocation leaves the observer on its
        // previous, consistent policy.
        var baseChunks =
            _baseChunks.Length < policy.VisibleChunkCount ? new ChunkCoord[policy.VisibleChunkCount] : _baseChunks;
        var partyChunks =
            _partyChunks.Length < policy.PartyRingCount ? new ChunkCoord[policy.PartyRingCount] : _partyChunks;

        _baseChunks = baseChunks;
        _partyChunks = partyChunks;
        Policy = policy;
        _pending |= InterestRecomputeReason.Policy;
    }

    /// <summary>The group membership revision last applied to this observer.</summary>
    internal int GroupRevision { get; set; } = -1;

    /// <summary>Replaces the party membership keys.</summary>
    /// <param name="partyKeys">The party member entity keys; duplicates are ignored.</param>
    internal void SetParty(ReadOnlySpan<EntityKey> partyKeys)
    {
        var normalized = partyKeys.ToArray();
        Array.Sort(normalized);
        var unique = 0;
        for (var i = 0; i < normalized.Length; i++)
        {
            if (normalized[i].IsEmpty)
            {
                continue;
            }

            if (unique == 0 || normalized[unique - 1] != normalized[i])
            {
                normalized[unique++] = normalized[i];
            }
        }

        if (unique == _partyKeys.Count)
        {
            var same = true;
            for (var i = 0; i < unique; i++)
            {
                if (_partyKeys[i] != normalized[i])
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return;
            }
        }

        _partyKeys.Clear();
        for (var i = 0; i < unique; i++)
        {
            _partyKeys.Add(normalized[i]);
        }

        _pending |= InterestRecomputeReason.Party;
    }

    /// <summary>Mirrors the session actor's acknowledgement watermarks.</summary>
    /// <param name="snapshot">The acknowledged snapshot sequence.</param>
    /// <param name="input">The acknowledged input sequence.</param>
    internal void SyncBaseline(uint snapshot, uint input)
    {
        if (snapshot > LastAckedSnapshot)
        {
            LastAckedSnapshot = snapshot;
        }

        if (input > LastAckedInput)
        {
            LastAckedInput = input;
        }
    }

    /// <summary>Releases the observer for a zone change and marks the next snapshot as a keyframe.</summary>
    /// <param name="zone">The zone engine the observer moves to.</param>
    /// <param name="position">The placement in the new zone.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The placement is taken here, not read from the previous zone, so a caller cannot accidentally
    /// query the new zone from a stale position. Aliases are cleared without recycling their values,
    /// the baseline is reset, and the slow-client flag is dropped: none of them can cross a zone.
    /// Party keys stay because party membership is world-scoped, but their handles are re-resolved in
    /// the new zone by the next query.
    /// </remarks>
    internal void Reset(ZoneInterest zone, in Position position)
    {
        ArgumentNullException.ThrowIfNull(zone);

        _zone = zone;
        Zone = zone.Zone;
        Position = position;
        CenterChunk = ChunkCoord.FromTile(position.Tile);
        ContentRevision = zone.ContentRevision;

        Aliases.Clear();
        CurrentEntities.Clear();
        NextEntities.Clear();
        _entered.Clear();
        _left.Clear();
        _unaliased.Clear();
        _pendingSpawns.Clear();
        PartyHandles.Clear();
        _partyAliases.Clear();
        BaseChunkCount = 0;
        PartyChunkCount = 0;
        LastAckedSnapshot = 0;
        LastAckedInput = 0;
        IsSlowClient = false;
        RequiresKeyframe = true;
        _pending =
            InterestRecomputeReason.ZoneChange
            | (_partyKeys.Count > 0 ? InterestRecomputeReason.Party : InterestRecomputeReason.None);
    }

    /// <summary>Releases every fact of the observer when the session ends.</summary>
    internal void Detach()
    {
        _zone = null;
        Zone = ZoneId.Empty;
        Aliases.Clear();
        CurrentEntities.Clear();
        NextEntities.Clear();
        _entered.Clear();
        _left.Clear();
        _unaliased.Clear();
        _pendingSpawns.Clear();
        _partyKeys.Clear();
        PartyHandles.Clear();
        _partyAliases.Clear();
        BaseChunkCount = 0;
        PartyChunkCount = 0;
        LastAckedSnapshot = 0;
        LastAckedInput = 0;
        IsSlowClient = false;
        RequiresKeyframe = true;
        _pending = InterestRecomputeReason.None;
    }

    /// <summary>Recomputes the chunk geometry when a trigger fired, and records why.</summary>
    /// <param name="zone">The engine of the observer's current zone.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    internal void RecomputeChunks(ZoneInterest zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        _zone = zone;
        var revision = zone.ContentRevision;
        var revisionChanged = revision != ContentRevision;

        if (!revisionChanged && _pending == InterestRecomputeReason.None)
        {
            LastRecompute = InterestRecomputeReason.None;
            return;
        }

        if (revisionChanged)
        {
            ContentRevision = revision;
            _pending |= InterestRecomputeReason.ContentRevision;
        }

        BaseChunkCount = zone.ComputeVisibleChunks(Position, Policy.RadiusChunks, _baseChunks);
        PartyChunkCount =
            Policy.PartyExtensionChunks == 0
                ? 0
                : zone.ComputePartyChunks(Position, Policy.RadiusChunks, Policy.PartyExtensionChunks, _partyChunks);
        CenterChunk = ChunkCoord.FromTile(Position.Tile);
        LastRecompute = _pending;
        _pending = InterestRecomputeReason.None;
    }

    /// <summary>Resolves the party keys to handles of the current zone inside the extension ring.</summary>
    /// <param name="zone">The engine of the observer's current zone.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The ring is not scanned. Each key is resolved inside this zone, its map must match the
    /// observer's, and its own chunk must be within the extended radius. A key that belongs to another
    /// zone resolves to nothing, so a foreign member can neither widen the interest set nor lend its
    /// handle to a local entity.
    /// </remarks>
    internal void ResolveParty(ZoneInterest zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        PartyHandles.Clear();
        if (_partyKeys.Count == 0)
        {
            return;
        }

        var extendedRadius = Policy.ExtendedRadiusChunks;
        for (var i = 0; i < _partyKeys.Count; i++)
        {
            if (
                !zone.TryResolveHandle(_partyKeys[i], out var handle)
                || !zone.TryGetPosition(handle, out var position)
                || position.Map != Position.Map
            )
            {
                continue;
            }

            if (InterestChunks.Distance(CenterChunk, ChunkCoord.FromTile(position.Tile)) > extendedRadius)
            {
                continue;
            }

            PartyHandles.Add(handle);
        }

        PartyHandles.Sort();
    }

    /// <summary>The buffer the manager fills with the next interest set, ascending.</summary>
    internal List<EntityHandle> NextEntities { get; private set; } = [];

    /// <summary>The current interest set, ascending.</summary>
    internal List<EntityHandle> CurrentEntities { get; private set; } = [];

    /// <summary>The resolved party handles of the current query, ascending.</summary>
    internal List<EntityHandle> PartyHandles { get; } = [];

    /// <summary>
    /// Diffs the freshly queried set against the previous one, releases departed aliases, assigns
    /// fresh aliases to new entities, and swaps the sets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both sets are sorted ascending by entity index, so the diff needs no hashing. Departed aliases
    /// are released and retired; new entities always receive the next fresh alias, never a retired
    /// one.
    /// </para>
    /// <para>
    /// An entity that stays visible but is unaliased because the budget is spent is reported through
    /// <see cref="UnaliasedEntities"/> and never as entered, because no spawn can be encoded for it.
    /// </para>
    /// </remarks>
    internal void CommitView()
    {
        NextEntities.Sort();
        CompactDuplicates(NextEntities);

        _entered.Clear();
        _left.Clear();

        for (var i = 0; i < CurrentEntities.Count; i++)
        {
            var handle = CurrentEntities[i];
            if (!ContainsSorted(NextEntities, handle))
            {
                _left.Add(handle);
            }
        }

        for (var i = 0; i < _left.Count; i++)
        {
            var handle = _left[i];
            _ = Aliases.Release(handle);
            RemoveSorted(_pendingSpawns, handle);
        }

        for (var i = 0; i < NextEntities.Count; i++)
        {
            var handle = NextEntities[i];
            if (Aliases.TryGetAlias(handle, out _))
            {
                continue;
            }

            if (_zone is null || !_zone.TryGetKey(handle, out var key))
            {
                continue;
            }

            _ = Aliases.TryAssign(handle, key, out _);
        }

        for (var i = 0; i < NextEntities.Count; i++)
        {
            var handle = NextEntities[i];
            var aliased = Aliases.TryGetAlias(handle, out _);
            var wasVisible = ContainsSorted(CurrentEntities, handle);
            if (aliased && !wasVisible)
            {
                _entered.Add(handle);
                InsertSorted(_pendingSpawns, handle);
            }
        }

        _unaliased.Clear();
        for (var i = 0; i < NextEntities.Count; i++)
        {
            if (!Aliases.TryGetAlias(NextEntities[i], out _))
            {
                _unaliased.Add(NextEntities[i]);
            }
        }

        (CurrentEntities, NextEntities) = (NextEntities, CurrentEntities);
        NextEntities.Clear();
        RefreshPartyAliases();
    }

    /// <summary>Rebuilds the ascending party alias view used by the snapshot planner.</summary>
    private void RefreshPartyAliases()
    {
        _partyAliases.Clear();
        for (var i = 0; i < PartyHandles.Count; i++)
        {
            if (Aliases.TryGetAlias(PartyHandles[i], out var alias))
            {
                _partyAliases.Add(alias);
            }
        }

        _partyAliases.Sort();
    }

    /// <summary>Removes adjacent duplicates from a sorted handle list.</summary>
    private static void CompactDuplicates(List<EntityHandle> handles)
    {
        if (handles.Count < 2)
        {
            return;
        }

        var write = 1;
        for (var read = 1; read < handles.Count; read++)
        {
            if (handles[read] != handles[write - 1])
            {
                handles[write++] = handles[read];
            }
        }

        if (write < handles.Count)
        {
            handles.RemoveRange(write, handles.Count - write);
        }
    }

    /// <summary>Returns whether a sorted list contains a handle.</summary>
    private static bool ContainsSorted(List<EntityHandle> handles, EntityHandle handle) =>
        handles.BinarySearch(handle) >= 0;

    /// <summary>Inserts a handle into a sorted list when it is absent.</summary>
    private static void InsertSorted(List<EntityHandle> handles, EntityHandle handle)
    {
        var index = handles.BinarySearch(handle);
        if (index < 0)
        {
            handles.Insert(~index, handle);
        }
    }

    /// <summary>Removes a handle from a sorted list when it is present.</summary>
    private static void RemoveSorted(List<EntityHandle> handles, EntityHandle handle)
    {
        var index = handles.BinarySearch(handle);
        if (index >= 0)
        {
            handles.RemoveAt(index);
        }
    }
}
