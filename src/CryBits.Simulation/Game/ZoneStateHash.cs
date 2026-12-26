using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.State;

namespace CryBits.Simulation.Game;

/// <summary>
/// The deterministic fingerprint of the authoritative state after one tick.
/// </summary>
/// <remarks>
/// <para>
/// The hash covers, per zone in ascending zone order: the zone identity, the zone tick, the world revision,
/// and every live entity in ascending slot order with its generation, stable key, component signature, and
/// — for every component the entity owns, in ascending component id — the component revision and the raw
/// unmanaged value bytes. It deliberately does not cover the wall clock, the scheduler, or any diagnostic
/// counter, so two runs that execute the same commands against the same content must produce the same
/// sequence of hashes.
/// </para>
/// <para>
/// Hashing the value bytes is what makes the fingerprint detect a state change that kept the same structure:
/// the same entity set with a different position, vital pool, or inventory must not hash the same. The bytes
/// include struct padding; the ECS default-initializes its storage and copies whole values, so padding is
/// stable for the same mutation history, which is exactly what a replay comparison needs.
/// </para>
/// <para>
/// Component columns are visited in ascending component id, not registration order, so two hosts that
/// register the same components in a different order still agree.
/// </para>
/// <para>
/// The hash is a desync and replay fingerprint, not a durable identity and not a security digest.
/// </para>
/// </remarks>
public static class ZoneStateHash
{
    private static readonly ConcurrentDictionary<Type, Func<Simulation.Ecs.World, EntityHandle, ulong>> ValueHashers = new();

    /// <summary>Computes the combined hash of every supplied zone.</summary>
    /// <param name="zones">The zones, in deterministic execution order.</param>
    /// <returns>The combined fingerprint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zones"/> is <see langword="null"/>.</exception>
    public static ulong Compute(IReadOnlyList<ZoneTickPlan> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);

        var combined = new StateHasher();

        for (var i = 0; i < zones.Count; i++)
        {
            combined.Append(Compute(zones[i].Zone));
        }

        return combined.Value;
    }

    /// <summary>Computes the hash of every supplied zone and of the state that belongs to no entity.</summary>
    /// <param name="zones">The zones, in deterministic execution order.</param>
    /// <param name="states">The captured states of the world.</param>
    /// <returns>The combined fingerprint.</returns>
    public static ulong Compute(IReadOnlyList<ZoneTickPlan> zones, SavedStates states)
    {
        ArgumentNullException.ThrowIfNull(states);

        var combined = new StateHasher();
        combined.Append(Compute(zones));
        states.AppendTo(ref combined);
        return combined.Value;
    }

    /// <summary>Computes the combined hash of every supplied zone except the excluded identities.</summary>
    /// <param name="zones">The zones, in deterministic execution order.</param>
    /// <param name="excludedZones">The zone identities to leave out of the fingerprint.</param>
    /// <returns>The combined fingerprint of the remaining zones.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="zones"/> or <paramref name="excludedZones"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// A tick that aborts a zone leaves that zone's half-applied world behind until the host discards and
    /// rebuilds it (ADR-069). Excluding it keeps the faulted tick's fingerprint a function of the committed
    /// zones only, instead of mixing in state that will never be replicated.
    /// </remarks>
    public static ulong Compute(IReadOnlyList<ZoneTickPlan> zones, IReadOnlyList<ZoneId> excludedZones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(excludedZones);

        var combined = new StateHasher();

        for (var i = 0; i < zones.Count; i++)
        {
            var zone = zones[i].Zone;

            if (Contains(excludedZones, zone.Id))
            {
                continue;
            }

            combined.Append(Compute(zone));
        }

        return combined.Value;
    }

    /// <summary>Computes the fingerprint of one zone.</summary>
    /// <param name="zone">The zone to fingerprint.</param>
    /// <returns>The zone fingerprint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    public static ulong Compute(Simulation.Zones.ZoneState zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        var hasher = new StateHasher();
        var world = zone.World;

        AppendGuid(ref hasher, zone.Id.Value);
        hasher.Append(zone.Tick.Value);
        hasher.Append(world.Revision);
        hasher.Append(Compute(world));

        return hasher.Value;
    }

    /// <summary>The fingerprint of the entities of one world and the values of their components.</summary>
    /// <param name="world">The world.</param>
    /// <returns>The hash.</returns>
    public static ulong Compute(Simulation.Ecs.World world)
    {
        ArgumentNullException.ThrowIfNull(world);

        var hasher = new StateHasher();
        var columns = ResolveColumns(world);
        hasher.Append(world.Entities.AliveCount);

        foreach (var handle in world.Entities.Alive())
        {
            hasher.Append(handle.Index);
            hasher.Append(handle.Generation);
            AppendGuid(ref hasher, world.Entities.Key(handle).Value);
            hasher.Append(world.Entities.Signature(handle).Count);

            for (var index = 0; index < columns.Length; index++)
            {
                var column = columns[index];

                if (!column.Column.Has(handle))
                {
                    continue;
                }

                hasher.Append(column.Column.Id);
                hasher.Append(column.Column.Revision(handle));
                hasher.Append(column.Hasher(world, handle));
            }
        }

        return hasher.Value;
    }

    private static bool Contains(IReadOnlyList<ZoneId> zones, ZoneId zone)
    {
        for (var index = 0; index < zones.Count; index++)
        {
            if (zones[index].Equals(zone))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Copies the registry's columns into an id-sorted array of value hashers.</summary>
    private static ColumnHasher[] ResolveColumns(Simulation.Ecs.World world)
    {
        IComponentColumn[] registered = [.. world.Components.All];
        Array.Sort(registered, static (left, right) => left.Id.CompareTo(right.Id));

        var columns = new ColumnHasher[registered.Length];

        for (var index = 0; index < registered.Length; index++)
        {
            columns[index] = new ColumnHasher(registered[index], ResolveHasher(registered[index].ComponentType));
        }

        return columns;
    }

    /// <summary>Gets the cached raw-byte hasher of one component type.</summary>
    private static Func<Simulation.Ecs.World, EntityHandle, ulong> ResolveHasher(Type componentType) =>
        ValueHashers.GetOrAdd(componentType, static type =>
        {
            var method = typeof(ZoneStateHash)
                .GetMethod(nameof(HashComponentValue), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(type);

            return method.CreateDelegate<Func<Simulation.Ecs.World, EntityHandle, ulong>>();
        });

    /// <summary>Hashes the raw unmanaged bytes of one component value.</summary>
    private static ulong HashComponentValue<T>(Simulation.Ecs.World world, EntityHandle handle)
        where T : unmanaged
    {
        ref readonly var value = ref world.Read<T>(handle);
        var span = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in value), 1);
        var hasher = new StateHasher();
        hasher.Append(MemoryMarshal.AsBytes(span));
        return hasher.Value;
    }

    /// <summary>Appends a GUID as its fixed sixteen-byte little-endian form.</summary>
    private static void AppendGuid(ref StateHasher hasher, Guid value)
    {
        Span<byte> buffer = stackalloc byte[16];
        value.TryWriteBytes(buffer);
        hasher.Append(buffer);
    }

    /// <summary>One component column and the value hasher of its component type.</summary>
    /// <param name="Column">The column metadata.</param>
    /// <param name="Hasher">The raw-byte hasher of the column's component type.</param>
    private readonly record struct ColumnHasher(
        IComponentColumn Column,
        Func<Simulation.Ecs.World, EntityHandle, ulong> Hasher);
}
