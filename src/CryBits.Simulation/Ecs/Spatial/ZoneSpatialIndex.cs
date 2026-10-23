using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;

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
    private readonly Dictionary<ChunkCoord, Bucket> _buckets = [];
    private readonly Dictionary<EntityHandle, Entry> _entries = [];
    private readonly Dictionary<OccupancyKey, EntityHandle> _occupancy = [];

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
    /// invariant failure: it throws in debug builds and logs a warning in release builds.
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
        if (collidable && _occupancy.ContainsKey(new OccupancyKey(position.Map, position.Tile)))
        {
            OnDuplicateOccupancy(handle, position.Map, position.Tile);
        }

        GetOrCreateBucket(chunk).Add(handle);
        if (collidable)
        {
            _occupancy[new OccupancyKey(position.Map, position.Tile)] = handle;
        }

        _entries.Add(handle, new Entry(position.Map, position.Tile, chunk, collidable));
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
    /// The chunk bucket only changes when the chunk changes, and tile occupancy only changes when the
    /// map, tile, or collidability changes. Moving onto a tile that another collidable entity already
    /// blocks is an invariant failure: it throws in debug builds and logs a warning in release builds.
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
                $"The old position {oldPosition.Map} {oldPosition.Tile} does not match the indexed position {entry.Map} {entry.Tile} of {handle}.");
        }

        var newChunk = ChunkCoord.FromTile(newPosition.Tile);
        var tileChanged = entry.Map != newPosition.Map || entry.Tile != newPosition.Tile;

        if (collidable && (tileChanged || !entry.Collidable)
            && _occupancy.ContainsKey(new OccupancyKey(newPosition.Map, newPosition.Tile)))
        {
            OnDuplicateOccupancy(handle, newPosition.Map, newPosition.Tile);
        }

        if (entry.Chunk != newChunk)
        {
            RemoveFromBucket(handle, entry.Chunk);
            GetOrCreateBucket(newChunk).Add(handle);
        }

        if (entry.Collidable && tileChanged)
        {
            _occupancy.Remove(new OccupancyKey(entry.Map, entry.Tile));
        }

        if (collidable && (tileChanged || !entry.Collidable))
        {
            _occupancy[new OccupancyKey(newPosition.Map, newPosition.Tile)] = handle;
        }

        _entries[handle] = new Entry(newPosition.Map, newPosition.Tile, newChunk, collidable);
    }

    /// <summary>Gets the sorted handles whose tile falls in one chunk.</summary>
    /// <param name="chunk">The chunk to query.</param>
    /// <returns>
    /// The handles in ascending order, or an empty span when the chunk has no entity. The span is
    /// valid until the next mutation of this index.
    /// </returns>
    public ReadOnlySpan<EntityHandle> QueryChunk(ChunkCoord chunk) =>
        _buckets.TryGetValue(chunk, out var bucket)
            ? bucket.Handles
            : ReadOnlySpan<EntityHandle>.Empty;

    /// <summary>Collects the sorted handles whose tile is inside a tile rectangle.</summary>
    /// <param name="bounds">The half-open tile bounds to query.</param>
    /// <param name="results">The list that receives the handles. Its previous content is replaced.</param>
    /// <exception cref="ArgumentNullException"><paramref name="results"/> is <see langword="null"/>.</exception>
    /// <remarks>The results are ascending by handle, independent of bucket iteration order.</remarks>
    public void QueryAabb(TileRect bounds, List<EntityHandle> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();

        if (bounds.IsEmpty)
        {
            return;
        }

        Collect(bounds, results);
        FilterByTile(bounds, results);
        results.Sort();
    }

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
    public void QueryRadius(TilePosition center, int radiusTiles, List<EntityHandle> results)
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
            var tile = _entries[handle].Tile;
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
    /// entity may occupy a tile. Every positioned entity in the world must be indexed.
    /// </para>
    /// <para>
    /// This is a debug invariant, not a hot-path check: it walks every indexed entity and every live
    /// entity, and it scans indexed handles in ascending order so the reported failure is deterministic.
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

        if (!world.Components.TryGet<Position>(out var positions))
        {
            return;
        }

        foreach (var handle in world.Entities.Alive())
        {
            if (positions.Has(handle) && !_entries.ContainsKey(handle))
            {
                throw new InvalidOperationException(
                    $"The positioned entity {handle} is missing from the spatial index.");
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
                $"The indexed position {entry.Map} {entry.Tile} of {handle} is stale; the world has {position.Map} {position.Tile}.");
        }

        var chunk = ChunkCoord.FromTile(position.Tile);
        if (chunk != entry.Chunk
            || !_buckets.TryGetValue(chunk, out var bucket)
            || bucket.IndexOf(handle) < 0)
        {
            throw new InvalidOperationException(
                $"The entity {handle} is missing from the chunk bucket {chunk}.");
        }

        var occupiedByThis = _occupancy.TryGetValue(new OccupancyKey(position.Map, position.Tile), out var occupant)
            && occupant == handle;

        if (entry.Collidable && !occupiedByThis)
        {
            throw new InvalidOperationException(
                $"The collidable entity {handle} is missing from the occupancy of {position.Map} {position.Tile}.");
        }

        if (!entry.Collidable && occupiedByThis)
        {
            throw new InvalidOperationException(
                $"The non-collidable entity {handle} occupies {position.Map} {position.Tile}.");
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

    /// <summary>Drops the collected handles whose tile lies outside the bounds.</summary>
    private void FilterByTile(TileRect bounds, List<EntityHandle> results)
    {
        var write = 0;
        for (var read = 0; read < results.Count; read++)
        {
            var handle = results[read];
            if (!_entries.TryGetValue(handle, out var entry) || !bounds.Contains(entry.Tile))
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

    /// <summary>Reports a tile that a second collidable entity tried to occupy.</summary>
    private static void OnDuplicateOccupancy(EntityHandle handle, MapId map, TilePosition tile)
    {
#if DEBUG
        throw new InvalidOperationException(
            $"The collidable entity {handle} cannot occupy {map} {tile}: the tile is already occupied.");
#else
        System.Diagnostics.Trace.TraceWarning(
            $"Duplicate tile occupancy at map {map.Value} tile {tile.X},{tile.Y}; the last collidable handle wins.");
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
        private int _count;

        /// <summary>Gets the sorted handles of this bucket.</summary>
        public ReadOnlySpan<EntityHandle> Handles => _handles.AsSpan(0, _count);

        /// <summary>Gets the number of handles in this bucket.</summary>
        public int Count => _count;

        /// <summary>Inserts a handle while keeping ascending order.</summary>
        /// <exception cref="InvalidOperationException">The handle is already present.</exception>
        public void Add(EntityHandle handle)
        {
            var index = Array.BinarySearch(_handles, 0, _count, handle);
            if (index >= 0)
            {
                throw new InvalidOperationException($"The handle {handle} is already in the chunk bucket.");
            }

            var insert = ~index;
            if (_count == _handles.Length)
            {
                var capacity = _handles.Length == 0
                    ? 4
                    : (int)Math.Min((long)_handles.Length * 2, Array.MaxLength);
                Array.Resize(ref _handles, capacity);
            }

            if (insert < _count)
            {
                Array.Copy(_handles, insert, _handles, insert + 1, _count - insert);
            }

            _handles[insert] = handle;
            _count++;
        }

        /// <summary>Removes a handle while keeping ascending order.</summary>
        /// <exception cref="InvalidOperationException">The handle is not present.</exception>
        public void Remove(EntityHandle handle)
        {
            var index = Array.BinarySearch(_handles, 0, _count, handle);
            if (index < 0)
            {
                throw new InvalidOperationException($"The handle {handle} is not in the chunk bucket.");
            }

            if (index < _count - 1)
            {
                Array.Copy(_handles, index + 1, _handles, index, _count - index - 1);
            }

            _handles[--_count] = default;
        }

        /// <summary>Finds the position of a handle in this bucket, or a negative value when absent.</summary>
        public int IndexOf(EntityHandle handle) => Array.BinarySearch(_handles, 0, _count, handle);
    }
}
