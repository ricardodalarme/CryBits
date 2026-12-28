using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Networking.Abstractions;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Operations;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Setup;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Replication;

/// <summary>
/// Decides who sees what: registers observers, builds and sends their snapshots and answers keyframes.
/// </summary>
public sealed class Replicator : IReplicationTickStep, IKeyframeRequestSink
{
    private readonly TickSessions _tickSessions;
    private readonly ObserverDirectory _observers;
    private readonly InterestManager _interest;
    private readonly TickCharacterPersistence _persistence;
    private readonly PartyRegistry? _parties;
    private readonly PartyReplication _partyReplication;
    private readonly MapGuide _mapGuide;
    private readonly SnapshotClientFlowPolicy _flowPolicy;
    private readonly ServerModel _game;
    private readonly ServerOptions _options;
    private readonly int _aliasCapacity;
    private readonly ServerMetrics _metrics;
    private readonly OutboundSends _sends;
    private readonly ILogger _logger;

    internal Replicator(
        TickSessions tickSessions,
        ObserverDirectory observers,
        InterestManager interest,
        TickCharacterPersistence persistence,
        PartyRegistry? parties,
        PartyReplication partyReplication,
        MapGuide mapGuide,
        SnapshotClientFlowPolicy flowPolicy,
        ServerModel game,
        ServerOptions options,
        int aliasCapacity,
        ServerMetrics metrics,
        OutboundSends sends,
        ILogger logger
    )
    {
        _tickSessions = tickSessions;
        _observers = observers;
        _interest = interest;
        _persistence = persistence;
        _parties = parties;
        _partyReplication = partyReplication;
        _mapGuide = mapGuide;
        _flowPolicy = flowPolicy;
        _game = game;
        _options = options;
        _aliasCapacity = aliasCapacity;
        _metrics = metrics;
        _sends = sends;
        _logger = logger;
    }

    private readonly ZoneActorIndex _actors = new();

    private readonly Dictionary<ZoneId, SnapshotBuilder> _builders = [];

    private readonly Dictionary<SessionId, byte[]> _keyframeRequests = [];

    private readonly List<EntityHandle> _visibleScratch = [];

    /// <summary>Gives a new zone its snapshot builder.</summary>
    internal void AddZone(ZoneState zone) =>
        _builders[zone.Id] = new SnapshotBuilder(zone, new SnapshotProjection(_game), flowPolicy: _flowPolicy);

    internal void RemoveZone(ZoneId zone) => _builders.Remove(zone);

    /// <summary>
    /// Stops replicating a session that left the world's view and forgets everything it was told.
    /// </summary>
    internal bool TryRemoveObserver(SessionId session, out ServerObserverReplication entry)
    {
        _keyframeRequests.Remove(session);
        _partyReplication.Forget(session);
        _mapGuide.Forget(session);
        return _observers.Remove(session, out entry);
    }

    /// <summary>Releases the interest state and the builder ledgers of a session.</summary>
    internal void Release(SessionId session)
    {
        _ = _interest.UnregisterObserver(session);
        ReleaseBuilders(session);
    }

    /// <summary>
    /// Releases a session's observer for a move to another zone. The map marks told stay remembered: the
    /// client still holds them, so a new place with none must say so.
    /// </summary>
    internal void MoveOut(SessionId session)
    {
        _ = _observers.Remove(session, out _);
        _keyframeRequests.Remove(session);
        _partyReplication.Forget(session);
        Release(session);
    }

    internal void Clear()
    {
        _keyframeRequests.Clear();
        _builders.Clear();
    }

    internal void DropKeyframeRequests() => _keyframeRequests.Clear();

    /// <inheritdoc />
    public void Replicate(ZoneTickPlan plan, Tick tick)
    {
        if (!_builders.TryGetValue(plan.Zone.Id, out var builder) || !IsSnapshotTick(tick))
        {
            return;
        }

        _actors.BeginTick();
        var count = _tickSessions.InZone(plan.Zone.Id);

        for (var index = 0; index < count; index++)
        {
            ReplicateObserver(builder, plan, _tickSessions.Found[index], tick);
        }
    }

