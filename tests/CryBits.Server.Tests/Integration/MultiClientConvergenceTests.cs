using CryBits.Contracts.Combat;
using CryBits.Contracts.Progression;
using CryBits.Content.Definitions;
using System.Buffers;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using Microsoft.Extensions.Logging.Abstractions;
using CryBits.Core.Ids;
using CryBits.Networking.Commands;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Server.Composition;
using CryBits.Server.Interest;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Ticking;
using CryBits.Simulation.Snapshots;
using VitalPools = CryBits.Contracts.Vitals.VitalPools;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers two clients in one production zone: a command is accepted and applied, the snapshots the server
/// builds converge through acknowledgements, the tick's facts reach both observers, and a disconnect releases
/// every tick-side fact.
/// </summary>
/// <remarks>
/// The zone is the production layout's zone, so the systems, the component registry, the interest manager, the
/// snapshot builder, and the event emitter are the real ones. Only the transport, the session manager, and the
/// persistence worker are fakes.
/// </remarks>
public sealed class MultiClientConvergenceTests
{
    private static readonly EntityKey FirstKey = new(Guid.Parse("b2000000-0000-4000-8000-000000000001"));
    private static readonly EntityKey SecondKey = new(Guid.Parse("b2000000-0000-4000-8000-000000000002"));

    /// <summary>Two clients converge: accepted commands become deltas, facts, and an advanced baseline.</summary>
    [Fact]
    public async Task Two_clients_converge_through_commands_snapshots_and_events()
    {
        var sink = new AcceptingSnapshotSink();
        ProductionServerZoneLayout layout = new([TestData.Zone], sink);
        using var harness = new RuntimeHarness(
            layout: layout,
            budget: new CryBits.Networking.Snapshots.SnapshotBandwidthPolicy(24 * 1024, 8 * 1024));

        // The first tick creates the production zone; a client can only enter after that.
        harness.Tick();

        EntityHandle first = harness.SpawnPlayer(10, 10, FirstKey);
        EntityHandle second = harness.SpawnPlayer(11, 10, SecondKey);

        // The production combat system needs the attacker's combat state; the victim only needs vitals.
        _ = harness.LiveZone.World.Add(
            first,
            new AttackState(EntityHandle.None, 0, harness.Content.Rules.Combat.AttackCooldownTicks));

        JoinedSession firstSession = await harness.JoinAsync(record: FirstRecord(), key: FirstKey);
        JoinedSession secondSession = await harness.JoinAsync(record: SecondRecord(), key: SecondKey);

        int firstBefore = harness.LiveZone.World.Read<VitalPools>(second).Hp;

        // Tick one registers both observers and sends the first snapshot of each.
        TickResult registration = harness.Tick();

        Assert.Equal(1, registration.ZonesTicked);
        Assert.Equal(2, harness.Host.ObserverCount);
        Assert.Single(firstSession.Snapshots);
        Assert.Single(secondSession.Snapshots);

        SnapshotReadResult keyframe = Decode(firstSession);
        Assert.True((keyframe.Header.Flags & SnapshotFlags.Keyframe) != 0);
        Assert.Equal(0u, keyframe.Header.BaselineSequence);

        uint acknowledged = keyframe.Header.SnapshotSequence;

        // The client acknowledges the snapshot the server sent, through the session-message path the transport
        // uses; the actor applies it before the next tick's handoff copies it into the interest state.
        await AcknowledgeAsync(firstSession, acknowledged);

        // One attack command: accepted by ingress, applied by the production combat system.
        uint sequence = 1;
        WireEntityId victimAlias = AliasOf(harness, firstSession, second);

        Assert.True(
            harness.QueueCommand(
                firstSession,
                RuntimeHarness.FrameCommand(
                    MessageIds.Attack,
                    new Attack(OwnAlias(harness, firstSession, first).Value, sequence, victimAlias.Value),
                    sequence),
                sequence));

        TickResult attack = harness.Tick();

        Assert.Equal(1, attack.CommandsAccepted);
        Assert.Equal(0, attack.ZonesFaulted);
        Assert.False(attack.FanOutFaulted);
        Assert.Equal(1, attack.EventsConsumed);
        Assert.True(harness.LiveZone.World.Read<VitalPools>(second).Hp < firstBefore);

        // The delta the attacker receives is built on the acknowledged baseline and carries the new vitals.
        SnapshotReadResult delta = Decode(firstSession);
        Assert.Equal(acknowledged, delta.Header.BaselineSequence);
        Assert.Equal(acknowledged + 1, delta.Header.SnapshotSequence);
        Assert.True((delta.Header.Flags & SnapshotFlags.Keyframe) == 0);

        EntityUpdateSnapshot update = Assert.Single(
            delta.Updates,
            candidate => candidate.Id == victimAlias);
        Assert.NotEqual(
            0ul,
            update.ComponentMask & SnapshotComponentId.Mask(SnapshotComponentId.Vitals));

        // Both observers can resolve the subjects, so both receive the same damage fact.
        Assert.Single(DamageEvents(firstSession));
        Assert.Single(DamageEvents(secondSession));
        Assert.Equal(2, harness.Metrics.EventsEmittedCount);

        // A second acknowledgement advances the baseline again: the client keeps converging on deltas.
        await AcknowledgeAsync(firstSession, delta.Header.SnapshotSequence);
        harness.Tick();

        // The persistence phase extracted a durable record for the player, keyed by its durable identity.
        CharacterSnapshot durable = sink.Snapshots.Last(candidate => candidate.Key.Equals(FirstKey));
        Assert.Equal(TestData.Zone, durable.Zone);
        Assert.True(durable.Tick.Value > 0);
        Assert.NotEmpty(durable.Profile.Name.ToString());

        SnapshotReadResult converged = Decode(firstSession);
        Assert.True(converged.Header.BaselineSequence >= delta.Header.SnapshotSequence);
    }

