using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Common;
using CryBits.Contracts.Death;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Party;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Trade;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using System.Buffers;
using ChatMessageFact = CryBits.Contracts.Chat.ChatMessageEvent;

#pragma warning disable xUnit1051 // Every send in these tests is synchronous and in-memory; there is no cancellation to observe.

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the server half of ADR-056: typed W3-B events become generated payloads framed by
/// <see cref="ISessionFrames"/>, which owns the only per-channel sequence counter.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class GameplayEventEmissionTests
{
    [Fact]
    public async Task AVisualCueReachesOnlyAnObserverThatSeesWhereItHappens()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);
        var visual = new ContentId<VisualEffectDefinition>(Guid.Parse("e27f0000-0000-4000-8000-000000000001"));
        var map = harness.Observer.Position.Map;
        var near = new CryBits.Core.Math.TilePosition(11, 10).ToWorld();
        var far = new CryBits.Core.Math.TilePosition(2000, 2000).ToWorld();

        Assert.True(await emitter.EmitAsync(new VisualCueEvent(npc, visual, map, near, new Tick(3))));
        Assert.True(await emitter.EmitAsync(new VisualCueEvent(default, visual, map, near, new Tick(3))));
        Assert.False(await emitter.EmitAsync(new VisualCueEvent(default, visual, map, far, new Tick(3))));

        Assert.Equal(2, frames.Sent.Count);
        Assert.True(MessageRegistry.TryRead(MessageIds.VisualCue, frames.Sent[0].Payload, out object? decoded));
        var cue = Assert.IsType<VisualCue>(decoded);
        Assert.Equal(harness.AliasOf(npc).Value, cue.Entity);
        Assert.Equal(visual.Value, cue.Visual);
        Assert.Equal(near, new CryBits.Core.Math.WorldPosition(cue.X, cue.Y));
    }

    [Fact]
    public async Task ChatIsFramedOnControlWithItsGeneratedId()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);

        var fact = new ChatMessageFact(
            harness.LocalPlayer,
            CryBits.Contracts.Chat.ChatChannel.Local,
            FixedString256.From("hello"),
            new Tick(12));

        Assert.True(await emitter.EmitAsync(fact));

        RecordingFrames.Frame frame = Assert.Single(frames.Sent);
        Assert.Equal(MessageIds.ChatMessage, frame.MessageId);
        Assert.Equal(MessageChannel.Control, frame.Channel);

        Assert.True(MessageRegistry.TryRead(MessageIds.ChatMessage, frame.Payload, out object? decoded));
        var chat = Assert.IsType<ChatMessage>(decoded);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer).Value, chat.Sender);
        Assert.Equal(ChatChannel.Local, chat.Channel);
        Assert.Equal("hello", chat.Message);
        Assert.Equal(12ul, chat.Tick);
    }

    [Fact]
    public async Task APrivateLineIsFramedForItsAddresseeAndForTheSenderEcho()
    {
        var recipientKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000001"));
        var harness = new ReplicationHarness(localPlayerKey: recipientKey);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        Tick tick = new(5);
        var whisper = new ChatMessageFact(
            npc,
            CryBits.Contracts.Chat.ChatChannel.Private,
            FixedString256.From("for you only"),
            tick,
            recipientKey);

        var toRecipient = new RecordingFrames();
        var recipient = new GameplayEventEmitter(toRecipient, harness.Observer, characterKey: recipientKey);

        Assert.True(await recipient.EmitAsync(whisper));
        Assert.Single(toRecipient.Sent);

        // The sender's own echo is delivered even though the emitter is another character.
        var senderEchoFact = whisper with { Sender = harness.LocalPlayer };
        var toSender = new RecordingFrames();
        var sender = new GameplayEventEmitter(toSender, harness.Observer, characterKey: new EntityKey(Guid.CreateVersion7()));

        Assert.True(await sender.EmitAsync(senderEchoFact));
        Assert.Single(toSender.Sent);
    }

    [Fact]
    public async Task APrivateLineNeverReachesABystander()
    {
        // The bystander resolves the sender's alias, so only the addressee rule can keep it out.
        var bystanderKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000002"));
        var recipientKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000003"));

        var harness = new ReplicationHarness(localPlayerKey: bystanderKey);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        var whisper = new ChatMessageFact(
            npc,
            CryBits.Contracts.Chat.ChatChannel.Private,
            FixedString256.From("for you only"),
            new Tick(5),
            recipientKey);

        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer, characterKey: bystanderKey);

        Assert.False(await emitter.EmitAsync(whisper));
        Assert.Empty(frames.Sent);
        Assert.Equal(1, emitter.SkippedEventCount);
    }

    [Fact]
    public async Task APrivateLineWithNoResolvedAddresseeIsNotBroadcast()
    {
        // A malformed fact (private channel, no resolved target) must not fall back to a broadcast.
        var bystanderKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000004"));
        var harness = new ReplicationHarness(localPlayerKey: bystanderKey);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        var malformed = new ChatMessageFact(
            npc,
            CryBits.Contracts.Chat.ChatChannel.Private,
            FixedString256.From("who?"),
            new Tick(5));

        Assert.False(malformed.HasTarget);

        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer, characterKey: bystanderKey);

        Assert.False(await emitter.EmitAsync(malformed));
        Assert.Empty(frames.Sent);

        // The sender's own echo is still delivered, because it is the one observer entitled to its own line.
        var echoFrames = new RecordingFrames();
        var sender = new GameplayEventEmitter(echoFrames, harness.Observer, characterKey: bystanderKey);

        Assert.True(await sender.EmitAsync(malformed with { Sender = harness.LocalPlayer }));
        Assert.Single(echoFrames.Sent);
    }

    [Fact]
    public async Task APrivateLineIsFailClosedWhenTheEmitterHasNoCharacterKey()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        var whisper = new ChatMessageFact(
            npc,
            CryBits.Contracts.Chat.ChatChannel.Private,
            FixedString256.From("for you only"),
            new Tick(5),
            new EntityKey(Guid.CreateVersion7()));

        var frames = new RecordingFrames();

        // No key means the observer cannot be proven to be the addressee, so the line is not encoded.
        var emitter = new GameplayEventEmitter(frames, harness.Observer);

        Assert.False(await emitter.EmitAsync(whisper));
        Assert.Empty(frames.Sent);
    }

    [Fact]
    public async Task AKeylessEmitterCannotAcceptAPrivateFactWithAnEmptyTarget()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        // A malformed private fact with no resolved addressee: an empty target must not match the empty
        // character key and let the line through a keyless emitter.
        var malformed = new ChatMessageFact(
            npc,
            CryBits.Contracts.Chat.ChatChannel.Private,
            FixedString256.From("who?"),
            new Tick(5));

        Assert.False(malformed.HasTarget);

        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);

        Assert.False(await emitter.EmitAsync(malformed));
        Assert.Empty(frames.Sent);
        Assert.Equal(1, emitter.SkippedEventCount);
    }

    [Fact]
    public async Task EveryFactMapsOntoItsDeclaredGeneratedId()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        EntityHandle groundItem = ReplicationTestKit.NewGroundItem(harness.Zone, 12, 10);
        harness.Sync();

        Assert.True(harness.Observer.Aliases.TryGetKey(harness.LocalPlayer, out EntityKey localKey));
        var otherKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000009"));
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer, characterKey: localKey);
        Tick tick = new(5);

        Assert.True(await emitter.EmitAsync(new DamageDealtEvent(harness.LocalPlayer, npc, 7, true, tick)));
        Assert.True(await emitter.EmitAsync(new EntityDiedEvent(npc, harness.LocalPlayer, tick)));
        Assert.True(await emitter.EmitAsync(new EntityRespawnedEvent(npc, new CryBits.Core.Math.TilePosition(2, 3), tick)));
        Assert.True(await emitter.EmitAsync(new ExperienceAwardedEvent(harness.LocalPlayer, 40, tick)));
        Assert.True(await emitter.EmitAsync(new LevelUpEvent(harness.LocalPlayer, 4, tick)));
        Assert.True(await emitter.EmitAsync(new CommandRejectedEvent(
            harness.LocalPlayer,
            9,
            CommandRejectionReason.OutOfRange,
            tick)));
        Assert.True(await emitter.EmitAsync(new ItemUsedEvent(harness.LocalPlayer, 1, tick)));
        Assert.True(await emitter.EmitAsync(new ItemEquippedEvent(harness.LocalPlayer, EquipmentSlot.Helmet, tick)));
        Assert.True(await emitter.EmitAsync(new ItemUnequippedEvent(harness.LocalPlayer, EquipmentSlot.Helmet, tick)));
        Assert.True(await emitter.EmitAsync(new ItemDroppedEvent(harness.LocalPlayer, groundItem, tick)));
        Assert.True(await emitter.EmitAsync(new ItemPickedUpEvent(harness.LocalPlayer, groundItem, tick)));
        Assert.True(await emitter.EmitAsync(new ShopPurchaseEvent(harness.LocalPlayer, ReplicationTestKit.ItemId, 1, 10, tick)));
        Assert.True(await emitter.EmitAsync(new ShopSaleEvent(harness.LocalPlayer, ReplicationTestKit.ItemId, 1, 5, tick)));
        Assert.True(await emitter.EmitAsync(new PartyChangedEvent(
            localKey,
            PartyChangeKind.Joined,
            localKey,
            tick)));
        Assert.True(await emitter.EmitAsync(new TradeCommittedEvent(
            harness.LocalPlayer,
            npc,
            localKey,
            otherKey,
            tick)));
        var rosterMembers = default(CryBits.Contracts.Party.PartyMemberList);
        rosterMembers[0] = new CryBits.Contracts.Party.PartyMemberState(
            localKey,
            CryBits.Core.Collections.FixedString64.From("Hero"),
            100,
            100);
        Assert.True(await emitter.EmitAsync(new PartyRosterEvent(7, localKey, rosterMembers, 1, tick)));
        var tradeOffers = default(CryBits.Contracts.Trade.TradeOfferList);
        tradeOffers[0] = new CryBits.Contracts.Trade.TradeOfferSnapshot(0, ReplicationTestKit.ItemId.Value, 2);
        Assert.True(await emitter.EmitAsync(new TradeUpdatedEvent(
            9,
            localKey,
            otherKey,
            TradeChangeKind.OfferChanged,
            2,
            true,
            false,
            tradeOffers,
            default,
            1,
            0,
            tick)));

        ushort[] expected =
        [
            MessageIds.DamageDealt,
            MessageIds.EntityDied,
            MessageIds.EntityRespawned,
            MessageIds.ExperienceAwarded,
            MessageIds.LevelUp,
            MessageIds.CommandRejected,
            MessageIds.ItemUsed,
            MessageIds.ItemEquipped,
            MessageIds.ItemUnequipped,
            MessageIds.ItemDropped,
            MessageIds.ItemPickedUp,
            MessageIds.ShopPurchase,
            MessageIds.ShopSale,
            MessageIds.PartyChanged,
            MessageIds.TradeCommitted,
            MessageIds.PartyRoster,
            MessageIds.TradeUpdated,
        ];

        Assert.Equal(expected, frames.Sent.Select(frame => frame.MessageId).ToArray());
        Assert.All(frames.Sent, frame => Assert.Equal(MessageChannel.Control, frame.Channel));
        Assert.Equal(expected.Length, emitter.EmittedEventCount);
        Assert.Equal(0, emitter.SkippedEventCount);
    }

    [Fact]
    public async Task ATradeUpdateForOtherParticipantsNeverReachesABystander()
    {
        var bystanderKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000010"));
        var participantA = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000011"));
        var participantB = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000012"));
        var harness = new ReplicationHarness(localPlayerKey: bystanderKey);
        harness.Sync();

        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer, characterKey: bystanderKey);
        var fact = new TradeUpdatedEvent(
            9,
            participantA,
            participantB,
            TradeChangeKind.OfferChanged,
            1,
            false,
            false,
            default,
            default,
            0,
            0,
            new Tick(8));

        Assert.False(await emitter.EmitAsync(fact));
        Assert.Empty(frames.Sent);
        Assert.Equal(1, emitter.SkippedEventCount);
    }

    [Fact]
    public async Task ATradeCommitForOtherParticipantsNeverReachesABystander()
    {
        var bystanderKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000015"));
        var participantA = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000016"));
        var participantB = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000017"));
        var harness = new ReplicationHarness(localPlayerKey: bystanderKey);
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();

        var frames = new RecordingFrames();
        var bystander = new GameplayEventEmitter(frames, harness.Observer, characterKey: bystanderKey);

        Assert.False(await bystander.EmitAsync(new TradeCommittedEvent(
            harness.LocalPlayer,
            npc,
            participantA,
            participantB,
            new Tick(8))));
        Assert.Empty(frames.Sent);
        Assert.Equal(1, bystander.SkippedEventCount);

        var participantFrames = new RecordingFrames();
        var participant = new GameplayEventEmitter(
            participantFrames,
            harness.Observer,
            characterKey: participantA);

        Assert.True(await participant.EmitAsync(new TradeCommittedEvent(
            harness.LocalPlayer,
            npc,
            participantA,
            participantB,
            new Tick(8))));
        Assert.Single(participantFrames.Sent);
    }

    [Fact]
    public async Task APartyRosterNeverReachesABystander()
    {
        var memberKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000013"));
        var bystanderKey = new EntityKey(Guid.Parse("e5000000-0000-4000-8000-000000000014"));
        var harness = new ReplicationHarness(localPlayerKey: bystanderKey);
        harness.Sync();

        var rosterMembers = default(CryBits.Contracts.Party.PartyMemberList);
        rosterMembers[0] = new CryBits.Contracts.Party.PartyMemberState(
            memberKey,
            CryBits.Core.Collections.FixedString64.From("Member"),
            100,
            100);

        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer, characterKey: bystanderKey);

        Assert.False(await emitter.EmitAsync(new PartyRosterEvent(7, memberKey, rosterMembers, 1, new Tick(8))));
        Assert.Empty(frames.Sent);
        Assert.Equal(1, emitter.SkippedEventCount);
    }

    [Fact]
    public async Task ThePayloadsCarryAliasesAndWireEnums()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);
        Tick tick = new(5);

        Assert.True(await emitter.EmitAsync(new DamageDealtEvent(harness.LocalPlayer, npc, 7, true, tick)));
        Assert.True(MessageRegistry.TryRead(MessageIds.DamageDealt, frames.Sent[0].Payload, out object? damagePayload));
        var damage = Assert.IsType<DamageDealt>(damagePayload);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer).Value, damage.Attacker);
        Assert.Equal(harness.AliasOf(npc).Value, damage.Victim);
        Assert.Equal(7, damage.Amount);
        Assert.True(damage.Critical);

        Assert.True(await emitter.EmitAsync(new EntityDiedEvent(npc, null, tick)));
        Assert.True(MessageRegistry.TryRead(MessageIds.EntityDied, frames.Sent[1].Payload, out object? diedPayload));
        var died = Assert.IsType<EntityDied>(diedPayload);
        Assert.Null(died.Killer);

        Assert.True(await emitter.EmitAsync(new CommandRejectedEvent(
            harness.LocalPlayer,
            3,
            CommandRejectionReason.RateLimited,
            tick)));
        Assert.True(MessageRegistry.TryRead(MessageIds.CommandRejected, frames.Sent[2].Payload, out object? rejectedPayload));
        var rejected = Assert.IsType<CommandRejected>(rejectedPayload);
        Assert.Equal(CommandRejectionReason.RateLimited, rejected.Reason);
        Assert.Equal(3u, rejected.Sequence);

        Assert.True(harness.Observer.Aliases.TryGetKey(harness.LocalPlayer, out EntityKey localPartyKey));
        Assert.True(await emitter.EmitAsync(new PartyChangedEvent(
            localPartyKey,
            PartyChangeKind.Disbanded,
            localPartyKey,
            tick)));
        Assert.True(MessageRegistry.TryRead(MessageIds.PartyChanged, frames.Sent[3].Payload, out object? partyPayload));
        Assert.Equal(PartyChangeKind.Disbanded, Assert.IsType<PartyChanged>(partyPayload).Kind);
        Assert.Equal(localPartyKey.Value, Assert.IsType<PartyChanged>(partyPayload).Entity);
        Assert.Equal(localPartyKey.Value, Assert.IsType<PartyChanged>(partyPayload).Leader);

        Assert.True(await emitter.EmitAsync(new ItemEquippedEvent(harness.LocalPlayer, EquipmentSlot.Shield, tick)));
        Assert.True(MessageRegistry.TryRead(MessageIds.ItemEquipped, frames.Sent[4].Payload, out object? equipPayload));
        Assert.Equal(EquipmentSlot.Shield, Assert.IsType<ItemEquipped>(equipPayload).Slot);
    }

    [Fact]
    public async Task DialogueEventsAreFramedForTheirPlayer()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);
        var speaker = new ContentId<NpcDefinition>(Guid.Parse("a1000000-0000-4000-8000-000000000001"));
        var dialogue = new ContentId<DialogueDefinition>(Guid.Parse("a1000000-0000-4000-8000-000000000002"));
        var shownTick = new Tick(14);
        var closedTick = new Tick(15);

        Assert.True(await emitter.EmitAsync(
            new DialogueShownEvent(harness.LocalPlayer, speaker, dialogue, 2, 5, shownTick)));
        Assert.True(await emitter.EmitAsync(
            new DialogueClosedEvent(harness.LocalPlayer, closedTick)));

        Assert.Equal(2, frames.Sent.Count);
        Assert.Equal(MessageIds.DialogueShown, frames.Sent[0].MessageId);
        Assert.Equal(MessageChannel.Control, frames.Sent[0].Channel);
        Assert.True(MessageRegistry.TryRead(MessageIds.DialogueShown, frames.Sent[0].Payload, out object? shownPayload));
        var shown = Assert.IsType<DialogueShown>(shownPayload);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer).Value, shown.Entity);
        Assert.Equal(speaker.Value, shown.Speaker);
        Assert.Equal(dialogue.Value, shown.Dialogue);
        Assert.Equal(2, shown.Node);
        Assert.Equal(5, shown.Choices);
        Assert.Equal(14ul, shown.Tick);

        Assert.Equal(MessageIds.DialogueClosed, frames.Sent[1].MessageId);
        Assert.Equal(MessageChannel.Control, frames.Sent[1].Channel);
        Assert.True(MessageRegistry.TryRead(MessageIds.DialogueClosed, frames.Sent[1].Payload, out object? closedPayload));
        var closed = Assert.IsType<DialogueClosed>(closedPayload);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer).Value, closed.Entity);
        Assert.Equal(15ul, closed.Tick);

        Assert.Equal(2, emitter.EmittedEventCount);
        Assert.Equal(0, emitter.SkippedEventCount);
    }

    [Fact]
    public async Task AnEventAboutAnInvisibleEntityIsSkipped()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);

        bool emitted = await emitter.EmitAsync(new LevelUpEvent(new EntityHandle(999, 1), 2, new Tick(3)));

        Assert.False(emitted);
        Assert.Equal(1, emitter.SkippedEventCount);
        Assert.Empty(frames.Sent);
    }

    [Fact]
    public async Task FramesKeepEmissionOrder()
    {
        var harness = new ReplicationHarness();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);
        Tick tick = new(8);

        Assert.True(await emitter.EmitAsync(new DamageDealtEvent(harness.LocalPlayer, npc, 3, false, tick)));
        Assert.True(await emitter.EmitAsync(new EntityDiedEvent(npc, harness.LocalPlayer, tick)));
        Assert.True(await emitter.EmitAsync(new ExperienceAwardedEvent(harness.LocalPlayer, 10, tick)));

        Assert.Equal(
            new[] { MessageIds.DamageDealt, MessageIds.EntityDied, MessageIds.ExperienceAwarded },
            frames.Sent.Select(frame => frame.MessageId).ToArray());
    }

    [Fact]
    public async Task AChatFromAnInvisibleSenderIsSkipped()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var frames = new RecordingFrames();
        var emitter = new GameplayEventEmitter(frames, harness.Observer);

        // A global line from a player far outside the observer's area of interest has no session alias,
        // and the payload carries no display name, so the emitter drops the line and meters the skip.
        var fact = new ChatMessageFact(
            new EntityHandle(4242, 3),
            CryBits.Contracts.Chat.ChatChannel.Global,
            FixedString256.From("hello world"),
            new Tick(4));

        Assert.False(await emitter.EmitAsync(fact));
        Assert.Empty(frames.Sent);
        Assert.Equal(1, emitter.SkippedEventCount);
    }

    [Fact]
    public void WireEnumsMirrorTheSimulationContracts()
    {
        AssertNumericParity<CommandRejectionReason, CommandRejectionReason>();
        AssertNumericParity<CryBits.Contracts.Chat.ChatChannel, ChatChannel>();
        AssertNumericParity<PartyChangeKind, PartyChangeKind>();
        AssertNumericParity<EquipmentSlot, EquipmentSlot>();
    }

    [Fact]
    public async Task SessionFramesIsTheOnlySequenceAuthority()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var transport = new RecordingTransport();
        var frames = new SessionFrames(transport);
        var emitter = new GameplayEventEmitter(frames, harness.Observer);

        Assert.True(await emitter.EmitAsync(new LevelUpEvent(harness.LocalPlayer, 2, new Tick(1))));
        await frames.SendProtocolErrorAsync(ProtocolErrorCode.BadFrame, "test");

        Assert.Equal(2, transport.Sent.Count);
        Assert.All(transport.Sent, sent => Assert.Equal(ChannelKind.Control, sent.Channel));

        uint first = ReadSequence(transport.Sent[0].Payload);
        uint second = ReadSequence(transport.Sent[1].Payload);
        Assert.True(second > first);
        Assert.Equal(0u, first);
        Assert.Equal(1u, second);
    }

    [Fact]
    public async Task TheKeyframeResponseRidesTheBulkChannelWithIdTen()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var frames = new RecordingFrames();
        var sender = new SnapshotSender(frames, new RecordingTransport());

        byte[] request = EncodeKeyframeRequest(0);
        KeyframeResponseResult response = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(response.Success);

        await sender.SendKeyframeResponseAsync(response);

        RecordingFrames.Frame frame = Assert.Single(frames.Sent);
        Assert.Equal(MessageIds.KeyframeResponse, frame.MessageId);
        Assert.Equal(MessageChannel.Bulk, frame.Channel);
    }

    [Fact]
    public async Task AFailedKeyframeResponseBecomesAProtocolError()
    {
        var harness = new ReplicationHarness();
        var frames = new RecordingFrames();
        var sender = new SnapshotSender(frames, new RecordingTransport());

        await sender.SendKeyframeResponseAsync(KeyframeResponseResult.Fail(
            KeyframeResponseErrorCode.ZoneMismatch,
            "wrong zone"));

        Assert.Empty(frames.Sent);
        Assert.Single(frames.ProtocolErrors);
        Assert.Equal(ProtocolErrorCode.InvalidState, frames.ProtocolErrors[0].Code);
    }

    [Fact]
    public async Task ASnapshotIsSentAsOneUnframedSnapshotPayload()
    {
        var harness = new ReplicationHarness();
        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new RecordingFrames(), transport);

        SnapshotBuildResult result = harness.Tick();
        Assert.True(await sender.SendAsync(result));

        var sent = Assert.Single(transport.Sent);
        Assert.Equal(ChannelKind.Snapshots, sent.Channel);
        Assert.Equal(DeliveryMode.ReliableOrdered, sent.Delivery);
        Assert.Equal(result.Payload.ToArray(), sent.Payload);
    }

    [Fact]
    public async Task ASkippedSnapshotSendsNothing()
    {
        var harness = new ReplicationHarness();
        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new RecordingFrames(), transport);

        SnapshotBuildResult skipped = default;
        Assert.False(await sender.SendAsync(skipped));
        Assert.Empty(transport.Sent);
    }

    private static void AssertNumericParity<TContract, TWire>()
        where TContract : struct, Enum
        where TWire : struct, Enum
    {
        TContract[] contract = Enum.GetValues<TContract>();
        TWire[] wire = Enum.GetValues<TWire>();

        Assert.Equal(contract.Length, wire.Length);

        foreach (TContract value in contract)
        {
            int numeric = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
            var copy = (TWire)Enum.ToObject(typeof(TWire), numeric);

            Assert.True(Enum.IsDefined(copy), typeof(TWire).Name + " is missing " + value + " (" + numeric + ").");
            Assert.Equal(value.ToString(), copy.ToString());
        }
    }

    private static uint ReadSequence(byte[] framed)
    {
        FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(framed));
        Assert.True(frame.Success);
        return frame.Header.Sequence;
    }

    private static byte[] EncodeKeyframeRequest(uint lastSequence)
    {
        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.KeyframeRequest,
            new CryBits.Networking.Messages.KeyframeRequest(ReplicationTestKit.ZoneId.Value, lastSequence),
            buffer));
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Records framed calls without owning a sequence counter.</summary>
    private sealed class RecordingFrames : ISessionFrames
    {
        public List<Frame> Sent { get; } = [];

        public List<(ProtocolErrorCode Code, string Detail)> ProtocolErrors { get; } = [];

        public ValueTask SendProtocolErrorAsync(
            ProtocolErrorCode code,
            string detail,
            CancellationToken cancellationToken = default)
        {
            ProtocolErrors.Add((code, detail));
            return ValueTask.CompletedTask;
        }

        public ValueTask SendAuthResultRefusalAsync(ushort errorCode, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SendAsync(
            ushort messageId,
            MessageChannel channel,
            ReadOnlyMemory<byte> payload,
            CancellationToken cancellationToken = default)
        {
            Sent.Add(new Frame(messageId, channel, payload.ToArray()));
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        internal readonly record struct Frame(ushort MessageId, MessageChannel Channel, byte[] Payload);
    }
}
