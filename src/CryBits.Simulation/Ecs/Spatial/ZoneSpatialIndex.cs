using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Ecs.Spatial;

/// <summary>
/// The deterministic spatial index of one zone.
/// </summary>
/// <remarks>
/// <para>
/// The index owns two explicit structures. <c>ChunkBuckets</c> maps a <see cref="ChunkCoord"/> to the
/// handles of the entities whose tile falls in that chunk, kept sorted ascending. <c>TileOccupancy</c>
/// maps a map and tile to the handle of the single collidable entity that blocks it.
/// </para>
/// <para>
/// The index is never updated by a constructor subscription or a world hook. Spawn, despawn, and
/// movement systems call <see cref="Add"/>, <see cref="Remove"/>, and <see cref="Move"/> explicitly,
/// so a bypass is visible at the call site instead of leaving silent stale entries.
/// </para>
/// <para>
/// Every query returns handles in ascending order regardless of insertion or removal history, and
/// regardless of how the internal storage grew. The index holds no static state and belongs to
/// exactly one zone.
/// </para>
/// </remarks>
public sealed class ZoneSpatialIndex
{
    /// <summary>Orders occupancy keys so an invariant failure names the same leaked tile every run.</summary>
    private static readonly Comparer<OccupancyKey> OccupancyOrder = Comparer<OccupancyKey>.Create(
        static (left, right) =>
        {
            var comparison = left.Map.Value.CompareTo(right.Map.Value);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.Tile.X.CompareTo(right.Tile.X);
            return comparison != 0 ? comparison : left.Tile.Y.CompareTo(right.Tile.Y);
        }
    );

    private readonly Dictionary<ChunkCoord, Bucket> _buckets = [];
    private readonly Dictionary<EntityHandle, Entry> _entries = [];
    private readonly Dictionary<OccupancyKey, EntityHandle> _occupancy = [];
    private EntityHandle[] _mapScratch = [];

    /// <summary>The number of indexed entities, collidable or not.</summary>
    public int Count => _entries.Count;

    /// <summary>Adds an entity to the chunk of its tile, and to tile occupancy when it is collidable.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <param name="position">The current authoritative position of the entity.</param>
    /// <param name="collidable">Whether the entity blocks other entities from entering its tile.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> is <see cref="EntityHandle.None"/>.</exception>
    /// <exception cref="InvalidOperationException">The handle is already indexed.</exception>
    /// <remarks>
    /// Registering a collidable entity on a tile that another collidable entity already blocks is an
    /// invariant failure: it throws in debug builds. In release builds the existing occupant keeps the
    /// tile, a warning is traced, and the incoming entity is indexed as non-blocking, so a tile never
    /// has two occupants and <see cref="Validate"/> keeps holding.
    /// </remarks>
    public void Add(EntityHandle handle, in Position position, bool collidable)
    {
        if (handle.IsNone)
        {
            throw new ArgumentException("The entity handle must not be none.", nameof(handle));
        }

        if (_entries.ContainsKey(handle))
        {
            throw new InvalidOperationException($"The entity {handle} is already indexed.");
        }

        var chunk = ChunkCoord.FromTile(position.Tile);
        var key = new OccupancyKey(position.Map, position.Tile);
        var blocks =
            collidable && (!_occupancy.ContainsKey(key) || TryClaimOccupiedTile(handle, position.Map, position.Tile));

        GetOrCreateBucket(chunk).Add(handle);
        if (blocks)
        {
            _occupancy[key] = handle;
        }

        _entries.Add(handle, new Entry(position.Map, position.Tile, chunk, blocks));
    }

    /// <summary>Removes an indexed entity from its chunk and, when collidable, from tile occupancy.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <exception cref="InvalidOperationException">The handle is not indexed.</exception>
    public void Remove(EntityHandle handle)
    {
        if (!_entries.TryGetValue(handle, out var entry))
        {
            throw new InvalidOperationException($"The entity {handle} is not indexed.");
        }

        RemoveFromBucket(handle, entry.Chunk);
        if (entry.Collidable)
        {
            _occupancy.Remove(new OccupancyKey(entry.Map, entry.Tile));
        }

        _entries.Remove(handle);
    }

