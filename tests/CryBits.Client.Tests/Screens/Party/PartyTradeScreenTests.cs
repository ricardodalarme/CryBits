using CryBits.Client.Chat;
using CryBits.Client.Inventory;
using CryBits.Client.Party;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Client.Trade;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Testing;

namespace CryBits.Client.Tests.Screens.Party;

/// <summary>The party and trade windows: commands, waiting states, refusals and server events.</summary>
public sealed class PartyTradeScreenTests
{
    [Fact]
    public async Task Party_invite_sends_the_command_and_lists_live_member_health()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        Assert.True(screens.State<PartyState>().Select(SocialScreenFixture.Other));
        Assert.Equal(SocialScreenFixture.Other, screens.State<PartyState>().Selected);
        Assert.True(screens.State<PartyState>().Invite(SocialScreenFixture.Other));

        var frame = await fixture.SingleSentAsync<InviteToParty>();
        var decoded = frame.Payload;
        var invite = ModuleFrames.ReadCommand<InviteToParty>(decoded);
        Assert.Equal(SocialScreenFixture.OtherAlias, invite.Target.Index);

        await fixture.PumpUntilAsync(
            () =>
                !screens.State<PartyState>().Waiting
                && screens.Bindings.Values["party.status"]().Contains("Invite sent", StringComparison.Ordinal),
            "the invite send never completed"
        );

        fixture.Runtime.Publish(PartyRaised.Create(101, SocialScreenFixture.Local, PartyChangeKind.Joined));
        screens.Update();

        Assert.Equal(2, screens.State<PartyState>().Members.Count);
        Assert.Contains(SocialScreenFixture.Local, screens.State<PartyState>().Members);
        Assert.Contains(SocialScreenFixture.Other, screens.State<PartyState>().Members);
        Assert.Equal(SocialScreenFixture.Local, screens.State<PartyState>().Leader);

        var members = screens.Bindings.Lists[PartyWindow.PartyMembersList]();
        Assert.Contains(members, row =>
            row.Text.Contains("leader: Hero (you)", StringComparison.Ordinal)
            && row.Text.Contains("HP 100/100", StringComparison.Ordinal)
        );
        Assert.Contains(members, row =>
            row.Text.Contains("member: Friend", StringComparison.Ordinal)
            && row.Text.Contains("HP 80/100", StringComparison.Ordinal)
        );

