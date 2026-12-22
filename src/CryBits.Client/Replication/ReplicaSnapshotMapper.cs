using CryBits.Contracts.Events;
using CryBits.Rendering.Views;
using CryBits.Networking.Snapshots;
using ViewKind = CryBits.Rendering.Views.EntityKind;

namespace CryBits.Client.Replication;

/// <summary>
/// Projects a decoded protocol snapshot onto the presentation replica input.
/// </summary>
/// <remarks>
/// <para>
/// The mapper is the only place that knows both the protocol snapshot records and the presentation
/// view values. It decodes each opaque component set through
/// <see cref="IReplicaComponentReader"/> and drops whatever the reader does not understand, so an
/// unknown component reduces the view set instead of failing the snapshot.
/// </para>
/// <para>
/// The mapper does not validate sequence order, aliases, or apply rules: those belong to
/// <see cref="ReplicaSynchronizer"/>. It is a pure, allocation-light projection and never mutates the
/// input.
/// </para>
/// </remarks>
public sealed class ReplicaSnapshotMapper
{
    private readonly IReplicaComponentReader _components;

    /// <summary>Creates a mapper.</summary>
    /// <param name="components">
    /// The component body projection, or <see langword="null"/> for
    /// <see cref="ReplicaComponentBodyReader.Default"/>.
    /// </param>
    public ReplicaSnapshotMapper(IReplicaComponentReader? components = null)
    {
        _components = components ?? ReplicaComponentBodyReader.Default;
    }

    /// <summary>Projects a successfully decoded snapshot.</summary>
    /// <param name="snapshot">The decoded protocol snapshot.</param>
    /// <returns>The presentation snapshot the replica applies.</returns>
    /// <exception cref="ArgumentException"><paramref name="snapshot"/> is not a successful decode.</exception>
    public ReplicaSnapshot Map(in SnapshotReadResult snapshot)
    {
        if (!snapshot.Success)
        {
            throw new ArgumentException(
                "Only a successfully decoded snapshot can be mapped to the replica.",
                nameof(snapshot));
        }

        var spawns = new ReplicaSpawn[snapshot.Spawns.Count];
        for (var index = 0; index < spawns.Length; index++)
        {
            EntitySpawnSnapshot spawn = snapshot.Spawns[index];
            spawns[index] = new ReplicaSpawn(
                spawn.Id,
                spawn.Key,
                MapKind(spawn.Kind),
                _components.Read(spawn.Components.Span));
        }

        var updates = new ReplicaUpdate[snapshot.Updates.Count];
        for (var index = 0; index < updates.Length; index++)
        {
            EntityUpdateSnapshot update = snapshot.Updates[index];
            updates[index] = new ReplicaUpdate(update.Id, _components.Read(update.Components.Span));
        }

        var despawns = new ReplicaDespawn[snapshot.Despawns.Count];
        for (var index = 0; index < despawns.Length; index++)
        {
            despawns[index] = new ReplicaDespawn(snapshot.Despawns[index].Id);
        }

        SnapshotHeader header = snapshot.Header;

        return new ReplicaSnapshot(
            header.ServerTick,
            header.SnapshotSequence,
            header.BaselineSequence,
            header.AckInputSequence,
            (header.Flags & SnapshotFlags.Keyframe) != 0,
            spawns,
            updates,
            despawns);
    }

    /// <summary>Maps a wire kind onto the presentation kind.</summary>
    /// <param name="kind">The protocol entity kind.</param>
    /// <returns>The presentation kind with the same wire value.</returns>
    /// <remarks>
    /// The two enums share numeric values by contract. The codec rejects an undefined kind before it
    /// reaches the mapper, so the cast cannot produce an unhandleable value.
    /// </remarks>
    public static ViewKind MapKind(CryBits.Contracts.Events.EntityKind kind) => (ViewKind)(byte)kind;
}
