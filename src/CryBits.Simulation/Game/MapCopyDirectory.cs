using System.Buffers.Binary;
using System.Security.Cryptography;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Game;

/// <summary>The groups that share one copy of a map, such as parties.</summary>
public interface IMapCopyGroups
{
    /// <summary>Gets the group a character belongs to, or zero for none.</summary>
    /// <param name="character">The character.</param>
    ulong GroupOf(EntityKey character);

    /// <summary>Gets whether a group still exists.</summary>
    /// <param name="group">The group, never zero.</param>
    bool Exists(ulong group);
}

/// <summary>
/// The copies of maps that are open: each belongs to one character or one group, and closes when it stays
/// empty or its group is gone. Only the tick thread uses it.
/// </summary>
public sealed class MapCopyDirectory
{
    private readonly GameWorld _world;
    private readonly IZoneLayout _layout;
    private readonly Func<ZoneId, ZoneState?> _zones;
    private readonly IMapCopyGroups? _groups;
    private readonly TickRate _rate;
    private readonly int _maxCopies;
    private readonly Dictionary<CopyKey, ZoneId> _copyZones = [];
    private readonly SortedDictionary<ZoneId, MapCopy> _copies = [];
    private readonly List<(ZoneId Zone, MapId Map)> _closing = [];
    private ulong _sequence;

    /// <summary>Creates an empty directory.</summary>
    /// <param name="world">The world that opens and closes the copy zones.</param>
    /// <param name="layout">The layout that describes a copy.</param>
    /// <param name="zones">Finds a running zone.</param>
    /// <param name="groups">The groups that share a copy, or <see langword="null"/>.</param>
    /// <param name="rate">The authoritative tick rate.</param>
    /// <param name="maxCopies">How many copies may be open at once.</param>
    public MapCopyDirectory(
        GameWorld world,
        IZoneLayout layout,
        Func<ZoneId, ZoneState?> zones,
        IMapCopyGroups? groups,
        TickRate rate,
        int maxCopies
    )
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(zones);
        _world = world;
        _layout = layout;
        _zones = zones;
        _groups = groups;
        _rate = rate;
        _maxCopies = maxCopies;
    }

    /// <summary>Gets how many copies are open.</summary>
    public int Count => _copies.Count;

    /// <summary>Gets whether a zone is an open copy.</summary>
    /// <param name="zone">The zone identity.</param>
    public bool IsCopy(ZoneId zone) => _copies.ContainsKey(zone);

    /// <summary>Gets the group a copy belongs to, or zero.</summary>
    /// <param name="zone">The zone identity.</param>
    public ulong GroupOfCopy(ZoneId zone) => _copies.TryGetValue(zone, out var copy) ? copy.Key.Group : 0;

    /// <summary>Gets whether a character is in the copy of a group it no longer belongs to.</summary>
    /// <param name="zone">The zone the character is in.</param>
    /// <param name="character">The character.</param>
    public bool HasLeft(ZoneId zone, EntityKey character) =>
        GroupOfCopy(zone) is var group && group != 0 && _groups?.GroupOf(character) != group;

    /// <summary>Finds the open copy of a map that a character enters.</summary>
    /// <param name="map">The copied map.</param>
    /// <param name="character">The character.</param>
    public ZoneState? Find(MapDefinition map, EntityKey character)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!_copyZones.TryGetValue(Owner(map, character), out var id))
        {
            return null;
        }

        // A faulted copy is discarded and not rebuilt, so its entry goes and the next visit opens a new one.
        if (!_world.TryGet(id, out _))
        {
            _ = Close(id);
            return null;
        }

        return _zones(id);
    }

    /// <summary>Finds the copy a character enters, opening it when it is not open yet.</summary>
    /// <param name="content">The live content.</param>
    /// <param name="map">The copied map.</param>
    /// <param name="character">The character.</param>
    /// <param name="opened">Whether this call opened the copy.</param>
    /// <returns>The copy, or <see langword="null"/> when no copy can be opened.</returns>
    public ZoneState? FindOrOpen(ContentSnapshot content, MapDefinition map, EntityKey character, out bool opened)
    {
        opened = false;
        if (Find(map, character) is { } open)
        {
            return open;
        }

        if (_copies.Count >= _maxCopies)
        {
            return null;
        }

        var id = CopyZoneId(map.Id, ++_sequence);
        if (_layout.CreateCopy(id, map.Id) is not { } definition)
        {
            return null;
        }

        var plan = _world.Open(definition, content);
        var key = Owner(map, character);
        _copyZones[key] = id;
        _copies[id] = new MapCopy(key, map.Copy.EffectiveResetSeconds);
        opened = true;
        return plan.Zone;
    }

    /// <summary>Closes the copies that stayed empty long enough or whose group is gone.</summary>
    /// <param name="tick">The current tick.</param>
    /// <param name="occupied">Whether a character is in a zone.</param>
    /// <returns>The closed copies and their maps.</returns>
    public IReadOnlyList<(ZoneId Zone, MapId Map)> CloseEmpty(Tick tick, Func<ZoneId, bool> occupied)
    {
        ArgumentNullException.ThrowIfNull(occupied);
        _closing.Clear();
        foreach (var (id, copy) in _copies)
        {
            if (occupied(id))
            {
                copy.EmptySinceTick = null;
                continue;
            }

            copy.EmptySinceTick ??= tick.Value;
            var abandoned = copy.Key.Group != 0 && _groups?.Exists(copy.Key.Group) != true;
            if (abandoned || tick.Value - copy.EmptySinceTick >= (long)copy.ResetSeconds * _rate.Hertz)
            {
                _closing.Add((id, copy.Key.Map));
            }
        }

        foreach (var (id, _) in _closing)
        {
            _ = Close(id);
        }

        return _closing;
    }

    /// <summary>Closes one copy. The next visitor gets a new one.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns><see langword="false"/> when it is not an open copy.</returns>
    public bool Close(ZoneId zone)
    {
        if (!_copies.Remove(zone, out var copy))
        {
            return false;
        }

        _ = _copyZones.Remove(copy.Key);
        _world.Close(zone);
        return true;
    }

    private CopyKey Owner(MapDefinition map, EntityKey character) =>
        map.Copy.Kind == MapCopies.Party && _groups?.GroupOf(character) is { } group && group != 0
            ? new CopyKey(map.Id, group, default)
            : new CopyKey(map.Id, 0, character);

    // Stable across runs, and never the identity of an authored zone.
    private static ZoneId CopyZoneId(MapId map, ulong sequence)
    {
        Span<byte> source = stackalloc byte[24];
        _ = map.Value.TryWriteBytes(source);
        BinaryPrimitives.WriteUInt64LittleEndian(source[16..], sequence);
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(source, hash);
        return new ZoneId(new Guid(hash[..16]));
    }

    private readonly record struct CopyKey(MapId Map, ulong Group, EntityKey Character);

    private sealed class MapCopy(CopyKey key, int resetSeconds)
    {
        public CopyKey Key { get; } = key;

        public int ResetSeconds { get; } = resetSeconds;

        public long? EmptySinceTick { get; set; }
    }
}