    /// <summary>Moves an indexed entity from its old position to its new position.</summary>
    /// <param name="handle">The handle of the entity.</param>
    /// <param name="oldPosition">The position the index currently holds for the entity.</param>
    /// <param name="newPosition">The position the entity is moving to.</param>
    /// <param name="collidable">Whether the entity blocks other entities at its new position.</param>
    /// <exception cref="InvalidOperationException">
    /// The handle is not indexed, or <paramref name="oldPosition"/> does not match the indexed position.
    /// </exception>
    /// <remarks>
    /// The chunk bucket only changes when the chunk changes. Tile occupancy changes when the map, the
    /// tile, or collidability changes, and the release is the exact mirror of the claim: an entity that
    /// stops blocking on its own tile frees that tile in the same call, so a same-tile demote never
    /// leaves a stale blocker behind. Moving onto a tile that another collidable entity already blocks
    /// is an invariant failure: it throws in debug builds. In release builds the existing occupant keeps
    /// the tile, a warning is traced, and the mover is indexed as non-blocking.
    /// </remarks>
    public void Move(EntityHandle handle, in Position oldPosition, in Position newPosition, bool collidable)
    {
        if (!_entries.TryGetValue(handle, out var entry))
        {
            throw new InvalidOperationException($"The entity {handle} is not indexed.");
        }

        if (entry.Map != oldPosition.Map || entry.Tile != oldPosition.Tile)
        {
            throw new InvalidOperationException(
                $"The old position {oldPosition.Map} {oldPosition.Tile} does not match the indexed position {entry.Map} {entry.Tile} of {handle}."
            );
        }

        var newChunk = ChunkCoord.FromTile(newPosition.Tile);
        var newKey = new OccupancyKey(newPosition.Map, newPosition.Tile);
        var tileChanged = entry.Map != newPosition.Map || entry.Tile != newPosition.Tile;

        var blocks = collidable;
        if (collidable && (tileChanged || !entry.Collidable))
        {
            blocks = !_occupancy.ContainsKey(newKey) || TryClaimOccupiedTile(handle, newPosition.Map, newPosition.Tile);
        }

        if (entry.Chunk != newChunk)
        {
            RemoveFromBucket(handle, entry.Chunk);
            GetOrCreateBucket(newChunk).Add(handle);
        }

        if (entry.Collidable && (tileChanged || !blocks))
        {
            _occupancy.Remove(new OccupancyKey(entry.Map, entry.Tile));
        }

        if (blocks && (tileChanged || !entry.Collidable))
        {
            _occupancy[newKey] = handle;
        }

        _entries[handle] = new Entry(newPosition.Map, newPosition.Tile, newChunk, blocks);
    }

    /// <summary>Gets the sorted handles whose tile falls in one chunk.</summary>
    /// <param name="chunk">The chunk to query.</param>
    /// <returns>
    /// The handles in ascending order, or an empty span when the chunk has no entity. The span is
    /// valid until the next mutation of this index.
    /// </returns>
    public ReadOnlySpan<EntityHandle> QueryChunk(ChunkCoord chunk) =>
        _buckets.TryGetValue(chunk, out var bucket) ? bucket.Handles : [];

    /// <summary>Gets the sorted handles of one map whose tile falls in one chunk.</summary>
    /// <param name="map">The map to query.</param>
    /// <param name="chunk">The chunk to query.</param>
    /// <returns>
    /// The handles of <paramref name="map"/> in ascending order, or an empty span when the chunk holds
    /// no entity of that map.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Chunk buckets are shared by every map in the zone, so the unscoped <see cref="QueryChunk(ChunkCoord)"/>
    /// returns handles of adjacent maps that happen to share tile coordinates. This overload narrows the
    /// answer to one map.
    /// </para>
    /// <para>
    /// The span is backed by a buffer the index reuses, so it is valid only until the next map-scoped
    /// chunk query or the next mutation. Copy it when it has to outlive either.
    /// </para>
    /// </remarks>
    public ReadOnlySpan<EntityHandle> QueryChunk(MapId map, ChunkCoord chunk)
    {
        if (!_buckets.TryGetValue(chunk, out var bucket))
        {
            return [];
        }

        var handles = bucket.Handles;
        if (_mapScratch.Length < handles.Length)
        {
            _mapScratch = new EntityHandle[handles.Length];
        }

        var write = 0;
        for (var i = 0; i < handles.Length; i++)
        {
            var handle = handles[i];
            if (_entries[handle].Map == map)
            {
                _mapScratch[write++] = handle;
            }
        }

        return _mapScratch.AsSpan(0, write);
    }

