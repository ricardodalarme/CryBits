using System.Buffers;
using CryBits.Content.Definitions;
using CryBits.Contracts;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Commands;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Composition;
using CryBits.Server.Interest;
using CryBits.Server.Sessions;
using CryBits.Server.World;
using CryBits.Server.Ticking;
using CryBits.Server.Tests.Replication;
using CryBits.Core.Collections;
using CryBits.Core.Math;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using CryBits.Contracts.Components;
using Vitals = CryBits.Contracts.Components.Vitals;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Drives two clients through the production layout's party and trade systems and asserts the social
/// wire events reach exactly the entitled players.
/// </summary>
public sealed class SocialEventsIntegrationTests
{
    private static readonly EntityKey AliceKey = new(Guid.Parse("d1000000-0000-4000-8000-000000000001"));
    private static readonly EntityKey BobKey = new(Guid.Parse("d1000000-0000-4000-8000-000000000002"));
    private static readonly EntityKey CharlieKey = new(Guid.Parse("d1000000-0000-4000-8000-000000000003"));

    [Fact]
    public async Task Party_invite_accept_roster_leave_and_decline_reach_their_members()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            partyRegistry: parties);
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        EntityHandle alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        EntityHandle bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");

        JoinedSession aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        JoinedSession bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        // Alice invites Bob: only Bob is told, and the event names Alice as the inviter.
        Queue(harness, aliceSession, 1, MessageIds.PartyInvite, new PartyInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            1,
            AliasOf(harness, aliceSession, bob).Value));
        TickResult inviteTick = harness.Tick();
        Assert.Equal(1, inviteTick.CommandsAccepted);

        var invited = SinglePartyEvent(bobSession, PartyChangeKind.Invited);
        Assert.Equal(BobKey.Value, invited.Entity);
        Assert.Equal(AliceKey.Value, invited.Leader);
        Assert.DoesNotContain(PartyEvents(aliceSession), change => change.Kind == PartyChangeKind.Invited);

        // Bob accepts: both receive Joined facts and the full roster with names and vitals.
        Queue(harness, bobSession, 1, MessageIds.PartyAccept, new PartyAccept(
            OwnAlias(harness, bobSession, bob).Value,
            1,
            AliasOf(harness, bobSession, alice).Value));
        TickResult acceptTick = harness.Tick();
        Assert.Equal(1, acceptTick.CommandsAccepted);
        Assert.True(parties.TryGetParty(BobKey, out var party));
        Assert.Equal(AliceKey, party.Leader);

        PartyChanged joined = PartyEvents(bobSession).Last(change =>
            change.Kind == PartyChangeKind.Joined && change.Entity == BobKey.Value);
        Assert.Equal(BobKey.Value, joined.Entity);
        Assert.Equal(AliceKey.Value, joined.Leader);
        Assert.Contains(PartyEvents(aliceSession), change => change.Kind == PartyChangeKind.Joined);

        PartyRoster aliceRoster = Assert.Single(SocialEvents<PartyRoster>(aliceSession, MessageIds.PartyRoster));
        PartyRoster bobRoster = Assert.Single(SocialEvents<PartyRoster>(bobSession, MessageIds.PartyRoster));
        Assert.Equal(party.Id.Value, aliceRoster.Party);
        Assert.Equal(AliceKey.Value, aliceRoster.Leader);
        Assert.Equal(2, aliceRoster.Members.Length);
        Assert.Contains(aliceRoster.Members, member => member.Character == AliceKey.Value && member.Name == "Alice" && member.Hp == 100 && member.MaxHp == 100);
        Assert.Contains(aliceRoster.Members, member => member.Character == BobKey.Value && member.Name == "Bob" && member.Hp == 100 && member.MaxHp == 100);
        Assert.Equal(party.Id.Value, bobRoster.Party);
        Assert.Equal(2, bobRoster.Members.Length);

        // Bob leaves the two-member party: Bob is told Left, Alice (the remaining member) is told Disbanded.
        Queue(harness, bobSession, 2, MessageIds.PartyLeave, new PartyLeave(OwnAlias(harness, bobSession, bob).Value, 2));
        TickResult leaveTick = harness.Tick();
        Assert.Equal(1, leaveTick.CommandsAccepted);
        Assert.Equal(0, parties.ActivePartyCount);

        PartyChanged left = PartyEvents(bobSession).Last(change => change.Kind == PartyChangeKind.Left);
        Assert.Equal(BobKey.Value, left.Entity);
        PartyChanged disbanded = PartyEvents(aliceSession).Last(change => change.Kind == PartyChangeKind.Disbanded);
        Assert.Equal(AliceKey.Value, disbanded.Entity);
        Assert.False(parties.TryGetParty(AliceKey, out _));

        // The roster is never re-sent to a player who is no longer on it.
        Assert.All(
            SocialEvents<PartyRoster>(aliceSession, MessageIds.PartyRoster),
            roster => Assert.NotEmpty(roster.Members));

        // Alice invites again and Bob declines by leaving: both are told about the decline.
        Queue(harness, aliceSession, 2, MessageIds.PartyInvite, new PartyInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            2,
            AliasOf(harness, aliceSession, bob).Value));
        harness.Tick();
        Queue(harness, bobSession, 3, MessageIds.PartyLeave, new PartyLeave(OwnAlias(harness, bobSession, bob).Value, 3));
        TickResult declineTick = harness.Tick();
        Assert.Equal(1, declineTick.CommandsAccepted);
        Assert.Equal(0, parties.PendingInviteCount);

        PartyChanged declinedForAlice = SinglePartyEvent(aliceSession, PartyChangeKind.Declined);
        Assert.Equal(BobKey.Value, declinedForAlice.Entity);
        Assert.Equal(AliceKey.Value, declinedForAlice.Leader);
        Assert.Contains(PartyEvents(bobSession), change => change.Kind == PartyChangeKind.Declined);
    }

    [Fact]
    public async Task Trade_invite_offers_confirm_and_commit_reach_both_participants()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            partyRegistry: parties);
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        EntityHandle alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        EntityHandle bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");

        JoinedSession aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        JoinedSession bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        // Alice opens the trade: both participants learn the partner identity.
        Queue(harness, aliceSession, 1, MessageIds.TradeInvite, new TradeInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            1,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        TradeUpdated aliceInvite = Assert.Single(SocialEvents<TradeUpdated>(aliceSession, MessageIds.TradeUpdated));
        Assert.Equal(BobKey.Value, aliceInvite.Partner);
        Assert.Equal(TradeChangeKind.Invited, aliceInvite.Change);
        TradeUpdated bobInvite = Assert.Single(SocialEvents<TradeUpdated>(bobSession, MessageIds.TradeUpdated));
        Assert.Equal(AliceKey.Value, bobInvite.Partner);
        Assert.Equal(TradeChangeKind.Invited, bobInvite.Change);

        // Alice offers one item: both see Alice's offer on the correct side.
        Queue(harness, aliceSession, 2, MessageIds.TradeOffer, new TradeOffer(
            OwnAlias(harness, aliceSession, alice).Value,
            2,
            AliasOf(harness, aliceSession, bob).Value,
            0,
            1));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        TradeUpdated aliceOffer = SocialEvents<TradeUpdated>(aliceSession, MessageIds.TradeUpdated).Last();
        Assert.Equal(TradeChangeKind.OfferChanged, aliceOffer.Change);
        Assert.Single(aliceOffer.OwnOffers);
        Assert.Empty(aliceOffer.PartnerOffers);
        Assert.Equal(1, aliceOffer.Version);

        TradeUpdated bobOffer = SocialEvents<TradeUpdated>(bobSession, MessageIds.TradeUpdated).Last();
        Assert.Equal(TradeChangeKind.OfferChanged, bobOffer.Change);
        Assert.Empty(bobOffer.OwnOffers);
        TradeOfferSnapshot partnerOffer = Assert.Single(bobOffer.PartnerOffers);
        Assert.Equal(0, partnerOffer.InventorySlot);
        Assert.Equal(ReplicationTestKit.ItemId.Value, partnerOffer.Item);
        Assert.Equal(1, partnerOffer.Amount);

        // Bob offers too: both sides' offers are carried in the update.
        Queue(harness, bobSession, 1, MessageIds.TradeOffer, new TradeOffer(
            OwnAlias(harness, bobSession, bob).Value,
            1,
            AliasOf(harness, bobSession, alice).Value,
            0,
            1));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        TradeUpdated bobBothOffers = SocialEvents<TradeUpdated>(bobSession, MessageIds.TradeUpdated).Last();
        Assert.Single(bobBothOffers.OwnOffers);
        Assert.Single(bobBothOffers.PartnerOffers);
        Assert.Equal(2, bobBothOffers.Version);

        // Alice confirms first: her side says own confirmed, Bob's says partner confirmed.
        Queue(harness, aliceSession, 3, MessageIds.TradeConfirm, new TradeConfirm(
            OwnAlias(harness, aliceSession, alice).Value,
            3,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        TradeUpdated aliceConfirm = SocialEvents<TradeUpdated>(aliceSession, MessageIds.TradeUpdated).Last();
        Assert.Equal(TradeChangeKind.Confirmed, aliceConfirm.Change);
        Assert.True(aliceConfirm.OwnConfirmed);
        Assert.False(aliceConfirm.PartnerConfirmed);
        TradeUpdated bobWait = SocialEvents<TradeUpdated>(bobSession, MessageIds.TradeUpdated).Last();
        Assert.False(bobWait.OwnConfirmed);
        Assert.True(bobWait.PartnerConfirmed);

        // Bob confirms: both receive the committed fact and the final state closes.
        int bobFramesBeforeCommit = bobSession.ControlFrames.Count;
        Queue(harness, bobSession, 2, MessageIds.TradeConfirm, new TradeConfirm(
            OwnAlias(harness, bobSession, bob).Value,
            2,
            AliasOf(harness, bobSession, alice).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // The confirmed update must be framed before the commit fact, so the client applies it and then
        // clears the window instead of reopening it on a late update.
        List<ushort> commitTick = FrameIds(bobSession).Skip(bobFramesBeforeCommit).ToList();
        int confirmedFrame = commitTick.IndexOf(MessageIds.TradeUpdated);
        int committedFrame = commitTick.IndexOf(MessageIds.TradeCommitted);
        Assert.True(confirmedFrame >= 0, "the confirmed update frame is missing");
        Assert.True(committedFrame > confirmedFrame, "TradeCommitted was framed before TradeUpdated");
        Assert.DoesNotContain(MessageIds.TradeUpdated, commitTick.Skip(committedFrame + 1));

        TradeUpdated aliceBothConfirmed = SocialEvents<TradeUpdated>(aliceSession, MessageIds.TradeUpdated).Last();
        Assert.Equal(TradeChangeKind.Confirmed, aliceBothConfirmed.Change);
        Assert.True(aliceBothConfirmed.OwnConfirmed);
        Assert.True(aliceBothConfirmed.PartnerConfirmed);
        TradeUpdated bobBothConfirmed = SocialEvents<TradeUpdated>(bobSession, MessageIds.TradeUpdated).Last();
        Assert.Equal(TradeChangeKind.Confirmed, bobBothConfirmed.Change);
        Assert.True(bobBothConfirmed.OwnConfirmed);
        Assert.True(bobBothConfirmed.PartnerConfirmed);

        Assert.Single(SocialEvents<TradeCommitted>(aliceSession, MessageIds.TradeCommitted));
        Assert.Single(SocialEvents<TradeCommitted>(bobSession, MessageIds.TradeCommitted));
    }

    [Fact]
    public async Task Bystanders_receive_no_party_or_trade_events()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            partyRegistry: parties);
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        EntityHandle alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        EntityHandle bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        _ = harness.SpawnPlayer(12, 10, CharlieKey, "Charlie");

        JoinedSession aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        JoinedSession bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        JoinedSession charlieSession = await harness.JoinAsync(record: Record("Charlie", 3), key: CharlieKey);
        harness.Tick();

        // Party invite and accept between Alice and Bob.
        Queue(harness, aliceSession, 1, MessageIds.PartyInvite, new PartyInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            1,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(harness, bobSession, 1, MessageIds.PartyAccept, new PartyAccept(
            OwnAlias(harness, bobSession, bob).Value,
            1,
            AliasOf(harness, bobSession, alice).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // Trade invite and offer between Alice and Bob.
        Queue(harness, aliceSession, 2, MessageIds.TradeInvite, new TradeInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            2,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(harness, aliceSession, 3, MessageIds.TradeOffer, new TradeOffer(
            OwnAlias(harness, aliceSession, alice).Value,
            3,
            AliasOf(harness, aliceSession, bob).Value,
            0,
            1));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(harness, bobSession, 2, MessageIds.TradeOffer, new TradeOffer(
            OwnAlias(harness, bobSession, bob).Value,
            2,
            AliasOf(harness, bobSession, alice).Value,
            0,
            1));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(harness, aliceSession, 4, MessageIds.TradeConfirm, new TradeConfirm(
            OwnAlias(harness, aliceSession, alice).Value,
            4,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(harness, bobSession, 3, MessageIds.TradeConfirm, new TradeConfirm(
            OwnAlias(harness, bobSession, bob).Value,
            3,
            AliasOf(harness, bobSession, alice).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // The participant sessions got their events; the bystander saw none of the addressed ones.
        Assert.NotEmpty(PartyEvents(aliceSession));
        Assert.NotEmpty(PartyEvents(bobSession));
        Assert.NotEmpty(SocialEvents<PartyRoster>(aliceSession, MessageIds.PartyRoster));
        Assert.NotEmpty(SocialEvents<TradeUpdated>(aliceSession, MessageIds.TradeUpdated));
        Assert.Single(SocialEvents<TradeCommitted>(aliceSession, MessageIds.TradeCommitted));
        Assert.Single(SocialEvents<TradeCommitted>(bobSession, MessageIds.TradeCommitted));
        Assert.Empty(SocialEvents<PartyChanged>(charlieSession, MessageIds.PartyChanged));
        Assert.Empty(SocialEvents<PartyRoster>(charlieSession, MessageIds.PartyRoster));
        Assert.Empty(SocialEvents<TradeUpdated>(charlieSession, MessageIds.TradeUpdated));
        Assert.Empty(SocialEvents<TradeCommitted>(charlieSession, MessageIds.TradeCommitted));
    }

    [Fact]
    public async Task Disconnect_cancels_open_trade_and_surviving_partner_receives_closed()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            partyRegistry: parties);
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        EntityHandle alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        EntityHandle bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        JoinedSession aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        JoinedSession bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        Queue(harness, aliceSession, 1, MessageIds.TradeInvite, new TradeInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            1,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(harness, aliceSession, 2, MessageIds.TradeOffer, new TradeOffer(
            OwnAlias(harness, aliceSession, alice).Value,
            2,
            AliasOf(harness, aliceSession, bob).Value,
            0,
            1));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // Bob disconnects, leaves the session manager, and his entity is released before the tick runs.
        await bobSession.Actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        harness.Sessions.Live.Remove(bobSession.Actor);
        harness.LiveZone.Spatial.Remove(bob);
        _ = harness.LiveZone.World.Destroy(bob);
        harness.Tick();

        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.False(harness.LiveZone.World.Entities.IsAlive(bob));

        TradeUpdated closed = SocialEvents<TradeUpdated>(aliceSession, MessageIds.TradeUpdated).Last();
        Assert.Equal(TradeChangeKind.Closed, closed.Change);
        Assert.Equal(BobKey.Value, closed.Partner);
        Assert.Empty(closed.OwnOffers);
        Assert.Empty(closed.PartnerOffers);
        Assert.False(closed.OwnConfirmed);
        Assert.False(closed.PartnerConfirmed);
    }

    [Fact]
    public async Task Zone_transfer_cancels_open_trade_and_surviving_partner_receives_closed()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            partyRegistry: parties);
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        EntityHandle alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        EntityHandle bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        JoinedSession aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        JoinedSession bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        Queue(harness, aliceSession, 1, MessageIds.TradeInvite, new TradeInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            1,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        _ = harness.LiveZone.World.Add(bob, default(ZoneTransfer));
        using (var write = harness.LiveZone.World.Write<ZoneTransfer>(bob))
        {
            write.Value = new ZoneTransfer(
                harness.SecondZoneId,
                TestData.Map,
                new TilePosition(2, 2),
                TransferState.Requested);
        }

        harness.Tick();

        TradeUpdated closed = SocialEvents<TradeUpdated>(aliceSession, MessageIds.TradeUpdated).Last();
        Assert.Equal(TradeChangeKind.Closed, closed.Change);
        Assert.Equal(BobKey.Value, closed.Partner);
        Assert.Empty(closed.OwnOffers);
        Assert.Empty(closed.PartnerOffers);
    }

    [Fact]
    public async Task Party_roster_resolves_cross_zone_members_and_updates_on_name_and_vitals()
    {
        // The zone registry orders plans by identity; keep the second zone after the fixture zone.
        var secondZone = new ZoneId(Guid.Parse("ffffffff-1212-1212-1212-121212121212"));
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone, secondZone],
            new AcceptingSink(),
            partyRegistry: parties);
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        EntityHandle alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        EntityHandle bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        JoinedSession aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        JoinedSession bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        Queue(harness, aliceSession, 1, MessageIds.PartyInvite, new PartyInvite(
            OwnAlias(harness, aliceSession, alice).Value,
            1,
            AliasOf(harness, aliceSession, bob).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(harness, bobSession, 1, MessageIds.PartyAccept, new PartyAccept(
            OwnAlias(harness, bobSession, bob).Value,
            1,
            AliasOf(harness, bobSession, alice).Value));
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // An unchanged roster is not re-sent on a later tick.
        int rostersBeforeIdleTick = SocialEvents<PartyRoster>(aliceSession, MessageIds.PartyRoster).Count;
        harness.Tick();
        Assert.Equal(
            rostersBeforeIdleTick,
            SocialEvents<PartyRoster>(aliceSession, MessageIds.PartyRoster).Count);

        // Bob moves to the second zone: the roster must still resolve his name and vitals from there.
        ZoneState targetZone = harness.World.FindZone(secondZone)!;
        EntityHandle bobSecond = ReplicationTestKit.NewPlayer(targetZone, 20, 20, "Bob", BobKey);
        bobSession.Actor.Observer.EnterZone(secondZone);
        harness.Tick();

        using (var write = targetZone.World.Write<Vitals>(bobSecond))
        {
            write.Value = write.Value with { Hp = 37, MaxHp = 90 };
        }

        using (var write = targetZone.World.Write<PlayerProfile>(bobSecond))
        {
            write.Value = write.Value with { Name = FixedString64.From("Bobby") };
        }

        harness.Tick();

        PartyRoster aliceRoster = SocialEvents<PartyRoster>(aliceSession, MessageIds.PartyRoster).Last();
        Assert.Equal(AliceKey.Value, aliceRoster.Leader);
        Assert.Contains(aliceRoster.Members, member =>
            member.Character == BobKey.Value && member.Name == "Bobby" && member.Hp == 37 && member.MaxHp == 90);

        PartyRoster bobRoster = SocialEvents<PartyRoster>(bobSession, MessageIds.PartyRoster).Last();
        Assert.Contains(bobRoster.Members, member =>
            member.Character == BobKey.Value && member.Name == "Bobby" && member.Hp == 37 && member.MaxHp == 90);
    }

    private static CryBits.Persistence.Models.CharacterRecord Record(string name, int index) =>
        TestData.Character(name, characterId: Guid.Parse($"d2000000-0000-4000-8000-00000000000{index}"));

    private static void Queue(RuntimeHarness harness, JoinedSession session, uint sequence, ushort messageId, object payload)
    {
        byte[] frame = RuntimeHarness.FrameCommand(messageId, payload, sequence).ToArray();
        Assert.True(harness.QueueCommand(session, frame, sequence));
    }

    private static WireEntityId AliasOf(RuntimeHarness harness, JoinedSession session, EntityHandle handle)
    {
        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.True(observer.Aliases.TryGetAlias(handle, out WireEntityId alias));
        return alias;
    }

    private static WireEntityId OwnAlias(RuntimeHarness harness, JoinedSession session, EntityHandle handle) =>
        AliasOf(harness, session, handle);

    private static List<PartyChanged> PartyEvents(JoinedSession session) =>
        SocialEvents<PartyChanged>(session, MessageIds.PartyChanged);

    private static PartyChanged SinglePartyEvent(JoinedSession session, PartyChangeKind kind) =>
        Assert.Single(PartyEvents(session), change => change.Kind == kind);

    private static List<T> SocialEvents<T>(JoinedSession session, ushort messageId)
        where T : struct
    {
        var events = new List<T>();

        foreach (byte[] frame in session.ControlFrames)
        {
            FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
            if (!read.Success || read.Header.MessageId != messageId)
            {
                continue;
            }

            byte[] body = read.Payload.IsSingleSegment ? read.Payload.FirstSpan.ToArray() : read.Payload.ToArray();
            Assert.True(
                MessageRegistry.TryRead(messageId, body, out object? message, out var error),
                error.Detail);
            events.Add(Assert.IsType<T>(message));
        }

        return events;
    }

    private static List<ushort> FrameIds(JoinedSession session)
    {
        var ids = new List<ushort>();

        foreach (byte[] frame in session.ControlFrames)
        {
            FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(frame));
            if (read.Success)
            {
                ids.Add(read.Header.MessageId);
            }
        }

        return ids;
    }

    private sealed class AcceptingSink : ICharacterSnapshotSink
    {
        public bool TryEnqueue(in CharacterSnapshot snapshot) => true;
    }
}
