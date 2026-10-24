using System.Runtime.InteropServices;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Protocol.Snapshots;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Server.Interest;

/// <summary>
/// Everything one observer sees and everything it has acknowledged.
/// </summary>
/// <remarks>
/// <para>
/// The observer is the per-session half of interest management. It owns the zone it observes, its
/// cached chunk square, the party extension ring, its alias table, the acknowledgements a baseline
/// needs, and the bandwidth budget. The entity set is recomputed by <see cref="InterestManager"/>
/// on the tick thread only.
/// </para>
/// <para>
/// <see cref="Entered"/> and <see cref="Left"/> are the spawn and despawn sets the next snapshot
/// must carry. They are spans over buffers reused by the next query, so the replication step must
/// consume them before querying again.
/// </para>
/// <para>
/// The instance is not thread-safe. It is mutated only by the tick thread that owns the observer;
/// the session actor reports acknowledgements and slow-client state through
/// <see cref="InterestManager"/> or directly on the tick hand-off.
/// </para>
/// </remarks>
public sealed class ObserverInterest : ISnapshotObserver
{
    private List<EntityHandle> _current = [];
    private List<EntityHandle> _next = [];
    private readonly List<EntityHandle> _entered = [];
    private readonly List<EntityHandle> _left = [];
    private readonly List<EntityHandle> _unaliased = [];
    private readonly List<EntityHandle> _party = [];
    private readonly List<WireEntityId> _partyAliases = [];
    private ChunkCoord[] _visibleChunks;
    private ChunkCoord[] _partyChunks;
    private int _visibleChunkCount;
    private int _partyChunkCount;
    private InterestRecomputeReason _pending = InterestRecomputeReason.Initial;
    private ZoneInterest? _zone;
    private ContentRevision _contentRevision;
    private uint _lastAckedSnapshot;
    private uint _lastAckedInput;

    /// <summary>Creates the interest state of one observer.</summary>
    /// <param name="session">The session the observer belongs to.</param>
    /// <param name="zone">The zone engine the observer starts in.</param>
    /// <param name="localPlayer">The observer's own entity handle.</param>
    /// <param name="position">The observer's authoritative placement.</param>
    /// <param name="policy">The visibility policy.</param>
    /// <param name="aliasCapacity">The maximum number of live aliases.</param>
    internal ObserverInterest(
        SessionId session,
        ZoneInterest zone,
        EntityHandle localPlayer,
        Position position,
        InterestPolicy policy,
        int aliasCapacity)
    {
        ArgumentNullException.ThrowIfNull(zone);

        Session = session;
        LocalPlayerHandle = localPlayer;
        Position = position;
        Policy = policy;
        CenterChunk = ChunkCoord.FromTile(position.Tile);
        Zone = zone.Zone;
        _zone = zone;
        Aliases = new ObserverAliasTable(aliasCapacity);
        _visibleChunks = new ChunkCoord[policy.VisibleChunkCount];
        _partyChunks = new ChunkCoord[policy.PartyRingCount];
    }

    /// <summary>The session the observer belongs to.</summary>
    public SessionId Session { get; }

    /// <summary>The zone the observer currently observes, or <see cref="ZoneId.Empty"/> when none.</summary>
    public ZoneId Zone { get; private set; }

    /// <summary>The observer's authoritative placement.</summary>
    public Position Position { get; private set; }

    /// <summary>The chunk containing the observer; updated by the last recompute.</summary>
    public ChunkCoord CenterChunk { get; private set; }

    /// <summary>The policy used for the current chunk set.</summary>
    public InterestPolicy Policy { get; private set; }

    /// <summary>The content revision the current chunk set was computed against.</summary>
    public ContentRevision ContentRevision => _contentRevision;

    /// <summary>The session-scoped alias bindings of this observer.</summary>
    public ObserverAliasTable Aliases { get; }

    /// <summary>The observer's own entity handle.</summary>
    public EntityHandle LocalPlayerHandle { get; private set; }

    /// <summary>The base chunk square, ascending on Y then X.</summary>
    public ReadOnlySpan<ChunkCoord> VisibleChunks => _visibleChunks.AsSpan(0, _visibleChunkCount);