    /// <summary>Collects the sorted handles whose tile is inside a tile rectangle.</summary>
    /// <param name="bounds">The half-open tile bounds to query.</param>
    /// <param name="results">The list that receives the handles. Its previous content is replaced.</param>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <remarks>The results are ascending by handle, independent of bucket iteration order.</remarks>
#pragma warning disable CA1002 // The query reuses the caller's list buffer; no allocation per tick.
    public void QueryAabb(TileRect bounds, List<EntityHandle> results) => QueryAabbCore(null, bounds, results);
#pragma warning restore CA1002

    /// <summary>Collects the sorted handles of one map whose tile is inside a tile rectangle.</summary>
    /// <param name="map">The map to query.</param>
    /// <param name="bounds">The half-open tile bounds to query.</param>
    /// <param name="results">The list that receives the handles. Its previous content is replaced.</param>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Bounds are tile coordinates, which adjacent maps can share; this overload excludes every other
    /// map of the zone. Results are ascending by handle.
    /// </remarks>
#pragma warning disable CA1002 // The query reuses the caller's list buffer; no allocation per tick.
    public void QueryAabb(MapId map, TileRect bounds, List<EntityHandle> results) =>
        QueryAabbCore(map, bounds, results);
#pragma warning restore CA1002

    /// <summary>Collects the sorted handles whose tile is within a square radius of a centre tile.</summary>
    /// <param name="center">The centre tile, included in the query.</param>
    /// <param name="radiusTiles">The radius in tiles, measured as a Chebyshev distance.</param>
    /// <param name="results">The list that receives the handles. Its previous content is replaced.</param>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="radiusTiles"/> is negative.</exception>
    /// <remarks>
    /// The radius is square, not circular: a tile is included when both coordinate deltas are at most
    /// <paramref name="radiusTiles"/>. Results are ascending by handle.
    /// </remarks>
#pragma warning disable CA1002 // The query reuses the caller's list buffer; no allocation per tick.
    public void QueryRadius(TilePosition center, int radiusTiles, List<EntityHandle> results) =>
        QueryRadiusCore(null, center, radiusTiles, results);
#pragma warning restore CA1002

    /// <summary>Collects the sorted handles of one map within a square radius of a centre tile.</summary>
    /// <param name="map">The map to query.</param>
    /// <param name="center">The centre tile, included in the query.</param>
    /// <param name="radiusTiles">The radius in tiles, measured as a Chebyshev distance.</param>
    /// <param name="results">The list that receives the handles. Its previous content is replaced.</param>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="radiusTiles"/> is negative.</exception>
    /// <remarks>
    /// The radius is square, not circular, and only tiles of <paramref name="map"/> are considered, so a
    /// neighbouring map that shares tile coordinates is never returned. Results are ascending by handle.
    /// </remarks>
#pragma warning disable CA1002 // The query reuses the caller's list buffer; no allocation per tick.
    public void QueryRadius(MapId map, TilePosition center, int radiusTiles, List<EntityHandle> results) =>
        QueryRadiusCore(map, center, radiusTiles, results);
#pragma warning restore CA1002

    /// <summary>Finds the collidable entity that blocks a tile on a map.</summary>
    /// <param name="map">The map to test.</param>
    /// <param name="tile">The tile to test.</param>
    /// <returns>The blocking handle, or <see langword="null"/> when the tile is free.</returns>
    public EntityHandle? FindBlockingEntity(MapId map, TilePosition tile) =>
        _occupancy.TryGetValue(new OccupancyKey(map, tile), out var handle) ? handle : null;

    /// <summary>Removes every chunk bucket, index entry, and occupancy entry.</summary>
    public void Clear()
    {
        _buckets.Clear();
        _entries.Clear();
        _occupancy.Clear();
    }