        var nearby = screens.Bindings.Lists[PartyWindow.PartyNearbyList]();
        var friend = Assert.Single(nearby);
        Assert.Contains("Friend", friend.Text, StringComparison.Ordinal);
        Assert.Contains("HP 80/100", friend.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_nearby_players_health_change_refreshes_the_open_lists()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        screens.State<ClientTradeState>().IsOpen = true;
        screens.Update();
        fixture.EnqueueOtherHealth(2, 70);
        await fixture.PumpUntilAsync(
            () => fixture.World.TryGet(SocialScreenFixture.Other, out var other) && other.Vitals.Hp == 70,
            "the first health change never arrived"
        );
        var before = screens.Bindings.Version;

        fixture.EnqueueOtherHealth(3, 55);

        await fixture.PumpUntilAsync(
            () => screens.Bindings.Version > before,
            "the new health never refreshed the interface"
        );
        var friend = Assert.Single(screens.Bindings.Lists[TradeWindow.TradeNearbyList]());
        Assert.Contains("HP 55/100", friend.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Party_waiting_state_and_refusal_are_visible()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Connection.CommandGate = gate;

        Assert.True(screens.State<PartyState>().Invite(SocialScreenFixture.Other));
        Assert.True(screens.State<PartyState>().Waiting);
        Assert.True(screens.Bindings.Flags["party.waiting"]());
        Assert.Contains("Waiting", screens.Bindings.Values["party.status"](), StringComparison.OrdinalIgnoreCase);
        Assert.False(screens.State<PartyState>().Invite(SocialScreenFixture.Other));

        gate.SetResult();
        await fixture.PumpUntilAsync(
            () =>
                !screens.State<PartyState>().Waiting
                && screens.Bindings.Values["party.status"]().Contains("Invite sent", StringComparison.Ordinal),
            "the held invite never completed"
        );

        fixture.EnqueueRejection(Contracts.Commands.CommandRejectionReason.InvalidState);
        await fixture.PumpUntilAsync(
            () => screens.Bindings.Values["party.status"]().Contains("cannot do that now", StringComparison.Ordinal),
            "the party refusal never reached the window"
        );
        Assert.False(screens.Bindings.Flags["party.waiting"]());
    }

    [Fact]
    public async Task Party_accept_is_optimistic_and_rolls_back_on_refusal()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        Assert.True(screens.State<PartyState>().Accept(SocialScreenFixture.Other));
        var frame = await fixture.SingleSentAsync<AcceptParty>();
        var decoded = frame.Payload;
        var accept = ModuleFrames.ReadCommand<AcceptParty>(decoded);
        Assert.Equal(SocialScreenFixture.OtherAlias, accept.Leader.Index);

        await fixture.PumpUntilAsync(
            () =>
                screens.State<PartyState>().Members.Count == 2
                && screens.State<PartyState>().Leader == SocialScreenFixture.Other,
            "the optimistic join never appeared"
        );
        Assert.Equal([SocialScreenFixture.Other, SocialScreenFixture.Local], screens.State<PartyState>().Members);

        fixture.EnqueueRejection(Contracts.Commands.CommandRejectionReason.InvalidState);
        await fixture.PumpUntilAsync(
            () =>
                screens.State<PartyState>().Members.Count == 0
                && screens.State<PartyState>().Leader.IsEmpty
                && screens.Bindings.Values["party.status"]().Contains("cannot do that now", StringComparison.Ordinal),
            "the refused accept never rolled back"
        );
    }

    [Fact]
    public async Task An_invitation_is_announced_and_nothing_is_kept_for_the_next_character()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        fixture.Runtime.Publish(
            PartyRaised.Create(101, SocialScreenFixture.Local, PartyChangeKind.Invited, SocialScreenFixture.Other)
        );
        screens.Update();

        Assert.Contains("invited you to a party", screens.Context.State<ChatLog>().Notice, StringComparison.Ordinal);
        Assert.Contains(
            "invited you to a party",
            screens.Context.State<ChatLog>().Text().Replace('\n', ' '),
            StringComparison.Ordinal
        );
        screens.Get<PartyWindow>().IsOpen = true;

        screens.Bindings.Actions["client.logout"]();

