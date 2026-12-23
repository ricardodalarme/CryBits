using CryBits.Client.Tests;
using CryBits.Client;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Session;
using CryBits.Client.Events;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Content.Definitions;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using CryBits.Contracts.Movement.Free;
using CryBits.Networking.Abstractions;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.EndToEnd.Tests;

/// <summary>Two real clients join a real server over UDP on this computer.</summary>
public sealed class OnlineTwoPlayerTests
{
    [Fact]
    public async Task Two_new_players_register_create_characters_join_and_see_each_other()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();

        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);

        await WaitUntilAsync(
            () => Sees(first, second) && Sees(second, first),
            () => first.Pump() + second.Pump(),
            ct);
    }

    [Fact]
    public async Task A_player_walks_through_a_warp_and_back_and_the_other_sees_them_leave_and_arrive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);
        MapId village = first.Runtime.Synchronizer.World.CurrentMap;
        Guid villageZone = first.Zone;

        await EnterWildsAsync(first, village, ct);
        Assert.NotEqual(villageZone, first.Zone);
        await WaitUntilAsync(() => !Sees(second, first), () => first.Pump() + second.Pump(), ct);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        WorldPosition door = new TilePosition(0, 14).ToWorldCenter();
        while (first.Runtime.Synchronizer.World.CurrentMap != village)
        {
            await StepAsync(first, door with { X = door.X - 1024 }, deadline.Token);
            await Task.Delay(33, deadline.Token);
            first.Pump();
        }

        Assert.Equal(villageZone, first.Zone);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);
    }

    [Fact]
    public async Task Moves_in_flight_across_a_zone_change_are_dropped_without_a_refusal()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession player = server.Client();
        await JoinAsync(player, "held_key", "Alice", ct);
        await WaitUntilAsync(() => !player.LocalPlayer.Key.IsEmpty && Sees(player, player), player.Pump, ct);
        MapId village = player.Runtime.Synchronizer.World.CurrentMap;
        ClientEventReader events = player.Runtime.Events.Subscribe();

        // Hold the direction through the door and only read the server now and then, as a slow link does:
        // several moves that name the village arrive after the character has left it.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        WorldPosition door = new TilePosition(39, 14).ToWorldCenter();
        for (var step = 1; player.Runtime.Synchronizer.World.CurrentMap == village; step++)
        {
            WorldPosition from = Self(player).Position.World;
            var lined = Math.Abs(from.Y - door.Y) < 200;
            await StepAsync(player, lined ? door with { X = door.X + 1024 } : door with { X = Math.Min(from.X, 37 * 1024) }, deadline.Token);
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

        while (events.TryRead(out ClientEvent raised))
        {
            Assert.NotEqual(ClientEventKind.CommandRejected, raised.Kind);
        }
    }

    [Fact]
    public async Task Two_players_walk_into_the_wilds_kill_a_spider_and_pick_up_its_drop()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);

        MapId village = first.Runtime.Synchronizer.World.CurrentMap;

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
            foreach (LiveClientSession client in new[] { first, second })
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
                    await client.AttackAsync(spider.Key, ct);
                }
            }

            await TickAsync(first, second, ct);
            ticks++;
            drop = Nearest(first, EntityKind.GroundItem);
        }

        var item = drop.GroundItem!.Value.Item;
        var before = Count(first, item);
        while (Count(first, item) == before)
        {
            deadline.Token.ThrowIfCancellationRequested();
            if (first.Runtime.Synchronizer.World.TryGet(drop.Key, out ReplicaEntity? lying))
            {
                if (Distance(Self(first), lying) > 700)
                {
                    await StepAsync(first, lying.Position.World, ct);
                }
                else if (ticks % 6 == 0)
                {
                    await first.PickUpAsync(drop.Key, ct);
                }
            }

            await TickAsync(first, second, ct);
            ticks++;
        }
    }

    [Fact]
    public async Task A_player_who_dies_in_the_wilds_respawns_in_the_village_and_is_seen_there_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);

        MapId village = first.Runtime.Synchronizer.World.CurrentMap;

        await EnterWildsAsync(first, village, ct);
        Assert.NotEqual(village, first.Runtime.Synchronizer.World.CurrentMap);
        await WaitUntilAsync(() => !Sees(second, first), () => first.Pump() + second.Pump(), ct);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));

        // Walk into the nearest wilds spider and stand still until it kills the player.
        while (first.Runtime.Synchronizer.World.CurrentMap != village)
        {
            deadline.Token.ThrowIfCancellationRequested();
            if (first.Runtime.Synchronizer.World.TryGet(first.LocalPlayer.Key, out ReplicaEntity? self) && self is not null)
            {
                ReplicaEntity? spider = Nearest(first, EntityKind.Npc);
                if (spider is not null && Distance(self, spider) > 500)
                {
                    await StepAsync(first, spider.Position.World, deadline.Token);
                }
            }

            await Task.Delay(33, deadline.Token);
            first.Pump();
        }

        await WaitUntilAsync(
            () =>
            {
                if (!first.Runtime.Synchronizer.World.TryGet(first.LocalPlayer.Key, out ReplicaEntity? self)
                    || self is null)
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
            deadline.Token);

        Assert.Equal(village, first.Runtime.Synchronizer.World.CurrentMap);
        ReplicaEntity respawned = Self(first);
        Assert.Equal(new TilePosition(19, 16), respawned.Position.Tile);
        Assert.True(respawned.Vitals.Hp > 0);
        await WaitUntilAsync(() => Sees(second, first) && Sees(first, second), () => first.Pump() + second.Pump(), deadline.Token);
    }

    [Fact]
    public async Task Two_players_trade_gold_for_potions_through_their_trade_windows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        ClientScreens alice = Screens(first);
        ClientScreens bruno = Screens(second);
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
            ct);

        Assert.True(alice.InviteToTrade(second.LocalPlayer.Key));
        await WaitUntilAsync(() => bruno.TradeOpen && !alice.TradeWaiting, Frame, ct);
        Assert.True(alice.OfferItem(SlotOf(first, gold), 20));
        await WaitUntilAsync(() => bruno.TradePartnerOffers.Count == 1 && !alice.TradeWaiting, Frame, ct);
        Assert.True(bruno.OfferItem(SlotOf(second, potion), 2));
        await WaitUntilAsync(() => alice.TradePartnerOffers.Count == 1 && !bruno.TradeWaiting, Frame, ct);

        Assert.True(alice.ConfirmTrade());
        await WaitUntilAsync(() => bruno.TradePartnerConfirmed, Frame, ct);
        Assert.True(bruno.ConfirmTrade());

        await WaitUntilAsync(
            () => Count(first, gold) == 30 && Count(first, potion) == 5
                && Count(second, gold) == 70 && Count(second, potion) == 1,
            Frame,
            ct);
        await WaitUntilAsync(() => alice.TradePartner.IsEmpty && bruno.TradePartner.IsEmpty, Frame, ct);
        Assert.False(alice.TradeOpen);
        Assert.False(bruno.TradeOpen);
    }

    [Fact]
    public async Task A_player_the_server_drops_is_sent_back_to_the_login_screen()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Server server = await Server.StartAsync(ct);
        await using LiveClientSession client = server.Client();
        await using (LiveClientSession setup = server.Client())
        {
            await JoinAsync(setup, "dropped", "Alice", ct);
            AssertOk(await setup.DisconnectAsync(ct));
        }

        ClientScreens screens = Screens(client);
        screens.LogIn("dropped", "password-1");
        await PumpUntilAsync(screens, () => screens.Screen == "Characters", ct);
        screens.Play("Alice");
        await PumpUntilAsync(screens, () => screens.Screen == "Hud", ct);

        await server.DisposeAsync();

        await WaitUntilAsync(
            () => screens.Screen == "Login",
            () =>
            {
                var applied = client.Pump();
                screens.Update();
                return applied;
            },
            ct);
        Assert.Contains("disconnected", screens.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_player_talks_to_the_shopkeeper_buys_sells_and_is_refused_what_they_cannot_afford()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession client = server.Client();
        await JoinAsync(client, "first_player", "Alice", ct);
        ClientEventReader events = client.Runtime.Events.Subscribe();
        await WaitUntilAsync(
            () => client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out _)
                && Nearest(client, EntityKind.Npc) is not null,
            client.Pump,
            ct);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        ReplicaEntity keeper = Nearest(client, EntityKind.Npc)!;
        while (Distance(Self(client), keeper) > 1500)
        {
            await StepAsync(client, keeper.Position.World, deadline.Token);
            await Task.Delay(33, deadline.Token);
            client.Pump();
        }

        await client.InteractAsync(keeper.Key, ct);
        ClientEvent dialogue = await NextAsync(client, events, ClientEventKind.DialogueShown, ct);
        Assert.Equal(0, dialogue.Amount);
        Assert.Equal(0b111, dialogue.Detail);

        // The merchant offers Trade, Ask about the ring and Goodbye; Trade opens the shop.
        await client.ChooseDialogueAsync(dialogue.Amount, 0, ct);
        ContentId<ShopDefinition> shop = (await NextAsync(client, events, ClientEventKind.ShopOpened, ct)).ShopId;
        var potion = new ContentId<ItemDefinition>(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"));
        var gold = new ContentId<ItemDefinition>(Guid.Parse("eb9883e0-b5f6-586e-b297-8ea1b7ebb2e3"));
        var potions = Count(client, potion);
        Assert.Equal(50, Count(client, gold));

        await client.BuyAsync(shop, potion, 1, ct);
        await WaitUntilAsync(() => Count(client, potion) == potions + 1, client.Pump, ct);
        await WaitUntilAsync(() => Count(client, gold) == 35, client.Pump, ct);

        // Bind the potion to the hotbar and move its stack to a later slot.
        var from = SlotOf(client, potion);
        await client.BindHotbarAsync(0, from, ct);
        await client.MoveItemAsync(from, 20, int.MaxValue, ct);
        await WaitUntilAsync(() => SlotOf(client, potion) == 20, client.Pump, ct);

        await client.SellAsync(shop, potion, 1, ct);
        await WaitUntilAsync(() => Count(client, potion) == potions, client.Pump, ct);
        await WaitUntilAsync(() => Count(client, gold) == 42, client.Pump, ct);

        await client.BuyAsync(shop, potion, 10, ct);
        ClientEvent refused = await NextAsync(client, events, ClientEventKind.CommandRejected, ct);
        Assert.Equal((int)CommandRejectionReason.NotEnoughCurrency, refused.Detail);

        // Walking away closes the shop.
        WorldPosition away = keeper.Position.World with { X = keeper.Position.World.X - (8 * 1024) };
        while (Distance(Self(client), keeper) < 5000)
        {
            await StepAsync(client, away, deadline.Token);
            await Task.Delay(33, deadline.Token);
            client.Pump();
        }

        await NextAsync(client, events, ClientEventKind.ShopClosed, ct);
    }

    private static ClientScreens Screens(LiveClientSession client) => new(
        client,
        client.Runtime,
        client.Runtime.Synchronizer.World,
        client.LocalPlayer,
        () => ContentSnapshot.Empty);

    private static int SlotOf(LiveClientSession client, ContentId<ItemDefinition> item)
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

    private static async Task<ClientEvent> NextAsync(
        LiveClientSession client,
        ClientEventReader events,
        ClientEventKind kind,
        CancellationToken ct)
    {
        ClientEvent found = default;
        var matched = false;
        await WaitUntilAsync(
            () =>
            {
                while (!matched && events.TryRead(out ClientEvent raised))
                {
                    matched = raised.Kind == kind;
                    found = raised;
                }

                return matched;
            },
            client.Pump,
            ct);
        return found;
    }

    private static ReplicaEntity Self(LiveClientSession client)
    {
        Assert.True(client.Runtime.Synchronizer.World.TryGet(client.LocalPlayer.Key, out ReplicaEntity? self));
        return self;
    }

    private static double Distance(ReplicaEntity from, ReplicaEntity to) =>
        Math.Sqrt(from.Position.World.DistanceSquared(to.Position.World));

    private static ReplicaEntity? Nearest(LiveClientSession client, CryBits.Rendering.Views.EntityKind kind)
    {
        ReplicaEntity self = Self(client);
        return client.Runtime.Synchronizer.World.Entities
            .Where(entity => entity.Kind == kind && (kind != EntityKind.Npc || entity.Vitals.Hp > 0))
            .OrderBy(entity => Distance(self, entity))
            .FirstOrDefault();
    }

    private static int Count(LiveClientSession client, ContentId<ItemDefinition> item)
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

    private static Task<ClientCommandResult> StepAsync(LiveClientSession client, WorldPosition to, CancellationToken ct)
    {
        WorldPosition from = Self(client).Position.World;
        return client.SendMoveAsync(Heading.FromVector(to.X - from.X, to.Y - from.Y), run: true, ct);
    }

    private static async Task TickAsync(LiveClientSession first, LiveClientSession second, CancellationToken ct)
    {
        await Task.Delay(33, ct);
        first.Pump();
        second.Pump();
    }

    private static async Task EnterWildsAsync(LiveClientSession client, MapId village, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        WorldPosition door = new TilePosition(39, 14).ToWorldCenter();
        while (client.Runtime.Synchronizer.World.CurrentMap == village)
        {
            // Line up with the doorway first, then walk through it.
            WorldPosition from = Self(client).Position.World;
            var lined = Math.Abs(from.Y - door.Y) < 200;
            await StepAsync(client, lined ? door with { X = door.X + 1024 } : door with { X = Math.Min(from.X, 37 * 1024) }, deadline.Token);
            await Task.Delay(33, deadline.Token);
            client.Pump();
        }
    }

    [Fact]
    public async Task A_new_player_signs_up_with_a_one_time_recovery_code_and_logs_in()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession client = server.Client();
        await using LiveClientSession other = server.Client();

        ClientCommandResult created = await client.RegisterAsync("new_hero", "password-1", ct);

        AssertOk(created);
        Assert.False(string.IsNullOrWhiteSpace(created.RecoveryCode));
        Assert.Contains("-", created.RecoveryCode, StringComparison.Ordinal);
        var duplicate = await other.RegisterAsync("NEW_HERO", "password-2", ct);
        Assert.Contains("taken", duplicate.Error, StringComparison.Ordinal);
        Assert.Null(duplicate.RecoveryCode);
        AssertOk(await client.LoginAsync("new_hero", "password-1", ct));
    }

    [Fact]
    public async Task Bad_names_are_refused_with_an_explicit_reason()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession client = server.Client();

        Assert.Contains("too short", (await client.RegisterAsync("ab", "password-1", ct)).Error, StringComparison.Ordinal);
        Assert.Contains("reserved", (await client.RegisterAsync("admin", "password-1", ct)).Error, StringComparison.Ordinal);
        Assert.Contains("look like", (await client.RegisterAsync("adm1n", "password-1", ct)).Error, StringComparison.Ordinal);
        Assert.Contains("letters, digits", (await client.RegisterAsync("bad name", "password-1", ct)).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Closed_server_refuses_new_accounts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct, openRegistration: false);
        await using LiveClientSession client = server.Client();

        var result = await client.RegisterAsync("hero", "password-1", ct);

        Assert.False(result.Succeeded);
        Assert.Contains("does not accept", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_address_is_limited_after_ten_sign_up_attempts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession client = server.Client();

        for (var index = 0; index < 10; index++)
        {
            AssertOk(await client.RegisterAsync($"hero{index}", "password-1", ct));
        }

        var limited = await client.RegisterAsync("hero_extra", "password-1", ct);

        Assert.False(limited.Succeeded);
        Assert.Contains("Too many attempts", limited.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accounts_and_characters_are_refused_with_a_reason_and_can_be_deleted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();

        AssertOk(await first.RegisterAsync("hero", "password-1", ct));
        Assert.Contains("taken", (await second.RegisterAsync("HERO", "password-2", ct)).Error, StringComparison.Ordinal);
        Assert.Contains("password", (await second.RegisterAsync("other", "short", ct)).Error, StringComparison.Ordinal);

        // A wrong password must not leave the client unable to try again.
        Assert.False((await first.LoginAsync("hero", "password-9", ct)).Succeeded);
        AssertOk(await first.LoginAsync("hero", "password-1", ct));

        AssertOk(await second.RegisterAsync("other", "password-2", ct));
        AssertOk(await second.LoginAsync("other", "password-2", ct));

        AssertOk(await first.CreateCharacterAsync("Alice", ct));
        Assert.Contains("taken", (await second.CreateCharacterAsync("alice", ct)).Error, StringComparison.Ordinal);

        var created = Assert.Single((await first.ListCharactersAsync(ct)).Characters);
        AssertOk(await first.DeleteCharacterAsync(created.Id, ct));
        Assert.Empty((await first.ListCharactersAsync(ct)).Characters);
        AssertOk(await second.CreateCharacterAsync("alice", ct));
    }

    private static bool Sees(LiveClientSession viewer, LiveClientSession other) =>
        !other.LocalPlayer.Key.IsEmpty
        && viewer.Runtime.Synchronizer.World.TryGet(other.LocalPlayer.Key, out _);

    private static async Task JoinAsync(LiveClientSession client, string account, string character, CancellationToken ct)
    {
        AssertOk(await client.RegisterAsync(account, "password-1", ct));
        AssertOk(await client.LoginAsync(account, "password-1", ct));
        AssertOk(await client.CreateCharacterAsync(character, ct));
        var created = Assert.Single((await client.ListCharactersAsync(ct)).Characters);
        AssertOk(await client.SelectCharacterAsync(created.Id, ct));
    }

    private static async Task PumpUntilAsync(
        ClientScreens screens,
        Func<bool> done,
        CancellationToken ct)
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

    private static void AssertOk(ClientCommandResult result) =>
        Assert.True(result.Succeeded, result.Error);

    private static async Task WaitUntilAsync(Func<bool> done, Func<int> pump, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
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
        string source = Path.Combine(root.FullName, "samples", "StarterGame");
        ContentCompileResult result = ContentCompiler.Compile(new ContentCompileRequest(
            source,
            Path.Combine(source, "assets"),
            ContentRevision.New(),
            ContentSchemaVersion.Current,
            Strict: true,
            Path.Combine(output, GameContent.BundleName)));
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
    }

    internal sealed class Server : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly DirectoryInfo _folder;
        private readonly TransportAddress _address;

        private Server(ServiceProvider services, DirectoryInfo folder, TransportAddress address)
        {
            _services = services;
            _folder = folder;
            _address = address;
        }

        public static async Task<Server> StartAsync(
            CancellationToken ct,
            bool openRegistration = true)
        {
            DirectoryInfo folder = Directory.CreateTempSubdirectory("crybits-online-");
            var settings = new Dictionary<string, string?>
            {
                ["Server:ConnectionString"] = "Data Source=" + Path.Combine(folder.FullName, "server.db") + ";Pooling=False",
                ["Server:Game"] = folder.FullName,
                ["Server:Network:ListenPort"] = "0",
                ["Server:PasswordHashing:MemorySizeKb"] = "8",
                ["Server:PasswordHashing:Iterations"] = "1",
                ["Server:PasswordHashing:Parallelism"] = "1",
                ["Server:OpenRegistration"] = openRegistration.ToString(),
            };
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            BuildStarterGame(folder.FullName);
            var transport = new RecordingTransportFactory();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IServerTransportFactory>(transport);
            services.AddCryBitsServer(configuration);
            ServiceProvider provider = services.BuildServiceProvider();

            await PersistenceBootstrapper.CreateIfMissingAsync(
                provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServerOptions>>().Value,
                ct);
            await provider.GetRequiredService<ServerRuntime>().StartAsync(ct);
            return new Server(provider, folder, transport.Address);
        }

        /// <summary>The game folder the server runs.</summary>
        public string Game => _folder.FullName;

        /// <summary>Where the server listens, as <c>--server</c> takes it.</summary>
        public string Address => _address.Host + ":" + _address.Port;

        public LiveClientSession Client()
        {
            ClientCompositionOptions defaults = HostTestKit.OnlineOptions();
            ClientCompositionOptions options = defaults with
            {
                Connection = new ClientConnectionOptions { Host = _address.Host, Port = _address.Port },
            };
            var cache = new ContentCache();
            return HostTestKit.Session(
                options,
                new UdpClientConnectionFactory(options.Connection),
                new GameLoader(Path.Combine(_folder.FullName, GameContent.BundleName), cache),
                cache);
        }

        public async ValueTask DisposeAsync()
        {
            await _services.GetRequiredService<ServerRuntime>().StopAsync(CancellationToken.None);
            await _services.DisposeAsync();
            _folder.Delete(recursive: true);
        }
    }

    private sealed class RecordingTransportFactory : IServerTransportFactory
    {
        public TransportAddress Address { get; private set; }

        public async ValueTask<ITransportListener> CreateAsync(CancellationToken cancellationToken)
        {
            ITransportListener listener = await new UdpServerTransportFactory(
                new ServerNetworkOptions { ListenPort = 0 },
                maxSessions: 8).CreateAsync(cancellationToken);
            Address = listener.LocalAddress;
            return listener;
        }
    }

    /// <summary>The client reads the same bundle as the server, as with <c>--game</c>.</summary>
    private sealed class GameLoader(string bundlePath, ContentCache cache) : IContentSnapshotLoader
    {
        public async Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            byte[] bundle = await File.ReadAllBytesAsync(bundlePath, ct);
            ContentHash hash = ContentHash.From(bundle);
            Assert.True(cache.Store(revision, hash, bundle).Success);
            var decoded = ContentBundleSnapshotReader.Read(
                bundle,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                revision);
            Assert.True(decoded.Success, decoded.Error?.Message);
            return ContentSnapshotLoadResult.Ok(decoded.Snapshot!, hash);
        }
    }
}
