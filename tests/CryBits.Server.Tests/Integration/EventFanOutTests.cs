using CryBits.Contracts.Commands;
using CryBits.Content.Definitions;
using System.Buffers;
using System.Buffers.Binary;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Commands;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Server.Interest;
using CryBits.Server.Replication;
using CryBits.Server.Tests.Ingress;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Ticking;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Movement;
using Vitals = CryBits.Contracts.Components.Vitals;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the whole-tick event fan-out: every phase's facts reach the observers that can resolve them, in
/// order, exactly once, and an event agrees with the snapshot of the same tick.
/// </summary>
/// <remarks>
/// The tests drive the production graph: ingress, the real zone systems, the real interest manager, the real
/// snapshot builder, and the real event emitter. Only the transport, the session manager, and the persistence
/// worker are fakes.
/// </remarks>
public sealed class EventFanOutTests
{
    private static readonly EntityKey FarKey = new(Guid.Parse("0f0f0f0f-2222-3333-4444-555555555555"));
    private static readonly EntityKey BystanderKey = new(Guid.Parse("0f0f0f0f-3333-4444-5555-666666666666"));

    /// <summary>An observer only receives a fact whose subject is in its own area of interest.</summary>
    [Fact]
    public async Task Observers_with_different_areas_of_interest_see_only_their_visible_facts()
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);
        EntityHandle near = harness.SpawnPlayer(10, 10);
        _ = harness.SpawnPlayer(300, 300, FarKey);

        JoinedSession nearSession = await harness.JoinAsync();
        JoinedSession farSession = await harness.JoinAsync(key: FarKey);

        // The first tick registers both observers and assigns their aliases.
        harness.Tick();

        QueueChat(harness, nearSession, near, "hello zone", sequence: 1);
        TickResult result = harness.Tick();

        Assert.Equal(1, result.EventsConsumed);
        Assert.Equal(1, harness.Metrics.EventsEmittedCount);
        Assert.Equal(1, harness.Metrics.EventsSkippedCount);
        Assert.Equal(1, harness.Metrics.EventsConsumedCount);
        Assert.False(result.FanOutFaulted);

        var seen = Assert.Single(ChatEvents(nearSession));
        Assert.Equal("hello zone", seen.Message);
        Assert.Empty(ChatEvents(farSession));
    }

    /// <summary>Facts of one tick are delivered in emission order, exactly once per observer.</summary>
    [Fact]
    public async Task Facts_are_delivered_in_order_without_duplicates()
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);
        EntityHandle player = harness.SpawnPlayer(10, 10);
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        QueueChat(harness, session, player, "first", sequence: 1);
        QueueChat(harness, session, player, "second", sequence: 2);

        TickResult result = harness.Tick();

        Assert.Equal(2, result.EventsConsumed);
        Assert.Equal(2, harness.Metrics.EventsEmittedCount);
        Assert.Equal(0, harness.Metrics.EventsSkippedCount);
        Assert.Equal(["first", "second"], ChatEvents(session).Select(chat => chat.Message));
    }

    /// <summary>A whisper reaches its recipient and the sender's echo, never a bystander.</summary>
    [Fact]
    public async Task A_whisper_reaches_its_recipient_and_the_sender_but_not_a_bystander()
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);

        EntityHandle alice = harness.SpawnPlayer(10, 10, IngressTestKit.PlayerKey, "Alice");
        _ = harness.SpawnPlayer(11, 10, FarKey, "Bob");
        _ = harness.SpawnPlayer(12, 10, BystanderKey, "Carol");

        JoinedSession aliceSession = await harness.JoinAsync(key: IngressTestKit.PlayerKey);
        JoinedSession bobSession = await harness.JoinAsync(key: FarKey);
        JoinedSession carolSession = await harness.JoinAsync(key: BystanderKey);

        // The first tick registers every observer and assigns its aliases. All three are adjacent, so each can
        // resolve the sender: visibility alone would broadcast the whisper to Carol.
        harness.Tick();

        QueueWhisper(harness, aliceSession, alice, "Bob", "for you only", sequence: 1);
        TickResult result = harness.Tick();

        Assert.Equal(1, result.EventsConsumed);
        Assert.False(result.FanOutFaulted);

        // Two frames: the addressee and the sender's own echo.
        Assert.Equal(2, harness.Metrics.EventsEmittedCount);
        Assert.Equal(1, harness.Metrics.EventsSkippedCount);

        var echo = Assert.Single(ChatEvents(aliceSession));
        Assert.Equal("for you only", echo.Message);

        var delivered = Assert.Single(ChatEvents(bobSession));
        Assert.Equal("for you only", delivered.Message);
        Assert.Equal(echo.Sender, delivered.Sender);

        Assert.Empty(ChatEvents(carolSession));
    }

    /// <summary>A party or trade line reaches only the sender's echo until a real audience exists.</summary>
    [Theory]
    [InlineData(ChatChannel.Party)]
    [InlineData(ChatChannel.Trade)]
    public async Task Addressed_party_and_trade_lines_reach_only_the_sender_echo(ChatChannel channel)
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);

        EntityHandle alice = harness.SpawnPlayer(10, 10, IngressTestKit.PlayerKey, "Alice");
        _ = harness.SpawnPlayer(11, 10, FarKey, "Bob");
        _ = harness.SpawnPlayer(12, 10, BystanderKey, "Carol");

        JoinedSession aliceSession = await harness.JoinAsync(key: IngressTestKit.PlayerKey);
        JoinedSession bobSession = await harness.JoinAsync(key: FarKey);
        JoinedSession carolSession = await harness.JoinAsync(key: BystanderKey);

        // All three are adjacent, so every observer resolves the sender: only the audience rule can keep the
        // line out of the two bystanders.
        harness.Tick();

        QueueChat(harness, aliceSession, alice, "addressed only", sequence: 1, channel: channel);
        TickResult result = harness.Tick();

        Assert.Equal(1, result.EventsConsumed);
        Assert.False(result.FanOutFaulted);

        // One frame for the sender's echo; the two bystanders are skipped.
        Assert.Equal(1, harness.Metrics.EventsEmittedCount);
        Assert.Equal(2, harness.Metrics.EventsSkippedCount);

        var echo = Assert.Single(ChatEvents(aliceSession));
        Assert.Equal("addressed only", echo.Message);
        Assert.Equal(channel, echo.Channel);

        Assert.Empty(ChatEvents(bobSession));
        Assert.Empty(ChatEvents(carolSession));
    }

    /// <summary>A global line is fanned out only inside the zone that emitted it.</summary>
    [Fact]
    public async Task A_global_line_stays_inside_the_emitting_zone()
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()], withSecondZone: true);

        EntityHandle alice = harness.SpawnPlayer(10, 10, IngressTestKit.PlayerKey, "Alice");
        JoinedSession aliceSession = await harness.JoinAsync(key: IngressTestKit.PlayerKey);

        _ = ReplicationTestKit.NewPlayer(harness.SecondZone!, 10, 10, "Bob", FarKey);
        JoinedSession bobSession = await harness.JoinAsync(key: FarKey);
        bobSession.Actor.Observer.EnterZone(harness.SecondZoneId);

        // The first tick creates both zones and registers each observer in its own zone.
        harness.Tick();
        Assert.Equal(2, harness.Host.ObserverCount);

        QueueChat(harness, aliceSession, alice, "hello server", sequence: 1, channel: ChatChannel.Global);
        TickResult result = harness.Tick();

        Assert.Equal(1, result.EventsConsumed);
        Assert.False(result.FanOutFaulted);

        // Cross-zone global chat is a W7-I gap: the contract wording is broader than the fan-out, which is
        // per zone. The observer in the other zone must not receive the line.
        var delivered = Assert.Single(ChatEvents(aliceSession));
        Assert.Equal("hello server", delivered.Message);
        Assert.Empty(ChatEvents(bobSession));
    }

    /// <summary>Dialogue facts reach only the player they name, never another observer.</summary>
    [Fact]
    public async Task Dialogue_facts_are_delivered_only_to_their_player()
    {
        var speaker = new ContentId<NpcDefinition>(Guid.Parse("b1000000-0000-4000-8000-000000000001"));
        var dialogue = new ContentId<DialogueDefinition>(Guid.Parse("b1000000-0000-4000-8000-000000000002"));
        var probe = new DialogueFactProbeSystem(speaker, dialogue, node: 2, choices: 41);
        using var harness = new RuntimeHarness(systems: [probe]);

        EntityHandle alice = harness.SpawnPlayer(10, 10, IngressTestKit.PlayerKey, "Alice");
        EntityHandle bob = harness.SpawnPlayer(11, 10, FarKey, "Bob");
        JoinedSession aliceSession = await harness.JoinAsync(key: IngressTestKit.PlayerKey);
        JoinedSession bobSession = await harness.JoinAsync(key: FarKey);

        // The first tick registers both observers; enable the probe afterwards.
        harness.Tick();
        probe.Enabled = true;
        TickResult result = harness.Tick();

        Assert.Equal(4, result.EventsConsumed);
        Assert.False(result.FanOutFaulted);

        var aliceShown = Assert.Single(DecodeEvents<DialogueShown>(
            aliceSession,
            GameplayEventIds.MessageId(GameplayEventKind.DialogueShown)));
        var bobShown = Assert.Single(DecodeEvents<DialogueShown>(
            bobSession,
            GameplayEventIds.MessageId(GameplayEventKind.DialogueShown)));

        Assert.Equal(AliasOf(harness, aliceSession, alice).Value, aliceShown.Entity);
        Assert.Equal(AliasOf(harness, bobSession, bob).Value, bobShown.Entity);
        Assert.Equal(speaker.Value, aliceShown.Speaker);
        Assert.Equal(dialogue.Value, aliceShown.Dialogue);
        Assert.Equal(2, aliceShown.Node);
        Assert.Equal(41, aliceShown.Choices);
        Assert.Equal(aliceShown.Entity, Assert.Single(DecodeEvents<DialogueClosed>(
            aliceSession,
            GameplayEventIds.MessageId(GameplayEventKind.DialogueClosed))).Entity);
        Assert.Equal(bobShown.Entity, Assert.Single(DecodeEvents<DialogueClosed>(
            bobSession,
            GameplayEventIds.MessageId(GameplayEventKind.DialogueClosed))).Entity);
    }

    /// <summary>A command rejection is not delivered by the fan-out; it travels to its sender only.</summary>
    [Fact]
    public async Task Rejection_facts_are_not_fanned_out()
    {
        using var harness = new RuntimeHarness(systems: [new SuppressedFactProbeSystem()]);
        _ = harness.SpawnPlayer(10, 10);
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        TickResult result = harness.Tick();

        // The death, the respawn and the rejection name no entity, so nothing is framed.
        Assert.Equal(3, result.EventsConsumed);
        Assert.Equal(0, harness.Metrics.EventsEmittedCount);
        Assert.Equal(4, harness.Metrics.EventsSkippedCount);
        Assert.Empty(session.ControlFrames);
    }

    /// <summary>A faulted send marks the tick faulted without aborting replication or starving a peer.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_send_marks_the_tick_faulted_and_keeps_the_tick_running(bool throwSynchronously)
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);
        _ = harness.SpawnPlayer(10, 10, IngressTestKit.PlayerKey, "Alice");
        EntityHandle healthy = harness.SpawnPlayer(11, 10, FarKey, "Bob");

        JoinedSession failingSession = await harness.JoinAsync(key: IngressTestKit.PlayerKey);
        JoinedSession healthySession = await harness.JoinAsync(key: FarKey);

        harness.Tick();

        // The failing lane rejects only control traffic, so the replication lane still works and the test
        // isolates the fan-out.
        failingSession.Transport.SendBehavior = channel => channel == ChannelKind.Control
            ? FailedSend(throwSynchronously)
            : ValueTask.CompletedTask;

        int snapshotsBefore = failingSession.Snapshots.Count;

        QueueChat(harness, healthySession, healthy, "ping", sequence: 1);
        TickResult result = harness.Tick();

        Assert.True(result.FanOutFaulted);
        Assert.True(result.IsFaulted);
        Assert.Equal(1, result.ZonesTicked);
        Assert.Equal(0, result.ZonesFaulted);
        Assert.False(result.ReplicationFaulted);
        Assert.True(harness.Metrics.EventFanOutFaultCount >= 1);

        // The replication pass had already queued this tick's snapshot before the fan-out ran.
        Assert.True(failingSession.Snapshots.Count > snapshotsBefore);

        // The healthy observer still received the fact: one failing lane starves nobody.
        var delivered = Assert.Single(ChatEvents(healthySession));
        Assert.Equal("ping", delivered.Message);
    }

    /// <summary>A failure that surfaces after the tick is reported by the next fan-out.</summary>
    [Fact]
    public async Task A_deferred_send_failure_is_reported_by_the_next_fan_out()
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);
        EntityHandle player = harness.SpawnPlayer(10, 10);
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        var pending = new TaskCompletionSource();
        session.Transport.SendBehavior = channel => channel == ChannelKind.Control
            ? new ValueTask(pending.Task)
            : ValueTask.CompletedTask;

        QueueChat(harness, session, player, "deferred", sequence: 1);
        TickResult emitTick = harness.Tick();

        // The tick never waits for a client queue, so an incomplete send cannot mark it.
        Assert.False(emitTick.FanOutFaulted);

        long faultsBefore = harness.Metrics.EventFanOutFaultCount;

        // Complete the send with a failure. The continuation runs inline, so the host observes it at once.
        pending.SetException(new IOException("The outbound queue rejected the frame."));

        session.Transport.SendBehavior = null;

        TickResult nextTick = harness.Tick();

        Assert.True(nextTick.FanOutFaulted);
        Assert.Equal(faultsBefore + 1, harness.Metrics.EventFanOutFaultCount);
    }

    /// <summary>A cancelled send is a closing session, not a fault, and starves nobody.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancellation_is_not_a_fan_out_fault(bool cancelSynchronously)
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);
        _ = harness.SpawnPlayer(10, 10, IngressTestKit.PlayerKey, "Alice");
        EntityHandle healthy = harness.SpawnPlayer(11, 10, FarKey, "Bob");

        JoinedSession cancelled = await harness.JoinAsync(key: IngressTestKit.PlayerKey);
        JoinedSession other = await harness.JoinAsync(key: FarKey);

        harness.Tick();

        var pending = cancelSynchronously ? null : new TaskCompletionSource();

        // The first observer's control lane cancels; the second observer must still receive the fact.
        cancelled.Transport.SendBehavior = channel =>
        {
            if (channel != ChannelKind.Control)
            {
                return ValueTask.CompletedTask;
            }

            if (cancelSynchronously)
            {
                throw new OperationCanceledException("The session is closing.");
            }

            return new ValueTask(pending!.Task);
        };

        QueueChat(harness, other, healthy, "still here", sequence: 1);
        TickResult emitTick = harness.Tick();

        Assert.False(emitTick.FanOutFaulted);
        Assert.Equal(0, harness.Metrics.EventFanOutFaultCount);

        var delivered = Assert.Single(ChatEvents(other));
        Assert.Equal("still here", delivered.Message);

        if (pending is not null)
        {
            // A deferred cancellation that surfaces after the tick must not be reported as a fault either.
            pending.SetException(new OperationCanceledException("The session is closing."));
        }

        TickResult observedTick = harness.Tick();

        Assert.False(observedTick.FanOutFaulted);
        Assert.False(observedTick.IsFaulted);
        Assert.Equal(0, harness.Metrics.EventFanOutFaultCount);
    }

    /// <summary>A fact the per-type capacity refuses is counted, not silently lost.</summary>
    [Fact]
    public async Task A_dropped_fact_is_counted()
    {
        using var harness = new RuntimeHarness(
            systems: [new ChatFactProbeSystem()],
            eventBatchCapacity: 1);

        EntityHandle player = harness.SpawnPlayer(10, 10);
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        QueueChat(harness, session, player, "one", sequence: 1);
        QueueChat(harness, session, player, "two", sequence: 2);
        QueueChat(harness, session, player, "three", sequence: 3);

        TickResult result = harness.Tick();

        Assert.Equal(1, result.EventsConsumed);
        Assert.Equal(2, result.EventsDropped);
        Assert.Equal(2, harness.Metrics.EventsDroppedCount);

        // The batch carries the first fact of the type and refuses the rest, so the client still sees one.
        Assert.Equal("one", Assert.Single(ChatEvents(session)).Message);
    }

    /// <summary>The facts of a tick are queued after that tick's snapshot and never before it.</summary>
    [Fact]
    public async Task Facts_are_queued_after_the_snapshot_of_the_same_tick()
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);
        EntityHandle player = harness.SpawnPlayer(10, 10);
        JoinedSession session = await harness.JoinAsync();
        harness.Tick();

        int before = session.Transport.Sent.Count;

        QueueChat(harness, session, player, "ordered", sequence: 1);
        harness.Tick();

        var queued = session.Transport.Sent.Skip(before).ToList();
        int snapshot = queued.FindIndex(entry => entry.Channel == ChannelKind.Snapshots);
        int fact = queued.FindIndex(
            entry => entry.Channel == ChannelKind.Control && FrameCodec.Read(new ReadOnlySequence<byte>(entry.Payload)).Header.MessageId == GameplayEventIds.MessageId(GameplayEventKind.ChatMessage));

        Assert.True(snapshot >= 0, "The tick queued no snapshot.");
        Assert.True(fact >= 0, "The tick queued no chat fact.");
        Assert.True(snapshot < fact, "The fact was queued before the snapshot of its own tick.");
    }

    /// <summary>A tick with no fact emits nothing and counts nothing.</summary>
    [Fact]
    public async Task A_tick_without_facts_emits_nothing()
    {
        using var harness = new RuntimeHarness(systems: [new ChatFactProbeSystem()]);
        _ = harness.SpawnPlayer(10, 10);
        _ = await harness.JoinAsync();
        harness.Tick();

        TickResult result = harness.Tick();

        Assert.Equal(0, result.EventsConsumed);
        Assert.Equal(0, harness.Metrics.EventsEmittedCount);
        Assert.Equal(0, harness.Metrics.EventsConsumedCount);
    }

    /// <summary>A damage fact and the vitals update of the same tick carry the same value.</summary>
    [Fact]
    public async Task A_damage_fact_and_the_snapshot_vitals_agree()
    {
        using var harness = new RuntimeHarness(
            budget: new CryBits.Networking.Snapshots.SnapshotBandwidthPolicy(24 * 1024, 8 * 1024),
            systems: [new MovementSystem(), new CombatSystem()]);
        EntityHandle attacker = harness.SpawnPlayer(10, 10);
        EntityHandle victim = harness.SpawnPlayer(11, 10, FarKey);

        // The attacker needs a combat state; the victim only needs position and vitals.
        _ = harness.Zone.World.Add(attacker, new Combat(EntityHandle.None, 0, 10));

        JoinedSession attackerSession = await harness.JoinAsync();
        JoinedSession victimSession = await harness.JoinAsync(key: FarKey);

        harness.Tick();

        int before = harness.Zone.World.Read<Vitals>(victim).Hp;
        WireEntityId victimAlias = AliasOf(harness, attackerSession, victim);
        uint sequence = 1;

        Assert.True(
            harness.QueueCommand(
                attackerSession,
                RuntimeHarness.FrameCommand(
                    MessageIds.Attack,
                    new Attack(OwnAlias(harness, attackerSession, attacker).Value, sequence, victimAlias.Value),
                    sequence),
                sequence));

        TickResult result = harness.Tick();

        var damage = Assert.Single(DamageEvents(attackerSession));
        int after = harness.Zone.World.Read<Vitals>(victim).Hp;

        Assert.Equal(before - after, damage.Amount);
        Assert.True(damage.Amount > 0);
        Assert.Equal(1, result.EventsConsumed);

        // Both observers can resolve the two subjects, so the same fact is emitted once to each.
        Assert.Single(DamageEvents(victimSession));

        // The snapshot the attacker received in the same tick carries the damage the fact reports.
        Assert.Equal(after, SnapshotHp(attackerSession, victimAlias));
        Assert.Equal(after, SnapshotHp(victimSession, AliasOf(harness, victimSession, victim)));
    }

    /// <summary>Rolls a chat frame with the sender's own alias and queues it for a session.</summary>
    private static void QueueChat(
        RuntimeHarness harness,
        JoinedSession session,
        EntityHandle sender,
        string text,
        uint sequence,
        ChatChannel channel = ChatChannel.Local)
    {
        WireEntityId alias = OwnAlias(harness, session, sender);
        var frame = RuntimeHarness.FrameCommand(
            MessageIds.Chat,
            new Chat(alias.Value, sequence, channel, text, string.Empty),
            sequence);

        Assert.True(harness.QueueCommand(session, frame, sequence));
    }

    /// <summary>Rolls a private chat frame and queues it for its sender.</summary>
    private static void QueueWhisper(
        RuntimeHarness harness,
        JoinedSession session,
        EntityHandle sender,
        string targetName,
        string text,
        uint sequence)
    {
        WireEntityId alias = OwnAlias(harness, session, sender);
        var frame = RuntimeHarness.FrameCommand(
            MessageIds.Chat,
            new Chat(alias.Value, sequence, ChatChannel.Private, text, targetName),
            sequence);

        Assert.True(harness.QueueCommand(session, frame, sequence));
    }

    /// <summary>Returns a send result that fails the way the test asked for.</summary>
    private static ValueTask FailedSend(bool throwSynchronously)
    {
        if (throwSynchronously)
        {
            throw new IOException("The outbound queue refused the frame.");
        }

        return ValueTask.FromException(new IOException("The outbound queue refused the frame."));
    }

    /// <summary>Returns the session's own alias of one of its entities.</summary>
    private static WireEntityId OwnAlias(RuntimeHarness harness, JoinedSession session, EntityHandle handle) =>
        AliasOf(harness, session, handle);

    /// <summary>Returns the observer alias of an entity, failing the test when it is not visible.</summary>
    private static WireEntityId AliasOf(RuntimeHarness harness, JoinedSession session, EntityHandle handle)
    {
        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.True(
            observer.Aliases.TryGetAlias(handle, out WireEntityId alias),
            "The session has no alias for the entity, so it cannot name it.");

        return alias;
    }

    /// <summary>Decodes every chat event frame the session received.</summary>
    private static List<ChatMessage> ChatEvents(JoinedSession session) =>
        DecodeEvents<ChatMessage>(session, GameplayEventIds.MessageId(GameplayEventKind.ChatMessage));

    /// <summary>Decodes every damage event frame the session received.</summary>
    private static List<DamageDealt> DamageEvents(JoinedSession session) =>
        DecodeEvents<DamageDealt>(session, GameplayEventIds.MessageId(GameplayEventKind.DamageDealt));

    /// <summary>Decodes every event frame of one message id the session received, in arrival order.</summary>
    private static List<T> DecodeEvents<T>(JoinedSession session, ushort messageId)
    {
        var decoded = new List<T>();

        foreach (byte[] frame in session.ControlFrames)
        {
            FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
            if (!read.Success || read.Header.MessageId != messageId)
            {
                continue;
            }

            byte[] body = read.Payload.IsSingleSegment ? read.Payload.First.ToArray() : read.Payload.ToArray();

            Assert.True(
                MessageRegistry.TryRead(messageId, body, out object? message, out ProtocolDecodeError error),
                error.Detail);

            decoded.Add(Assert.IsType<T>(message));
        }

        return decoded;
    }

    /// <summary>Reads the health an entity's latest snapshot record carries.</summary>
    private static int SnapshotHp(JoinedSession session, WireEntityId alias)
    {
        // The session acknowledges nothing, so the builder keeps sending keyframes; the last snapshot of the
        // tick therefore describes the entity's current state.
        for (var index = session.Snapshots.Count - 1; index >= 0; index--)
        {
            SnapshotReadResult snapshot = SnapshotCodec.Read(new ReadOnlySequence<byte>(session.Snapshots[index]));
            Assert.True(snapshot.Success);

            foreach (EntitySpawnSnapshot spawn in snapshot.Spawns)
            {
                if (spawn.Id == alias && TryReadHp(spawn.Components.Span, out int spawned))
                {
                    return spawned;
                }
            }

            foreach (EntityUpdateSnapshot update in snapshot.Updates)
            {
                if (update.Id == alias && TryReadHp(update.Components.Span, out int updated))
                {
                    return updated;
                }
            }
        }

        throw new Xunit.Sdk.XunitException($"No snapshot of the session carried a vitals record for {alias}.");
    }

    /// <summary>Reads the vitals entry of a component set.</summary>
    private static bool TryReadHp(ReadOnlySpan<byte> set, out int hp)
    {
        hp = 0;
        var offset = 0;

        while (set.Length - offset >= 4)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(set[offset..]);
            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(set[(offset + 2)..]);

            if (id == SnapshotComponentId.Vitals)
            {
                if (!SnapshotComponentBodyCodec.TryReadVitals(set.Slice(offset + 4, length), out Vitals vitals))
                {
                    return false;
                }

                hp = vitals.Hp;
                return true;
            }

            offset += 4 + length;
        }

        return false;
    }
}
