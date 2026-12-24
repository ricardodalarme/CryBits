using CryBits.Client.Screens.Inventory;
using CryBits.Client.Screens.Trade;
using CryBits.Client.Screens.Party;
using CryBits.Client.Startup;
using System.Collections.Immutable;
using CryBits.Client;
using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Contracts.Commands;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using PartyChange = CryBits.Contracts.Events.PartyChangeKind;

namespace CryBits.Client.Tests;

/// <summary>The party and trade windows: commands, waiting states, refusals and server events.</summary>
public sealed class PartyTradeScreenTests
{
    [Fact]
    public async Task Party_invite_sends_the_command_and_lists_live_member_health()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        Assert.True(screens.Get<PartyWindow>().SelectPartyPlayer(SocialScreenFixture.Other));
        Assert.Equal(SocialScreenFixture.Other, screens.Get<PartyWindow>().SelectedPartyPlayer);
        Assert.True(screens.Get<PartyWindow>().InviteToParty(SocialScreenFixture.Other));

        FakeClientConnection.SentFrame frame =
            await fixture.SingleSentAsync(MessageIds.PartyInvite);
        Assert.True(MessageRegistry.TryRead(MessageIds.PartyInvite, frame.Payload, out object? decoded));
        var invite = Assert.IsType<PartyInvite>(decoded);
        Assert.Equal(SocialScreenFixture.OtherAlias, invite.Target);

        await fixture.PumpUntilAsync(
            () => !screens.Get<PartyWindow>().PartyWaiting && screens.Bindings.Values["party.status"]().Contains("Invite sent", StringComparison.Ordinal),
            "the invite send never completed");

        fixture.Runtime.Publish(ClientEvent.Party(101, SocialScreenFixture.Local, PartyChange.Joined));
        screens.Update();

        Assert.Equal(2, screens.Get<PartyWindow>().PartyMembers.Count);
        Assert.Contains(SocialScreenFixture.Local, screens.Get<PartyWindow>().PartyMembers);
        Assert.Contains(SocialScreenFixture.Other, screens.Get<PartyWindow>().PartyMembers);
        Assert.Equal(SocialScreenFixture.Local, screens.Get<PartyWindow>().PartyLeader);

        IReadOnlyList<ListEntry> members = screens.Bindings.Lists[PartyWindow.PartyMembersList]();
        Assert.Contains(members, row => row.Text.Contains("leader: Hero (you)", StringComparison.Ordinal)
            && row.Text.Contains("HP 100/100", StringComparison.Ordinal));
        Assert.Contains(members, row => row.Text.Contains("member: Friend", StringComparison.Ordinal)
            && row.Text.Contains("HP 80/100", StringComparison.Ordinal));