    /// <summary>The player who dies and the player who watched both hear about it, once.</summary>
    [Fact]
    public async Task A_death_is_told_to_the_dead_player_and_the_observer()
    {
        ProductionServerZoneLayout layout = new([TestData.Zone], new AcceptingSnapshotSink());
        using var harness = new RuntimeHarness(layout: layout);
        harness.Tick();
        EntityHandle first = harness.SpawnPlayer(10, 10, FirstKey);
        EntityHandle second = harness.SpawnPlayer(11, 10, SecondKey);
        _ = harness.LiveZone.World.Add(
            first,
            new AttackState(EntityHandle.None, 0, harness.Content.Rules.Combat.AttackCooldownTicks));
        using (var vitals = harness.LiveZone.World.Write<VitalPools>(second))
        {
            vitals.Value = vitals.Value with { Hp = 1 };
        }

        JoinedSession attacker = await harness.JoinAsync(record: FirstRecord(), key: FirstKey);
        JoinedSession victim = await harness.JoinAsync(record: SecondRecord(), key: SecondKey);
        harness.Tick();

        Assert.True(
            harness.QueueCommand(
                attacker,
                RuntimeHarness.FrameCommand(
                    MessageIds.Attack,
                    new Attack(OwnAlias(harness, attacker, first).Value, 1, AliasOf(harness, attacker, second).Value),
                    1),
                1));
        for (var tick = 0; tick < 4; tick++)
        {
            harness.Tick();
        }

        ushort died = GameplayEventIds.MessageId(GameplayEventKind.EntityDied);
        foreach (JoinedSession session in new[] { attacker, victim })
        {
            Assert.Single(
                session.ControlFrames,
                frame => FrameCodec.Read(new ReadOnlySequence<byte>(frame)).Header.MessageId == died);
        }
    }