    /// <summary>Checks the index against the authoritative world state.</summary>
    /// <param name="world">The world the index belongs to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The index and the world disagree.</exception>
    /// <remarks>
    /// <para>
    /// Every indexed entity must be alive, own a <see cref="Position"/>, and sit in the chunk bucket of
    /// that position. Every collidable entity must own its tile in occupancy, and no non-collidable
    /// entity may occupy a tile. Every occupancy value must resolve to an indexed, collidable entry on
    /// exactly that map and tile, so a leaked or dead occupancy entry is caught even when no live entity
    /// points at it. Every positioned entity in the world must be indexed.
    /// </para>
    /// <para>
    /// This is a debug invariant, not a hot-path check: it walks every indexed entity, every occupancy
    /// entry, and every live entity, and it scans handles and occupancy keys in ascending order so the
    /// reported failure is deterministic.
    /// </para>
    /// </remarks>
    public void Validate(World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (_entries.Count > 0)
        {
            var handles = new EntityHandle[_entries.Count];
            _entries.Keys.CopyTo(handles, 0);
            Array.Sort(handles);

            for (var i = 0; i < handles.Length; i++)
            {
                ValidateEntry(world, handles[i]);
            }
        }

        if (_occupancy.Count > 0)
        {
            var keys = new OccupancyKey[_occupancy.Count];
            _occupancy.Keys.CopyTo(keys, 0);
            Array.Sort(keys, OccupancyOrder);

            for (var i = 0; i < keys.Length; i++)
            {
                ValidateOccupancy(keys[i], _occupancy[keys[i]]);
            }
        }

        if (!world.Components.TryGet<Position>(out var positions))
        {
            return;
        }

        foreach (var handle in world.Entities.Alive())
        {
            if (positions.Has(handle) && !_entries.ContainsKey(handle))
            {
                throw new InvalidOperationException(
                    $"The positioned entity {handle} is missing from the spatial index."
                );
            }
        }
    }

    /// <summary>Builds the inclusive tile rectangle covered by a square radius.</summary>
    /// <exception cref="OverflowException">The rectangle is outside the <see cref="int"/> range.</exception>
    private static TileRect ToBounds(TilePosition center, int radiusTiles)
    {
        var size = checked((radiusTiles * 2) + 1);
        var x = checked(center.X - radiusTiles);
        var y = checked(center.Y - radiusTiles);

        _ = x + size;
        _ = y + size;

        return new TileRect(x, y, size, size);
    }

    /// <summary>Implements a rectangle query, optionally narrowed to one map.</summary>
    private void QueryAabbCore(MapId? map, TileRect bounds, List<EntityHandle> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();

        if (bounds.IsEmpty)
        {
            return;
        }

        Collect(bounds, results);
        FilterByTile(bounds, map, results);
        results.Sort();
    }

    /// <summary>Implements a square-radius query, optionally narrowed to one map.</summary>
    private void QueryRadiusCore(MapId? map, TilePosition center, int radiusTiles, List<EntityHandle> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentOutOfRangeException.ThrowIfNegative(radiusTiles);

        results.Clear();

        var bounds = ToBounds(center, radiusTiles);
        Collect(bounds, results);

        var write = 0;
        for (var read = 0; read < results.Count; read++)
        {
            var handle = results[read];
            var entry = _entries[handle];
            if (map is { } expectedMap && entry.Map != expectedMap)
            {
                continue;
            }

            var tile = entry.Tile;
            var dx = tile.X - (long)center.X;
            var dy = tile.Y - (long)center.Y;
            if (dx is < 0 ? -dx > radiusTiles : dx > radiusTiles)
            {
                continue;
            }

            if (dy is < 0 ? -dy > radiusTiles : dy > radiusTiles)
            {
                continue;
            }

            results[write++] = handle;
        }

        if (write < results.Count)
        {
            results.RemoveRange(write, results.Count - write);
        }

        results.Sort();
    }

