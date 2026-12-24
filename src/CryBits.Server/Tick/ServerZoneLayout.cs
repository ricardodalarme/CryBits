using CryBits.Core.Ids;
using CryBits.Content.Catalogs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Ticking;

/// <summary>
/// One zone the composed server creates and simulates.
/// </summary>
/// <remarks>
/// <para>
/// The definition is static data: the zone identity, its stable world seed, and the systems the host
/// schedules for it. It carries no <c>ZoneState</c>, because a zone can only be created once a live
/// content snapshot exists; the tick host creates the state when content first becomes ready.
/// </para>
/// <para>
/// Two hosts that build the same definitions create the same zones with the same seeds, which is what
/// makes a cross-host state hash comparable.
/// </para>
/// </remarks>
/// <param name="Zone">The stable zone identity.</param>
/// <param name="WorldSeed">
/// The zone's deterministic world seed. It must be constant for the life of the world, so it is
/// configuration rather than something a tick or a system derives.
/// </param>
/// <param name="Systems">The systems to schedule for the zone, in declaration order; empty when none.</param>
/// <param name="Factory">
/// The zone builder. A real gameplay layout must supply one so the zone's world registers the components its
/// systems and the replication projection read; a world created without it has no component registry and can
/// host no entity, so the factory is required rather than optional.
/// </param>
public readonly record struct ServerZoneDefinition(
    ZoneId Zone,
    ulong WorldSeed,
    IReadOnlyList<SystemDescriptor> Systems,
    Func<ContentSnapshot, ZoneState>? Factory)
{
    /// <summary>Creates a definition, treating an omitted system sequence as an empty one.</summary>
    /// <param name="zone">The stable zone identity.</param>
    /// <param name="worldSeed">The zone's deterministic world seed.</param>
    /// <param name="systems">The systems to schedule, or <see langword="null"/> for none.</param>
    /// <param name="factory">The zone builder; it is required.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException"><paramref name="zone"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Both checks run here, at creation, instead of at the first tick: a zone without an identity or a
    /// builder would exist for the entry gate but could never host, replicate, or save an entity, and an
    /// operator would only discover it after a client connected.
    /// </remarks>
    public static ServerZoneDefinition Create(
        ZoneId zone,
        ulong worldSeed = 0,
        IEnumerable<SystemDescriptor>? systems = null,
        Func<ContentSnapshot, ZoneState>? factory = null)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A composed zone definition must name a zone identity.", nameof(zone));
        }

        if (factory is null)
        {
            throw new ArgumentNullException(
                nameof(factory),
                "A composed zone definition must supply the zone builder; a bare zone registers no components and can host no entity.");
        }

        return new(zone, worldSeed, systems is null ? [] : [.. systems], factory);
    }

    /// <summary>The systems to schedule for the zone, never <see langword="null"/>.</summary>
    public IReadOnlyList<SystemDescriptor> ScheduledSystems => Systems ?? [];
}

/// <summary>
/// The static description of every zone the composed server simulates.
/// </summary>
/// <remarks>
/// <para>
/// The layout is deliberately a composition seam instead of a hardcoded list: the server package must not
/// depend on one gameplay system set, and a host (or a test) supplies the definitions it owns. The tick
/// host turns each definition into a <see cref="ZoneTickPlan"/> over the content snapshot that is live when
/// the first tick can run.
/// </para>
/// <para>
/// The composition root binds a real gameplay layout by default; the empty layout is the explicit
/// alternative for a host (or a test) that simulates no zone, so such a server reports zero zones instead of
/// pretending a zone exists.
/// </para>
/// </remarks>
public interface IServerZoneLayout
{
    /// <summary>The zones to create, in any order; the registry sorts them by identity.</summary>
    IReadOnlyList<ServerZoneDefinition> Zones { get; }

    /// <summary>Builds the definition a faulted zone restarts from (ADR-069).</summary>
    /// <param name="definition">The definition of the discarded zone.</param>
    /// <param name="restart">How many times this zone has been restarted, starting at one.</param>
    /// <returns>
    /// A definition whose factory builds a fresh world. A layout whose systems hold per-zone state must
    /// also return fresh systems; the old world and systems were discarded with the faulted zone.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="definition"/> does not belong to this layout.
    /// </exception>
    ServerZoneDefinition Rebuild(ServerZoneDefinition definition, int restart);

    /// <summary>Describes a new zone that is a copy of one map, or <see langword="null"/> when the layout cannot copy maps.</summary>
    /// <param name="zone">The identity of the copy.</param>
    /// <param name="map">The copied map.</param>
    ServerZoneDefinition? CreateCopy(ZoneId zone, MapId map) => null;
}

/// <summary>
/// The explicit "this host composes no zone" layout.
/// </summary>
/// <remarks>
/// A host without a gameplay system set binds this layout. The tick then runs ingress, the global domain,
/// persistence, and the state hash over zero zones; it never invents a zone the runtime cannot replicate.
/// </remarks>
public sealed class EmptyServerZoneLayout : IServerZoneLayout
{
    /// <summary>The shared instance.</summary>
    public static EmptyServerZoneLayout Instance { get; } = new();

    /// <inheritdoc />
    public IReadOnlyList<ServerZoneDefinition> Zones => [];

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The empty layout simulates no zone to rebuild.</exception>
    public ServerZoneDefinition Rebuild(ServerZoneDefinition definition, int restart) =>
        throw new InvalidOperationException("The empty layout simulates no zone to rebuild.");
}