        IReadOnlyList<ListEntry> nearby = screens.Bindings.Lists[PartyWindow.PartyNearbyList]();
        ListEntry friend = Assert.Single(nearby);
        Assert.Contains("Friend", friend.Text, StringComparison.Ordinal);
        Assert.Contains("HP 80/100", friend.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_nearby_players_health_change_refreshes_the_open_lists()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;
        screens.Get<TradeWindow>().IsOpen = true;
        screens.Update();
        fixture.EnqueueOtherHealth(2, 70);
        await fixture.PumpUntilAsync(
            () => fixture.World.TryGet(SocialScreenFixture.Other, out var other) && other.Vitals.Hp == 70,
            "the first health change never arrived");
        long before = screens.Bindings.Version;

        fixture.EnqueueOtherHealth(3, 55);

        await fixture.PumpUntilAsync(
            () => screens.Bindings.Version > before,
            "the new health never refreshed the interface");
        ListEntry friend = Assert.Single(screens.Bindings.Lists[TradeWindow.TradeNearbyList]());
        Assert.Contains("HP 55/100", friend.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Party_waiting_state_and_refusal_are_visible()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Connection.CommandGate = gate;

        Assert.True(screens.Get<PartyWindow>().InviteToParty(SocialScreenFixture.Other));
        Assert.True(screens.Get<PartyWindow>().PartyWaiting);
        Assert.True(screens.Bindings.Flags["party.waiting"]());
        Assert.Contains("Waiting", screens.Bindings.Values["party.status"](), StringComparison.OrdinalIgnoreCase);
        Assert.False(screens.Get<PartyWindow>().InviteToParty(SocialScreenFixture.Other));

        gate.SetResult();
        await fixture.PumpUntilAsync(
            () => !screens.Get<PartyWindow>().PartyWaiting && screens.Bindings.Values["party.status"]().Contains("Invite sent", StringComparison.Ordinal),
            "the held invite never completed");

        fixture.EnqueueRejection(CryBits.Contracts.Commands.CommandRejectionReason.InvalidState);
        await fixture.PumpUntilAsync(
            () => screens.Bindings.Values["party.status"]().Contains("cannot do that now", StringComparison.Ordinal),
            "the party refusal never reached the window");
        Assert.False(screens.Bindings.Flags["party.waiting"]());
    }

    [Fact]
    public async Task Party_accept_is_optimistic_and_rolls_back_on_refusal()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        Assert.True(screens.Get<PartyWindow>().AcceptPartyInvite(SocialScreenFixture.Other));
        FakeClientConnection.SentFrame frame =
            await fixture.SingleSentAsync(MessageIds.PartyAccept);
        Assert.True(MessageRegistry.TryRead(MessageIds.PartyAccept, frame.Payload, out object? decoded));
        var accept = Assert.IsType<PartyAccept>(decoded);
        Assert.Equal(SocialScreenFixture.OtherAlias, accept.Leader);

        await fixture.PumpUntilAsync(
            () => screens.Get<PartyWindow>().PartyMembers.Count == 2 && screens.Get<PartyWindow>().PartyLeader == SocialScreenFixture.Other,
            "the optimistic join never appeared");
        Assert.Equal([SocialScreenFixture.Other, SocialScreenFixture.Local], screens.Get<PartyWindow>().PartyMembers);

        fixture.EnqueueRejection(CryBits.Contracts.Commands.CommandRejectionReason.InvalidState);
        await fixture.PumpUntilAsync(
            () => screens.Get<PartyWindow>().PartyMembers.Count == 0 && screens.Get<PartyWindow>().PartyLeader.IsEmpty
                && screens.Bindings.Values["party.status"]().Contains("cannot do that now", StringComparison.Ordinal),
            "the refused accept never rolled back");
    }

    [Fact]
    public async Task Party_leave_sends_the_command_and_clears_the_roster()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        fixture.Runtime.Publish(ClientEvent.Party(1, SocialScreenFixture.Local, PartyChange.Joined));
        fixture.Runtime.Publish(ClientEvent.Party(2, SocialScreenFixture.Other, PartyChange.Joined));
        screens.Update();
        Assert.True(screens.Get<PartyWindow>().InParty);
        Assert.Equal(2, screens.Get<PartyWindow>().PartyMembers.Count);

        Assert.True(screens.Get<PartyWindow>().LeaveParty());
        FakeClientConnection.SentFrame frame =
            await fixture.SingleSentAsync(MessageIds.PartyLeave);
        Assert.True(MessageRegistry.TryRead(MessageIds.PartyLeave, frame.Payload, out object? decoded));
        Assert.IsType<PartyLeave>(decoded);

