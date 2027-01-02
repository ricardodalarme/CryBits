using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Messages;
using CryBits.Server.Sessions;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Replication;
using CryBits.Server.Tests.Setup;
using CryBits.Testing;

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
            new BoundedTradeJournal(),
            partyRegistry: parties,
            itemCustody: new AcceptingItemCustody()
        );
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        var alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        var bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");

        var aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        var bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        // Alice invites Bob: only Bob is told, and the event names Alice as the inviter.
        Queue(
            harness,
            aliceSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                1,
                new InviteToParty(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        var inviteTick = harness.Tick();
        Assert.Equal(1, inviteTick.CommandsAccepted);

        var invited = SinglePartyEvent(bobSession, PartyChangeKind.Invited);
        Assert.Equal(BobKey, invited.Entity);
        Assert.Equal(AliceKey, invited.Leader);
        Assert.DoesNotContain(PartyEvents(aliceSession), change => change.Kind == PartyChangeKind.Invited);

        // Bob accepts: both receive Joined facts and the full roster with names and vitals.
        Queue(
            harness,
            bobSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                1,
                new AcceptParty(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1))
            )
        );
        var acceptTick = harness.Tick();
        Assert.Equal(1, acceptTick.CommandsAccepted);
        Assert.True(parties.TryGetParty(BobKey, out var party));
        Assert.Equal(AliceKey, party.Leader);

        var joined = PartyEvents(bobSession)
            .Last(change => change.Kind == PartyChangeKind.Joined && change.Entity == BobKey);
        Assert.Equal(BobKey, joined.Entity);
        Assert.Equal(AliceKey, joined.Leader);
        Assert.Contains(PartyEvents(aliceSession), change => change.Kind == PartyChangeKind.Joined);

        var aliceRoster = Assert.Single(ModuleFrames.Read<PartyRosterNotice>(aliceSession.ControlFrames));
        var bobRoster = Assert.Single(ModuleFrames.Read<PartyRosterNotice>(bobSession.ControlFrames));
        Assert.Equal(party.Id.Value, aliceRoster.Party);
        Assert.Equal(AliceKey, aliceRoster.Leader);
        Assert.Equal(2, aliceRoster.Members.Length);
        Assert.Contains(aliceRoster.Members, member =>
            member.Character == AliceKey && member.Name == "Alice" && member.Hp == 100 && member.MaxHp == 100
        );
        Assert.Contains(aliceRoster.Members, member =>
            member.Character == BobKey && member.Name == "Bob" && member.Hp == 100 && member.MaxHp == 100
        );
        Assert.Equal(party.Id.Value, bobRoster.Party);
        Assert.Equal(2, bobRoster.Members.Length);

        // Bob leaves the two-member party: Bob is told Left, Alice (the remaining member) is told Disbanded.
        Queue(
            harness,
            bobSession,
            2,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(OwnAlias(harness, bobSession, bob).Value, 2, new LeaveParty())
        );
        var leaveTick = harness.Tick();
        Assert.Equal(1, leaveTick.CommandsAccepted);
        Assert.Equal(0, parties.ActivePartyCount);

        var left = PartyEvents(bobSession).Last(change => change.Kind == PartyChangeKind.Left);
        Assert.Equal(BobKey, left.Entity);
        var disbanded = PartyEvents(aliceSession).Last(change => change.Kind == PartyChangeKind.Disbanded);
        Assert.Equal(AliceKey, disbanded.Entity);
        Assert.False(parties.TryGetParty(AliceKey, out _));

        // The roster is never re-sent to a player who is no longer on it.
        Assert.All(ModuleFrames.Read<PartyRosterNotice>(aliceSession.ControlFrames), roster =>
            Assert.NotEmpty(roster.Members)
        );

        // Alice invites again and Bob declines by leaving: both are told about the decline.
        Queue(
            harness,
            aliceSession,
            2,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                2,
                new InviteToParty(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        harness.Tick();
        Queue(
            harness,
            bobSession,
            3,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(OwnAlias(harness, bobSession, bob).Value, 3, new LeaveParty())
        );
        var declineTick = harness.Tick();
        Assert.Equal(1, declineTick.CommandsAccepted);
        Assert.Equal(0, parties.PendingInviteCount);

        var declinedForAlice = SinglePartyEvent(aliceSession, PartyChangeKind.Declined);
        Assert.Equal(BobKey, declinedForAlice.Entity);
        Assert.Equal(AliceKey, declinedForAlice.Leader);
        Assert.Contains(PartyEvents(bobSession), change => change.Kind == PartyChangeKind.Declined);
    }

    [Fact]
    public async Task Trade_invite_offers_confirm_and_commit_reach_both_participants()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            new BoundedTradeJournal(),
            partyRegistry: parties,
            itemCustody: new AcceptingItemCustody()
        );
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        var alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        var bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");

        var aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        var bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        // Alice opens the trade: both participants learn the partner identity.
        Queue(
            harness,
            aliceSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                1,
                new InviteToTrade(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        var aliceInvite = Assert.Single(ModuleFrames.Read<TradeUpdatedEvent>(aliceSession.ControlFrames));
        Assert.Equal(BobKey, aliceInvite.ParticipantB);
        Assert.Equal(TradeChangeKind.Invited, aliceInvite.Change);
        var bobInvite = Assert.Single(ModuleFrames.Read<TradeUpdatedEvent>(bobSession.ControlFrames));
        Assert.Equal(AliceKey, bobInvite.ParticipantB);
        Assert.Equal(TradeChangeKind.Invited, bobInvite.Change);

        Queue(
            harness,
            bobSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                1,
                new AcceptTrade(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        // Alice offers one item: both see Alice's offer on the correct side.
        Queue(
            harness,
            aliceSession,
            2,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                2,
                new OfferTrade(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1), 0, 1)
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        var aliceOffer = ModuleFrames.Read<TradeUpdatedEvent>(aliceSession.ControlFrames).Last();
        Assert.Equal(TradeChangeKind.OfferChanged, aliceOffer.Change);
        Assert.Single(Offers(aliceOffer.OffersA, aliceOffer.OfferCountA));
        Assert.Empty(Offers(aliceOffer.OffersB, aliceOffer.OfferCountB));
        Assert.Equal(1, aliceOffer.Version);

        var bobOffer = ModuleFrames.Read<TradeUpdatedEvent>(bobSession.ControlFrames).Last();
        Assert.Equal(TradeChangeKind.OfferChanged, bobOffer.Change);
        Assert.Empty(Offers(bobOffer.OffersA, bobOffer.OfferCountA));
        var partnerOffer = Assert.Single(Offers(bobOffer.OffersB, bobOffer.OfferCountB));
        Assert.Equal(0, partnerOffer.InventorySlot);
        Assert.Equal(ReplicationTestKit.ItemId.Value, partnerOffer.Item);
        Assert.Equal(1, partnerOffer.Amount);

        // Bob offers too: both sides' offers are carried in the update.
        Queue(
            harness,
            bobSession,
            2,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                2,
                new OfferTrade(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1), 0, 1)
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        var bobBothOffers = ModuleFrames.Read<TradeUpdatedEvent>(bobSession.ControlFrames).Last();
        Assert.Single(Offers(bobBothOffers.OffersA, bobBothOffers.OfferCountA));
        Assert.Single(Offers(bobBothOffers.OffersB, bobBothOffers.OfferCountB));
        Assert.Equal(2, bobBothOffers.Version);

        // Alice confirms first: her side says own confirmed, Bob's says partner confirmed.
        Queue(
            harness,
            aliceSession,
            3,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                3,
                new ConfirmTrade(
                    new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1),
                    ConfirmTrade.CurrentOfferVersion
                )
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        var aliceConfirm = ModuleFrames.Read<TradeUpdatedEvent>(aliceSession.ControlFrames).Last();
        Assert.Equal(TradeChangeKind.Confirmed, aliceConfirm.Change);
        Assert.True(aliceConfirm.ConfirmedA);
        Assert.False(aliceConfirm.ConfirmedB);
        var bobWait = ModuleFrames.Read<TradeUpdatedEvent>(bobSession.ControlFrames).Last();
        Assert.False(bobWait.ConfirmedA);
        Assert.True(bobWait.ConfirmedB);

        // Bob confirms: both receive the committed fact and the final state closes.
        var bobFramesBeforeCommit = bobSession.ControlFrames.Count;
        Queue(
            harness,
            bobSession,
            3,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                3,
                new ConfirmTrade(
                    new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1),
                    ConfirmTrade.CurrentOfferVersion
                )
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // The confirmed update must be framed before the commit fact, so the client applies it and then
        // clears the window instead of reopening it on a late update.
        List<ushort> commitTick = [.. FrameIds(bobSession).Skip(bobFramesBeforeCommit)];
        var confirmedFrame = commitTick.IndexOf(ModuleFrames.EventNumber<TradeUpdatedEvent>());
        var committedFrame = commitTick.IndexOf(ModuleFrames.EventNumber<TradeCommittedEvent>());
        Assert.True(confirmedFrame >= 0, "the confirmed update frame is missing");
        Assert.True(committedFrame > confirmedFrame, "TradeCommitted was framed before TradeUpdated");
        Assert.DoesNotContain(ModuleFrames.EventNumber<TradeUpdatedEvent>(), commitTick.Skip(committedFrame + 1));

        var aliceBothConfirmed = ModuleFrames.Read<TradeUpdatedEvent>(aliceSession.ControlFrames).Last();
        Assert.Equal(TradeChangeKind.Confirmed, aliceBothConfirmed.Change);
        Assert.True(aliceBothConfirmed.ConfirmedA);
        Assert.True(aliceBothConfirmed.ConfirmedB);
        var bobBothConfirmed = ModuleFrames.Read<TradeUpdatedEvent>(bobSession.ControlFrames).Last();
        Assert.Equal(TradeChangeKind.Confirmed, bobBothConfirmed.Change);
        Assert.True(bobBothConfirmed.ConfirmedA);
        Assert.True(bobBothConfirmed.ConfirmedB);

        Assert.Single(ModuleFrames.Read<TradeCommittedEvent>(aliceSession.ControlFrames));
        Assert.Single(ModuleFrames.Read<TradeCommittedEvent>(bobSession.ControlFrames));
    }

    [Fact]
    public async Task Bystanders_receive_no_party_or_trade_events()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            new BoundedTradeJournal(),
            partyRegistry: parties,
            itemCustody: new AcceptingItemCustody()
        );
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        var alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        var bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        _ = harness.SpawnPlayer(12, 10, CharlieKey, "Charlie");

        var aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        var bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        var charlieSession = await harness.JoinAsync(record: Record("Charlie", 3), key: CharlieKey);
        harness.Tick();

        // Party invite and accept between Alice and Bob.
        Queue(
            harness,
            aliceSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                1,
                new InviteToParty(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            bobSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                1,
                new AcceptParty(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // Trade invite and offer between Alice and Bob.
        Queue(
            harness,
            aliceSession,
            2,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                2,
                new InviteToTrade(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            bobSession,
            2,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                2,
                new AcceptTrade(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            aliceSession,
            3,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                3,
                new OfferTrade(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1), 0, 1)
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            bobSession,
            3,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                3,
                new OfferTrade(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1), 0, 1)
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            aliceSession,
            4,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                4,
                new ConfirmTrade(
                    new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1),
                    ConfirmTrade.CurrentOfferVersion
                )
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            bobSession,
            4,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                4,
                new ConfirmTrade(
                    new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1),
                    ConfirmTrade.CurrentOfferVersion
                )
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // The participant sessions got their events; the bystander saw none of the addressed ones.
        Assert.NotEmpty(PartyEvents(aliceSession));
        Assert.NotEmpty(PartyEvents(bobSession));
        Assert.NotEmpty(ModuleFrames.Read<PartyRosterNotice>(aliceSession.ControlFrames));
        Assert.NotEmpty(ModuleFrames.Read<TradeUpdatedEvent>(aliceSession.ControlFrames));
        Assert.Single(ModuleFrames.Read<TradeCommittedEvent>(aliceSession.ControlFrames));
        Assert.Single(ModuleFrames.Read<TradeCommittedEvent>(bobSession.ControlFrames));
        Assert.Empty(ModuleFrames.Read<PartyChangedEvent>(charlieSession.ControlFrames));
        Assert.Empty(ModuleFrames.Read<PartyRosterNotice>(charlieSession.ControlFrames));
        Assert.Empty(ModuleFrames.Read<TradeUpdatedEvent>(charlieSession.ControlFrames));
        Assert.Empty(ModuleFrames.Read<TradeCommittedEvent>(charlieSession.ControlFrames));
    }

    [Fact]
    public async Task Disconnect_cancels_open_trade_and_surviving_partner_receives_closed()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            new BoundedTradeJournal(),
            partyRegistry: parties,
            itemCustody: new AcceptingItemCustody()
        );
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        var alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        var bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        var aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        var bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        Queue(
            harness,
            aliceSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                1,
                new InviteToTrade(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            bobSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                1,
                new AcceptTrade(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            aliceSession,
            2,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                2,
                new OfferTrade(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1), 0, 1)
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // Bob disconnects, leaves the session manager, and his entity is released before the tick runs.
        await bobSession.Actor.DrainAsync(SessionCloseReason.ClientRequest, TestContext.Current.CancellationToken);
        harness.Sessions.Live.Remove(bobSession.Actor);
        harness.LiveZone.Spatial.Remove(bob);
        _ = harness.LiveZone.World.Destroy(bob);
        harness.Tick();

        Assert.Equal(1, harness.Host.ObserverCount);
        Assert.False(harness.LiveZone.World.Entities.IsAlive(bob));

        var closed = ModuleFrames.Read<TradeUpdatedEvent>(aliceSession.ControlFrames).Last();
        Assert.Equal(TradeChangeKind.Closed, closed.Change);
        Assert.Equal(BobKey, closed.ParticipantB);
        Assert.Empty(Offers(closed.OffersA, closed.OfferCountA));
        Assert.Empty(Offers(closed.OffersB, closed.OfferCountB));
        Assert.False(closed.ConfirmedA);
        Assert.False(closed.ConfirmedB);
    }

    [Fact]
    public async Task Zone_transfer_cancels_open_trade_and_surviving_partner_receives_closed()
    {
        var parties = new PartyRegistry(PartyRules.Default);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new AcceptingSink(),
            new BoundedTradeJournal(),
            partyRegistry: parties,
            itemCustody: new AcceptingItemCustody()
        );
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        var alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        var bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        var aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        var bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        Queue(
            harness,
            aliceSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                1,
                new InviteToTrade(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        _ = harness.LiveZone.World.Add(bob, default(ZoneTransfer));
        using (var write = harness.LiveZone.World.Write<ZoneTransfer>(bob))
        {
            write.Value = new ZoneTransfer(
                harness.SecondZoneId,
                TestData.Map,
                new TilePosition(2, 2),
                TransferState.Requested
            );
        }

        harness.Tick();

        var closed = ModuleFrames.Read<TradeUpdatedEvent>(aliceSession.ControlFrames).Last();
        Assert.Equal(TradeChangeKind.Closed, closed.Change);
        Assert.Equal(BobKey, closed.ParticipantB);
        Assert.Empty(Offers(closed.OffersA, closed.OfferCountA));
        Assert.Empty(Offers(closed.OffersB, closed.OfferCountB));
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
            new BoundedTradeJournal(),
            partyRegistry: parties,
            itemCustody: new AcceptingItemCustody()
        );
        using var harness = new RuntimeHarness(layout: layout, parties: parties);

        harness.Tick();
        var alice = harness.SpawnPlayer(10, 10, AliceKey, "Alice");
        var bob = harness.SpawnPlayer(11, 10, BobKey, "Bob");
        var aliceSession = await harness.JoinAsync(record: Record("Alice", 1), key: AliceKey);
        var bobSession = await harness.JoinAsync(record: Record("Bob", 2), key: BobKey);
        harness.Tick();

        Queue(
            harness,
            aliceSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, aliceSession, alice).Value,
                1,
                new InviteToParty(new EntityHandle(AliasOf(harness, aliceSession, bob).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);
        Queue(
            harness,
            bobSession,
            1,
            MessageIds.ModuleCommand,
            ModuleFrames.Command(
                OwnAlias(harness, bobSession, bob).Value,
                1,
                new AcceptParty(new EntityHandle(AliasOf(harness, bobSession, alice).Value, 1))
            )
        );
        Assert.Equal(1, harness.Tick().CommandsAccepted);

        // An unchanged roster is not re-sent on a later tick.
        var rostersBeforeIdleTick = ModuleFrames.Read<PartyRosterNotice>(aliceSession.ControlFrames).Count;
        harness.Tick();
        Assert.Equal(rostersBeforeIdleTick, ModuleFrames.Read<PartyRosterNotice>(aliceSession.ControlFrames).Count);

        // Bob moves to the second zone: the roster must still resolve his name and vitals from there.
        var targetZone = harness.World.FindZone(secondZone)!;
        var bobSecond = ReplicationTestKit.NewPlayer(targetZone, 20, 20, "Bob", BobKey);
        bobSession.Actor.Observer.EnterZone(secondZone);
        harness.Tick();

        using (var write = targetZone.World.Write<VitalPools>(bobSecond))
        {
            write.Value = write.Value with { Hp = 37, MaxHp = 90 };
        }

        using (var write = targetZone.World.Write<PlayerProfile>(bobSecond))
        {
            write.Value = write.Value with { Name = FixedString64.From("Bobby") };
        }

        harness.Tick();

        var aliceRoster = ModuleFrames.Read<PartyRosterNotice>(aliceSession.ControlFrames).Last();
        Assert.Equal(AliceKey, aliceRoster.Leader);
        Assert.Contains(aliceRoster.Members, member =>
            member.Character == BobKey && member.Name == "Bobby" && member.Hp == 37 && member.MaxHp == 90
        );

        var bobRoster = ModuleFrames.Read<PartyRosterNotice>(bobSession.ControlFrames).Last();
        Assert.Contains(bobRoster.Members, member =>
            member.Character == BobKey && member.Name == "Bobby" && member.Hp == 37 && member.MaxHp == 90
        );
    }

    private static Persistence.Records.CharacterRecord Record(string name, int index) =>
        TestData.Character(name, characterId: Guid.Parse($"d2000000-0000-4000-8000-00000000000{index}"));

    private static void Queue(
        RuntimeHarness harness,
        JoinedSession session,
        uint sequence,
        ushort messageId,
        object payload
    )
    {
        var frame = RuntimeHarness.FrameCommand(messageId, payload, sequence).ToArray();
        Assert.True(harness.QueueCommand(session, frame, sequence));
    }

    private static WireEntityId AliasOf(RuntimeHarness harness, JoinedSession session, EntityHandle handle)
    {
        Assert.True(harness.Interest.TryGetObserver(session.Id, out var observer));
        Assert.True(observer.Aliases.TryGetAlias(handle, out var alias));
        return alias;
    }

    private static WireEntityId OwnAlias(RuntimeHarness harness, JoinedSession session, EntityHandle handle) =>
        AliasOf(harness, session, handle);

    private static List<PartyChangedEvent> PartyEvents(JoinedSession session) =>
        ModuleFrames.Read<PartyChangedEvent>(session.ControlFrames);

    private static PartyChangedEvent SinglePartyEvent(JoinedSession session, PartyChangeKind kind) =>
        Assert.Single(PartyEvents(session), change => change.Kind == kind);

    private static TradeOfferSnapshot[] Offers(TradeOfferList offers, int count) =>
        [.. Enumerable.Range(0, count).Select(index => offers[index])];

    private static List<ushort> FrameIds(JoinedSession session) =>
        [
            .. session.ControlFrames.Select(frame =>
                ModuleFrames.Is<TradeUpdatedEvent>(frame) ? ModuleFrames.EventNumber<TradeUpdatedEvent>()
                : ModuleFrames.Is<TradeCommittedEvent>(frame) ? ModuleFrames.EventNumber<TradeCommittedEvent>()
                : ushort.MaxValue
            ),
        ];

    private sealed class AcceptingSink : ICharacterSaveSink
    {
        public bool TryEnqueue(in CharacterSave snapshot) => true;
    }
}