    /// <summary>The number of chunks in the base square.</summary>
    public int VisibleChunkCount => _visibleChunkCount;

    /// <summary>The party extension ring, ascending on Y then X; empty when party visibility is off.</summary>
    public ReadOnlySpan<ChunkCoord> PartyChunks => _partyChunks.AsSpan(0, _partyChunkCount);

    /// <summary>The number of chunks in the party extension ring.</summary>
    public int PartyChunkCount => _partyChunkCount;

    /// <summary>The number of entities in the current interest set.</summary>
    public int VisibleEntityCount => _current.Count;

    /// <summary>Entities that entered the interest set in the last query, ascending by entity index.</summary>
    public ReadOnlySpan<EntityHandle> Entered => CollectionsMarshal.AsSpan(_entered);

    /// <summary>Entities that left the interest set in the last query, ascending by entity index.</summary>
    public ReadOnlySpan<EntityHandle> Left => CollectionsMarshal.AsSpan(_left);

    /// <summary>Visible entities that have no alias because the table is full.</summary>
    public int UnaliasedCount => _unaliased.Count;

    /// <summary>The reason the chunk set was recomputed by the last query, or <see cref="InterestRecomputeReason.None"/>.</summary>
    public InterestRecomputeReason LastRecompute { get; private set; } = InterestRecomputeReason.Initial;

    /// <summary>The last snapshot sequence the client acknowledged, or zero when none.</summary>
    public uint LastAckedSnapshot => _lastAckedSnapshot;

    /// <summary>The last input sequence the client acknowledged, or zero when none.</summary>
    public uint LastAckedInput => _lastAckedInput;

    /// <summary>Returns whether the client acknowledged a snapshot.</summary>
    public bool HasAckedSnapshot => _lastAckedSnapshot != 0;

    /// <summary>The snapshot bandwidth budget of this observer.</summary>
    public SnapshotBandwidthPolicy Budget => Policy.Budget;

    /// <summary>The budget actually available: the slow-client budget when the client lags.</summary>
    public int EffectiveBudgetBytes =>
        IsSlowClient ? Budget.SlowClientBytes : Budget.MaxSnapshotBytes;

    /// <summary>Whether the observer is on the reduced snapshot budget.</summary>
    public bool IsSlowClient { get; private set; }

    /// <summary>The last measured inbound bandwidth in bytes per second, or zero when unknown.</summary>
    public long BytesPerSecond { get; private set; }

    /// <summary>The alias of the observer's own player, or <see cref="WireEntityId.None"/> when not visible.</summary>
    public WireEntityId LocalPlayer =>
        Aliases.TryGetAlias(LocalPlayerHandle, out var alias) ? alias : WireEntityId.None;

    /// <summary>The aliases of the party members that are currently visible, ascending.</summary>
    public IReadOnlyCollection<WireEntityId> Party => _partyAliases;

    /// <summary>The aliases the observer currently knows about, ascending.</summary>
    public IReadOnlyCollection<WireEntityId> KnownEntities => Aliases.LiveAliases;

    /// <summary>Records an acknowledged snapshot sequence.</summary>
    /// <param name="sequence">The acknowledged sequence.</param>
    /// <returns><see langword="true"/> when the acknowledgement advanced the baseline.</returns>
    public bool AcknowledgeSnapshot(uint sequence)
    {
        if (sequence == 0 || sequence <= _lastAckedSnapshot)
        {
            return false;
        }

        _lastAckedSnapshot = sequence;
        return true;
    }

    /// <summary>Records an acknowledged input sequence.</summary>
    /// <param name="sequence">The acknowledged sequence.</param>
    /// <returns><see langword="true"/> when the acknowledgement advanced the baseline.</returns>
    public bool AcknowledgeInput(uint sequence)
    {
        if (sequence == 0 || sequence <= _lastAckedInput)
        {
            return false;
        }

        _lastAckedInput = sequence;
        return true;
    }

    /// <summary>Records whether the observer is on the reduced snapshot budget.</summary>
    /// <param name="slowClient">Whether the client is slow.</param>
    public void SetSlowClient(bool slowClient) => IsSlowClient = slowClient;