        await fixture.PumpUntilAsync(
            () => !screens.Get<PartyWindow>().InParty && screens.Get<PartyWindow>().PartyMembers.Count == 0,
            "the leave never cleared the roster");
        Assert.Contains("left the party", screens.Bindings.Values["party.status"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Party_events_show_invites_and_disband_and_window_actions_toggle()
    {
        var world = new CryBits.Rendering.Views.ReplicaWorld();
        var runtime = new ClientRuntime(new CryBits.Client.Replication.ReplicaSynchronizer(world, CryBits.Core.Ids.ZoneId.Empty));
        var live = new ClientScreens(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            runtime,
            world,
            new CryBits.Client.Session.ClientUiLocalPlayer { Key = SocialScreenFixture.Local, Name = "Hero" },
            () => ClientContentFixture.ItemSnapshot());

        Assert.False(live.Get<PartyWindow>().IsOpen);
        live.Bindings.Actions["rpg.toggle_party"]();
        Assert.True(live.Get<PartyWindow>().IsOpen);
        Assert.True(live.Bindings.Flags["window.party"]());
        live.Bindings.Actions["rpg.close_party"]();
        Assert.False(live.Get<PartyWindow>().IsOpen);

        runtime.Publish(ClientEvent.Party(1, SocialScreenFixture.Local, PartyChange.Invited));
        live.Update();
        Assert.Contains("invite", live.Bindings.Values["party.status"](), StringComparison.OrdinalIgnoreCase);

        runtime.Publish(ClientEvent.Party(2, SocialScreenFixture.Local, PartyChange.Joined));
        live.Update();
        Assert.Contains(SocialScreenFixture.Local, live.Get<PartyWindow>().PartyMembers);
        Assert.Equal(SocialScreenFixture.Local, live.Get<PartyWindow>().PartyLeader);

        runtime.Publish(ClientEvent.Party(3, SocialScreenFixture.Local, PartyChange.Disbanded));
        live.Update();
        Assert.False(live.Get<PartyWindow>().InParty);
        Assert.Contains("disbanded", live.Bindings.Values["party.status"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dropping_an_item_sends_the_drop_command()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        Assert.True(screens.Get<InventoryWindow>().DropItem(0, 2));
        FakeClientConnection.SentFrame frame = await fixture.SingleSentAsync(MessageIds.DropItem);
        Assert.True(MessageRegistry.TryRead(MessageIds.DropItem, frame.Payload, out object? decoded));
        var drop = Assert.IsType<DropItem>(decoded);
        Assert.Equal(0, drop.InventorySlot);
        Assert.Equal(2, drop.Amount);
    }

    [Fact]
    public async Task An_inviter_sees_the_invitation_sent_not_the_partner_inviting_them()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        Assert.True(screens.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        _ = await fixture.SingleSentAsync(MessageIds.TradeInvite);
        await fixture.PumpUntilAsync(() => !screens.Get<TradeWindow>().TradeWaiting, "the trade invite never completed");

        fixture.Runtime.Publish(ClientEvent.TradeUpdated(
            1,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Invited,
            0,
            false,
            false,
            [],
            []));
        screens.Update();

        Assert.True(screens.Get<TradeWindow>().IsOpen);
        string status = screens.Bindings.Values["trade.status"]();
        Assert.Contains("Invite sent to Friend", status, StringComparison.Ordinal);
        Assert.DoesNotContain("wants to trade", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trade_invite_offer_confirm_and_cancel_encode_each_command()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        Assert.True(screens.Get<TradeWindow>().SelectTradePlayer(SocialScreenFixture.Other));
        Assert.True(screens.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        FakeClientConnection.SentFrame inviteFrame =
            await fixture.SingleSentAsync(MessageIds.TradeInvite);
        Assert.True(MessageRegistry.TryRead(MessageIds.TradeInvite, inviteFrame.Payload, out object? decodedInvite));
        var invite = Assert.IsType<TradeInvite>(decodedInvite);
        Assert.Equal(SocialScreenFixture.OtherAlias, invite.Target);
        await fixture.PumpUntilAsync(
            () => screens.Get<TradeWindow>().TradePartner == SocialScreenFixture.Other && !screens.Get<TradeWindow>().TradeWaiting,
            "the trade invite never completed");

        Assert.True(screens.Get<TradeWindow>().OfferItem(0));
        FakeClientConnection.SentFrame offerFrame =
            await fixture.SingleSentAsync(MessageIds.TradeOffer);
        Assert.True(MessageRegistry.TryRead(MessageIds.TradeOffer, offerFrame.Payload, out object? decodedOffer));
        var offer = Assert.IsType<TradeOffer>(decodedOffer);
        Assert.Equal(SocialScreenFixture.OtherAlias, offer.Target);
        Assert.Equal(0, offer.InventorySlot);
        Assert.Equal(5, offer.Amount);
        Assert.False(screens.Get<TradeWindow>().OfferItem(0));

        await fixture.PumpUntilAsync(() => screens.Get<TradeWindow>().TradeOffers.Count == 1, "the offer never appeared");
        Assert.Contains("Slot 1: Potion x5", screens.Bindings.Lists[TradeWindow.TradeYourOffersList]()[0].Text, StringComparison.Ordinal);
        Assert.Contains("[offered]", screens.Bindings.Lists[TradeWindow.TradeInventoryList]()[0].Text, StringComparison.Ordinal);
        Assert.Contains("other player", screens.Bindings.Lists[TradeWindow.TradeTheirOffersList]()[0].Text, StringComparison.OrdinalIgnoreCase);

        Assert.True(screens.Get<TradeWindow>().ConfirmTrade());
        FakeClientConnection.SentFrame confirmFrame =
            await fixture.SingleSentAsync(MessageIds.TradeConfirm);
        Assert.True(MessageRegistry.TryRead(MessageIds.TradeConfirm, confirmFrame.Payload, out object? decodedConfirm));
        TradeConfirm confirmed = Assert.IsType<TradeConfirm>(decodedConfirm);
        Assert.Equal(SocialScreenFixture.OtherAlias, confirmed.Target);
        Assert.Equal(screens.Get<TradeWindow>().TradeVersion, confirmed.Version);
        await fixture.PumpUntilAsync(() => screens.Get<TradeWindow>().TradeWaiting, "the confirmed waiting state never appeared");
        Assert.True(screens.Bindings.Flags["trade.waiting"]());
        Assert.Contains("Waiting", screens.Bindings.Values["trade.status"](), StringComparison.OrdinalIgnoreCase);

        Assert.True(screens.Get<TradeWindow>().CancelTrade());
        FakeClientConnection.SentFrame cancelFrame =
            await fixture.SingleSentAsync(MessageIds.TradeCancel);
        Assert.True(MessageRegistry.TryRead(MessageIds.TradeCancel, cancelFrame.Payload, out object? decodedCancel));
        Assert.Equal(SocialScreenFixture.OtherAlias, Assert.IsType<TradeCancel>(decodedCancel).Target);
        await fixture.PumpUntilAsync(
            () => screens.Get<TradeWindow>().TradePartner.IsEmpty && !screens.Get<TradeWindow>().TradeWaiting && screens.Get<TradeWindow>().TradeOffers.Count == 0,
            "the cancel never cleared the trade");
        Assert.Contains("cancelled", screens.Bindings.Values["trade.status"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Trade_offer_refusal_rolls_the_unconfirmed_offer_back()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        Assert.True(screens.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        await fixture.PumpUntilAsync(() => !screens.Get<TradeWindow>().TradeWaiting, "the invite never completed");
        Assert.True(screens.Get<TradeWindow>().OfferItem(0));
        await fixture.PumpUntilAsync(() => screens.Get<TradeWindow>().TradeOffers.Count == 1, "the offer never appeared");

        fixture.EnqueueRejection(CryBits.Contracts.Commands.CommandRejectionReason.InvalidState);
        await fixture.PumpUntilAsync(
            () => screens.Get<TradeWindow>().TradeOffers.Count == 0
                && screens.Bindings.Values["trade.status"]().Contains("cannot do that now", StringComparison.Ordinal),
            "the refused offer never rolled back");
        Assert.False(screens.Bindings.Flags["trade.waiting"]());
    }

    [Fact]
    public async Task Trade_commit_closes_the_window_and_clears_offers()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        screens.Bindings.Actions["rpg.toggle_trade"]();
        Assert.True(screens.Get<TradeWindow>().IsOpen);
        Assert.True(screens.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        await fixture.PumpUntilAsync(() => !screens.Get<TradeWindow>().TradeWaiting, "the invite never completed");
        Assert.True(screens.Get<TradeWindow>().OfferItem(0));
        await fixture.PumpUntilAsync(() => screens.Get<TradeWindow>().TradeOffers.Count == 1, "the offer never appeared");

        fixture.Runtime.Publish(ClientEvent.Trade(120, SocialScreenFixture.Local, SocialScreenFixture.Other));
        screens.Update();

        Assert.False(screens.Get<TradeWindow>().IsOpen);
        Assert.True(screens.Get<TradeWindow>().TradePartner.IsEmpty);
        Assert.Empty(screens.Get<TradeWindow>().TradeOffers);
        Assert.False(screens.Bindings.Flags["trade.waiting"]());
        Assert.Contains("Trade complete with Friend", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
        Assert.Contains("Trade complete with Friend", screens.Bindings.Values["chat.log"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trade_commit_leaves_the_window_closed_and_a_late_confirmed_update_cannot_reopen_it()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens live = fixture.Screens;
        var potion = new ContentId<ItemDefinition>(ClientContentFixture.Potion.Value);

        fixture.Runtime.Publish(ClientEvent.TradeUpdated(
            1,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Invited,
            0,
            false,
            false,
            [],
            []));
        fixture.Runtime.Publish(ClientEvent.TradeUpdated(
            2,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Confirmed,
            1,
            true,
            true,
            [new ClientTradeOffer(0, potion, 5)],
            [new ClientTradeOffer(1, potion, 2)]));
        live.Update();
        Assert.True(live.Get<TradeWindow>().TradeWaiting);

        // The server frames the commit after the confirmed update.
        fixture.Runtime.Publish(ClientEvent.Trade(3, SocialScreenFixture.Local, SocialScreenFixture.Other));
        live.Update();

        Assert.False(live.Get<TradeWindow>().IsOpen);
        Assert.True(live.Get<TradeWindow>().TradePartner.IsEmpty);
        Assert.Empty(live.Get<TradeWindow>().TradeOffers);
        Assert.Empty(live.Get<TradeWindow>().TradePartnerOffers);
        Assert.False(live.Get<TradeWindow>().TradeWaiting);
        Assert.False(live.Bindings.Flags["trade.waiting"]());
        Assert.Contains("Trade complete", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        // A late Confirmed update that arrives after the commit must not restore stale offers or wait state.
        fixture.Runtime.Publish(ClientEvent.TradeUpdated(
            4,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Confirmed,
            1,
            true,
            true,
            [new ClientTradeOffer(0, potion, 5)],
            [new ClientTradeOffer(1, potion, 2)]));
        live.Update();

        Assert.False(live.Get<TradeWindow>().IsOpen);
        Assert.True(live.Get<TradeWindow>().TradePartner.IsEmpty);
        Assert.Empty(live.Get<TradeWindow>().TradeOffers);
        Assert.Empty(live.Get<TradeWindow>().TradePartnerOffers);
        Assert.False(live.Get<TradeWindow>().TradeWaiting);
        Assert.False(live.Bindings.Flags["trade.waiting"]());

        // The next invite is not blocked by the old confirmed flag.
        Assert.True(live.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        await fixture.SingleSentAsync(MessageIds.TradeInvite);
    }

    [Fact]
    public async Task Trade_invite_waits_and_displays_status()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Connection.CommandGate = gate;

        Assert.True(screens.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        Assert.True(screens.Get<TradeWindow>().TradeWaiting);
        Assert.True(screens.Bindings.Flags["trade.waiting"]());
        Assert.Contains("Inviting Friend", screens.Bindings.Values["trade.status"](), StringComparison.OrdinalIgnoreCase);
        gate.SetResult();
        await fixture.PumpUntilAsync(() => !screens.Get<TradeWindow>().TradeWaiting, "the held invite never completed");
        Assert.Contains("Invite sent to Friend", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invite_during_an_open_trade_is_refused_and_keeps_the_trade()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;
        fixture.Runtime.Publish(ClientEvent.TradeUpdated(
            1,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Invited,
            0,
            false,
            false,
            [],
            []));
        screens.Update();

        Assert.False(screens.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        Assert.Equal(SocialScreenFixture.Other, screens.Get<TradeWindow>().TradePartner);
        Assert.False(screens.Get<TradeWindow>().TradeWaiting);
        Assert.Contains("current trade first", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_completed_request_changes_the_screen_only_in_Update()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Connection.CommandGate = gate;

        Assert.True(screens.Get<TradeWindow>().InviteToTrade(SocialScreenFixture.Other));
        Assert.True(screens.Get<PartyWindow>().InviteToParty(SocialScreenFixture.Other));
        gate.SetResult();

        // Let both sends finish without a frame. The delay only gives a wrong, off-thread completion time to run.
        while (fixture.Connection.Sends.Count(frame =>
            frame.MessageId is MessageIds.TradeInvite or MessageIds.PartyInvite) < 2)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.True(screens.Get<TradeWindow>().TradeWaiting);
        Assert.True(screens.Get<PartyWindow>().PartyWaiting);
        Assert.Contains("Inviting Friend", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        await fixture.PumpUntilAsync(
            () => !screens.Get<TradeWindow>().TradeWaiting && !screens.Get<PartyWindow>().PartyWaiting,
            "the queued completions were never applied");
        Assert.Contains("Invite sent to Friend", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Party_invite_and_roster_events_select_the_inviter_and_show_live_names_and_health()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens live = fixture.Screens;

        fixture.Runtime.Publish(ClientEvent.Party(1, SocialScreenFixture.Local, PartyChange.Invited, SocialScreenFixture.Other));
        live.Update();

        Assert.False(live.Get<PartyWindow>().PartyWaiting);
        Assert.Equal(SocialScreenFixture.Other, live.Get<PartyWindow>().SelectedPartyPlayer);
        Assert.Contains("Friend invited you", live.Bindings.Values["party.status"](), StringComparison.Ordinal);

        fixture.Runtime.Publish(ClientEvent.PartyRoster(
            2,
            SocialScreenFixture.Other,
            [
                new ClientPartyMember(SocialScreenFixture.Other, "Friend", 80, 100),
                new ClientPartyMember(SocialScreenFixture.Local, "Hero", 65, 100),
            ]));
        live.Update();

        Assert.True(live.Get<PartyWindow>().InParty);
        Assert.Equal(SocialScreenFixture.Other, live.Get<PartyWindow>().PartyLeader);
        Assert.Equal([SocialScreenFixture.Other, SocialScreenFixture.Local], live.Get<PartyWindow>().PartyMembers);
        IReadOnlyList<ListEntry> rows = live.Bindings.Lists[PartyWindow.PartyMembersList]();
        Assert.Contains(rows, row => row.Text.Contains("leader: Friend", StringComparison.Ordinal)
            && row.Text.Contains("HP 80/100", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.Text.Contains("member: Hero (you)", StringComparison.Ordinal)
            && row.Text.Contains("HP 65/100", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Party_decline_event_clears_the_invitation_and_tells_the_inviter()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens live = fixture.Screens;

        fixture.Runtime.Publish(ClientEvent.Party(1, SocialScreenFixture.Local, PartyChange.Invited, SocialScreenFixture.Other));
        live.Update();
        Assert.Equal(SocialScreenFixture.Other, live.Get<PartyWindow>().SelectedPartyPlayer);

        fixture.Runtime.Publish(ClientEvent.Party(2, SocialScreenFixture.Local, PartyChange.Declined, SocialScreenFixture.Other));
        live.Update();
        Assert.Contains("Invitation declined", live.Bindings.Values["party.status"](), StringComparison.Ordinal);

        fixture.Runtime.Publish(ClientEvent.Party(3, SocialScreenFixture.Other, PartyChange.Declined, SocialScreenFixture.Local));
        live.Update();
        Assert.Contains("declined your party invitation", live.Bindings.Values["party.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trade_updated_events_show_partner_offers_confirmation_and_close()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens live = fixture.Screens;
        var potion = new ContentId<ItemDefinition>(ClientContentFixture.Potion.Value);
        var runtime = fixture.Runtime;

        runtime.Publish(ClientEvent.TradeUpdated(
            1,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Invited,
            0,
            false,
            false,
            [],
            []));
        live.Update();
        Assert.True(live.Get<TradeWindow>().IsOpen);
        Assert.Equal(SocialScreenFixture.Other, live.Get<TradeWindow>().TradePartner);
        Assert.Contains("Friend wants to trade", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        runtime.Publish(ClientEvent.TradeUpdated(
            2,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.OfferChanged,
            1,
            false,
            false,
            [new ClientTradeOffer(0, potion, 5)],
            [new ClientTradeOffer(1, potion, 2)]));
        live.Update();
        Assert.Single(live.Get<TradeWindow>().TradeOffers);
        Assert.Single(live.Get<TradeWindow>().TradePartnerOffers);
        Assert.Equal(1, live.Get<TradeWindow>().TradeVersion);
        Assert.Contains("Slot 1: Potion x5", live.Bindings.Lists[TradeWindow.TradeYourOffersList]()[0].Text, StringComparison.Ordinal);
        Assert.Contains("Slot 2: Potion x2", live.Bindings.Lists[TradeWindow.TradeTheirOffersList]()[0].Text, StringComparison.Ordinal);

        runtime.Publish(ClientEvent.TradeUpdated(
            3,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Confirmed,
            1,
            false,
            true,
            [new ClientTradeOffer(0, potion, 5)],
            [new ClientTradeOffer(1, potion, 2)]));
        live.Update();
        Assert.Contains("Friend confirmed", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        runtime.Publish(ClientEvent.TradeUpdated(
            4,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Confirmed,
            1,
            true,
            true,
            [new ClientTradeOffer(0, potion, 5)],
            [new ClientTradeOffer(1, potion, 2)]));
        live.Update();
        Assert.Contains("Both confirmed", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        runtime.Publish(ClientEvent.TradeUpdated(
            5,
            SocialScreenFixture.Local,
            SocialScreenFixture.Other,
            CryBits.Contracts.Events.TradeChangeKind.Cancelled,
            1,
            false,
            false,
            [],
            []));
        live.Update();
        Assert.False(live.Get<TradeWindow>().IsOpen);
        Assert.True(live.Get<TradeWindow>().TradePartner.IsEmpty);
        Assert.Empty(live.Get<TradeWindow>().TradeOffers);
        Assert.Empty(live.Get<TradeWindow>().TradePartnerOffers);
        Assert.Contains("cancelled", live.Bindings.Values["trade.status"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Wire_social_events_decode_through_the_live_session()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        fixture.Connection.Enqueue(
            MessageIds.PartyChanged,
            MessageChannel.Control,
            new PartyChanged(
                SocialScreenFixture.Local.Value,
                CryBits.Contracts.Events.PartyChangeKind.Invited,
                SocialScreenFixture.Other.Value,
                10));
        await fixture.PumpUntilAsync(
            () => screens.Get<PartyWindow>().SelectedPartyPlayer == SocialScreenFixture.Other,
            "the party invite event never decoded");
        Assert.Contains("Friend invited you", screens.Bindings.Values["party.status"](), StringComparison.Ordinal);

        fixture.Connection.Enqueue(
            MessageIds.PartyRoster,
            MessageChannel.Control,
            new PartyRoster(
                7,
                SocialScreenFixture.Other.Value,
                [
                    new PartyMember(SocialScreenFixture.Other.Value, "Friend", 80, 100),
                    new PartyMember(SocialScreenFixture.Local.Value, "Hero", 65, 100),
                ],
                11));
        await fixture.PumpUntilAsync(
            () => screens.Get<PartyWindow>().InParty && screens.Get<PartyWindow>().PartyMembers.Count == 2,
            "the party roster event never decoded");
        Assert.Equal(SocialScreenFixture.Other, screens.Get<PartyWindow>().PartyLeader);

        fixture.Connection.Enqueue(
            MessageIds.TradeUpdated,
            MessageChannel.Control,
            new TradeUpdated(
                9,
                SocialScreenFixture.Other.Value,
                CryBits.Contracts.Events.TradeChangeKind.Invited,
                0,
                false,
                false,
                [],
                [],
                12));
        await fixture.PumpUntilAsync(
            () => screens.Get<TradeWindow>().IsOpen && screens.Get<TradeWindow>().TradePartner == SocialScreenFixture.Other,
            "the trade update event never decoded");
        Assert.Contains("wants to trade", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Four_nearby_trade_rows_all_select_by_click_and_keyboard()
    {
        await using SocialScreenFixture fixture = await SocialScreenFixture.StartAsync();
        ClientScreens screens = fixture.Screens;

        EntityKey[] others =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111")),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222")),
            new(Guid.Parse("33333333-3333-4333-8333-333333333333")),
            new(Guid.Parse("44444444-4444-4444-8444-444444444444")),
        ];
        string[] names = ["Alice", "Bruna", "Carla", "Dario"];
        var spawns = new List<CryBits.Networking.Snapshots.EntitySpawnSnapshot>
        {
            SnapshotFactory.Spawn(
                1,
                SocialScreenFixture.Local,
                CryBits.Contracts.Events.EntityKind.Player,
                SnapshotFactory.Set(
                    (SnapshotComponentId.Position, SnapshotFactory.Position(4, 6, 4608, 6656, Direction.Down)),
                    (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                    (SnapshotComponentId.Vitals, SnapshotFactory.Vitals(100, 50, 100, 50)),
                    (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(
                        Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
                    (SnapshotComponentId.PlayerProfile, [.. Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa").ToByteArray(), 0, 4, .. "Hero"u8]))),
        };
        for (var i = 0; i < others.Length; i++)
        {
            byte[] nameBytes = System.Text.Encoding.UTF8.GetBytes(names[i]);
            spawns.Add(SnapshotFactory.Spawn(
                (uint)(10 + i),
                others[i],
                CryBits.Contracts.Events.EntityKind.Player,
                SnapshotFactory.Set(
                    (SnapshotComponentId.Position, SnapshotFactory.Position(5 + i, 6, ((5 + i) * 1024) + 512, 6656, Direction.Down)),
                    (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                    (SnapshotComponentId.Vitals, SnapshotFactory.Vitals(100, 50, 100, 50)),
                    (SnapshotComponentId.Appearance, SnapshotFactory.Appearance(
                        Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
                    (SnapshotComponentId.PlayerProfile, [.. Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb").ToByteArray(), 0, (byte)nameBytes.Length, .. nameBytes]))));
        }

        Assert.True(fixture.Runtime.Synchronizer.Apply(SnapshotFactory.Decode(SnapshotFactory.Encode(
            2,
            keyframe: true,
            spawns: [.. spawns],
            map: ClientContentFixture.Map))).Applied);
        screens.Get<TradeWindow>().IsOpen = true;
        screens.Update();

        IReadOnlyList<CryBits.Client.Interface.ListEntry> rows = screens.Bindings.Lists[TradeWindow.TradeNearbyList]();
        Assert.Equal(4, rows.Count);

        for (var i = 0; i < others.Length; i++)
        {
            long versionBefore = screens.Bindings.Version;
            rows[i].Activate();
            Assert.Equal(others[i], screens.Get<TradeWindow>().SelectedTradePlayer);
            Assert.True(screens.Bindings.Version > versionBefore, $"Selecting row {i} must refresh bindings.");
            IReadOnlyList<CryBits.Client.Interface.ListEntry> refreshed = screens.Bindings.Lists[TradeWindow.TradeNearbyList]();
            Assert.StartsWith("> " + names[i], refreshed[i].Text, StringComparison.Ordinal);
        }

        // Keyboard navigation moves cleanly across all four rows and wraps around.
        Assert.True(screens.Get<TradeWindow>().MoveTradePlayerSelection(1));
        Assert.Equal(others[0], screens.Get<TradeWindow>().SelectedTradePlayer);
        Assert.True(screens.Get<TradeWindow>().MoveTradePlayerSelection(1));
        Assert.Equal(others[1], screens.Get<TradeWindow>().SelectedTradePlayer);
        Assert.True(screens.Get<TradeWindow>().MoveTradePlayerSelection(-1));
        Assert.Equal(others[0], screens.Get<TradeWindow>().SelectedTradePlayer);
        Assert.True(screens.Get<TradeWindow>().MoveTradePlayerSelection(-1));
        Assert.Equal(others[3], screens.Get<TradeWindow>().SelectedTradePlayer);
    }
}
