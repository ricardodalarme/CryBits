using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Client.Events;
using CryBits.Client.Prediction;
using CryBits.Client.Replication;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Movement;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Startup;

/// <summary>
/// The client runtime façade: one object the host composes the zone loop around.
/// </summary>
/// <remarks>
/// <para>
/// The façade connects the three pieces that must agree on a snapshot: the replica pipeline
/// (<see cref="ReplicaSynchronizer"/>), the local prediction (<see cref="PredictionQueue"/>), and the
/// immutable event stream the user interface and the audio layer consume (<see cref="Events"/>).
/// Applying a snapshot in one call keeps them from drifting apart, which is exactly the failure mode a
/// per-call-site wiring invites.
/// </para>
/// <para>
/// Its ordering contract is:
/// </para>
/// <list type="number">
/// <item><description>replica pipeline: validate, commit aliases, apply records;</description></item>
/// <item><description>replica changes become events, in apply order: a replica reset before spawns;</description></item>
/// <item><description>the local prediction reconciles against the placement the result exposes.</description></item>
/// </list>
/// <para>
/// The stream is the W8-G binding point. The server's social facts — damage, chat, shop, party, trade,
/// level-up — are decoded by the event pipeline and published through <see cref="Publish"/>, so the UI
/// sees one ordered stream regardless of whether a fact came from a snapshot difference or from a decoded
/// server event. Nothing in the façade reads a clock and nothing allocates per event beyond the ring slot.
/// </para>
/// </remarks>
public sealed class ClientRuntime : IReplicaChangeSink
{
    private readonly Func<ContentSnapshot>? _content;

    private PredictionQueue? _prediction;
    private ContentRevision _predictionRevision;
    private readonly EventWalls _eventWalls = new();
    private MapWalls _walls;
    private ulong _tick;
    private ulong _serverTick;

    /// <summary>Creates a runtime façade.</summary>
    /// <param name="synchronizer">The replica pipeline to drive.</param>
    /// <param name="prediction">The local prediction, or <see langword="null"/> for a spectating session.</param>
    /// <param name="events">The event stream, or <see langword="null"/> for a private one.</param>
    /// <param name="content">
    /// The active content provider, or <see langword="null"/> when the host supplies its own prediction.
    /// When set, the runtime creates the local prediction on the first snapshot that carries the local
    /// player, using the map walls and movement rules of that content.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="synchronizer"/> is <see langword="null"/>.</exception>
    public ClientRuntime(
        ReplicaSynchronizer synchronizer,
        PredictionQueue? prediction = null,
        ClientEventStream? events = null,
        Func<ContentSnapshot>? content = null)
    {
        ArgumentNullException.ThrowIfNull(synchronizer);

        Synchronizer = synchronizer;
        _prediction = prediction;
        _content = content;
        Events = events ?? new ClientEventStream();
    }

    /// <summary>The replica pipeline.</summary>
    public ReplicaSynchronizer Synchronizer { get; }

    /// <summary>The local prediction, or <see langword="null"/>.</summary>
    public PredictionQueue? Prediction => _prediction;

    /// <summary>The immutable event stream the UI and audio layers bind to.</summary>
    public ClientEventStream Events { get; }

    /// <summary>The durable key of the predicted entity, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey LocalPlayerKey => Synchronizer.LocalPlayerKey;

    /// <summary>The server tick of the newest snapshot, sent every tick whether anything moved or not.</summary>
    public ulong ServerTick => _serverTick;

    /// <summary>Applies one decoded snapshot from the snapshot channel end to end.</summary>
    /// <param name="snapshot">The decoded snapshot.</param>
    /// <returns>What the replica pipeline did with the snapshot.</returns>
    /// <remarks>
    /// A snapshot that is superseded, rejected, or for another zone publishes nothing and does not touch
    /// the prediction, except that a snapshot-channel keyframe for another zone follows a warp. An applied
    /// snapshot reconciles the prediction even when it acknowledges no command, because the authoritative
    /// placement may still have moved the player.
    /// </remarks>
    public SnapshotSyncResult ApplySnapshot(in SnapshotReadResult snapshot) =>
        ApplySnapshotCore(in snapshot, allowZoneAdoption: true);