    /// <summary>Records the measured inbound bandwidth.</summary>
    /// <param name="bytesPerSecond">The sample; negative values are ignored.</param>
    public void RecordBandwidth(long bytesPerSecond)
    {
        if (bytesPerSecond >= 0)
        {
            BytesPerSecond = bytesPerSecond;
        }
    }

    /// <summary>Returns whether an entity is in the current interest set.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <returns><see langword="true"/> when the entity is visible.</returns>
    public bool Contains(EntityHandle handle) => _current.BinarySearch(handle) >= 0;

    /// <summary>Returns whether a handle belongs to the observer's party.</summary>
    /// <param name="handle">The entity handle.</param>
    /// <returns><see langword="true"/> when the handle was reported as a party member.</returns>
    public bool IsPartyMember(EntityHandle handle) => _party.BinarySearch(handle) >= 0;

    /// <summary>Returns the chunk distance between the observer and an alias's entity.</summary>
    /// <param name="id">The session-scoped alias.</param>
    /// <returns>
    /// The Chebyshev chunk distance, zero for the observer's own chunk, or <see cref="int.MaxValue"/>
    /// when the alias or its position is unknown.
    /// </returns>
    public int DistanceChunks(WireEntityId id)
    {
        if (!Aliases.TryResolve(id, out var handle) || _zone is null)
        {
            return int.MaxValue;
        }

        return _zone.TryGetChunk(handle, out var chunk)
            ? InterestChunks.Distance(CenterChunk, chunk)
            : int.MaxValue;
    }

    /// <summary>Replaces the observer's placement.</summary>
    /// <param name="position">The new authoritative placement.</param>
    internal void SetPosition(in Position position)
    {
        var previous = ChunkCoord.FromTile(Position.Tile);
        var changedMap = Position.Map != position.Map;
        Position = position;

        if (changedMap || ChunkCoord.FromTile(position.Tile) != previous)
        {
            _pending |= InterestRecomputeReason.ChunkBoundary;
        }
    }

    /// <summary>Replaces the observer's own entity handle.</summary>
    /// <param name="handle">The new handle.</param>
    internal void SetLocalPlayer(EntityHandle handle) => LocalPlayerHandle = handle;

    /// <summary>Replaces the visibility policy.</summary>
    /// <param name="policy">The new policy.</param>
    internal void SetPolicy(InterestPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (Policy == policy)
        {
            return;
        }

        Policy = policy;
        if (_visibleChunks.Length < policy.VisibleChunkCount)
        {
            _visibleChunks = new ChunkCoord[policy.VisibleChunkCount];
        }

        if (_partyChunks.Length < policy.PartyRingCount)
        {
            _partyChunks = new ChunkCoord[policy.PartyRingCount];
        }

        _pending |= InterestRecomputeReason.Policy;
    }

