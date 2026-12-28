using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Networking.Snapshots;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Replication;

/// <summary>
/// What the projection produced for one entity.
/// </summary>
public enum ProjectionStatus : byte
{
    /// <summary>Nothing replicated changed; the entity needs no record in this snapshot.</summary>
    Empty = 0,

    /// <summary>The component set was encoded.</summary>
    Encoded = 1,

    /// <summary>The entity cannot be encoded without breaking the wire contract.</summary>
    Invariant = 2,
}

/// <summary>
/// The result of projecting one entity into a snapshot component set.
/// </summary>
/// <param name="Status">What the projection produced.</param>
/// <param name="Kind">The wire kind the entity was classified as.</param>
/// <param name="Written">The component numbers of the encoded entries.</param>
/// <param name="Components">The encoded component set, exactly as it travels.</param>
/// <param name="Error">The invariant failure when <see cref="Status"/> is <see cref="ProjectionStatus.Invariant"/>.</param>
public readonly record struct ProjectionResult(
    ProjectionStatus Status,
    EntityKind Kind,
    BitSet256 Written,
    ReadOnlyMemory<byte> Components,
    SnapshotError Error
)
{
    /// <summary>The values the owner's client holds in parts once it applies the set.</summary>
    internal SentValue[] Sent { get; init; } = [];
}

/// <summary>
/// Projects simulation entities onto the wire component sets of one zone.
/// </summary>
/// <remarks>
/// <para>
/// The projection is the single place that reads components for clients. A component says who sees it with
/// <c>[Component(SeenBy = ...)]</c>, how it travels with <see cref="ClientWire{T}"/> and, when that takes
/// content or other components, what is seen with a <see cref="ClientView{T}"/> of the server part. It never
/// mutates the world, the observer, the alias table, or the content catalog: encoding a snapshot must not
/// change what the next snapshot is allowed to contain.
/// </para>
/// <para>
/// A spawn is all-or-nothing: when the projected set misses a component the spawn policy requires, the
/// result is an invariant failure instead of a partial entity. The caller rejects the whole snapshot for
/// that observer, because a client that received the partial spawn would desynchronize permanently.
/// </para>
/// <para>
/// <b>Thread affinity.</b> The projection owns a reusable component-set buffer, so one instance belongs to
/// exactly one tick thread and normally to one zone's <see cref="SnapshotBuilder"/>. It must not be shared
/// between zones that tick on different threads, and it must not be called concurrently. Encoding one
/// entity never mutates another entity's result because every result is an independent exact-size copy.
/// </para>
/// </remarks>
public sealed class SnapshotProjection
{
    private readonly SnapshotComponentSetWriter _writer = new();
    private readonly List<SentValue> _sent = [];
    private readonly SentComponent[] _components;
    private readonly ClientViews _views;

    /// <summary>Creates a projection.</summary>
    /// <param name="game">
    /// The game whose components clients see. Required: a default would silently leave out a game's own modules.
    /// </param>
    /// <param name="spawnPolicy">Required-component policy; <see cref="SnapshotSpawnPolicy.Default"/> when omitted.</param>
    public SnapshotProjection(ServerModel game, SnapshotSpawnPolicy? spawnPolicy = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        SpawnPolicy = spawnPolicy ?? SnapshotSpawnPolicy.Default;
        _components = SentComponent.Of(game.Game);
        _views = game.Registry<ClientViews>();
    }

    /// <summary>The required-component policy applied to spawns.</summary>
    public SnapshotSpawnPolicy SpawnPolicy { get; }

    /// <summary>Classifies an entity by the marker component it owns.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind when the entity is classified.</param>
    /// <returns><see langword="true"/> when the entity has a replication kind.</returns>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public bool TryClassify(ZoneState zone, EntityHandle handle, out EntityKind kind)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return TryClassify(zone.World, handle, out kind);
    }