        // Logging out from the world starts the screens over.
        await fixture.PumpUntilAsync(() => !screens.Get<PartyWindow>().IsOpen, "the window stayed open");
        Assert.Empty(screens.Context.State<ChatLog>().Text());
        Assert.Empty(screens.Context.State<ChatLog>().Notice);
    }

    [Fact]
    public async Task Party_leave_sends_the_command_and_clears_the_roster()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        fixture.Runtime.Publish(PartyRaised.Create(1, SocialScreenFixture.Local, PartyChangeKind.Joined));
        fixture.Runtime.Publish(PartyRaised.Create(2, SocialScreenFixture.Other, PartyChangeKind.Joined));
        screens.Update();
        Assert.True(screens.State<PartyState>().InParty);
        Assert.Equal(2, screens.State<PartyState>().Members.Count);

        Assert.True(screens.State<PartyState>().Leave());
        var frame = await fixture.SingleSentAsync<LeaveParty>();
        var decoded = frame.Payload;
        ModuleFrames.ReadCommand<LeaveParty>(decoded);

        await fixture.PumpUntilAsync(
            () => !screens.State<PartyState>().InParty && screens.State<PartyState>().Members.Count == 0,
            "the leave never cleared the roster"
        );
        Assert.Contains(
            "left the party",
            screens.Bindings.Values["party.status"](),
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public void Party_events_show_invites_and_disband_and_window_actions_toggle()
    {
        var world = new Client.Replication.ReplicaWorld();
        var runtime = new ClientRuntime(new Client.Replication.ReplicaSynchronizer(world, ZoneId.Empty));
        var live = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            runtime,
            world,
            new ClientUiLocalPlayer { Key = SocialScreenFixture.Local, Name = "Hero" },
            ClientContentFixture.ItemSnapshot
        );

        Assert.False(live.Get<PartyWindow>().IsOpen);
        live.Bindings.Actions["rpg.toggle_party"]();
        Assert.True(live.Get<PartyWindow>().IsOpen);
        Assert.True(live.Bindings.Flags["window.party"]());
        live.Bindings.Actions["rpg.close_party"]();
        Assert.False(live.Get<PartyWindow>().IsOpen);

        runtime.Publish(PartyRaised.Create(1, SocialScreenFixture.Local, PartyChangeKind.Invited));
        live.Update();
        Assert.Contains("invite", live.Bindings.Values["party.status"](), StringComparison.OrdinalIgnoreCase);

        runtime.Publish(PartyRaised.Create(2, SocialScreenFixture.Local, PartyChangeKind.Joined));
        live.Update();
        Assert.Contains(SocialScreenFixture.Local, live.State<PartyState>().Members);
        Assert.Equal(SocialScreenFixture.Local, live.State<PartyState>().Leader);

        runtime.Publish(PartyRaised.Create(3, SocialScreenFixture.Local, PartyChangeKind.Disbanded));
        live.Update();
        Assert.False(live.State<PartyState>().InParty);
        Assert.Contains("disbanded", live.Bindings.Values["party.status"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dropping_an_item_sends_the_drop_command()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        Assert.True(screens.Get<InventoryWindow>().DropItem(0, 2));
        var frame = await fixture.SingleSentAsync<DropItem>();
        var decoded = frame.Payload;
        var drop = ModuleFrames.ReadCommand<DropItem>(decoded);
        Assert.Equal(0, drop.InventorySlot);
        Assert.Equal(2, drop.Amount);
    }

    [Fact]
    public async Task An_inviter_sees_the_invitation_sent_not_the_partner_inviting_them()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        Assert.True(screens.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        _ = await fixture.SingleSentAsync<InviteToTrade>();
        await fixture.PumpUntilAsync(
            () => !screens.State<ClientTradeState>().Waiting,
            "the trade invite never completed"
        );

        fixture.Runtime.Publish(
            TradeUpdatedRaised.Create(
                1,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Invited,
                0,
                false,
                false,
                [],
                []
            )
        );
        screens.Update();

        Assert.True(screens.State<ClientTradeState>().IsOpen);
        var status = screens.Bindings.Values["trade.status"]();
        Assert.Contains("Invite sent to Friend", status, StringComparison.Ordinal);
        Assert.DoesNotContain("wants to trade", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trade_invite_offer_confirm_and_cancel_encode_each_command()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        Assert.True(screens.State<ClientTradeState>().Select(SocialScreenFixture.Other));
        Assert.True(screens.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        var inviteFrame = await fixture.SingleSentAsync<InviteToTrade>();
        var decodedInvite = inviteFrame.Payload;
        var invite = ModuleFrames.ReadCommand<InviteToTrade>(decodedInvite);
        Assert.Equal(SocialScreenFixture.OtherAlias, invite.Target.Index);
        await fixture.PumpUntilAsync(
            () =>
                screens.State<ClientTradeState>().Partner == SocialScreenFixture.Other
                && !screens.State<ClientTradeState>().Waiting,
            "the trade invite never completed"
        );

        Assert.True(screens.State<ClientTradeState>().Offer(0));
        var offerFrame = await fixture.SingleSentAsync<OfferTrade>();
        var decodedOffer = offerFrame.Payload;
        var offer = ModuleFrames.ReadCommand<OfferTrade>(decodedOffer);
        Assert.Equal(SocialScreenFixture.OtherAlias, offer.Target.Index);
        Assert.Equal(0, offer.InventorySlot);
        Assert.Equal(5, offer.Amount);
        Assert.False(screens.State<ClientTradeState>().Offer(0));

        await fixture.PumpUntilAsync(
            () => screens.State<ClientTradeState>().Offers.Count == 1,
            "the offer never appeared"
        );
        Assert.Contains(
            "Slot 1: Potion x5",
            screens.Bindings.Lists[TradeWindow.TradeYourOffersList]()[0].Text,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "[offered]",
            screens.Bindings.Lists[TradeWindow.TradeInventoryList]()[0].Text,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "other player",
            screens.Bindings.Lists[TradeWindow.TradeTheirOffersList]()[0].Text,
            StringComparison.OrdinalIgnoreCase
        );

        Assert.True(screens.State<ClientTradeState>().Confirm());
        var confirmFrame = await fixture.SingleSentAsync<ConfirmTrade>();
        var decodedConfirm = confirmFrame.Payload;
        var confirmed = ModuleFrames.ReadCommand<ConfirmTrade>(decodedConfirm);
        Assert.Equal(SocialScreenFixture.OtherAlias, confirmed.Target.Index);
        Assert.Equal(screens.State<ClientTradeState>().Version, confirmed.Version);
        await fixture.PumpUntilAsync(
            () => screens.State<ClientTradeState>().Waiting,
            "the confirmed waiting state never appeared"
        );
        Assert.True(screens.Bindings.Flags["trade.waiting"]());
        Assert.Contains("Waiting", screens.Bindings.Values["trade.status"](), StringComparison.OrdinalIgnoreCase);

        Assert.True(screens.State<ClientTradeState>().Cancel());
        var cancelFrame = await fixture.SingleSentAsync<CancelTrade>();
        var decodedCancel = cancelFrame.Payload;
        Assert.Equal(SocialScreenFixture.OtherAlias, ModuleFrames.ReadCommand<CancelTrade>(decodedCancel).Target.Index);
        await fixture.PumpUntilAsync(
            () =>
                screens.State<ClientTradeState>().Partner.IsEmpty
                && !screens.State<ClientTradeState>().Waiting
                && screens.State<ClientTradeState>().Offers.Count == 0,
            "the cancel never cleared the trade"
        );
        Assert.Contains("cancelled", screens.Bindings.Values["trade.status"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Trade_offer_refusal_rolls_the_unconfirmed_offer_back()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        Assert.True(screens.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        await fixture.PumpUntilAsync(() => !screens.State<ClientTradeState>().Waiting, "the invite never completed");
        Assert.True(screens.State<ClientTradeState>().Offer(0));
        await fixture.PumpUntilAsync(
            () => screens.State<ClientTradeState>().Offers.Count == 1,
            "the offer never appeared"
        );

        fixture.EnqueueRejection(Contracts.Commands.CommandRejectionReason.InvalidState);
        await fixture.PumpUntilAsync(
            () =>
                screens.State<ClientTradeState>().Offers.Count == 0
                && screens.Bindings.Values["trade.status"]().Contains("cannot do that now", StringComparison.Ordinal),
            "the refused offer never rolled back"
        );
        Assert.False(screens.Bindings.Flags["trade.waiting"]());
    }

    [Fact]
    public async Task Trade_commit_closes_the_window_and_clears_offers()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        screens.Bindings.Actions["rpg.toggle_trade"]();
        Assert.True(screens.State<ClientTradeState>().IsOpen);
        Assert.True(screens.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        await fixture.PumpUntilAsync(() => !screens.State<ClientTradeState>().Waiting, "the invite never completed");
        Assert.True(screens.State<ClientTradeState>().Offer(0));
        await fixture.PumpUntilAsync(
            () => screens.State<ClientTradeState>().Offers.Count == 1,
            "the offer never appeared"
        );

        fixture.Runtime.Publish(TradeRaised.Create(120, SocialScreenFixture.Local, SocialScreenFixture.Other));
        screens.Update();

        Assert.False(screens.State<ClientTradeState>().IsOpen);
        Assert.True(screens.State<ClientTradeState>().Partner.IsEmpty);
        Assert.Empty(screens.State<ClientTradeState>().Offers);
        Assert.False(screens.Bindings.Flags["trade.waiting"]());
        Assert.Contains(
            "Trade complete with Friend",
            screens.Bindings.Values["trade.status"](),
            StringComparison.Ordinal
        );
        Assert.Contains("Trade complete with Friend", screens.Bindings.Values["chat.log"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trade_commit_leaves_the_window_closed_and_a_late_confirmed_update_cannot_reopen_it()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var live = fixture.Screens;
        var potion = new ContentId<ItemDefinition>(ClientContentFixture.Potion.Value);

        fixture.Runtime.Publish(
            TradeUpdatedRaised.Create(
                1,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Invited,
                0,
                false,
                false,
                [],
                []
            )
        );
        fixture.Runtime.Publish(
            TradeUpdatedRaised.Create(
                2,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Confirmed,
                1,
                true,
                true,
                [new ClientTradeOffer(0, potion, 5)],
                [new ClientTradeOffer(1, potion, 2)]
            )
        );
        live.Update();
        Assert.True(live.State<ClientTradeState>().Waiting);

        // The server frames the commit after the confirmed update.
        fixture.Runtime.Publish(TradeRaised.Create(3, SocialScreenFixture.Local, SocialScreenFixture.Other));
        live.Update();

        Assert.False(live.State<ClientTradeState>().IsOpen);
        Assert.True(live.State<ClientTradeState>().Partner.IsEmpty);
        Assert.Empty(live.State<ClientTradeState>().Offers);
        Assert.Empty(live.State<ClientTradeState>().PartnerOffers);
        Assert.False(live.State<ClientTradeState>().Waiting);
        Assert.False(live.Bindings.Flags["trade.waiting"]());
        Assert.Contains("Trade complete", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        // A late Confirmed update that arrives after the commit must not restore stale offers or wait state.
        fixture.Runtime.Publish(
            TradeUpdatedRaised.Create(
                4,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Confirmed,
                1,
                true,
                true,
                [new ClientTradeOffer(0, potion, 5)],
                [new ClientTradeOffer(1, potion, 2)]
            )
        );
        live.Update();

        Assert.False(live.State<ClientTradeState>().IsOpen);
        Assert.True(live.State<ClientTradeState>().Partner.IsEmpty);
        Assert.Empty(live.State<ClientTradeState>().Offers);
        Assert.Empty(live.State<ClientTradeState>().PartnerOffers);
        Assert.False(live.State<ClientTradeState>().Waiting);
        Assert.False(live.Bindings.Flags["trade.waiting"]());

        // The next invite is not blocked by the old confirmed flag.
        Assert.True(live.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        await fixture.SingleSentAsync<InviteToTrade>();
    }

    [Fact]
    public async Task Trade_invite_waits_and_displays_status()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Connection.CommandGate = gate;

        Assert.True(screens.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        Assert.True(screens.State<ClientTradeState>().Waiting);
        Assert.True(screens.Bindings.Flags["trade.waiting"]());
        Assert.Contains(
            "Inviting Friend",
            screens.Bindings.Values["trade.status"](),
            StringComparison.OrdinalIgnoreCase
        );
        gate.SetResult();
        await fixture.PumpUntilAsync(
            () => !screens.State<ClientTradeState>().Waiting,
            "the held invite never completed"
        );
        Assert.Contains("Invite sent to Friend", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invite_during_an_open_trade_is_refused_and_keeps_the_trade()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        fixture.Runtime.Publish(
            TradeUpdatedRaised.Create(
                1,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Invited,
                0,
                false,
                false,
                [],
                []
            )
        );
        screens.Update();

        Assert.False(screens.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        Assert.Equal(SocialScreenFixture.Other, screens.State<ClientTradeState>().Partner);
        Assert.False(screens.State<ClientTradeState>().Waiting);
        Assert.Contains("current trade first", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_completed_request_changes_the_screen_only_in_Update()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Connection.CommandGate = gate;

        Assert.True(screens.State<ClientTradeState>().Invite(SocialScreenFixture.Other));
        Assert.True(screens.State<PartyState>().Invite(SocialScreenFixture.Other));
        gate.SetResult();

        // Let both sends finish without a frame. The delay only gives a wrong, off-thread completion time to run.
        while (
            fixture.Connection.Sends.Count(frame =>
                ModuleFrames.IsCommand<InviteToTrade>(frame.Payload)
                || ModuleFrames.IsCommand<InviteToParty>(frame.Payload)
            ) < 2
        )
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.True(screens.State<ClientTradeState>().Waiting);
        Assert.True(screens.State<PartyState>().Waiting);
        Assert.Contains("Inviting Friend", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        await fixture.PumpUntilAsync(
            () => !screens.State<ClientTradeState>().Waiting && !screens.State<PartyState>().Waiting,
            "the queued completions were never applied"
        );
        Assert.Contains("Invite sent to Friend", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Party_invite_and_roster_events_select_the_inviter_and_show_live_names_and_health()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var live = fixture.Screens;

        fixture.Runtime.Publish(
            PartyRaised.Create(1, SocialScreenFixture.Local, PartyChangeKind.Invited, SocialScreenFixture.Other)
        );
        live.Update();

        Assert.False(live.State<PartyState>().Waiting);
        Assert.Equal(SocialScreenFixture.Other, live.State<PartyState>().Selected);
        Assert.Contains("Friend invited you", live.Bindings.Values["party.status"](), StringComparison.Ordinal);

        fixture.Runtime.Publish(
            PartyRosterRaised.Create(
                2,
                SocialScreenFixture.Other,
                [
                    new ClientPartyMember(SocialScreenFixture.Other, "Friend", 80, 100),
                    new ClientPartyMember(SocialScreenFixture.Local, "Hero", 65, 100),
                ]
            )
        );
        live.Update();

        Assert.True(live.State<PartyState>().InParty);
        Assert.Equal(SocialScreenFixture.Other, live.State<PartyState>().Leader);
        Assert.Equal([SocialScreenFixture.Other, SocialScreenFixture.Local], live.State<PartyState>().Members);
        var rows = live.Bindings.Lists[PartyWindow.PartyMembersList]();
        Assert.Contains(rows, row =>
            row.Text.Contains("leader: Friend", StringComparison.Ordinal)
            && row.Text.Contains("HP 80/100", StringComparison.Ordinal)
        );
        Assert.Contains(rows, row =>
            row.Text.Contains("member: Hero (you)", StringComparison.Ordinal)
            && row.Text.Contains("HP 65/100", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Party_decline_event_clears_the_invitation_and_tells_the_inviter()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var live = fixture.Screens;

        fixture.Runtime.Publish(
            PartyRaised.Create(1, SocialScreenFixture.Local, PartyChangeKind.Invited, SocialScreenFixture.Other)
        );
        live.Update();
        Assert.Equal(SocialScreenFixture.Other, live.State<PartyState>().Selected);

        fixture.Runtime.Publish(
            PartyRaised.Create(2, SocialScreenFixture.Local, PartyChangeKind.Declined, SocialScreenFixture.Other)
        );
        live.Update();
        Assert.Contains("Invitation declined", live.Bindings.Values["party.status"](), StringComparison.Ordinal);

        fixture.Runtime.Publish(
            PartyRaised.Create(3, SocialScreenFixture.Other, PartyChangeKind.Declined, SocialScreenFixture.Local)
        );
        live.Update();
        Assert.Contains(
            "declined your party invitation",
            live.Bindings.Values["party.status"](),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Trade_updated_events_show_partner_offers_confirmation_and_close()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var live = fixture.Screens;
        var potion = new ContentId<ItemDefinition>(ClientContentFixture.Potion.Value);
        var runtime = fixture.Runtime;

        runtime.Publish(
            TradeUpdatedRaised.Create(
                1,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Invited,
                0,
                false,
                false,
                [],
                []
            )
        );
        live.Update();
        Assert.True(live.State<ClientTradeState>().IsOpen);
        Assert.Equal(SocialScreenFixture.Other, live.State<ClientTradeState>().Partner);
        Assert.Contains("Friend wants to trade", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        runtime.Publish(
            TradeUpdatedRaised.Create(
                2,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.OfferChanged,
                1,
                false,
                false,
                [new ClientTradeOffer(0, potion, 5)],
                [new ClientTradeOffer(1, potion, 2)]
            )
        );
        live.Update();
        Assert.Single(live.State<ClientTradeState>().Offers);
        Assert.Single(live.State<ClientTradeState>().PartnerOffers);
        Assert.Equal(1, live.State<ClientTradeState>().Version);
        Assert.Contains(
            "Slot 1: Potion x5",
            live.Bindings.Lists[TradeWindow.TradeYourOffersList]()[0].Text,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Slot 2: Potion x2",
            live.Bindings.Lists[TradeWindow.TradeTheirOffersList]()[0].Text,
            StringComparison.Ordinal
        );

        runtime.Publish(
            TradeUpdatedRaised.Create(
                3,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Confirmed,
                1,
                false,
                true,
                [new ClientTradeOffer(0, potion, 5)],
                [new ClientTradeOffer(1, potion, 2)]
            )
        );
        live.Update();
        Assert.Contains("Friend confirmed", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        runtime.Publish(
            TradeUpdatedRaised.Create(
                4,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Confirmed,
                1,
                true,
                true,
                [new ClientTradeOffer(0, potion, 5)],
                [new ClientTradeOffer(1, potion, 2)]
            )
        );
        live.Update();
        Assert.Contains("Both confirmed", live.Bindings.Values["trade.status"](), StringComparison.Ordinal);

        runtime.Publish(
            TradeUpdatedRaised.Create(
                5,
                SocialScreenFixture.Local,
                SocialScreenFixture.Other,
                TradeChangeKind.Cancelled,
                1,
                false,
                false,
                [],
                []
            )
        );
        live.Update();
        Assert.False(live.State<ClientTradeState>().IsOpen);
        Assert.True(live.State<ClientTradeState>().Partner.IsEmpty);
        Assert.Empty(live.State<ClientTradeState>().Offers);
        Assert.Empty(live.State<ClientTradeState>().PartnerOffers);
        Assert.Contains("cancelled", live.Bindings.Values["trade.status"](), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Wire_social_events_decode_through_the_live_session()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        fixture.Connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(
                new PartyChangedEvent(
                    SocialScreenFixture.Local,
                    PartyChangeKind.Invited,
                    SocialScreenFixture.Other,
                    new Tick(10)
                )
            )
        );
        await fixture.PumpUntilAsync(
            () => screens.State<PartyState>().Selected == SocialScreenFixture.Other,
            "the party invite event never decoded"
        );
        Assert.Contains("Friend invited you", screens.Bindings.Values["party.status"](), StringComparison.Ordinal);

        fixture.Connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(
                new PartyRosterNotice(
                    7,
                    SocialScreenFixture.Other,
                    [
                        new PartyMemberLine(SocialScreenFixture.Other, "Friend", 80, 100),
                        new PartyMemberLine(SocialScreenFixture.Local, "Hero", 65, 100),
                    ],
                    new Tick(11)
                )
            )
        );
        await fixture.PumpUntilAsync(
            () => screens.State<PartyState>().InParty && screens.State<PartyState>().Members.Count == 2,
            "the party roster event never decoded"
        );
        Assert.Equal(SocialScreenFixture.Other, screens.State<PartyState>().Leader);

        fixture.Connection.Enqueue(
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            ModuleFrames.Event(
                new TradeUpdatedEvent(
                    9,
                    SocialScreenFixture.Local,
                    SocialScreenFixture.Other,
                    TradeChangeKind.Invited,
                    0,
                    false,
                    false,
                    default,
                    default,
                    0,
                    0,
                    new Tick(12)
                )
            )
        );
        await fixture.PumpUntilAsync(
            () =>
                screens.State<ClientTradeState>().IsOpen
                && screens.State<ClientTradeState>().Partner == SocialScreenFixture.Other,
            "the trade update event never decoded"
        );
        Assert.Contains("wants to trade", screens.Bindings.Values["trade.status"](), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Four_nearby_trade_rows_all_select_by_click_and_keyboard()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;

        EntityKey[] others =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111111")),
            new(Guid.Parse("22222222-2222-4222-8222-222222222222")),
            new(Guid.Parse("33333333-3333-4333-8333-333333333333")),
            new(Guid.Parse("44444444-4444-4444-8444-444444444444")),
        ];
        string[] names = ["Alice", "Bruna", "Carla", "Dario"];
        var spawns = new List<EntitySpawnSnapshot>
        {
            SnapshotFactory.Spawn(
                1,
                SocialScreenFixture.Local,
                EntityKind.Player,
                SnapshotFactory.Set(
                    (ComponentId.Position, SnapshotFactory.Position(4, 6, 4608, 6656, Direction.Down)),
                    (ComponentId.Movement, SnapshotFactory.Movement()),
                    (
                        RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                        SnapshotFactory.Vitals(100, 50, 100, 50)
                    ),
                    (
                        RpgShared.Model.Components.NumberOf<Appearance>(),
                        SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                    ),
                    (
                        RpgShared.Model.Components.NumberOf<PlayerProfile>(),
                        SnapshotFactory.Profile(Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), "Hero")
                    )
                )
            ),
        };
        for (var i = 0; i < others.Length; i++)
        {
            spawns.Add(
                SnapshotFactory.Spawn(
                    (uint)(10 + i),
                    others[i],
                    EntityKind.Player,
                    SnapshotFactory.Set(
                        (
                            ComponentId.Position,
                            SnapshotFactory.Position(5 + i, 6, ((5 + i) * 1024) + 512, 6656, Direction.Down)
                        ),
                        (ComponentId.Movement, SnapshotFactory.Movement()),
                        (
                            RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                            SnapshotFactory.Vitals(100, 50, 100, 50)
                        ),
                        (
                            RpgShared.Model.Components.NumberOf<Appearance>(),
                            SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                        ),
                        (
                            RpgShared.Model.Components.NumberOf<PlayerProfile>(),
                            SnapshotFactory.Profile(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"), names[i])
                        )
                    )
                )
            );
        }

        Assert.True(
            fixture
                .Runtime.Synchronizer.Apply(
                    SnapshotFactory.Decode(
                        SnapshotFactory.Encode(2, keyframe: true, spawns: [.. spawns], map: ClientContentFixture.Map)
                    )
                )
                .Applied
        );
        screens.State<ClientTradeState>().IsOpen = true;
        screens.Update();

        var rows = screens.Bindings.Lists[TradeWindow.TradeNearbyList]();
        Assert.Equal(4, rows.Count);

        for (var i = 0; i < others.Length; i++)
        {
            var versionBefore = screens.Bindings.Version;
            rows[i].Activate();
            Assert.Equal(others[i], screens.State<ClientTradeState>().Selected);
            Assert.True(screens.Bindings.Version > versionBefore, $"Selecting row {i} must refresh bindings.");
            var refreshed = screens.Bindings.Lists[TradeWindow.TradeNearbyList]();
            Assert.StartsWith("> " + names[i], refreshed[i].Text, StringComparison.Ordinal);
        }

        // Keyboard navigation moves cleanly across all four rows and wraps around.
        Assert.True(screens.State<ClientTradeState>().MoveSelection(1));
        Assert.Equal(others[0], screens.State<ClientTradeState>().Selected);
        Assert.True(screens.State<ClientTradeState>().MoveSelection(1));
        Assert.Equal(others[1], screens.State<ClientTradeState>().Selected);
        Assert.True(screens.State<ClientTradeState>().MoveSelection(-1));
        Assert.Equal(others[0], screens.State<ClientTradeState>().Selected);
        Assert.True(screens.State<ClientTradeState>().MoveSelection(-1));
        Assert.Equal(others[3], screens.State<ClientTradeState>().Selected);
    }
}