    /// <summary>Replaces the party membership.</summary>
    /// <param name="party">The party member handles; duplicates are ignored.</param>
    internal void SetParty(ReadOnlySpan<EntityHandle> party)
    {
        var normalized = party.ToArray();
        Array.Sort(normalized);
        var unique = 0;
        for (var i = 0; i < normalized.Length; i++)
        {
            if (normalized[i].IsNone)
            {
                continue;
            }

            if (unique == 0 || normalized[unique - 1] != normalized[i])
            {
                normalized[unique++] = normalized[i];
            }
        }

        if (unique == _party.Count)
        {
            var same = true;
            for (var i = 0; i < unique; i++)
            {
                if (_party[i] != normalized[i])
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

        _party.Clear();
        for (var i = 0; i < unique; i++)
        {
            _party.Add(normalized[i]);
        }

        _pending |= InterestRecomputeReason.Party;
    }

    /// <summary>Replaces the content revision the interest was computed against.</summary>
    /// <param name="revision">The revision pinned for the tick.</param>
    internal void SetContentRevision(ContentRevision revision)
    {
        if (_contentRevision == revision)
        {
            return;
        }

        _contentRevision = revision;
        _pending |= InterestRecomputeReason.ContentRevision;
    }

    /// <summary>Releases every alias and chunk before the observer joins another zone.</summary>
    /// <param name="zone">The zone engine the observer moves to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    internal void Reset(ZoneInterest zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        _zone = zone;
        Zone = zone.Zone;
        Aliases.Clear();
        _current.Clear();
        _next.Clear();
        _entered.Clear();
        _left.Clear();
        _unaliased.Clear();
        _party.Clear();
        _partyAliases.Clear();
        _visibleChunkCount = 0;
        _partyChunkCount = 0;
        _pending |= InterestRecomputeReason.ZoneChange;
    }

    /// <summary>Recomputes the chunk set when a trigger fired, and records why.</summary>
    /// <param name="zone">The engine of the observer's current zone.</param>
    internal void RecomputeChunks(ZoneInterest zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        _zone = zone;
        if (_pending == InterestRecomputeReason.None)
        {
            LastRecompute = InterestRecomputeReason.None;
            return;
        }

        _visibleChunkCount = zone.ComputeVisibleChunks(Position, Policy.RadiusChunks, _visibleChunks);
        _partyChunkCount = Policy.PartyExtensionChunks == 0
            ? 0
            : zone.ComputePartyChunks(
                Position,
                Policy.RadiusChunks,
                Policy.PartyExtensionChunks,
                _partyChunks);
        CenterChunk = ChunkCoord.FromTile(Position.Tile);
        LastRecompute = _pending;
        _pending = InterestRecomputeReason.None;
    }

    /// <summary>The buffer the manager fills with the next interest set, ascending.</summary>
    internal List<EntityHandle> NextEntities => _next;

    /// <summary>The current interest set, ascending.</summary>
    internal List<EntityHandle> CurrentEntities => _current;

    /// <summary>
    /// Diffs the freshly queried set against the previous one, releases departed aliases, assigns
    /// deterministic aliases to new entities, and swaps the sets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both sets are sorted ascending by entity index, so the diff needs no hashing. Departed
    /// aliases are released before new ones are assigned, which lets a departing alias be reused in
    /// the same tick without ever handing out a still-live alias.
    /// </para>
    /// <para>
    /// An entity that stays visible but was unaliased because the table was full becomes
    /// <see cref="Entered"/> when capacity frees up: from the client's perspective it is a new
    /// spawn.
    /// </para>
    /// </remarks>
    internal void CommitView()
    {
        _next.Sort();

        _entered.Clear();
        _left.Clear();

        for (var i = 0; i < _current.Count; i++)
        {
            var handle = _current[i];
            if (!ContainsSorted(_next, handle))
            {
                _left.Add(handle);
            }
        }

        for (var i = 0; i < _left.Count; i++)
        {
            Aliases.Release(_left[i]);
        }

        for (var i = 0; i < _next.Count; i++)
        {
            var handle = _next[i];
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
        for (var i = 0; i < _next.Count; i++)
        {
            var handle = _next[i];
            var aliased = Aliases.TryGetAlias(handle, out _);
            var wasVisible = ContainsSorted(_current, handle);
            var wasUnaliased = ContainsSorted(_unaliased, handle);
            if (aliased && (!wasVisible || wasUnaliased))
            {
                _entered.Add(handle);
            }
        }

        _unaliased.Clear();
        for (var i = 0; i < _next.Count; i++)
        {
            if (!Aliases.TryGetAlias(_next[i], out _))
            {
                _unaliased.Add(_next[i]);
            }
        }

        (_current, _next) = (_next, _current);
        _next.Clear();
        RefreshPartyAliases();
    }

    /// <summary>Rebuilds the ascending party alias view used by the snapshot planner.</summary>
    private void RefreshPartyAliases()
    {
        _partyAliases.Clear();
        for (var i = 0; i < _party.Count; i++)
        {
            if (Aliases.TryGetAlias(_party[i], out var alias))
            {
                _partyAliases.Add(alias);
            }
        }

        _partyAliases.Sort();
    }

    /// <summary>Returns whether a sorted list contains a handle.</summary>
    private static bool ContainsSorted(List<EntityHandle> handles, EntityHandle handle) =>
        handles.BinarySearch(handle) >= 0;
}