#pragma warning restore CA1822

    /// <summary>Classifies an entity by the marker component it owns.</summary>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind when the entity is classified.</param>
    /// <returns><see langword="true"/> when the entity has a replication kind.</returns>
    internal static bool TryClassify(World world, EntityHandle handle, out EntityKind kind)
    {
        ArgumentNullException.ThrowIfNull(world);

        if (Has<PlayerProfile>(world, handle))
        {
            kind = EntityKind.Player;
            return true;
        }

        if (Has<NpcState>(world, handle))
        {
            kind = EntityKind.Npc;
            return true;
        }

        if (Has<GroundItem>(world, handle))
        {
            kind = EntityKind.GroundItem;
            return true;
        }

        if (Has<AreaView>(world, handle))
        {
            kind = EntityKind.Area;
            return true;
        }

        if (Has<Appearance>(world, handle))
        {
            kind = EntityKind.Effect;
            return true;
        }

        kind = default;
        return false;
    }

    /// <summary>Projects the full component set of a spawn.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="isOwner">Whether the observer owns the entity.</param>
    /// <returns>The projected spawn set, or an invariant failure.</returns>
    public ProjectionResult ProjectSpawn(ZoneState zone, EntityHandle handle, bool isOwner)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (!TryClassify(zone, handle, out var kind))
        {
            return new ProjectionResult(
                ProjectionStatus.Invariant,
                default,
                default,
                ReadOnlyMemory<byte>.Empty,
                new SnapshotError(
                    SnapshotErrorCode.UnknownKind,
                    "Entity " + handle + " has no replication marker component."
                )
            );
        }

        _writer.Reset();
        _sent.Clear();
        ViewContext context = new(zone, handle, isOwner);
        foreach (var component in _components)
        {
            Write(component, in context, kind, baselines: null);
        }

        var missing = SpawnPolicy.Required(kind);
        missing.ExceptWith(_writer.Written);
        if (!missing.IsEmpty)
        {
            var numbers = new List<int>(missing.Count);
            foreach (var id in missing)
            {
                numbers.Add(id);
            }

            return new ProjectionResult(
                ProjectionStatus.Invariant,
                kind,
                default,
                ReadOnlyMemory<byte>.Empty,
                new SnapshotError(
                    SnapshotErrorCode.SpawnMissingRequiredComponent,
                    "A " + kind + " spawn is missing required component(s) " + string.Join(", ", numbers) + "."
                )
            );
        }

        return new ProjectionResult(ProjectionStatus.Encoded, kind, _writer.Written, _writer.ToMemory(), default)
        {
            Sent = [.. _sent],
        };
    }

    /// <summary>Projects the changed components of an update.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind of the entity.</param>
    /// <param name="changed">The components that changed since the observer's baseline.</param>
    /// <param name="isOwner">Whether the observer owns the entity.</param>
    /// <returns>
    /// <see cref="ProjectionStatus.Empty"/> when no replicated component changed,
    /// <see cref="ProjectionStatus.Encoded"/> when a body was written.
    /// </returns>
    public ProjectionResult ProjectUpdate(
        ZoneState zone,
        EntityHandle handle,
        EntityKind kind,
        BitSet256 changed,
        bool isOwner
    ) => ProjectUpdate(zone, handle, kind, changed, isOwner, baselines: null);

    internal ProjectionResult ProjectUpdate(
        ZoneState zone,
        EntityHandle handle,
        EntityKind kind,
        BitSet256 changed,
        bool isOwner,
        ISentBaselines? baselines
    )
    {
        ArgumentNullException.ThrowIfNull(zone);

        _writer.Reset();
        _sent.Clear();

        foreach ((var source, var resent) in _views.Resends(zone.World.Components))
        {
            if (changed.Has(source))
            {
                changed.Set(resent);
            }
        }

        ViewContext context = new(zone, handle, isOwner);
        foreach (var component in _components)
        {
            if (changed.Has(component.Id))
            {
                Write(component, in context, kind, baselines);
            }
        }

        return _writer.Count == 0
            ? new ProjectionResult(ProjectionStatus.Empty, kind, default, ReadOnlyMemory<byte>.Empty, default)
            : new ProjectionResult(ProjectionStatus.Encoded, kind, _writer.Written, _writer.ToMemory(), default)
            {
                Sent = [.. _sent],
            };
    }

    private void Write(SentComponent component, in ViewContext context, EntityKind kind, ISentBaselines? baselines)
    {
        if (component.Audience == Audience.Everyone || (context.IsOwner && kind == EntityKind.Player))
        {
            component.Write(in context, _views, baselines, _writer, _sent);
        }
    }

    /// <summary>Returns whether a live entity owns a registered component.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="world">The world that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <returns><see langword="true"/> when the component is registered and present.</returns>
    private static bool Has<T>(World world, EntityHandle handle)
        where T : unmanaged => world.Components.TryGet<T>(out var column) && column.Has(handle);
}