    /// <summary>Verifies one indexed entry against the world and against the bucket and occupancy maps.</summary>
    private void ValidateEntry(World world, EntityHandle handle)
    {
        var entry = _entries[handle];

        if (!world.Entities.IsAlive(handle))
        {
            throw new InvalidOperationException($"The indexed entity {handle} is not alive.");
        }

        if (!world.Components.TryGet<Position>(out var positions) || !positions.Has(handle))
        {
            throw new InvalidOperationException($"The indexed entity {handle} has no Position.");
        }

        var position = positions.Read(handle);
        if (position.Map != entry.Map || position.Tile != entry.Tile)
        {
            throw new InvalidOperationException(
                $"The indexed position {entry.Map} {entry.Tile} of {handle} is stale; the world has {position.Map} {position.Tile}."
            );
        }

        var chunk = ChunkCoord.FromTile(position.Tile);
        if (chunk != entry.Chunk || !_buckets.TryGetValue(chunk, out var bucket) || bucket.IndexOf(handle) < 0)
        {
            throw new InvalidOperationException($"The entity {handle} is missing from the chunk bucket {chunk}.");
        }

        var occupiedByThis =
            _occupancy.TryGetValue(new OccupancyKey(position.Map, position.Tile), out var occupant)
            && occupant == handle;

        if (entry.Collidable && !occupiedByThis)
        {
            throw new InvalidOperationException(
                $"The collidable entity {handle} is missing from the occupancy of {position.Map} {position.Tile}."
            );
        }

        if (!entry.Collidable && occupiedByThis)
        {
            throw new InvalidOperationException(
                $"The non-collidable entity {handle} occupies {position.Map} {position.Tile}."
            );
        }
    }

    /// <summary>Verifies one occupancy entry against the entries map.</summary>
    /// <exception cref="InvalidOperationException">The occupancy points at a missing, non-collidable, or moved entity.</exception>
    private void ValidateOccupancy(OccupancyKey key, EntityHandle handle)
    {
        if (!_entries.TryGetValue(handle, out var entry))
        {
            throw new InvalidOperationException(
                $"The occupancy of {key.Map} {key.Tile} points at {handle}, which is not indexed."
            );
        }

        if (!entry.Collidable)
        {
            throw new InvalidOperationException(
                $"The occupancy of {key.Map} {key.Tile} points at the non-collidable entity {handle}."
            );
        }

        if (entry.Map != key.Map || entry.Tile != key.Tile)
        {
            throw new InvalidOperationException(
                $"The occupancy of {key.Map} {key.Tile} points at {handle}, which is indexed at {entry.Map} {entry.Tile}."
            );
        }
    }

    /// <summary>Appends every handle whose chunk intersects the bounds.</summary>
    /// <remarks>
    /// Chunk granularity is coarser than tile granularity, so the caller still has to filter by tile.
    /// Chunk iteration is ascending on both axes, which keeps the work independent of dictionary order.
    /// </remarks>
    private void Collect(TileRect bounds, List<EntityHandle> results)
    {
        var min = ChunkCoord.FromTile(new TilePosition(bounds.X, bounds.Y));
        var max = ChunkCoord.FromTile(new TilePosition(bounds.Right - 1, bounds.Bottom - 1));

        for (var y = min.Y; ; y++)
        {
            for (var x = min.X; ; x++)
            {
                if (_buckets.TryGetValue(new ChunkCoord(x, y), out var bucket))
                {
                    var handles = bucket.Handles;
                    for (var i = 0; i < handles.Length; i++)
                    {
                        results.Add(handles[i]);
                    }
                }

                if (x == max.X)
                {
                    break;
                }
            }

            if (y == max.Y)
            {
                break;
            }
        }
    }

    /// <summary>Drops the collected handles whose tile lies outside the bounds, or outside the map.</summary>
    private void FilterByTile(TileRect bounds, MapId? map, List<EntityHandle> results)
    {
        var write = 0;
        for (var read = 0; read < results.Count; read++)
        {
            var handle = results[read];
            if (
                !_entries.TryGetValue(handle, out var entry)
                || !bounds.Contains(entry.Tile)
                || (map is { } expectedMap && entry.Map != expectedMap)
            )
            {
                continue;
            }

            results[write++] = handle;
        }

        if (write < results.Count)
        {
            results.RemoveRange(write, results.Count - write);
        }
    }

    /// <summary>Returns the bucket for a chunk, creating it when it does not exist yet.</summary>
    private Bucket GetOrCreateBucket(ChunkCoord chunk)
    {
        if (_buckets.TryGetValue(chunk, out var bucket))
        {
            return bucket;
        }

        bucket = new Bucket();
        _buckets.Add(chunk, bucket);
        return bucket;
    }

