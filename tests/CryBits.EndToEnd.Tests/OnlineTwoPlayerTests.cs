using System.Diagnostics;
using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Dialogues;
using CryBits.Client.Events;
using CryBits.Client.Hotbar;
using CryBits.Client.Inventory;
using CryBits.Client.Login;
using CryBits.Client.Menus;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Shops;
using CryBits.Client.Startup;
using CryBits.Client.Tests;
using CryBits.Client.Trade;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Udp;
using CryBits.Networking.Versioning;
using CryBits.Server.Admin;
using CryBits.Server.Options;
using CryBits.Server.Setup;
using CryBits.Server.Zones;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CryBits.EndToEnd.Tests;

/// <summary>Two real clients join a real server over UDP on this computer.</summary>
public sealed partial class OnlineTwoPlayerTests
{
    [Fact]
    public async Task Two_new_players_register_create_characters_join_and_see_each_other()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var first = server.Client();
        await using var second = server.Client();

        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);

        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);
    }

    [Fact]
    public async Task A_player_walks_through_a_warp_and_back_and_the_other_sees_them_leave_and_arrive()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var first = server.Client();
        await using var second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);
        var village = first.Runtime.Synchronizer.World.CurrentMap;
        var villageZone = first.Replication.Zone;

        await EnterWildsAsync(first, village, ct);
        Assert.NotEqual(villageZone, first.Replication.Zone);
        await WaitUntilAsync(() => !Sees(second, first), () => first.Pump() + second.Pump(), ct);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var door = new TilePosition(0, 14).ToWorldCenter();
        while (first.Runtime.Synchronizer.World.CurrentMap != village)
        {
            await StepAsync(first, door with { X = door.X - 1024 }, deadline.Token);
            await Task.Delay(33, deadline.Token);
            first.Pump();
        }

        Assert.Equal(villageZone, first.Replication.Zone);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);
    }

    [Fact]
    public async Task Moves_in_flight_across_a_zone_change_are_dropped_without_a_refusal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var player = server.Client();
        await JoinAsync(player, "held_key", "Alice", ct);
        await WaitUntilAsync(() => !player.LocalPlayer.Key.IsEmpty && Sees(player, player), player.Pump, ct);
        var village = player.Runtime.Synchronizer.World.CurrentMap;
        var events = player.Runtime.Events.Subscribe();

        // Hold the direction through the door and only read the server now and then, as a slow link does:
        // several moves that name the village arrive after the character has left it.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var door = new TilePosition(39, 14).ToWorldCenter();
        for (var step = 1; player.Runtime.Synchronizer.World.CurrentMap == village; step++)
        {
            var from = Self(player).Position.World;
            var lined = Math.Abs(from.Y - door.Y) < 200;
            await StepAsync(
                player,
                lined ? door with { X = door.X + 1024 } : door with { X = Math.Min(from.X, 37 * 1024) },
                deadline.Token
            );
            await Task.Delay(33, deadline.Token);
            if (!lined || step % 15 == 0)
            {
                player.Pump();
            }
        }

        for (var frame = 0; frame < 15; frame++)
        {
            await Task.Delay(33, deadline.Token);
            player.Pump();
        }

        while (events.TryRead(out var raised))
        {
            Assert.IsNotType<CommandRejectedRaised>(raised);
        }
    }

    [Fact]
    public async Task Two_players_walk_into_the_wilds_kill_a_spider_and_pick_up_its_drop()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var first = server.Client();
        await using var second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);

        var village = first.Runtime.Synchronizer.World.CurrentMap;

        // Over the warp at the east edge of the village.
        await Task.WhenAll(EnterWildsAsync(first, village, ct), EnterWildsAsync(second, village, ct));
        Assert.Equal(first.Runtime.Synchronizer.World.CurrentMap, second.Runtime.Synchronizer.World.CurrentMap);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);

        // Fight spiders until one of them leaves something behind.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        ReplicaEntity? drop = null;
        var ticks = 0;
        while (drop is null)
        {
            deadline.Token.ThrowIfCancellationRequested();
            foreach (var client in new[] { first, second })
            {
                if (Nearest(client, EntityKind.Npc) is not { } spider)
                {
                    continue;
                }

                if (Distance(Self(client), spider) > 1200)
                {
                    await StepAsync(client, spider.Position.World, ct);
                }
                else if (ticks % 6 == 0)
                {
                    await new CombatSender(client.Commands).AttackAsync(spider.Key, ct);
                }
            }

            await TickAsync(first, second, ct);
            ticks++;
            drop = Nearest(first, EntityKind.GroundItem);
        }

        var item = drop.GroundItem!.Value.Item;
        var beforeFirst = Count(first, item);
        var beforeSecond = Count(second, item);
        var heard = first.Runtime.Events.Subscribe();
        var events = new List<ClientEvent>();
        while (Count(first, item) == beforeFirst && Count(second, item) == beforeSecond)
        {
            deadline.Token.ThrowIfCancellationRequested();
            foreach (var client in new[] { first, second })
            {
                if (client.Runtime.Synchronizer.World.TryGet(drop.Key, out var lying))
                {
                    if (Distance(Self(client), lying) > 700)
                    {
                        await StepAsync(client, lying.Position.World, ct);
                    }
                    else if (ticks % 6 == 0)
                    {
                        await new InventorySender(client.Commands).PickUpAsync(drop.Key, ct);
                    }
                }
            }

            await TickAsync(first, second, ct);
            ticks++;
        }

        // The whole stack is gone, and whoever watched still hears that it was picked up.
        await WaitUntilAsync(
            () =>
            {
                heard.Drain(events);
                return events.Any(static raised => raised is PickUpRaised);
            },
            () => first.Pump() + second.Pump(),
            ct
        );
    }

    [Fact]
    public async Task A_player_who_dies_in_the_wilds_respawns_in_the_village_and_is_seen_there_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var first = server.Client();
        await using var second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);

        var village = first.Runtime.Synchronizer.World.CurrentMap;

        await EnterWildsAsync(first, village, ct);
        Assert.NotEqual(village, first.Runtime.Synchronizer.World.CurrentMap);
        await WaitUntilAsync(() => !Sees(second, first), () => first.Pump() + second.Pump(), ct);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(180));

        var marks = first.Runtime.Events.Subscribe();
        var fell = false;

        // Walk into the nearest wilds spider and stand still until it kills the player.
        while (first.Runtime.Synchronizer.World.CurrentMap != village)
        {
            deadline.Token.ThrowIfCancellationRequested();
            if (first.Runtime.Synchronizer.World.TryGet(first.LocalPlayer.Key, out var self) && self is not null)
            {
                var spider = Nearest(first, EntityKind.Npc);
                if (spider is not null && Distance(self, spider) > 500)
                {
                    await StepAsync(first, spider.Position.World, deadline.Token);
                }
            }

            await Task.Delay(33, deadline.Token);
            first.Pump();
            while (marks.TryRead(out var raised))
            {
                fell |=
                    raised is MapMarksRaised marked
                    && marked.Map != village
                    && marked.Marks.Any(static mark => mark.Kind == MapMarkKind.Death);
            }
        }

        await WaitUntilAsync(
            () =>
            {
                if (!first.Runtime.Synchronizer.World.TryGet(first.LocalPlayer.Key, out var self) || self is null)
                {
                    return false;
                }

                return self.Vitals.Hp > 0 && Nearest(first, EntityKind.Npc) is not null;
            },
            () =>
            {
                first.Pump();
                second.Pump();
                return 0;
            },
            deadline.Token
        );

        Assert.Equal(village, first.Runtime.Synchronizer.World.CurrentMap);
        var respawned = Self(first);
        Assert.Equal(new TilePosition(19, 16), respawned.Position.Tile);
        Assert.True(respawned.Vitals.Hp > 0);
        await WaitUntilAsync(
            () => Sees(second, first) && Sees(first, second),
            () => first.Pump() + second.Pump(),
            deadline.Token
        );

        // The server marked where they fell, on the map they fell on.
        Assert.True(fell);
    }

    [Fact]
    public async Task Two_players_trade_gold_for_potions_through_their_trade_windows()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var first = server.Client();
        await using var second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        var alice = Screens(first);
        var bruno = Screens(second);
        int Frame()
        {
            var applied = first.Pump() + second.Pump();
            alice.Update();
            bruno.Update();
            return applied;
        }

        var potion = new ContentId<ItemDefinition>(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"));
        var gold = new ContentId<ItemDefinition>(Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3"));
        await WaitUntilAsync(
            () => Sees(first, second) && Sees(second, first) && Count(first, gold) == 50 && Count(second, potion) == 3,
            Frame,
            ct
        );

        Assert.True(alice.State<ClientTradeState>().Invite(second.LocalPlayer.Key));
        await WaitUntilAsync(
            () => bruno.State<ClientTradeState>().IsAsked && !alice.State<ClientTradeState>().Waiting,
            Frame,
            ct
        );
        Assert.True(bruno.State<ClientTradeState>().Accept());
        await WaitUntilAsync(
            () => alice.State<ClientTradeState>().IsOpen && bruno.State<ClientTradeState>().IsOpen,
            Frame,
            ct
        );
        Assert.True(alice.State<ClientTradeState>().Offer(SlotOf(first, gold), 20));
        await WaitUntilAsync(
            () => bruno.State<ClientTradeState>().PartnerOffers.Count == 1 && !alice.State<ClientTradeState>().Waiting,
            Frame,
            ct
        );
        Assert.True(bruno.State<ClientTradeState>().Offer(SlotOf(second, potion), 2));
        await WaitUntilAsync(
            () => alice.State<ClientTradeState>().PartnerOffers.Count == 1 && !bruno.State<ClientTradeState>().Waiting,
            Frame,
            ct
        );

        Assert.True(alice.State<ClientTradeState>().Confirm());
        await WaitUntilAsync(() => bruno.State<ClientTradeState>().PartnerConfirmed, Frame, ct);
        Assert.True(bruno.State<ClientTradeState>().Confirm());

        await WaitUntilAsync(
            () =>
                Count(first, gold) == 30
                && Count(first, potion) == 5
                && Count(second, gold) == 70
                && Count(second, potion) == 1,
            Frame,
            ct
        );
        await WaitUntilAsync(
            () => alice.State<ClientTradeState>().Partner.IsEmpty && bruno.State<ClientTradeState>().Partner.IsEmpty,
            Frame,
            ct
        );
        Assert.False(alice.State<ClientTradeState>().IsOpen);
        Assert.False(bruno.State<ClientTradeState>().IsOpen);
    }

    [Fact]
    public async Task A_player_the_server_drops_is_sent_back_to_the_login_screen()
    {
        var ct = TestContext.Current.CancellationToken;
        var server = await Server.StartAsync(ct);
        await using var client = server.Client();
        await using (var setup = server.Client())
        {
            await JoinAsync(setup, "dropped", "Alice", ct);
            AssertOk(await setup.DisconnectAsync(ct));
        }

        var screens = Screens(client);
        screens.Get<MenusWindow>().LogIn("dropped", "password-1");
        await PumpUntilAsync(screens, () => screens.Screen == ClientScreen.Characters, ct);
        screens.Get<MenusWindow>().Play("Alice");
        await PumpUntilAsync(screens, () => screens.Screen == ClientScreen.Hud, ct);

        await server.DisposeAsync();

        await WaitUntilAsync(
            () => screens.Screen == ClientScreen.Login,
            () =>
            {
                var applied = client.Pump();
                screens.Update();
                return applied;
            },
            ct
        );
        Assert.Contains("disconnected", screens.Get<MenusWindow>().Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_character_enters_the_world_at_once_and_a_refused_one_stays_on_the_screen()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using (var setup = server.Client())
        {
            await JoinAsync(setup, "first_owner", "Alice", ct);
            AssertOk(await setup.DisconnectAsync(ct));
        }

        await using var client = server.Client();
        AssertOk(await client.Accounts.RegisterAsync("creator", "password-1", ct));
        var screens = Screens(client);
        screens.Get<MenusWindow>().LogIn("creator", "password-1");
        await PumpUntilAsync(screens, () => screens.Screen == ClientScreen.CreateCharacter, ct);

        var cleared = 0;
        screens.Get<MenusWindow>().ClearNewCharacterName = () => cleared++;
        screens.Get<MenusWindow>().NewCharacterName = () => "Alice";
        screens.Bindings.Actions["client.create_character"]();
        var refusedFrom = screens.Get<MenusWindow>().Status;
        await PumpUntilAsync(screens, () => screens.Get<MenusWindow>().Status != refusedFrom, ct);
        Assert.Equal(ClientScreen.CreateCharacter, screens.Screen);
        Assert.Equal(0, cleared);

        screens.Get<MenusWindow>().NewCharacterName = () => "Carla";
        screens.Bindings.Actions["client.create_character"]();
        await PumpUntilAsync(screens, () => screens.Screen == ClientScreen.Hud, ct);
        Assert.Equal(1, cleared);
    }

    [Fact]
    public async Task Registering_signs_in_and_opens_character_creation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var client = server.Client();
        var screens = Screens(client);
        var menus = screens.Get<MenusWindow>();
        menus.Credentials = () => ("newcomer", "password-1");
        menus.ConfirmPassword = () => "password-1";

        screens.Bindings.Actions["client.register"]();
        await PumpUntilAsync(screens, () => screens.Screen == ClientScreen.CreateCharacter, ct);

        menus.NewCharacterName = () => "Nora";
        screens.Bindings.Actions["client.create_character"]();
        await PumpUntilAsync(screens, () => screens.Screen == ClientScreen.Hud, ct);
    }

    [Fact]
    public async Task A_one_time_gift_stays_taken_after_a_relog_and_a_restart()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("crybits-gift-");
        var potion = new ContentId<ItemDefinition>(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"));
        try
        {
            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using (var client = server.Client())
                {
                    await JoinAsync(client, "gift_player", "Alice", ct);
                    var events = client.Runtime.Events.Subscribe();
                    var (keeper, dialogue) = await TalkToShopkeeperAsync(client, events, ct);
                    Assert.Equal(0b101111, dialogue.Choices);
                    var before = Count(client, potion);
                    await new DialogueSender(client.Commands).ChooseDialogueAsync(dialogue.Node, 2, ct);
                    await WaitUntilAsync(() => Count(client, potion) == before + 2, client.Pump, ct);
                    AssertOk(await client.DisconnectAsync(ct));
                }

                await using var again = server.Client();
                await LogInAndSelectAsync(again, "gift_player", ct);
                var reread = again.Runtime.Events.Subscribe();
                Assert.Equal(0b101011, (await TalkToShopkeeperAsync(again, reread, ct)).Dialogue.Choices);
                AssertOk(await again.DisconnectAsync(ct));
            }

            await using var restarted = await Server.StartAsync(folder, ct);
            await using var last = restarted.Client();
            await LogInAndSelectAsync(last, "gift_player", ct);
            var after = last.Runtime.Events.Subscribe();
            Assert.Equal(0b101011, (await TalkToShopkeeperAsync(last, after, ct)).Dialogue.Choices);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_chest_pays_each_player_once_and_a_shared_gate_stays_open_over_a_relog_and_a_restart()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("crybits-chest-");
        var gold = new ContentId<ItemDefinition>(Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3"));

        // The village places the chest first and the garden lever fourth.
        const int Chest = 0;
        const int Lever = 3;
        const int Gate = 4;
        try
        {
            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using (var client = server.Client())
                await using (var other = server.Client())
                {
                    await JoinAsync(client, "chest_player", "Alice", ct);
                    await JoinAsync(other, "other_player", "Bruno", ct);
                    await WalkToAsync(client, new TilePosition(17, 13), ct);
                    await FaceAsync(client, new TilePosition(16, 13).ToWorldCenter(), ct);
                    await UseAsync(client, Chest, ct);
                    await WaitUntilAsync(() => Count(client, gold) == 75, client.Pump, ct);
                    await AnswerAsync(client, ct);
                    await WaitUntilAsync(
                        () => PageOf(client, Chest) == 1 && PageOf(other, Chest) == 0,
                        () => client.Pump() + other.Pump(),
                        ct
                    );

                    await WalkToAsync(client, new TilePosition(15, 21), ct);
                    await FaceAsync(client, new TilePosition(15, 22).ToWorldCenter(), ct);
                    await new DialogueSender(client.Commands).UseEventAsync(Lever, ct);
                    await WaitUntilAsync(() => PageOf(client, Gate) == 1, client.Pump, ct);
                    await WaitUntilAsync(() => PageOf(other, Gate) == 1, other.Pump, ct);
                    AssertOk(await client.DisconnectAsync(ct));
                    AssertOk(await other.DisconnectAsync(ct));
                }

                await using var again = server.Client();
                await LogInAndSelectAsync(again, "chest_player", ct);
                await WaitUntilAsync(() => PageOf(again, Chest) == 1 && PageOf(again, Gate) == 1, again.Pump, ct);
                AssertOk(await again.DisconnectAsync(ct));
            }

            await using var restarted = await Server.StartAsync(folder, ct);
            await using var last = restarted.Client();
            await LogInAndSelectAsync(last, "chest_player", ct);
            await WaitUntilAsync(() => PageOf(last, Chest) == 1 && PageOf(last, Gate) == 1, last.Pump, ct);
            Assert.Equal(75, Count(last, gold));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static int PageOf(ServerConnection client, int placement)
    {
        if (client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out var self))
        {
            foreach (var seen in self.Events.Seen)
            {
                if (seen.Placement == placement)
                {
                    return seen.Page;
                }
            }
        }

        return -1;
    }

    private static async Task WalkToAsync(ServerConnection client, TilePosition tile, CancellationToken ct)
    {
        await WaitUntilAsync(
            () => client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out _),
            client.Pump,
            ct
        );
        var goal = tile.ToWorldCenter();
        await ApproachAsync(client, goal, at => Math.Abs(at.X - goal.X) + Math.Abs(at.Y - goal.Y) <= 400, ct);
    }

    /// <summary>Walks until the character stands where <paramref name="arrived"/> says.</summary>
    /// <remarks>
    /// The replica lags behind the server, more on a busy machine, and a held heading carries the character
    /// past a small target. So it runs only while far, then takes single steps and lets each one land.
    /// </remarks>
    private static async Task ApproachAsync(
        ServerConnection client,
        WorldPosition goal,
        Func<WorldPosition, bool> arrived,
        CancellationToken ct
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        while (true)
        {
            var from = Self(client).Position.World;
            if (from.DistanceSquared(goal) > 3072L * 3072L)
            {
                await StepAsync(client, goal, deadline.Token);
            }
            else if (Self(client).Movement is { Moving: true })
            {
                await new MovementSender(client.Commands).SendMoveAsync(Heading.None, run: false, deadline.Token);
            }
            else if (arrived(from))
            {
                return;
            }
            else
            {
                await TapAsync(client, Heading.FromVector(goal.X - from.X, goal.Y - from.Y), deadline.Token);
            }

            await Task.Delay(50, deadline.Token);
            client.Pump();
        }
    }

    /// <summary>One step, then stand.</summary>
    private static async Task TapAsync(ServerConnection client, Heading heading, CancellationToken ct)
    {
        await new MovementSender(client.Commands).SendMoveAsync(heading, run: false, ct);
        await new MovementSender(client.Commands).SendMoveAsync(Heading.None, run: false, ct);
    }

    private static async Task UseAsync(ServerConnection client, int placement, CancellationToken ct)
    {
        await new DialogueSender(client.Commands).UseEventAsync(placement, ct);
        await WaitUntilAsync(() => Self(client).Events.Asks, client.Pump, ct);
    }

    private static async Task AnswerAsync(ServerConnection client, CancellationToken ct)
    {
        await new DialogueSender(client.Commands).AnswerEventAsync(Self(client).Events.PromptStep, -1, ct);
        await WaitUntilAsync(() => !Self(client).Events.Asks, client.Pump, ct);
    }

    private static async Task LogInAndSelectAsync(ServerConnection client, string account, CancellationToken ct)
    {
        AssertOk(await client.Accounts.LoginAsync(account, "password-1", ct));
        var character = Assert.Single((await client.Characters.ListCharactersAsync(ct)).Characters);
        AssertOk(await client.Characters.SelectCharacterAsync(character.Id, ct));
    }

    private static async Task<(ReplicaEntity Keeper, DialogueShownRaised Dialogue)> TalkToShopkeeperAsync(
        ServerConnection client,
        ClientEventReader events,
        CancellationToken ct
    )
    {
        await WaitUntilAsync(
            () =>
                client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out _)
                && Nearest(client, EntityKind.Npc) is not null,
            client.Pump,
            ct
        );
        var keeper = Nearest(client, EntityKind.Npc)!;
        await ApproachAsync(
            client,
            keeper.Position.World,
            at => at.DistanceSquared(keeper.Position.World) <= 1500L * 1500L,
            ct
        );
        await FaceAsync(client, keeper.Position.World, ct);
        await new InteractionSender(client.Commands).InteractAsync(keeper.Key, ct);
        return (keeper, await NextDialogueAsync(client, keeper, events, ct));
    }

    private static async Task<DialogueShownRaised> NextDialogueAsync(
        ServerConnection client,
        ReplicaEntity keeper,
        ClientEventReader events,
        CancellationToken ct
    )
    {
        DialogueShownRaised found = null!;
        await WaitUntilAsync(
            () =>
            {
                while (events.TryRead(out var raised))
                {
                    if (raised is DialogueShownRaised dialogue)
                    {
                        found = dialogue;
                        return true;
                    }

                    if (raised is CommandRejectedRaised rejected && rejected.Subject == client.LocalPlayer.Key)
                    {
                        var self = Self(client);
                        throw new InvalidOperationException(
                            $"Interact rejected: {rejected.Reason} ({rejected.Message ?? "none"}) "
                                + $"at {self.Position.World} facing {self.Position.Facing}, "
                                + $"keeper at {keeper.Position.World}."
                        );
                    }
                }

                return false;
            },
            client.Pump,
            ct
        );
        return found;
    }

    [Fact]
    public async Task A_player_talks_to_the_shopkeeper_buys_sells_and_is_refused_what_they_cannot_afford()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var client = server.Client();
        await JoinAsync(client, "first_player", "Alice", ct);
        var events = client.Runtime.Events.Subscribe();
        await WaitUntilAsync(
            () =>
                client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out _)
                && Nearest(client, EntityKind.Npc) is not null,
            client.Pump,
            ct
        );

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var keeper = Nearest(client, EntityKind.Npc)!;
        await ApproachAsync(
            client,
            keeper.Position.World,
            at => at.DistanceSquared(keeper.Position.World) <= 1500L * 1500L,
            ct
        );
        await FaceAsync(client, keeper.Position.World, ct);
        await new InteractionSender(client.Commands).InteractAsync(keeper.Key, ct);
        var dialogue = await NextAsync<DialogueShownRaised>(client, events, ct);
        Assert.Equal(0, dialogue.Node);
        Assert.Equal(0b101111, dialogue.Choices);

        // The merchant offers Trade, Ask about the ring, a newcomer gift and Goodbye; Trade opens the shop.
        await new DialogueSender(client.Commands).ChooseDialogueAsync(dialogue.Node, 0, ct);
        var shop = (await NextAsync<ShopOpenedRaised>(client, events, ct)).ShopId;
        var potion = new ContentId<ItemDefinition>(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"));
        var gold = new ContentId<ItemDefinition>(Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3"));
        var potions = Count(client, potion);
        Assert.Equal(50, Count(client, gold));

        await new ShopSender(client.Commands).BuyAsync(shop, potion, 1, ct);
        await WaitUntilAsync(() => Count(client, potion) == potions + 1, client.Pump, ct);
        await WaitUntilAsync(() => Count(client, gold) == 35, client.Pump, ct);

        // Bind the potion to the hotbar and move its stack to a later slot.
        var from = SlotOf(client, potion);
        await new HotbarSender(client.Commands).BindHotbarAsync(0, from, ct);
        await new InventorySender(client.Commands).MoveItemAsync(from, 20, int.MaxValue, ct);
        await WaitUntilAsync(() => SlotOf(client, potion) == 20, client.Pump, ct);

        await new InventorySender(client.Commands).SellAsync(shop, potion, 1, ct);
        await WaitUntilAsync(() => Count(client, potion) == potions, client.Pump, ct);
        await WaitUntilAsync(() => Count(client, gold) == 42, client.Pump, ct);

        await new ShopSender(client.Commands).BuyAsync(shop, potion, 10, ct);
        var refused = await NextAsync<CommandRejectedRaised>(client, events, ct);
        Assert.Equal(CommandRejectionReason.NotEnoughCurrency, refused.Reason);

        // Walking away closes the shop.
        var away = keeper.Position.World with { X = keeper.Position.World.X - (8 * 1024) };
        while (Distance(Self(client), keeper) < 5000)
        {
            await StepAsync(client, away, deadline.Token);
            await Task.Delay(33, deadline.Token);
            client.Pump();
        }

        await NextAsync<ShopClosedRaised>(client, events, ct);
    }

    [Fact]
    public async Task A_client_with_default_options_registers_and_logs_in_on_the_server_computer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        var defaults = HostTestKit.OnlineOptions();
        var options = defaults with
        {
            Connection = new ClientConnectionOptions
            {
                Port = server.Endpoint.Port,
                LoginPort = server.LoginAddress.Port,
            },
        };
        var cache = new ContentCache();
        await using var client = HostTestKit.Session(
            options,
            new UdpClientConnectionFactory(options.Connection),
            new GameLoader(Path.Combine(server.Game, GameContent.BundleName), cache),
            cache
        );

        var registered = await client.Accounts.RegisterAsync("first_player", "password-1", ct);
        var loggedIn = await client.Accounts.LoginAsync("first_player", "password-1", ct);

        Assert.True(registered.Succeeded, registered.Error);
        Assert.True(loggedIn.Succeeded, loggedIn.Error);
    }

    [Fact]
    public async Task A_token_issued_before_a_password_change_cannot_enter_the_game()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        var clientOptions = new ClientConnectionOptions
        {
            Host = "127.0.0.1",
            Port = server.Endpoint.Port,
            LoginHost = server.LoginAddress.Host,
            LoginPort = server.LoginAddress.Port,
            TrustMode = LoginTrustMode.Pinned,
            Pin = server.LoginFingerprint,
        };
        var login = new TlsLoginClient(
            clientOptions.Login(),
            new LoginTrustStore(),
            NetworkContract.HashFor(RpgShared.Model),
            "test-client"
        );
        var nonce = Guid.Parse("a1a1a1a1-1111-4111-8111-111111111111");
        var registered = await login.RegisterAsync("token_race", "password-1", ct);
        Assert.Equal((ushort)AccountError.None, registered.ErrorCode);
        var issued = await login.SignInAsync("token_race", "password-1", nonce, ct);
        Assert.Equal((ushort)0, issued.ErrorCode);
        var changed = await login.ChangePasswordAsync("token_race", "password-1", "password-2", nonce, ct);
        Assert.Equal((ushort)0, changed.ErrorCode);

        await using var udp = new UdpTransportClient();
        var channel = await udp.ConnectSecureAsync(
            server.Endpoint,
            new ConnectTokenCredential(issued.ConnectToken, issued.ClientToServerRootKey, issued.ServerToClientRootKey),
            ct
        );
        await using var connection = new TransportClientConnection(channel);
        var hello = new ClientHello(
            ProtocolVersion.Current,
            NetworkContract.HashFor(RpgShared.Model),
            "test-client",
            Guid.Empty,
            (ulong)ProtocolCapabilities.Snapshots
        );
        var body = new System.Buffers.ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(MessageIds.ClientHello, hello, body));
        await connection.SendControlAsync(MessageIds.ClientHello, body.WrittenMemory, ct);

        var helloReply = await connection.ReceiveAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(helloReply.Success);
        Assert.Equal(MessageIds.ServerHello, helloReply.Frame.MessageId);

        var authReply = await connection.ReceiveAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(authReply.Success);
        Assert.Equal(MessageIds.AuthResult, authReply.Frame.MessageId);
        Assert.True(MessageRegistry.TryRead(MessageIds.AuthResult, authReply.Frame.Payload.Span, out var decoded));
        var refusal = Assert.IsType<AuthResult>(decoded);
        Assert.Equal((ushort)AccountError.InvalidCredentials, refusal.ErrorCode);
        Assert.Equal(Guid.Empty, refusal.AccountId);
    }

    [Fact]
    public async Task A_player_registers_logs_in_changes_recovers_and_deletes_over_the_tls_login_endpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var client = server.Client();

        var registered = await client.Accounts.RegisterAsync("hero", "password-1", ct);
        AssertOk(registered);
        Assert.False(string.IsNullOrWhiteSpace(registered.RecoveryCode));

        var wrong = await client.Accounts.LoginAsync("hero", "wrong-password", ct);
        Assert.False(wrong.Succeeded);
        Assert.Contains("incorrect", wrong.Error, StringComparison.OrdinalIgnoreCase);

        AssertOk(await client.Accounts.LoginAsync("hero", "password-1", ct));
        var changed = await client.Accounts.ChangePasswordAsync("password-1", "password-2", ct);
        AssertOk(changed);
        Assert.Equal(ClientSessionState.Disconnected, client.Session.State);

        Assert.False((await client.Accounts.LoginAsync("hero", "password-1", ct)).Succeeded);
        AssertOk(await client.Accounts.LoginAsync("hero", "password-2", ct));
        AssertOk(await client.DisconnectAsync(ct));

        var resetRequest = await client.Accounts.RequestPasswordResetAsync("hero", registered.RecoveryCode, ct);
        Assert.True(resetRequest.Succeeded, resetRequest.Error);
        Assert.False(string.IsNullOrWhiteSpace(resetRequest.ResetToken));
        Assert.False(string.IsNullOrWhiteSpace(resetRequest.NewRecoveryCode));

        AssertOk(await client.Accounts.ResetPasswordAsync("hero", resetRequest.ResetToken!, "password-3", ct));
        AssertOk(await client.Accounts.LoginAsync("hero", "password-3", ct));
        AssertOk(await client.DisconnectAsync(ct));

        var deleteRequest = await client.Accounts.RequestPasswordResetAsync("hero", resetRequest.NewRecoveryCode, ct);
        Assert.True(deleteRequest.Succeeded, deleteRequest.Error);
        AssertOk(await client.Accounts.DeleteAccountWithTokenAsync("hero", deleteRequest.ResetToken!, ct));
        Assert.False((await client.Accounts.LoginAsync("hero", "password-3", ct)).Succeeded);
    }

    [Fact]
    public async Task A_capture_of_two_players_shows_no_readable_credentials_chat_or_character_data()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var firstProxy = new FaultyUdpProxy(server.Endpoint, TimeSpan.Zero, 0) { Capture = true };
        await using var secondProxy = new FaultyUdpProxy(server.Endpoint, TimeSpan.Zero, 0) { Capture = true };
        await using var loginProxy = new CapturingTcpProxy(server.LoginAddress);
        await using var first = server.Client(firstProxy.Address, loginProxy.Address);
        await using var second = server.Client(secondProxy.Address, loginProxy.Address);

        await JoinAsync(first, "secret_account_one", "Selene", ct);
        await JoinAsync(second, "secret_account_two", "Bram", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);

        var events = second.Runtime.Events.Subscribe();
        AssertOk(await new ChatSender(first.Commands).SendChatAsync("TopSecretChatNine", ct));
        var sawChat = false;
        await WaitUntilAsync(
            () =>
            {
                while (events.TryRead(out var raised))
                {
                    if (
                        raised is ChatRaised chat
                        && (chat.Message ?? string.Empty).Contains("TopSecretChatNine", StringComparison.Ordinal)
                    )
                    {
                        sawChat = true;
                    }
                }

                return sawChat;
            },
            second.Pump,
            ct
        );

        string[] secrets =
        [
            "password-1",
            "secret_account_one",
            "secret_account_two",
            "Selene",
            "Bram",
            "TopSecretChatNine",
        ];

        foreach (var datagram in firstProxy.Captured.Concat(secondProxy.Captured))
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, System.Text.Encoding.UTF8.GetString(datagram), StringComparison.Ordinal);
            }
        }

        Assert.NotEmpty(firstProxy.Captured);
        Assert.NotEmpty(secondProxy.Captured);
        Assert.NotEmpty(loginProxy.Captured);
        foreach (var chunk in loginProxy.Captured)
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, System.Text.Encoding.UTF8.GetString(chunk), StringComparison.Ordinal);
            }
        }
    }

    private static ScreenList Screens(ServerConnection client) =>
        new(client, client.Runtime, client.Runtime.Synchronizer.World, client.LocalPlayer, () => ContentSnapshot.Empty);

    private static int SlotOf(ServerConnection client, ContentId<ItemDefinition> item)
    {
        if (Self(client).Inventory is { } bag)
        {
            for (var index = 0; index < bag.Slots.Length; index++)
            {
                if (!bag[index].IsEmpty && bag[index].Item == item)
                {
                    return index;
                }
            }
        }

        return -1;
    }

    private static async Task<TRaised> NextAsync<TRaised>(
        ServerConnection client,
        ClientEventReader events,
        CancellationToken ct
    )
        where TRaised : ClientEvent
    {
        TRaised found = null!;
        var matched = false;
        await WaitUntilAsync(
            () =>
            {
                while (!matched && events.TryRead(out var raised))
                {
                    if (raised is TRaised match)
                    {
                        matched = true;
                        found = match;
                    }
                }

                return matched;
            },
            client.Pump,
            ct
        );
        return found;
    }

    private static ReplicaEntity Self(ServerConnection client)
    {
        Assert.True(client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out var self));
        return self;
    }

    private static double Distance(ReplicaEntity from, ReplicaEntity to) =>
        Math.Sqrt(from.Position.World.DistanceSquared(to.Position.World));

    private static ReplicaEntity? Nearest(ServerConnection client, EntityKind kind)
    {
        var self = Self(client);
        return client
            .Runtime.Synchronizer.World.Entities.Where(entity =>
                entity.Kind == kind && (kind != EntityKind.Npc || entity.Vitals.Hp > 0)
            )
            .OrderBy(entity => Distance(self, entity))
            .FirstOrDefault();
    }

    private static ReplicaEntity? NearestDrop(ServerConnection client, HashSet<ContentId<ItemDefinition>> skipped)
    {
        var self = Self(client);
        return client
            .Runtime.Synchronizer.World.Entities.Where(entity =>
                entity.GroundItem is { } lying && !skipped.Contains(lying.Item)
            )
            .OrderBy(entity => Distance(self, entity))
            .FirstOrDefault();
    }

    private static int Count(ServerConnection client, ContentId<ItemDefinition> item)
    {
        var total = 0;
        if (Self(client).Inventory is { } bag)
        {
            for (var index = 0; index < bag.Slots.Length; index++)
            {
                total += !bag[index].IsEmpty && bag[index].Item == item ? bag[index].Amount : 0;
            }
        }

        return total;
    }

    // The talk key uses only what the character faces.
    private static async Task FaceAsync(ServerConnection client, WorldPosition target, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));

        // Moves are unreliable, so a lost one is sent again. Skip the tap when already facing the target
        // and stationary so an unnecessary step cannot race the next command; after a tap, wait for a
        // newer server snapshot before reading facing and movement back.
        while (true)
        {
            var self = Self(client);
            var from = self.Position.World;
            var x = target.X - from.X;
            var y = target.Y - from.Y;
            var heading =
                Math.Abs(x) > Math.Abs(y)
                    ? (x < 0 ? Heading.Left : Heading.Right)
                    : (y < 0 ? Heading.Up : Heading.Down);
            if (self.Position.Facing == heading.Facing)
            {
                if (self.Movement is not { Moving: true })
                {
                    return;
                }

                // Already facing the target but still stopping from an earlier step: wait to settle without
                // starting a new step that could race the next command.
                var stopTick = client.Runtime.Synchronizer.World.LastServerTick;
                await new MovementSender(client.Commands).SendMoveAsync(Heading.None, run: false, deadline.Token);
                await WaitUntilAsync(
                    () =>
                    {
                        var latest = Self(client);
                        var elapsed = client.Runtime.Synchronizer.World.LastServerTick - stopTick;
                        return (elapsed > 0 && latest.Movement is not { Moving: true }) || elapsed >= 5;
                    },
                    client.Pump,
                    deadline.Token
                );
                continue;
            }

            var beforeTick = client.Runtime.Synchronizer.World.LastServerTick;
            await TapAsync(client, heading, deadline.Token);
            await WaitUntilAsync(
                () =>
                {
                    var latest = Self(client);
                    var elapsed = client.Runtime.Synchronizer.World.LastServerTick - beforeTick;
                    return (
                            elapsed > 0
                            && latest.Position.Facing == heading.Facing
                            && latest.Movement is not { Moving: true }
                        )
                        || elapsed >= 5;
                },
                client.Pump,
                deadline.Token
            );
        }
    }

    private static Task<ClientCommandResult> StepAsync(ServerConnection client, WorldPosition to, CancellationToken ct)
    {
        var from = Self(client).Position.World;
        return new MovementSender(client.Commands).SendMoveAsync(
            Heading.FromVector(to.X - from.X, to.Y - from.Y),
            run: true,
            ct
        );
    }

    private static async Task TickAsync(ServerConnection first, ServerConnection second, CancellationToken ct)
    {
        await Task.Delay(33, ct);
        first.Pump();
        second.Pump();
    }

    private static async Task EnterWildsAsync(ServerConnection client, MapId village, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var approach = new TilePosition(37, 14).ToWorldCenter();
        while (client.Runtime.Synchronizer.World.CurrentMap == village)
        {
            // Line up with the doorway first, then walk through it.
            if (Self(client).Position.Tile.Y == 14)
            {
                await new MovementSender(client.Commands).SendMoveAsync(Heading.Right, run: true, deadline.Token);
                await Task.Delay(33, deadline.Token);
                client.Pump();
            }
            else
            {
                await ApproachAsync(client, approach, at => at.ToTile().Y == 14, deadline.Token);
            }
        }
    }

    [Fact]
    public async Task A_new_player_signs_up_with_a_one_time_recovery_code_and_logs_in()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var client = server.Client();
        await using var other = server.Client();

        var created = await client.Accounts.RegisterAsync("new_hero", "password-1", ct);

        AssertOk(created);
        Assert.False(string.IsNullOrWhiteSpace(created.RecoveryCode));
        Assert.Contains("-", created.RecoveryCode, StringComparison.Ordinal);
        var duplicate = await other.Accounts.RegisterAsync("NEW_HERO", "password-2", ct);
        Assert.Contains("taken", duplicate.Error, StringComparison.Ordinal);
        Assert.Null(duplicate.RecoveryCode);
        AssertOk(await client.Accounts.LoginAsync("new_hero", "password-1", ct));
    }

    [Fact]
    public async Task Bad_names_are_refused_with_an_explicit_reason()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var client = server.Client();

        Assert.Contains(
            "too short",
            (await client.Accounts.RegisterAsync("ab", "password-1", ct)).Error,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "reserved",
            (await client.Accounts.RegisterAsync("admin", "password-1", ct)).Error,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "look like",
            (await client.Accounts.RegisterAsync("adm1n", "password-1", ct)).Error,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "letters, digits",
            (await client.Accounts.RegisterAsync("bad name", "password-1", ct)).Error,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Closed_server_refuses_new_accounts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct, openRegistration: false);
        await using var client = server.Client();

        var result = await client.Accounts.RegisterAsync("hero", "password-1", ct);

        Assert.False(result.Succeeded);
        Assert.Contains("does not accept", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_address_is_limited_after_ten_sign_up_attempts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var client = server.Client();

        for (var index = 0; index < 10; index++)
        {
            AssertOk(await client.Accounts.RegisterAsync($"hero{index}", "password-1", ct));
        }

        var limited = await client.Accounts.RegisterAsync("hero_extra", "password-1", ct);

        Assert.False(limited.Succeeded);
        Assert.Contains("Too many attempts", limited.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accounts_and_characters_are_refused_with_a_reason_and_can_be_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using var first = server.Client();
        await using var second = server.Client();

        AssertOk(await first.Accounts.RegisterAsync("hero", "password-1", ct));
        Assert.Contains(
            "taken",
            (await second.Accounts.RegisterAsync("HERO", "password-2", ct)).Error,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "password",
            (await second.Accounts.RegisterAsync("other", "short", ct)).Error,
            StringComparison.Ordinal
        );

        // A wrong password must not leave the client unable to try again.
        Assert.False((await first.Accounts.LoginAsync("hero", "password-9", ct)).Succeeded);
        AssertOk(await first.Accounts.LoginAsync("hero", "password-1", ct));

        AssertOk(await second.Accounts.RegisterAsync("other", "password-2", ct));
        AssertOk(await second.Accounts.LoginAsync("other", "password-2", ct));

        AssertOk(await first.Characters.CreateCharacterAsync("Alice", ct));
        Assert.Contains(
            "taken",
            (await second.Characters.CreateCharacterAsync("alice", ct)).Error,
            StringComparison.Ordinal
        );

        var created = Assert.Single((await first.Characters.ListCharactersAsync(ct)).Characters);
        AssertOk(await first.Characters.DeleteCharacterAsync(created.Id, ct));
        Assert.Empty((await first.Characters.ListCharactersAsync(ct)).Characters);
        AssertOk(await second.Characters.CreateCharacterAsync("alice", ct));
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("combined")]
    public async Task Two_players_finish_the_slice_from_sign_up_to_return_after_a_server_restart(string condition)
    {
        var profile = FaultProfile.ByName(condition);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Slice fault matrix condition {profile} (seed=0x{profile.Seed:X16})"
        );
        try
        {
            await RunSliceAsync(profile, TestContext.Current.CancellationToken);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Assert.Fail($"Slice fault matrix condition {profile.Name} failed; seed=0x{profile.Seed:X16}: {exception}");
        }
    }

    private static async Task RunSliceAsync(FaultProfile profile, CancellationToken ct)
    {
        var folder = Directory.CreateTempSubdirectory("crybits-slice-");
        Server? server = null;
        FaultyUdpProxy? proxy = null;
        ServerConnection? alice = null;
        ServerConnection? bruno = null;
        long proxyDropped = 0;
        long proxyForwarded = 0;
        long proxyDuplicated = 0;
        long proxyReordered = 0;
        try
        {
            server = await Server.StartAsync(folder, ct, deleteFolder: false);
            var gameFolder = GameFolder.Open(server.Game, new ContentCache());
            var content = gameFolder.Snapshot;
            if (profile.HasFaults)
            {
                proxy = new FaultyUdpProxy(server.Endpoint, profile);
            }

            alice = server.Client(proxy?.Address);
            bruno = server.Client(proxy?.Address);
            await JoinAsync(alice, "first_player", "Alice", ct);
            await JoinAsync(bruno, "second_player", "Bruno", ct);
            await WaitUntilAsync(() => Sees(alice, bruno) && Sees(bruno, alice), () => alice.Pump() + bruno.Pump(), ct);
            var village = alice.Runtime.Synchronizer.World.CurrentMap;

            // Shop in the village after they meet.
            var keeperId = new ContentId<NpcDefinition>(Guid.Parse("e77052b0-c925-54fd-87be-79aedd54bb49"));
            var potion = new ContentId<ItemDefinition>(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"));
            var gold = new ContentId<ItemDefinition>(Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3"));
            var events = alice.Runtime.Events.Subscribe();
            using (var shopDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                shopDeadline.CancelAfter(TimeSpan.FromSeconds(180));
                ReplicaEntity? keeper = null;
                while (keeper is null)
                {
                    shopDeadline.Token.ThrowIfCancellationRequested();
                    keeper = alice.Runtime.Synchronizer.World.Entities.FirstOrDefault(entity => entity.Npc == keeperId);
                    if (keeper is null)
                    {
                        alice.Pump();
                        bruno.Pump();
                        await Task.Delay(25, shopDeadline.Token);
                    }
                }

                while (Distance(Self(alice), keeper) > 1500)
                {
                    await StepTowardAsync(alice, content, keeper.Position.World, shopDeadline.Token);
                    await Task.Delay(33, shopDeadline.Token);
                    alice.Pump();
                }

                await ApproachAsync(
                    alice,
                    keeper.Position.World,
                    at => at.DistanceSquared(keeper.Position.World) <= 1500L * 1500L,
                    shopDeadline.Token
                );
                await FaceAsync(alice, keeper.Position.World, shopDeadline.Token);
                await new InteractionSender(alice.Commands).InteractAsync(keeper.Key, shopDeadline.Token);
                var dialogue = await NextAsync<DialogueShownRaised>(alice, events, shopDeadline.Token);
                await new DialogueSender(alice.Commands).ChooseDialogueAsync(dialogue.Node, 0, shopDeadline.Token);
                var shop = (await NextAsync<ShopOpenedRaised>(alice, events, shopDeadline.Token)).ShopId;
                var potionsBefore = Count(alice, potion);
                var goldBefore = Count(alice, gold);
                await new ShopSender(alice.Commands).BuyAsync(shop, potion, 1, shopDeadline.Token);
                await WaitUntilAsync(
                    () => Count(alice, potion) == potionsBefore + 1 && Count(alice, gold) < goldBefore,
                    alice.Pump,
                    shopDeadline.Token
                );
                Assert.Equal(potionsBefore + 1, Count(alice, potion));
                Assert.True(Count(alice, gold) < goldBefore);
            }

            // Warp to the wilds and fight until Alice levels.
            await WalkThroughDoorAsync(alice, content, village, new TilePosition(39, 14), 60, ct);
            await WalkThroughDoorAsync(bruno, content, village, new TilePosition(39, 14), 60, ct);
            var wilds = alice.Runtime.Synchronizer.World.CurrentMap;
            Assert.NotEqual(village, wilds);
            await WaitUntilAsync(() => Sees(alice, bruno) && Sees(bruno, alice), () => alice.Pump() + bruno.Pump(), ct);

            using (var fightDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                fightDeadline.CancelAfter(TimeSpan.FromSeconds(300));
                // Timed by the clock: a busy machine makes fewer passes while the server keeps its tick rate.
                long swung = 0;
                while ((Self(alice).Progression?.Level ?? 0) < 2)
                {
                    fightDeadline.Token.ThrowIfCancellationRequested();
                    var swing = Stopwatch.GetElapsedTime(swung) >= TimeSpan.FromMilliseconds(200);
                    if (swing)
                    {
                        swung = Stopwatch.GetTimestamp();
                    }

                    foreach (var client in new[] { alice, bruno })
                    {
                        if (client.Runtime.Synchronizer.World.CurrentMap != wilds)
                        {
                            await WalkThroughDoorAsync(
                                client,
                                content,
                                village,
                                new TilePosition(39, 14),
                                60,
                                fightDeadline.Token
                            );
                            continue;
                        }

                        if (Nearest(client, EntityKind.Npc) is not { } enemy)
                        {
                            continue;
                        }

                        if (Distance(Self(client), enemy) > 1200)
                        {
                            await StepTowardAsync(client, content, enemy.Position.World, fightDeadline.Token);
                        }
                        else if (swing)
                        {
                            await new CombatSender(client.Commands).AttackAsync(enemy.Key, fightDeadline.Token);
                        }
                    }

                    await Task.Delay(33, fightDeadline.Token);
                    alice.Pump();
                    bruno.Pump();
                }
            }

            Assert.True((Self(alice).Progression?.Level ?? 0) >= 2);

            // Pick up a drop. It belongs to whoever earned it for a while, so both players try.
            using (var lootDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                lootDeadline.CancelAfter(TimeSpan.FromSeconds(180));
                ServerConnection[] players = [alice, bruno];
                // A level reward can reach a bag just after the fight, so the counted drop is never one of its items.
                HashSet<ContentId<ItemDefinition>> rewarded =
                [
                    .. content
                        .Definitions.Classes.Items.SelectMany(static definition => definition.LevelRewards)
                        .SelectMany(static reward => reward.Effects)
                        .OfType<GiveItemEffect>()
                        .Select(static effect => effect.Item),
                ];
                ReplicaEntity? drop = null;
                while (drop is null)
                {
                    lootDeadline.Token.ThrowIfCancellationRequested();
                    drop = NearestDrop(alice, rewarded) ?? NearestDrop(bruno, rewarded);
                    if (drop is null)
                    {
                        await Task.Delay(33, lootDeadline.Token);
                        alice.Pump();
                        bruno.Pump();
                    }
                }

                var lootItem = drop.GroundItem!.Value.Item;
                var amount = drop.GroundItem!.Value.Amount;
                var aliceBefore = Count(alice, lootItem);
                var brunoBefore = Count(bruno, lootItem);
                var ticks = 0;

                // A bag count also changes for other reasons, and reads zero until a respawned player's bag
                // arrives. Only a bigger bag with the stack out of that player's sight is the pickup.
                bool Took(ServerConnection client, int before) =>
                    Count(client, lootItem) - before >= amount
                    && !client.Runtime.Synchronizer.World.TryGet(drop.Key, out _);
                while (!Took(alice, aliceBefore) && !Took(bruno, brunoBefore))
                {
                    lootDeadline.Token.ThrowIfCancellationRequested();
                    foreach (var client in players)
                    {
                        // Someone who died while waiting walks back to the stack.
                        if (client.Runtime.Synchronizer.World.CurrentMap != wilds)
                        {
                            await WalkThroughDoorAsync(
                                client,
                                content,
                                village,
                                new TilePosition(39, 14),
                                60,
                                lootDeadline.Token
                            );
                            continue;
                        }

                        if (!client.Runtime.Synchronizer.World.TryGet(drop.Key, out var lying) || lying is null)
                        {
                            continue;
                        }

                        if (Distance(Self(client), lying) > 700)
                        {
                            await StepTowardAsync(client, content, lying.Position.World, lootDeadline.Token);
                        }
                        else if (ticks % 6 == 0)
                        {
                            await new InventorySender(client.Commands).PickUpAsync(drop.Key, lootDeadline.Token);
                        }
                    }

                    await Task.Delay(33, lootDeadline.Token);
                    alice.Pump();
                    bruno.Pump();
                    ticks++;
                }

                // The stack leaving the ground and the bag filling can arrive in different messages.
                await WaitUntilAsync(
                    () => players.All(player => !player.Runtime.Synchronizer.World.TryGet(drop.Key, out _)),
                    () => alice.Pump() + bruno.Pump(),
                    lootDeadline.Token
                );
                int[] gained = [Count(alice, lootItem) - aliceBefore, Count(bruno, lootItem) - brunoBefore];
                Assert.Equal([0, amount], gained.Order());
            }

            // Walk back to the village so both characters log out together in a quiet zone.
            await WalkThroughDoorAsync(alice, content, wilds, new TilePosition(0, 14), 90, ct);
            await WalkThroughDoorAsync(bruno, content, wilds, new TilePosition(0, 14), 90, ct);
            await Task.Delay(250, ct);
            alice.Pump();
            bruno.Pump();
            await WaitUntilAsync(() => Sees(alice, bruno) && Sees(bruno, alice), () => alice.Pump() + bruno.Pump(), ct);

            var savedMap = alice.Runtime.Synchronizer.World.CurrentMap;
            var savedLevel = Self(alice).Progression?.Level ?? 0;
            var savedPotions = Count(alice, potion);
            Assert.Equal(village, savedMap);
            Assert.True(savedLevel >= 2);
            Assert.True(savedPotions >= 2);

            // Log out, stop the server and restart it on the same game folder and database.
            AssertOk(await alice.DisconnectAsync(ct));
            await alice.DisposeAsync();
            alice = null;
            AssertOk(await bruno.DisconnectAsync(ct));
            await bruno.DisposeAsync();
            bruno = null;
            await server.DisposeAsync();
            server = null;
            if (proxy is not null)
            {
                proxyDropped += proxy.Dropped;
                proxyForwarded += proxy.Forwarded;
                proxyDuplicated += proxy.Duplicated;
                proxyReordered += proxy.Reordered;
                await proxy.DisposeAsync();
                proxy = null;
            }

            server = await Server.StartAsync(folder, ct, deleteFolder: false);
            if (profile.HasFaults)
            {
                proxy = new FaultyUdpProxy(server.Endpoint, profile);
            }

            alice = server.Client(proxy?.Address);
            bruno = server.Client(proxy?.Address);
            await ReturnAsync(alice, "first_player", "Alice", ct);
            await ReturnAsync(bruno, "second_player", "Bruno", ct);
            await WaitUntilAsync(() => Sees(alice, bruno) && Sees(bruno, alice), () => alice.Pump() + bruno.Pump(), ct);

            Assert.Equal(savedMap, alice.Runtime.Synchronizer.World.CurrentMap);
            Assert.True((Self(alice).Progression?.Level ?? 0) >= savedLevel);
            Assert.True(
                Count(alice, potion) >= savedPotions,
                "the potion bought before the restart is still in the bag"
            );
            if (proxy is not null)
            {
                proxyDropped += proxy.Dropped;
                proxyForwarded += proxy.Forwarded;
                proxyDuplicated += proxy.Duplicated;
                proxyReordered += proxy.Reordered;
                Assert.True(proxyForwarded > 0, "the proxy forwarded traffic");
                if (profile.LossPermille > 0)
                {
                    Assert.True(proxyDropped > 0, "the proxy dropped packets under loss");
                }
                else
                {
                    Assert.Equal(0, proxyDropped);
                }

                Assert.Equal(profile.DuplicationPermille > 0, proxyDuplicated > 0);
                Assert.Equal(profile.ReorderPermille > 0, proxyReordered > 0);
            }
        }
        finally
        {
            if (alice is not null)
            {
                await alice.DisposeAsync();
            }

            if (bruno is not null)
            {
                await bruno.DisposeAsync();
            }

            if (server is not null)
            {
                await server.DisposeAsync();
            }

            if (proxy is not null)
            {
                await proxy.DisposeAsync();
            }

            try
            {
                folder.Delete(recursive: true);
            }
            catch (IOException) { }
        }
    }

    private static async Task ReturnAsync(
        ServerConnection client,
        string account,
        string character,
        CancellationToken ct
    )
    {
        AssertOk(await client.Accounts.LoginAsync(account, "password-1", ct));
        var characters = (await client.Characters.ListCharactersAsync(ct)).Characters;
        var chosen = Assert.Single(characters, candidate =>
            string.Equals(candidate.Name, character, StringComparison.OrdinalIgnoreCase)
        );
        AssertOk(await client.Characters.SelectCharacterAsync(chosen.Id, ct));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        while (!client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out _))
        {
            client.Pump();
            await Task.Delay(25, deadline.Token);
        }
    }

    private static async Task WalkThroughDoorAsync(
        ServerConnection client,
        ContentSnapshot content,
        MapId fromMap,
        TilePosition door,
        double seconds,
        CancellationToken ct
    )
    {
        var waited = Stopwatch.StartNew();
        var east = door.X > 20;
        var approach = new TilePosition(door.X + (east ? -2 : 2), door.Y).ToWorldCenter();
        while (client.Runtime.Synchronizer.World.CurrentMap == fromMap)
        {
            if (waited.Elapsed.TotalSeconds > seconds)
            {
                var where = client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out var found)
                    ? found
                    : null;
                throw new InvalidOperationException(
                    FormattableString.Invariant(
                        $"Door walk from {fromMap} through {door} timed out. map={client.Runtime.Synchronizer.World.CurrentMap} tile={where?.Position.Tile} world={where?.Position.World} hp={where?.Vitals.Hp}"
                    )
                );
            }

            if (!client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out var self) || self is null)
            {
                client.Pump();
                await Task.Delay(25, ct);
                continue;
            }

            var from = self.Position.World;
            if (from.ToTile().Y == door.Y)
            {
                await new MovementSender(client.Commands).SendMoveAsync(
                    Heading.FromVector(east ? 1 : -1, 0),
                    run: true,
                    ct
                );
            }
            else if (from.DistanceSquared(approach) > 3072L * 3072L)
            {
                await StepTowardAsync(client, content, approach, ct);
            }
            else
            {
                // Close by, a held heading would carry the character past the row of the door and back again.
                await ApproachAsync(client, approach, at => at.ToTile().Y == door.Y, ct);
            }

            await Task.Delay(33, ct);
            client.Pump();
        }
    }

    private static Task<ClientCommandResult> StepTowardAsync(
        ServerConnection client,
        ContentSnapshot content,
        WorldPosition target,
        CancellationToken ct
    )
    {
        var self = Self(client);
        var map = client.Runtime.Synchronizer.World.CurrentMap;
        var from = self.Position.Tile;
        var goal = target.ToTile();
        var next = from == goal ? null : NextTile(content, map, from, goal);
        var aim = next is { } step ? step.ToWorldCenter() : target;
        return StepAsync(client, aim, ct);
    }

    private static TilePosition? NextTile(ContentSnapshot content, MapId map, TilePosition from, TilePosition goal)
    {
        if (from == goal)
        {
            return goal;
        }

        var collision = new MapCatalogCollision(content.Maps);
        var seen = new HashSet<TilePosition> { from };
        var queue = new Queue<(TilePosition Tile, TilePosition? First)>();
        queue.Enqueue((from, null));
        (int X, int Y)[] steps = [(0, -1), (1, 0), (0, 1), (-1, 0)];
        while (queue.Count > 0 && seen.Count < 20_000)
        {
            (var tile, var first) = queue.Dequeue();
            foreach ((var dx, var dy) in steps)
            {
                var next = new TilePosition(tile.X + dx, tile.Y + dy);
                var open = next == goal || (collision.IsInBounds(map, next) && !collision.IsBlocked(map, next));
                if (!open || !seen.Add(next))
                {
                    continue;
                }

                if (next == goal)
                {
                    return first ?? next;
                }

                queue.Enqueue((next, first ?? next));
            }
        }

        return null;
    }

    private static bool Sees(ServerConnection viewer, ServerConnection other) =>
        !other.LocalPlayer.Key.IsEmpty && viewer.Runtime.Synchronizer.World.TryGet(other.LocalPlayer.Key, out _);

    private static async Task JoinAsync(ServerConnection client, string account, string character, CancellationToken ct)
    {
        AssertOk(await client.Accounts.RegisterAsync(account, "password-1", ct));
        AssertOk(await client.Accounts.LoginAsync(account, "password-1", ct));
        AssertOk(await client.Characters.CreateCharacterAsync(character, ct));
        var created = Assert.Single((await client.Characters.ListCharactersAsync(ct)).Characters);
        AssertOk(await client.Characters.SelectCharacterAsync(created.Id, ct));
    }

    private static async Task PumpUntilAsync(ScreenList screens, Func<bool> done, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        while (!done())
        {
            deadline.Token.ThrowIfCancellationRequested();
            screens.Update();
            await Task.Delay(16, deadline.Token);
        }

        // Let the completed request settle so the next action is not queued behind it.
        await Task.Delay(16, deadline.Token);
    }

    private static void AssertOk(ClientCommandResult result) => Assert.True(result.Succeeded, result.Error);

    private static async Task WaitUntilAsync(Func<bool> done, Func<int> pump, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // A guard against a hang, not a speed check: a loaded runner is many times slower.
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        while (!done())
        {
            pump();
            await Task.Delay(16, deadline.Token);
        }
    }

    /// <summary>Builds the sample game the way the content build does, into a game folder.</summary>
    private static void BuildStarterGame(string output)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CryBits.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var source = Path.Combine(root.FullName, "samples", "StarterGame");
        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                source,
                Path.Combine(source, "assets"),
                ContentRevision.New(),
                ContentSchemaVersion.Current,
                Strict: true,
                Path.Combine(output, GameContent.BundleName),
                Effects: RpgShared.Model.Effects
            )
        );
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
    }

    internal sealed class Server : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly DirectoryInfo _folder;
        private readonly bool _deleteFolder;

        private Server(
            ServiceProvider services,
            DirectoryInfo folder,
            TransportAddress address,
            TransportAddress loginAddress,
            string loginFingerprint,
            bool deleteFolder
        )
        {
            _services = services;
            _folder = folder;
            Endpoint = address;
            LoginAddress = loginAddress;
            LoginFingerprint = loginFingerprint;
            _deleteFolder = deleteFolder;
        }

        /// <summary>The content the server plays.</summary>
        public ContentSnapshot Content => _services.GetRequiredService<IContentReadiness>().Snapshot!;

        /// <summary>The host administrative service of the running server.</summary>
        public IAdminService Admin => _services.GetRequiredService<IAdminService>();

        public static async Task<Server> StartAsync(CancellationToken ct, bool openRegistration = true)
        {
            var folder = Directory.CreateTempSubdirectory("crybits-online-");
            return await StartAsync(folder, ct, openRegistration, deleteFolder: true);
        }

        /// <summary>Starts a server over an existing game folder and database, as a restart does.</summary>
        public static async Task<Server> StartAsync(
            DirectoryInfo folder,
            CancellationToken ct,
            bool openRegistration = true,
            bool deleteFolder = false
        )
        {
            var settings = new Dictionary<string, string?>
            {
                ["Server:ConnectionString"] =
                    "Data Source=" + Path.Combine(folder.FullName, "server.db") + ";Pooling=False",
                ["Server:Game"] = folder.FullName,
                ["Server:Network:ListenPort"] = "0",
                ["Server:Network:LoginHost"] = "127.0.0.1",
                ["Server:Network:LoginPort"] = "0",
                ["Server:Network:LoginTls:DataDirectory"] = Path.Combine(folder.FullName, "server-data"),
                ["Server:PasswordHashing:MemorySizeKb"] = "8",
                ["Server:PasswordHashing:Iterations"] = "1",
                ["Server:PasswordHashing:Parallelism"] = "1",
                ["Server:OpenRegistration"] = openRegistration.ToString(),
                ["Server:ZoneWorldSeed"] = "1",
            };
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

            if (!File.Exists(Path.Combine(folder.FullName, GameContent.BundleName)))
            {
                BuildStarterGame(folder.FullName);
            }

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddCryBitsServer(configuration);
            var provider = services.BuildServiceProvider();

            await PersistenceBootstrapper.CreateIfMissingAsync(
                provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServerOptions>>().Value,
                ct
            );
            // Every hosted service in registration order, as the host starts them.
            foreach (var hosted in provider.GetServices<IHostedService>())
            {
                await hosted.StartAsync(ct);
            }

            var runtime = provider.GetRequiredService<ServerRuntime>();
            return new Server(
                provider,
                folder,
                runtime.GameAddress ?? throw new InvalidOperationException("The game listener did not bind."),
                runtime.LoginAddress ?? throw new InvalidOperationException("The login listener did not bind."),
                runtime.LoginFingerprint ?? string.Empty,
                deleteFolder
            );
        }

        /// <summary>The game folder the server runs.</summary>
        public string Game => _folder.FullName;

        /// <summary>Where the server listens, as <c>--server</c> takes it.</summary>
        public string Address => Endpoint.Host + ":" + Endpoint.Port;

        /// <summary>The endpoint the server listens on.</summary>
        public TransportAddress Endpoint { get; }

        /// <summary>The TLS login endpoint the server listens on.</summary>
        public TransportAddress LoginAddress { get; }

        /// <summary>The generated pinned login certificate fingerprint, or empty.</summary>
        public string LoginFingerprint { get; }

        public ServerConnection Client(string? through = null, string? loginThrough = null)
        {
            var endpoint = Endpoint;
            if (!string.IsNullOrWhiteSpace(through))
            {
                var colon = through.LastIndexOf(':');
                endpoint = new TransportAddress(
                    through[..colon],
                    int.Parse(through[(colon + 1)..], System.Globalization.CultureInfo.InvariantCulture)
                );
            }

            var loginEndpoint = LoginAddress;
            if (!string.IsNullOrWhiteSpace(loginThrough))
            {
                var colon = loginThrough.LastIndexOf(':');
                loginEndpoint = new TransportAddress(
                    loginThrough[..colon],
                    int.Parse(loginThrough[(colon + 1)..], System.Globalization.CultureInfo.InvariantCulture)
                );
            }

            var defaults = HostTestKit.OnlineOptions();
            var options = defaults with
            {
                Connection = new ClientConnectionOptions
                {
                    Host = endpoint.Host,
                    Port = endpoint.Port,
                    LoginHost = loginEndpoint.Host,
                    LoginPort = loginEndpoint.Port,
                    TrustMode = LoginTrustMode.Pinned,
                    Pin = LoginFingerprint,
                },
            };
            var cache = new ContentCache();
            return HostTestKit.Session(
                options,
                new UdpClientConnectionFactory(options.Connection),
                new GameLoader(Path.Combine(_folder.FullName, GameContent.BundleName), cache),
                cache
            );
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var hosted in _services.GetServices<IHostedService>().Reverse())
            {
                await hosted.StopAsync(CancellationToken.None);
            }

            await _services.DisposeAsync();
            if (_deleteFolder)
            {
                _folder.Delete(recursive: true);
            }
        }
    }

    /// <summary>The client reads the same bundle as the server, as with <c>--game</c>.</summary>
    private sealed class GameLoader(string bundlePath, ContentCache cache) : IContentSnapshotLoader
    {
        public async Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            var bundle = await File.ReadAllBytesAsync(bundlePath, ct);
            var hash = ContentHash.From(bundle);
            Assert.True(cache.Store(revision, hash, bundle).Success);
            var decoded = ContentBundleSnapshotReader.Read(
                bundle,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                revision
            );
            Assert.True(decoded.Success, decoded.Error?.Message);
            return ContentSnapshotLoadResult.Ok(decoded.Snapshot!, hash);
        }
    }
}