    /// <summary>Applies one decoded keyframe response end to end.</summary>
    /// <param name="snapshot">The decoded keyframe payload.</param>
    /// <returns>What the replica pipeline did with the response.</returns>
    /// <remarks>
    /// A keyframe response is scoped to the zone that requested it and never adopts a foreign zone: a
    /// stale response for the zone the client left is rejected without touching the replica or prediction.
    /// </remarks>
    public SnapshotSyncResult ApplyKeyframeResponse(in SnapshotReadResult snapshot) =>
        ApplySnapshotCore(in snapshot, allowZoneAdoption: false);

    /// <summary>Applies one decoded snapshot with an explicit zone-adoption rule.</summary>
    private SnapshotSyncResult ApplySnapshotCore(in SnapshotReadResult snapshot, bool allowZoneAdoption)
    {
        _tick = snapshot.Success ? snapshot.Header.ServerTick : _tick;

        SnapshotSyncResult result = allowZoneAdoption
            ? Synchronizer.Apply(snapshot, this)
            : Synchronizer.ApplyKeyframeResponse(snapshot, this);

        if (result.Applied)
        {
            _serverTick = result.ServerTick;
        }
        else if (result.Superseded)
        {
        }
        else if (result.RequiresKeyframe)
        {
        }

        if (result.Applied && result.LocalPlayer is { } local)
        {
            MapId map = Synchronizer.World.CurrentMap;
            Position authoritative = new(
                map,
                local.Position.World,
                local.Position.Facing,
                local.Position.Floor);

            EnsurePrediction(authoritative);
            if (Synchronizer.World.TryGet(Synchronizer.LocalPlayerKey, out ReplicaEntity? self))
            {
                UpdateEventWalls(map, self.Events, self.TryGet(out CutsceneWatch watch) && watch.IsWatching);
            }

            if (_prediction is not null)
            {
                PredictionReconcileResult reconcile = _prediction.Reconcile(
                    authoritative,
                    result.AckInputSequence);

                if (reconcile.CorrectionStarted)
                {
                }
            }
        }

        return result;
    }

    /// <summary>Sets the durable key of the predicted local player.</summary>
    /// <param name="key">The local player's key, or <see cref="EntityKey.Empty"/> when nobody is predicted.</param>
    /// <remarks>
    /// Selecting a different character drops the prediction created for the previous one; the next
    /// applied snapshot creates a fresh queue from the authoritative placement.
    /// </remarks>
    public void SetLocalPlayer(EntityKey key)
    {
        if (Synchronizer.LocalPlayerKey != key)
        {
            _prediction = null;
        }

        Synchronizer.SetLocalPlayer(key);
    }

    /// <summary>Records a server rejection and publishes it for the UI.</summary>
    /// <param name="rejected">The rejection event from the server.</param>
    /// <returns><see langword="true"/> when the rejected command was still pending locally.</returns>
    /// <remarks>
    /// The rejection is published even for a command that was already acknowledged: the player pressed a
    /// key and the server refused it, and the UI must say so either way.
    /// </remarks>
    public bool ApplyCommandRejection(in CommandRejectedEvent rejected)
    {
        bool removed = _prediction?.ApplyRejection(rejected) ?? false;


        // The event carries the shared contract enum directly; there is no mirror to map.
        Publish(ClientEvent.CommandRejected(
            TickOf(rejected.Tick),
            LocalPlayerKey,
            rejected.Reason,
            rejected.Reason == CommandRejectionReason.Custom ? rejected.Text.ToString() : null));

        return removed;
    }

    /// <summary>Publishes a decoded server fact for the UI and the audio layer.</summary>
    /// <param name="clientEvent">The event to publish.</param>
    /// <remarks>
    /// The event decoder publishes through this method. A fact the replica can derive itself — a move, a
    /// death, a spawn, a despawn — is already published by <see cref="ApplySnapshot"/>.
    /// </remarks>
    public void Publish(in ClientEvent clientEvent) => Events.Publish(clientEvent);