    /// <summary>Replicates one observer of one zone.</summary>
    private void ReplicateObserver(SnapshotBuilder builder, ZoneTickPlan plan, SessionActor actor, Tick tick)
    {
        if (actor.State != SessionState.Active || actor.HasDisconnected)
        {
            return;
        }

        var character = actor.Character;
        if (character is null)
        {
            return;
        }

        if (actor.Observer.Zone != plan.Zone.Id)
        {
            // The session observes another zone; this zone must not encode it.
            return;
        }

        if (
            !_actors.TryResolve(plan.Zone, tick, character.Key, out var handle)
            || !plan.Zone.World.Entities.IsAlive(handle)
            || !plan.Zone.World.Has<Position>(handle)
        )
        {
            // The character is not spawned in this zone yet: it enters replication on a later tick.
            return;
        }

        if (!_observers.TryGetValue(actor.Id, out var entry))
        {
            if (!TryRegisterObserver(plan.Zone, actor, character, handle))
            {
                return;
            }

            entry = _observers[actor.Id];
        }
        else if (entry.Zone != plan.Zone.Id)
        {
            // A zone change releases every alias and ledger of the previous zone; the interest reset marks
            // the next snapshot as a keyframe.
            ReleaseBuilders(actor.Id);
            entry.Zone = plan.Zone.Id;
            entry.LocalPlayer = handle;
        }

        if (entry.LocalPlayer != handle)
        {
            entry.LocalPlayer = handle;
            _interest.SetLocalPlayer(actor.Id, handle);
        }

        var position = plan.Zone.World.Read<Position>(handle);
        actor.SetCurrentMap(position.Map);

        if (!_interest.TryGetObserver(actor.Id, out var observer))
        {
            return;
        }

        if (_parties is not null && entry.PartyRevision != _parties.Revision)
        {
            Span<EntityKey> partyKeys = stackalloc EntityKey[PartyRegistry.MaxMembers];
            var partyCount = _parties.CopyPartyMembers(character.Key, partyKeys);
            _interest.SetParty(actor.Id, partyKeys[..partyCount]);
            entry.PartyRevision = _parties.Revision;
        }

        _ = _interest.SyncFrom(actor.Id, actor.Observer, position);

        // Recompute the interest set so entered/left aliases and pending spawns are diffed for this tick.
        // The query is the only per-tick entry point that assigns or retires an alias.
        _ = _interest.Query(actor.Id, _visibleScratch);

        if (ServeKeyframe(entry, builder, observer))
        {
            return;
        }

        var result = builder.Build(observer, reliableKeyframe: entry.Sender.KeyframesAreReliable);
        ApplyFlowHint(entry, observer, result.Flow);

        switch (result.Status)
        {
            case SnapshotBuildStatus.Skipped:
                _metrics.SnapshotCoalesced();
                return;

            case SnapshotBuildStatus.Invariant:
                _metrics.SnapshotFailed();
                _logger.LogWarning(
                    "The snapshot of session {SessionId} in zone {ZoneId} failed with {Error} at tick {Tick}; the tick is kept and the next snapshot retries.",
                    actor.Id,
                    plan.Zone.Id,
                    result.Error.Code,
                    tick.Value
                );
                return;
        }

        if (result.DeferredCount > 0)
        {
            _metrics.SnapshotsDeferred(result.DeferredCount);
        }

        if (!result.HasPayload)
        {
            return;
        }

        SendSnapshot(entry, result, keyframe: result.IsKeyframe);
    }

    /// <summary>Returns whether the configured snapshot cadence builds a snapshot on this tick.</summary>
    /// <param name="tick">The tick about to replicate.</param>
    /// <returns><see langword="true"/> when a snapshot is due.</returns>
    /// <remarks>
    /// The cadence is integer-only and independent of the tick rate. A tick boundary belongs to the
    /// snapshot stream when the accumulated snapshot count advances, so 20 Hz on a 30 Hz tick builds two
    /// of every three ticks and 10 Hz builds one in three. Snapshots never run faster than ticks.
    /// </remarks>
    private bool IsSnapshotTick(Tick tick)
    {
        if (_options.SnapshotRate >= _options.TickRate)
        {
            return true;
        }

        var current = checked(tick.Value * _options.SnapshotRate) / _options.TickRate;
        var previous = tick.Value <= 0 ? -1 : checked((tick.Value - 1) * _options.SnapshotRate) / _options.TickRate;
        return current != previous;
    }

