using CryBits.Client.Chat;
using CryBits.Client.Interface;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests;

/// <summary>The bound-widget cache: unchanged widgets are neither recomputed every frame nor rewritten.</summary>
public sealed class InterfaceRefreshTests
{
    [Fact]
    public void Updating_100_unchanged_widgets_allocates_nothing()
    {
        var refresh = new InterfaceRefresh();
        var writes = new int[100];
        for (var index = 0; index < writes.Length; index++)
        {
            var slot = index;
            refresh.AddText(() => "unchanged text", value => writes[slot]++);
        }

        long version = 0;
        refresh.Run(version);
        Assert.All(writes, static count => Assert.Equal(1, count));

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 100; frame++)
        {
            refresh.Run(version);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.All(writes, static count => Assert.Equal(1, count));
    }

    [Fact]
    public void A_new_version_still_writes_only_widgets_whose_value_changed()
    {
        var refresh = new InterfaceRefresh();
        string[] values = [.. Enumerable.Repeat("same", 100)];
        var writes = new int[100];
        for (var index = 0; index < writes.Length; index++)
        {
            var slot = index;
            refresh.AddText(() => values[slot], value => writes[slot]++);
        }

        long version = 1;
        refresh.Run(version);
        version++;
        refresh.Run(version);
        Assert.All(writes, static count => Assert.Equal(1, count));

        values[42] = "changed";
        version++;
        refresh.Run(version);

        Assert.Equal(2, writes[42]);
        Assert.All(writes.Where((_, index) => index != 42), static count => Assert.Equal(1, count));
    }

    [Fact]
    public void Percents_and_visibility_only_write_changes()
    {
        var refresh = new InterfaceRefresh();
        double percent = 50;
        var visible = true;
        var percentWrites = 0;
        var visibleWrites = 0;
        refresh.AddPercent(() => percent, _ => percentWrites++);
        refresh.AddVisible(() => visible, _ => visibleWrites++);

        refresh.Run(1);
        refresh.Run(1);
        Assert.Equal(1, percentWrites);
        Assert.Equal(1, visibleWrites);

        refresh.Run(2);
        Assert.Equal(1, percentWrites);
        Assert.Equal(1, visibleWrites);

        percent = 75;
        visible = false;
        refresh.Run(3);
        Assert.Equal(2, percentWrites);
        Assert.Equal(2, visibleWrites);
    }

    [Fact]
    public void The_exported_name_list_matches_the_client_bindings()
    {
        var world = new ReplicaWorld();
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer(),
            () => ContentSnapshot.Empty
        );

        var vocabulary = RpgShared.Model.Effects;
        Assert.Equal(
            vocabulary.WindowNames("values").Concat(vocabulary.WindowNames("percents")).Order(StringComparer.Ordinal),
            screens.Bindings.Values.Keys.Concat(screens.Bindings.Percents.Keys).Order(StringComparer.Ordinal)
        );
        Assert.Equal(vocabulary.WindowNames("percents"), screens.Bindings.Percents.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(vocabulary.WindowNames("visible"), screens.Bindings.Flags.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(vocabulary.WindowNames("actions"), screens.Bindings.Actions.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(vocabulary.WindowNames("lists"), screens.Bindings.Lists.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("player.gold", vocabulary.WindowBindingsJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void Unchanged_hud_updates_and_active_notice_allocate_nothing()
    {
        var world = new ReplicaWorld();
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer { Name = "Hero" },
            () => ContentSnapshot.Empty
        );

        var refresh = new InterfaceRefresh();
        foreach (var reader in screens.Bindings.Values.Values)
        {
            refresh.AddText(reader, static _ => { });
        }

        foreach (var reader in screens.Bindings.Percents.Values)
        {
            refresh.AddPercent(reader, static _ => { });
        }

        foreach (var reader in screens.Bindings.Flags.Values)
        {
            refresh.AddVisible(reader, static _ => { });
        }

        screens.Context.State<ChatLog>().Announce("Level 2!", seconds: 10);
        screens.Update();
        refresh.Run(screens.Bindings.Version);

        var versionBefore = screens.Bindings.Version;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 100; frame++)
        {
            screens.Update();
            refresh.Run(screens.Bindings.Version);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(versionBefore, screens.Bindings.Version);
        Assert.Equal(0, allocated);
    }
}