    /// <summary>Removes a handle from the bucket of a chunk and drops the bucket when it becomes empty.</summary>
    private void RemoveFromBucket(EntityHandle handle, ChunkCoord chunk)
    {
        if (!_buckets.TryGetValue(chunk, out var bucket))
        {
            throw new InvalidOperationException($"The chunk bucket {chunk} is missing for {handle}.");
        }

        bucket.Remove(handle);
        if (bucket.Count == 0)
        {
            _buckets.Remove(chunk);
        }
    }

    /// <summary>Decides whether an entity may take a tile that another entity already blocks.</summary>
    /// <returns>
    /// <see langword="true"/> when the caller may take the tile; <see langword="false"/> when the existing
    /// occupant keeps it.
    /// </returns>
    /// <exception cref="InvalidOperationException">Always thrown in debug builds.</exception>
    /// <remarks>
    /// A duplicate occupancy is an invariant failure. Debug builds stop at the offending call. Release
    /// builds keep the existing occupant, trace a warning, and index the incoming entity as non-blocking,
    /// so a tile has exactly one occupant and the <see cref="Validate"/> invariant still holds.
    /// </remarks>
    private static bool TryClaimOccupiedTile(EntityHandle handle, MapId map, TilePosition tile)
    {
#if DEBUG
        throw new InvalidOperationException(
            $"The collidable entity {handle} cannot occupy {map} {tile}: the tile is already occupied."
        );
#else
        System.Diagnostics.Trace.TraceWarning(
            $"Duplicate tile occupancy at map {map.Value} tile {tile.X},{tile.Y}; the existing occupant is kept and {handle} is indexed as non-blocking."
        );
        return false;
#endif
    }

    /// <summary>The immutable placement and chunk the index holds for one entity.</summary>
    private readonly record struct Entry(MapId Map, TilePosition Tile, ChunkCoord Chunk, bool Collidable);

    /// <summary>The identity of one occupied map tile.</summary>
    private readonly record struct OccupancyKey(MapId Map, TilePosition Tile);

    /// <summary>A chunk bucket with handles kept sorted ascending.</summary>
    private sealed class Bucket
    {
        private EntityHandle[] _handles = [];

        /// <summary>Gets the sorted handles of this bucket.</summary>
        public ReadOnlySpan<EntityHandle> Handles => _handles.AsSpan(0, Count);

        /// <summary>Gets the number of handles in this bucket.</summary>
        public int Count { get; private set; }

        /// <summary>Inserts a handle while keeping ascending order.</summary>
        /// <exception cref="InvalidOperationException">The handle is already present.</exception>
        public void Add(EntityHandle handle)
        {
            var index = Array.BinarySearch(_handles, 0, Count, handle);
            if (index >= 0)
            {
                throw new InvalidOperationException($"The handle {handle} is already in the chunk bucket.");
            }

            var insert = ~index;
            if (Count == _handles.Length)
            {
                var capacity = _handles.Length == 0 ? 4 : (int)Math.Min((long)_handles.Length * 2, Array.MaxLength);
                Array.Resize(ref _handles, capacity);
            }

            if (insert < Count)
            {
                Array.Copy(_handles, insert, _handles, insert + 1, Count - insert);
            }

            _handles[insert] = handle;
            Count++;
        }

        /// <summary>Removes a handle while keeping ascending order.</summary>
        /// <exception cref="InvalidOperationException">The handle is not present.</exception>
        public void Remove(EntityHandle handle)
        {
            var index = Array.BinarySearch(_handles, 0, Count, handle);
            if (index < 0)
            {
                throw new InvalidOperationException($"The handle {handle} is not in the chunk bucket.");
            }

            if (index < Count - 1)
            {
                Array.Copy(_handles, index + 1, _handles, index, Count - index - 1);
            }

            _handles[--Count] = default;
        }

        /// <summary>Finds the position of a handle in this bucket, or a negative value when absent.</summary>
        public int IndexOf(EntityHandle handle) => Array.BinarySearch(_handles, 0, Count, handle);
    }
}