    /// <summary>Answers a pending keyframe request at the observer's current zone.</summary>
    /// <returns><see langword="true"/> when the request was answered and the regular build must be skipped.</returns>
    private bool ServeKeyframe(ServerObserverReplication entry, SnapshotBuilder builder, ObserverInterest observer)
    {
        if (!_keyframeRequests.Remove(entry.Session, out var payload))
        {
            return false;
        }

        var result = builder.BuildKeyframeResponse(observer, payload);

        if (result.Success)
        {
            if (result.AlreadySentThisTick)
            {
                return false;
            }

            _metrics.KeyframeServed();
            var send = entry.Sender.SendKeyframeResponseAsync(result);
            if (!send.IsCompletedSuccessfully)
            {
                _ = _sends.ObserveAsync(send.AsTask(), entry.Session);
            }

            _metrics.SnapshotsSent(1);
            return true;
        }

        if (result.ErrorCode == KeyframeResponseErrorCode.ZoneMismatch)
        {
            // The request named a zone the session already left. Its zone change already forced a keyframe
            // in the zone it observes now, so dropping the stale request loses nothing and must never
            // become a session-fatal protocol error.
            _metrics.KeyframeDropped();
            return false;
        }

        _metrics.KeyframeFailed();
        var failure = entry.Sender.SendKeyframeResponseAsync(result);
        if (!failure.IsCompletedSuccessfully)
        {
            _ = _sends.ObserveAsync(failure.AsTask(), entry.Session);
        }

        _logger.LogWarning(
            "The keyframe request of session {SessionId} could not be answered ({ErrorCode}); the session is kept and a structured error is framed.",
            entry.Session,
            result.ErrorCode
        );

        return true;
    }

    /// <summary>Applies the flow hint of one built snapshot to the observer's interest state.</summary>
    /// <remarks>
    /// <para>
    /// A slow client is marked slow and takes the reduced radius immediately. Recovery is slower on purpose:
    /// after <see cref="SnapshotClientFlowPolicy.SlowClientRecoveryBuilds"/> consecutive attempts whose
    /// <b>measured backlog is below the threshold</b>, the observer's own registered radius comes back, so a
    /// link that recovers does not keep a permanently reduced area of interest and a marginal link does not
    /// oscillate.
    /// </para>
    /// <para>
    /// A coalesced build counts as an attempt. The builder computes the hint before it decides to skip, so the
    /// hint of a skipped result still reports the backlog measured on that tick; skipping only means no
    /// payload was encoded, not that no evidence arrived.
    /// </para>
    /// <para>
    /// The measured backlog, not <see cref="SnapshotFlowHint.SuggestedSlowClient"/>, is what ends the latch.
    /// The hint folds the observer's own slow flag into its verdict (it also governs the reduced budget and
    /// the build interval), so it would keep reporting "slow" forever once set. Only evidence that the client
    /// caught up can clear the latch, which is what makes the policy two-way instead of one-way.
    /// </para>
    /// <para>
    /// The "needs a fresh session" fact is permanent (aliases are never reused) and the hint repeats it on
    /// every build, so it is logged once per observer and counted every time.
    /// </para>
    /// </remarks>
    private void ApplyFlowHint(ServerObserverReplication entry, ObserverInterest observer, in SnapshotFlowHint hint)
    {
        if (hint.AliasExhausted)
        {
            _metrics.AliasExhausted();
        }

        if (hint.SuggestedReconnect && !entry.ReconnectReported)
        {
            entry.ReconnectReported = true;
            _logger.LogWarning(
                "Session {SessionId} spent its lifetime alias budget and its own player has no alias; the client needs a fresh session. This is reported once per observer.",
                entry.Session
            );
        }

        if (hint.BacklogSnapshots >= _flowPolicy.SlowClientBacklogSnapshots)
        {
            entry.CleanBuilds = 0;
            _interest.SetSlowClient(entry.Session, true);

            if (hint.SuggestedRadiusChunks < entry.BaseRadiusChunks)
            {
                entry.RadiusReduced = true;

                if (hint.SuggestedRadiusChunks != observer.Policy.RadiusChunks)
                {
                    SetRadius(entry.Session, observer, hint.SuggestedRadiusChunks);
                }
            }

            return;
        }

        if (!entry.RadiusReduced)
        {
            // The client is not lagging and no reduction is outstanding: release the budget latch so a
            // transient backlog does not outlive the condition that set it.
            _interest.SetSlowClient(entry.Session, false);
            return;
        }

        entry.CleanBuilds++;

        if (entry.CleanBuilds < _flowPolicy.SlowClientRecoveryBuilds)
        {
            return;
        }

        entry.CleanBuilds = 0;
        entry.RadiusReduced = false;
        _interest.SetSlowClient(entry.Session, false);

        if (observer.Policy.RadiusChunks == entry.BaseRadiusChunks)
        {
            return;
        }

        SetRadius(entry.Session, observer, entry.BaseRadiusChunks);

        _logger.LogInformation(
            "Session {SessionId} recovered from the slow-client budget after {CleanBuilds} clean replication attempt(s); its interest radius is restored to {RadiusChunks} chunk(s).",
            entry.Session,
            _flowPolicy.SlowClientRecoveryBuilds,
            entry.BaseRadiusChunks
        );
    }

