using CryBits.Client.Chat;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Hud;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Hud;

public sealed class ScreenBindingTests
{
    private static readonly EntityKey PlayerKey = new(Guid.Parse("44444444-4444-4444-8444-444444444444"));

    [Fact]
    public void Hud_bindings_show_the_map_name_and_gold()
    {
        var content = ClientContentFixture.Snapshot();
        var world = new ReplicaWorld { CurrentMap = ClientContentFixture.Map };
        var player = new ClientUiLocalPlayer { Key = PlayerKey };
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: PlayerKey);
        var runtime = new ClientRuntime(sync);
        var session = HostTestKit.Session(HostTestKit.OnlineOptions());
        var screens = new ScreenList(session, runtime, world, player, () => content);

        Assert.Equal("Village", screens.Get<HudWindow>().MapName());
        Assert.Equal("Village", screens.Bindings.Values["map.name"]());
        Assert.Equal("0 gold", screens.Bindings.Values["player.gold"]());

        var components = SnapshotFactory.Set(
            (
                1,
                SnapshotFactory.Position(
                    2,
                    2,
                    (2 * WorldUnits.PerTile) + 512,
                    (2 * WorldUnits.PerTile) + 512,
                    Direction.Down
                )
            ),
            (2, SnapshotFactory.Movement()),
            (
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                SnapshotFactory.Vitals(100, 50, 100, 50)
            ),
            (3, SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
            (99, [0x01, 0x02]),
            (5, SnapshotFactory.Inventory([(ClientContentFixture.Gold.Value, 42)]))
        );
        var result = sync.Apply(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.Spawn(7, PlayerKey, EntityKind.Player, components)],
                    map: ClientContentFixture.Map
                )
            )
        );

        Assert.True(result.Applied);
        Assert.Equal("42 gold", screens.Bindings.Values["player.gold"]());
    }

    [Fact]
    public void Chat_lines_are_coloured_tabbed_and_filtered()
    {
        var content = ClientContentFixture.Snapshot();
        var world = new ReplicaWorld { CurrentMap = ClientContentFixture.Map };
        var player = new ClientUiLocalPlayer { Key = PlayerKey };
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: PlayerKey);
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(sync),
            world,
            player,
            () => content
        );
        var log = screens.Context.Log;
        log.Tab = ChatTab.Game;

        log.Add(ChatTab.Talk, "Bruna: hello", new LookTint(1, 2, 3, 255), []);

        Assert.True(log.IsUnread(ChatTab.Talk));
        Assert.Empty(log.Text());
        log.Tab = ChatTab.Talk;
        Assert.False(log.IsUnread(ChatTab.Talk));
        Assert.Equal("[Red=1][Green=2][Blue=3]Bruna: hello[/Blue][/Green][/Red]", log.Text());
    }

    [Fact]
    public void Long_chat_log_shows_only_the_newest_lines_that_fit()
    {
        var content = ClientContentFixture.Snapshot();
        var world = new ReplicaWorld { CurrentMap = ClientContentFixture.Map };
        var player = new ClientUiLocalPlayer { Key = PlayerKey };
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: PlayerKey);
        var runtime = new ClientRuntime(sync);
        var session = HostTestKit.Session(HostTestKit.OnlineOptions());
        var screens = new ScreenList(session, runtime, world, player, () => content);

        for (var index = 1; index <= 10; index++)
        {
            screens.Context.Log.Add("line " + index);
        }

        var shown = screens.Bindings.Values["chat.log"]();

        Assert.Equal("line 3\nline 4\nline 5\nline 6\nline 7\nline 8\nline 9\nline 10", shown);
    }

    [Fact]
    public void Hud_bindings_are_empty_before_the_map_is_known()
    {
        var world = new ReplicaWorld();
        var player = new ClientUiLocalPlayer();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var runtime = new ClientRuntime(sync);
        var session = HostTestKit.Session(HostTestKit.OnlineOptions());
        var screens = new ScreenList(session, runtime, world, player, () => ContentSnapshot.Empty);

        Assert.Equal(string.Empty, screens.Bindings.Values["map.name"]());
        Assert.Equal("0 gold", screens.Bindings.Values["player.gold"]());
        Assert.True(screens.Bindings.Knows("ValueName", "map.name"));
        Assert.True(screens.Bindings.Knows("ValueName", "player.gold"));
    }
}