    /// <summary>A refused stat point is answered to the player who asked, and to nobody else.</summary>
    [Fact]
    public async Task A_refused_command_is_told_to_its_sender()
    {
        ProductionServerZoneLayout layout = new([TestData.Zone], new AcceptingSnapshotSink());
        using var harness = new RuntimeHarness(layout: layout);
        harness.Tick();
        EntityHandle first = harness.SpawnPlayer(10, 10, FirstKey);
        _ = harness.SpawnPlayer(11, 10, SecondKey);
        using (var progression = harness.LiveZone.World.Write<ProgressionState>(first))
        {
            progression.Value = progression.Value with { StatPoints = 0 };
        }

        JoinedSession asker = await harness.JoinAsync(record: FirstRecord(), key: FirstKey);
        JoinedSession other = await harness.JoinAsync(record: SecondRecord(), key: SecondKey);
        harness.Tick();

        Assert.True(
            harness.QueueCommand(
                asker,
                RuntimeHarness.FrameCommand(
                    MessageIds.AllocateStat,
                    new AllocateStat(OwnAlias(harness, asker, first).Value, 1, AttributeKind.Strength),
                    1),
                1));
        harness.Tick();

        static bool IsRejection(byte[] frame) =>
            FrameCodec.Read(new ReadOnlySequence<byte>(frame)).Header.MessageId == MessageIds.CommandRejected;
        Assert.Single(asker.ControlFrames, IsRejection);
        Assert.DoesNotContain(other.ControlFrames, IsRejection);
    }