    /// <summary>Replaces an observer's interest radius, keeping its party rule and budget.</summary>
    private void SetRadius(SessionId session, ObserverInterest observer, int radiusChunks) =>
        _interest.SetPolicy(session, new InterestPolicy(radiusChunks, observer.Policy.Party, observer.Policy.Budget));

    /// <summary>Registers an observer and binds the character it loaded.</summary>
    private bool TryRegisterObserver(
        ZoneState zone,
        SessionActor actor,
        SessionCharacter character,
        EntityHandle handle
    )
    {
        var transport = actor.Snapshots;
        if (transport is null)
        {
            // The session has no snapshot lane, so replication would have nowhere to send. Skipping is
            // explicit: a host that composes replication binds the lane in the actor factory.
            return false;
        }

        if (actor.Observer.Zone != zone.Id || !zone.World.Has<Position>(handle))
        {
            return false;
        }

        var position = zone.World.Read<Position>(handle);
        var observer = _interest.RegisterObserver(actor.Id, zone.Id, handle, position, _aliasCapacity);

        // The durable identity is bound before the first projection so a save can never invent one.
        _ = _persistence.Roster.EnsureCharacterBound(character.Key, character.Record);

        var entry = new ServerObserverReplication(
            actor.Id,
            zone.Id,
            character.Key,
            handle,
            new SnapshotSender(actor.Frames, transport),
            new GameplayEventEmitter(actor.Frames),
            observer
        )
        {
            BaseRadiusChunks = observer.Policy.RadiusChunks,
        };

        _observers.Add(entry);

        return true;
    }

    /// <summary>Releases every builder ledger of a session.</summary>
    private void ReleaseBuilders(SessionId session)
    {
        // Not just the current zone: a session that changed zone must not leave a ledger (and its known-alias
        // set) behind in the zone it left.
        foreach (var builder in _builders.Values)
        {
            _ = builder.Release(session);
        }
    }

    /// <summary>Queues one built snapshot without waiting for the client.</summary>
    /// <param name="entry">The observer's replication state.</param>
    /// <param name="result">The snapshot the builder produced.</param>
    /// <param name="keyframe">
    /// Whether this is a full keyframe, which travels reliably on the bulk channel when the transport can
    /// lose snapshot payloads.
    /// </param>
    private void SendSnapshot(ServerObserverReplication entry, in SnapshotBuildResult result, bool keyframe = false)
    {
        var send = keyframe ? entry.Sender.SendKeyframeAsync(result) : entry.Sender.SendAsync(result);

        _metrics.SnapshotsSent(1);

        if (!send.IsCompletedSuccessfully)
        {
            _ = _sends.ObserveAsync(send.AsTask(), entry.Session);
        }
    }

    /// <summary>Returns the snapshot builder of a zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="builder">The zone's builder when it exists.</param>
    /// <returns><see langword="true"/> when the zone was created.</returns>
    public bool TryGetBuilder(ZoneId zone, out SnapshotBuilder builder) => _builders.TryGetValue(zone, out builder!);

    /// <inheritdoc />
    public void Request(SessionId session, ReadOnlyMemory<byte> payload)
    {
        // Latest request wins: a client only ever needs the newest keyframe, and a queue would let a peer
        // grow server memory one control frame at a time.
        _keyframeRequests[session] = payload.ToArray();
        _metrics.KeyframeRequested();
    }
}
