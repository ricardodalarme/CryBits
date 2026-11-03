using System.Buffers;
using System.Buffers.Binary;
using CryBits.Core.Ids;
using CryBits.Protocol.Commands;
using CryBits.Protocol.Errors;
using CryBits.Protocol.Framing;
using CryBits.Protocol.Messages;
using CryBits.Protocol.Snapshots;
using CryBits.Server.Interest;
using CryBits.Server.Replication;
using CryBits.Server.Tests.Ingress;
using CryBits.Server.Ticking;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Systems.Combat;
using CryBits.Simulation.Systems.Movement;
using Vitals = CryBits.Simulation.Contracts.Components.Vitals;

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
        using var harness = new RuntimeHarness(systems: [new MovementSystem(), new CombatSystem()]);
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
        uint sequence)
    {
        WireEntityId alias = OwnAlias(harness, session, sender);
        var frame = RuntimeHarness.FrameCommand(
            MessageIds.Chat,
            new Chat(alias.Value, sequence, WireChatChannel.Local, text, string.Empty),
            sequence);

        Assert.True(harness.QueueCommand(session, frame, sequence));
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