    /// <summary>
    /// A client whose acknowledgements take several ticks leaves keyframes behind as soon as the first one
    /// arrives over the wire.
    /// </summary>
    [Fact]
    public async Task A_client_a_round_trip_behind_still_gets_deltas()
    {
        ProductionServerZoneLayout layout = new([TestData.Zone], new AcceptingSnapshotSink());
        using var harness = new RuntimeHarness(layout: layout);
        harness.Tick();
        _ = harness.SpawnPlayer(10, 10, FirstKey);
        JoinedSession session = await harness.JoinAsync(record: FirstRecord(), key: FirstKey);

        harness.Tick();
        uint first = Decode(session).Header.SnapshotSequence;
        harness.Tick();
        harness.Tick();
        Assert.True((Decode(session).Header.Flags & SnapshotFlags.Keyframe) != 0);

        var payload = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.SnapshotAck, new SnapshotAck(TestData.Zone.Value, first), payload));
        var frame = new ArrayBufferWriter<byte>();
        FrameCodec.Write(
            frame,
            FrameCodec.CreateHeader(
                MessageIds.SnapshotAck, FrameFlags.None, MessageChannel.Control, 1, payload.WrittenSpan),
            payload.WrittenSpan);
        new SessionReceiveRouter(NullLogger.Instance).OnReceived(
            session.Actor, TransportReceiveResult.Ok(ChannelKind.Control, frame.WrittenMemory));
        await session.Actor.ProcessAllAsync(TestContext.Current.CancellationToken);
        harness.Tick();

        SnapshotReadResult delta = Decode(session);
        Assert.Equal(SnapshotFlags.None, delta.Header.Flags & SnapshotFlags.Keyframe);
        Assert.Equal(first, delta.Header.BaselineSequence);
    }

    /// <summary>A disconnect releases the observer, the builder ledger, and the character binding.</summary>
    [Fact]
    public async Task A_disconnect_releases_every_tick_side_fact()
    {
        ProductionServerZoneLayout layout = new([TestData.Zone], new AcceptingSnapshotSink());
        using var harness = new RuntimeHarness(layout: layout);
        harness.Tick();

        _ = harness.SpawnPlayer(10, 10, FirstKey);
        _ = harness.SpawnPlayer(11, 10, SecondKey);

        JoinedSession firstSession = await harness.JoinAsync(record: FirstRecord(), key: FirstKey);
        JoinedSession secondSession = await harness.JoinAsync(record: SecondRecord(), key: SecondKey);

        harness.Tick();

        Assert.Equal(2, harness.Host.ObserverCount);
        Assert.Equal(2, harness.Interest.ObserverCount);
        Assert.Equal(2, harness.Persistence.Roster.BoundCharacterCount);
        Assert.True(
            harness.Host.Replicator.TryGetBuilder(TestData.Zone, out SnapshotBuilder builder));
        Assert.True(builder.TryGetLedger(firstSession.Id, out _));

        int snapshotsBefore = firstSession.Snapshots.Count;

        // The session closes and leaves the manager: the next tick retires every tick-side fact of it.
        await firstSession.Actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        harness.Sessions.Live.Remove(firstSession.Actor);

        harness.Tick();

        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.Equal(1, harness.Interest.ObserverCount);
        Assert.Equal(1, harness.Persistence.Roster.BoundCharacterCount);
        Assert.False(builder.TryGetLedger(firstSession.Id, out _));
        Assert.False(harness.Host.Observers.TryGetEmitter(firstSession.Id, out _));
        Assert.Equal(snapshotsBefore, firstSession.Snapshots.Count);

        // The remaining client still replicates.
        Assert.True(secondSession.Snapshots.Count > 1);
    }

    /// <summary>The durable record of the first client.</summary>
    private static CryBits.Persistence.Models.CharacterRecord FirstRecord() =>
        TestData.Character("Alice", characterId: Guid.Parse("c3000000-0000-4000-8000-000000000001"));

    /// <summary>The durable record of the second client.</summary>
    private static CryBits.Persistence.Models.CharacterRecord SecondRecord() =>
        TestData.Character("Bob", characterId: Guid.Parse("c3000000-0000-4000-8000-000000000002"));

    /// <summary>Sends one acknowledgement through the session's message queue and drains it.</summary>
    private static async Task AcknowledgeAsync(JoinedSession session, uint snapshotSequence)
    {
        Assert.True(session.Actor.TryEnqueue(new SessionMessage.SnapshotAcknowledged(snapshotSequence, 0)));
        await session.Actor.ProcessAllAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Decodes the newest snapshot a session received.</summary>
    private static SnapshotReadResult Decode(JoinedSession session)
    {
        Assert.NotEmpty(session.Snapshots);

        SnapshotReadResult decoded = SnapshotCodec.Read(
            new ReadOnlySequence<byte>(session.Snapshots[^1]));
        Assert.True(decoded.Success);

        return decoded;
    }

    /// <summary>Returns the observer alias of an entity.</summary>
    private static WireEntityId AliasOf(RuntimeHarness harness, JoinedSession session, EntityHandle handle)
    {
        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.True(observer.Aliases.TryGetAlias(handle, out WireEntityId alias));

        return alias;
    }

    /// <summary>Returns the session's own alias of its character.</summary>
    private static WireEntityId OwnAlias(RuntimeHarness harness, JoinedSession session, EntityHandle handle) =>
        AliasOf(harness, session, handle);

    /// <summary>Decodes every damage event frame the session received.</summary>
    private static List<DamageDealt> DamageEvents(JoinedSession session)
    {
        ushort messageId = GameplayEventIds.MessageId(GameplayEventKind.DamageDealt);
        var events = new List<DamageDealt>();

        foreach (byte[] frame in session.ControlFrames)
        {
            var read = CryBits.Networking.Framing.FrameCodec.Read(new ReadOnlySequence<byte>(frame));
            if (!read.Success || read.Header.MessageId != messageId)
            {
                continue;
            }

            byte[] body = read.Payload.IsSingleSegment ? read.Payload.First.ToArray() : read.Payload.ToArray();

            Assert.True(
                MessageRegistry.TryRead(messageId, body, out object? message, out var error),
                error.Detail);

            events.Add(Assert.IsType<DamageDealt>(message));
        }

        return events;
    }

    /// <summary>Accepts and records every character snapshot the persistence phase extracts.</summary>
    private sealed class AcceptingSnapshotSink : ICharacterSnapshotSink
    {
        private readonly List<CharacterSnapshot> _snapshots = [];

        /// <summary>The snapshots the sink accepted, in extraction order.</summary>
        public IReadOnlyList<CharacterSnapshot> Snapshots
        {
            get
            {
                lock (_snapshots)
                {
                    return [.. _snapshots];
                }
            }
        }

        /// <inheritdoc />
        public bool TryEnqueue(in CharacterSnapshot snapshot)
        {
            lock (_snapshots)
            {
                _snapshots.Add(snapshot);
            }

            return true;
        }
    }
}
