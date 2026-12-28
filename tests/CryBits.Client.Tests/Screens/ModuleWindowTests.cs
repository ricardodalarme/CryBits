using CryBits.Client.Interface;
using CryBits.Client.Modules;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Hud;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens;

public sealed class ModuleWindowTests
{
    [Fact]
    public void A_module_window_binds_its_names_and_closes_with_the_others()
    {
        var screens = Screens(Model(new DiceModule()));
        var window = screens.Get<DiceWindow>();

        screens.Bindings.Actions["mygame.roll"]();
        Assert.True(screens.Bindings.Flags["mygame.dice_visible"]());
        screens.CloseAll();

        Assert.False(window.IsOpen);
        Assert.NotNull(screens.Get<HudWindow>());
    }

    [Fact]
    public void Two_windows_cannot_share_a_name()
    {
        var error = Assert.Throws<ModuleException>(() => Model(new DiceModule(), new SecondDiceModule()));

        Assert.Contains("mygame.dice", error.Message, StringComparison.Ordinal);
    }

    private static ClientModel Model(params IClientModule[] modules)
    {
        var game = new GameBuilder().Add<RpgShared>();
        foreach (var module in modules)
        {
            game.AddClient(module);
        }

        return game.AddClient(new BuiltInWindows()).Build().Client();
    }

    private static ScreenList Screens(ClientModel model)
    {
        var world = new ReplicaWorld();
        var runtime = new ClientRuntime(new ReplicaSynchronizer(world, SnapshotFactory.Zone));
        var session = HostTestKit.Session(HostTestKit.OnlineOptions());
        return new ScreenList(
            session,
            runtime,
            world,
            new ClientUiLocalPlayer(),
            () => ContentSnapshot.Empty,
            modules: model
        );
    }

    [Fact]
    public void A_module_window_reads_its_own_state()
    {
        var screens = Screens(Model(new DiceModule()));
        var window = screens.Get<DiceWindow>();

        window.Roll();

        Assert.Equal(1, screens.State<DiceState>().Rolls);
    }

    private sealed class DiceModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddWindow("mygame.dice", context => new DiceWindow(context)).AddState(static () => new DiceState());
    }

    private sealed class DiceState
    {
        public int Rolls { get; set; }
    }

    private sealed class SecondDiceModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddWindow("mygame.dice", context => new DiceWindow(context));
    }

    private sealed class DiceWindow(ScreenContext context) : ClientWindow(context)
    {
        public override WindowKind Kind => WindowKind.Panel;

        public void Roll() => Context.State<DiceState>().Rolls++;

        public override void Bind(InterfaceBindings bindings)
        {
            bindings.Actions["mygame.roll"] = () => IsOpen = true;
            bindings.Flags["mygame.dice_visible"] = () => IsOpen;
        }
    }
}