    /// <summary>Resets every derived table for a reconnect or a zone change.</summary>
    /// <param name="localStart">The authoritative placement the local player starts from.</param>
    /// <remarks>
    /// The command sequence belongs to the command generator, which the host resets alongside this call.
    /// </remarks>
    public void Reset(in Position localStart)
    {
        Synchronizer.Reset();
        _prediction?.Reset(localStart);
        Events.Clear();
        _tick = 0;
        _serverTick = 0;
    }

    // The events the player sees as solid are walls to the prediction, as they are to the server.
    private void UpdateEventWalls(MapId map, EventViewsView seen, bool watching)
    {
        if (_content is null || _walls.Map != map)
        {
            return;
        }

        _eventWalls.Reset(_walls, watching || (seen.Asks && seen.Map == map));
        if (seen.Map != map)
        {
            return;
        }

        ContentSnapshot content = _content();
        foreach (EventSeen one in seen.Seen)
        {
            _eventWalls.Add(content, one.Placement, one.Page);
        }
    }

    private void EnsurePrediction(in Position start)
    {
        if (_content is null || Synchronizer.LocalPlayerKey.IsEmpty)
        {
            return;
        }

        ContentSnapshot content = _content();
        bool mapChanged = _prediction is not null && _prediction.Position.Map != start.Map;
        bool revisionChanged = _prediction is not null && _predictionRevision != content.Revision;
        if (_prediction is not null && !mapChanged && !revisionChanged)
        {
            return;
        }

        if (!Synchronizer.World.TryGet(Synchronizer.LocalPlayerKey, out ReplicaEntity? local))
        {
            return;
        }

        // The client has no simulation handle. The queue only needs a stable, non-none identity, and the
        // wire alias is unique for the life of this session.
        var actor = new EntityHandle(local.WireId.Value, 1);
        _walls = new MapWalls(new MapCatalogCollision(content.Maps), start.Map);
        _eventWalls.Reset(_walls, held: false);
        _prediction = new PredictionQueue(
            actor, start, _eventWalls, content.Rules.Movement, modifiers: LocalWalkModifiers);
        _predictionRevision = content.Revision;
    }

    private WalkModifiers LocalWalkModifiers() =>
        _content is not null && Synchronizer.World.TryGet(Synchronizer.LocalPlayerKey, out ReplicaEntity? local)
            ? WalkStep.Modifiers(_content(), local.ActiveStatuses.AsSpan())
            : default;

    /// <inheritdoc />
    void IReplicaChangeSink.OnReplicaReset()
    {
        // The keyframe replaced the live set without emitting a despawn per old entity. Tell the UI to
        // drop its per-entity cache and rebuild from the replica; the new spawns follow in this same
        // publish pass, so the replica holds the new set by the time the UI drains.
        Events.Publish(ClientEvent.ReplicaReset(_tick));
    }

    /// <inheritdoc />
    void IReplicaChangeSink.OnEntitySpawned(ReplicaEntity entity)
    {
        Events.Publish(ClientEvent.EntitySpawned(_tick, entity.Key));
    }

    /// <inheritdoc />
    void IReplicaChangeSink.OnEntityUpdated(
        ReplicaEntity entity,
        in PositionView previousPosition,
        bool positionChanged,
        bool died)
    {
        _ = previousPosition;

        // The server's death event is the one report of a death; it also names the killer.
        _ = died;

        if (positionChanged)
        {
            Events.Publish(ClientEvent.EntityMoved(_tick, entity.Key));
        }
    }

    /// <inheritdoc />
    void IReplicaChangeSink.OnEntityDespawned(ReplicaEntity entity)
    {
        Events.Publish(ClientEvent.EntityDespawned(_tick, entity.Key));
    }

    private static ulong TickOf(CryBits.Core.Time.Tick tick) =>
        tick.Value > 0 ? (ulong)tick.Value : 0;
}
