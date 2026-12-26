using System.Reflection;
using System.Reflection.Emit;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Client.Input;
using CryBits.Client.Modules;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Networking.Versioning;
using Mining.Client;
using Mining.Shared;

namespace CryBits.Client.Tests.Modules;

public sealed class ClientModuleTests
{
    private sealed class Source(MiningSkill? skill) : IComponentSource
    {
        public bool TryGet<T>(out T component)
            where T : unmanaged
        {
            component = skill is { } value && value is T typed ? typed : default;
            return skill is not null && typeof(T) == typeof(MiningSkill);
        }
    }

    private sealed class Sink : ICommandSink
    {
        public object? Sent { get; private set; }

        public void Send<T>(in T command)
            where T : struct => Sent = command;
    }

    private sealed class EventSink : IClientEventSink
    {
        public List<string> Lines { get; } = [];

        public void Log(string message) => Lines.Add(message);

        public EntityKey KeyOf(EntityHandle entity) => EntityKey.Empty;

        public void Publish(CryBits.Client.Events.ClientEvent raised)
        {
        }

        public string Text(LocalizationKey key) => "Mined {0} (+{1} experience, mining level {2}).";

        public string NameOf<T>(ContentId<T> id)
            where T : Definition<T> => "copper ore";
    }

    private sealed class Chopping : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.BindCommand("mygame.chop", InputControl.E, input => new Mine(input.Target));
    }

    [Fact]
    public void Values_and_bindings_are_found_by_listing_them()
    {
        var client = new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().Build().Client();
        var sink = new Sink();
        var target = new EntityHandle(3, 1);

        var value = Assert.Single(client.Values);
        var binding = Assert.Single(client.Bindings, b => b.Key == InputControl.E);
        binding.Run(new InputContext(target), sink);

        Assert.Equal("mining.level", value.Name);
        Assert.Equal("7", value.Text(new Source(new MiningSkill(7, 0))));
        Assert.Null(value.Text(new Source(null)));
        Assert.Equal(new Mine(target), sink.Sent);
    }

    [Fact]
    public void Two_actions_on_one_key_are_reported()
    {
        var model = new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().AddClient<Chopping>().Build();

        var warning = Assert.Single(model.Warnings);
        Assert.Contains("MiningClient", warning, StringComparison.Ordinal);
        Assert.Contains("Chopping", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void The_mining_binding_only_applies_to_an_ore_node_target()
    {
        var client = new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().Build().Client();
        var binding = Assert.Single(client.Bindings, b => b.Key == InputControl.E);
        var sink = new Sink();
        var target = new EntityHandle(3, 1);

        Assert.False(binding.TryRun(new InputContext(target, EntityKind.Npc, null), sink));
        Assert.Null(sink.Sent);
        Assert.False(
            binding.TryRun(new InputContext(target, EntityKind.Npc, new ContentId<NpcDefinition>(Guid.NewGuid())), sink));
        Assert.Null(sink.Sent);
        Assert.True(
            binding.TryRun(new InputContext(target, EntityKind.Npc, MiningContent.NodeDefinition), sink));
        Assert.Equal(new Mine(target), sink.Sent);
    }

    [Fact]
    public void The_mining_client_handles_its_event()
    {
        var host = new ClientModuleHost(
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().Build());
        var sink = new EventSink();

        Assert.True(host.TryHandleEvent(
            new Mined(2, 25, 25, new ContentId<OreDefinition>(Guid.NewGuid())),
            sink));

        Assert.Contains("Mined copper ore", Assert.Single(sink.Lines), StringComparison.Ordinal);
    }

    [Fact]
    public void A_module_command_sent_before_the_session_is_live_is_counted_as_a_failure()
    {
        var host = new ClientModuleHost(
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().Build());
        LiveClientSession session = HostTestKit.Session(HostTestKit.OnlineOptions(), host);

        ((ICommandSink)session.Commands).Send(new Mine(EntityHandle.None));

        Assert.Equal(1, session.Commands.ModuleCommandFailures);
    }

    [Fact]
    public void The_client_loads_its_module_parts_from_a_temp_folder()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-client-modules");
        try
        {
            var modules = folder.CreateSubdirectory(ModuleFolder.Name);
            foreach (var name in new[] { "Mining.Shared.dll", "Mining.Client.dll", "Mining.Server.dll" })
            {
                File.Copy(
                    Path.Combine(AppContext.BaseDirectory, name),
                    Path.Combine(modules.FullName, name));
            }

            ClientModuleHost host = ClientModuleHost.Load(folder.FullName);

            Assert.True(host.Model.Components.Contains(typeof(MiningSkill)));
            Assert.True(host.Model.Commands.Contains(typeof(Mine)));
            Assert.Single(host.Client.Bindings, binding => binding.Key == InputControl.E);
            Assert.Contains(
                host.Warnings,
                warning => warning.Contains("Mining.Server.dll", StringComparison.Ordinal));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_client_skips_a_server_module_that_uses_only_the_server_gameplay()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-client-gameplay-module");
        try
        {
            var probe = new PersistedAssemblyBuilder(new AssemblyName("Probe.Server"), typeof(object).Assembly);
            TypeBuilder type = probe.DefineDynamicModule("Probe.Server").DefineType("Probe.Uses", TypeAttributes.Public);
            type.DefineField("Effects", typeof(EffectsServer), FieldAttributes.Public);
            type.CreateType();
            probe.Save(Path.Combine(folder.CreateSubdirectory(ModuleFolder.Name).FullName, "Probe.Server.dll"));

            ClientModuleHost host = ClientModuleHost.Load(folder.FullName);

            Assert.Contains(host.Warnings, warning => warning.Contains("Probe.Server.dll", StringComparison.Ordinal));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_client_without_a_modules_folder_loads_the_engine_alone()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-client-no-modules");
        try
        {
            ClientModuleHost host = ClientModuleHost.Load(folder.FullName);

            Assert.Empty(host.Client.Bindings);
            Assert.Equal(NetworkContract.HashFor(RpgShared.Model), NetworkContract.HashFor(host.Model));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private sealed class DuplicateWidgetModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddWidget("mining.progress_bar", _ => new Gum.Wireframe.GraphicalUiElement());
    }

    private sealed class DuplicateVisualModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddEntityVisual<MiningSkill>("mining.pickaxe_badge", static (_, _) => { });
    }

    private sealed class DuplicateSoundModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddSound("mining.strike", MiningClient.StrikeSound);
    }

    private sealed class CrossCollisionEventSoundModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddEventSound<Mined>("mining.strike", _ => MiningClient.StrikeSound);
    }

    private sealed class CrossCollisionSoundModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddSound("mining.mined_sound", MiningClient.StrikeSound);
    }

    private sealed class DuplicateScreenModule : IClientModule
    {
        public void Configure(ClientBuilder client) =>
            client.AddScreen("mining.window", "Screens/MiningWindow.json", "{}");
    }

    [Fact]
    public void Mining_window_shows_live_level_creates_widget_draws_visual_plays_sound_and_sends_command()
    {
        var model = new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().Build();
        var host = new ClientModuleHost(model);
        var sink = new Sink();
        var source = new Source(new MiningSkill(12, 40));
        var target = new EntityHandle(9, 1);
        var input = new InputContext(target, EntityKind.Npc, MiningContent.NodeDefinition);

        // Live value & command without any custom interface code.
        Assert.Equal("12", host.Bridge.ReadValue("mining.level", source));
        Assert.True(host.Bridge.TryInvokeAction("mygame.mine", in input, sink));
        Assert.Equal(new Mine(target), sink.Sent);

        // Custom Gum widget receives live module values.
        var widget = host.Bridge.TryCreateWidget("mining.progress_bar", source, sink, () => input);
        Assert.NotNull(widget);
        Assert.Equal("MiningLevel_12", widget!.Name);

        // Entity visual draws through DrawListBuilder without replica internals.
        var drawList = new CryBits.Rendering.DrawLists.DrawListBuilder();
        var visualCtx = new EntityVisualContext(
            EntityKey.New(),
            EntityKind.Player,
            new CryBits.Core.Math.WorldPosition(100, 200),
            CryBits.Core.Math.Direction.Down,
            drawList);
        Assert.Equal(1, host.Bridge.DrawEntityVisuals(source, in visualCtx));
        Assert.Single(drawList.Build().Commands);

        // Named sound & event sound resolve cleanly.
        Assert.Equal(MiningClient.StrikeSound, host.Bridge.FindSound("mining.strike"));
        var mined = new Mined(10, 40, 12, new ContentId<OreDefinition>(Guid.NewGuid()));
        Assert.Equal(MiningClient.StrikeSound, host.Bridge.SelectEventSound(mined));

        // Default screen copies to a game's ui/ folder and preserves customized copies.
        var uiDir = Directory.CreateTempSubdirectory("crybits-module-screens");
        try
        {
            var written = host.Bridge.CopyDefaultScreens(uiDir.FullName);
            Assert.Equal(["Screens/MiningWindow.json"], written);
            var screenPath = Path.Combine(uiDir.FullName, "Screens/MiningWindow.json");
            Assert.Contains("mining.level", File.ReadAllText(screenPath), StringComparison.Ordinal);
            Assert.Contains("mygame.mine", File.ReadAllText(screenPath), StringComparison.Ordinal);

            // Game maker customizes the screen; re-copying does not overwrite it.
            File.WriteAllText(screenPath, "{ \"custom\": true }");
            Assert.Empty(host.Bridge.CopyDefaultScreens(uiDir.FullName, overwrite: false));
            Assert.Equal("{ \"custom\": true }", File.ReadAllText(screenPath));

            // Trailing directory separator on uiFolder must not be rejected as path traversal.
            var withTrailingSep = uiDir.FullName + Path.DirectorySeparatorChar;
            Assert.Equal(["Screens/MiningWindow.json"], host.Bridge.CopyDefaultScreens(withTrailingSep, overwrite: true));
        }
        finally
        {
            uiDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Duplicate_widget_visual_sound_and_screen_names_fail_naming_both_modules()
    {
        var wEx = Assert.Throws<ModuleException>(() =>
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().AddClient<DuplicateWidgetModule>().Build());
        Assert.Contains("MiningClient", wEx.Message, StringComparison.Ordinal);
        Assert.Contains("DuplicateWidgetModule", wEx.Message, StringComparison.Ordinal);

        var vEx = Assert.Throws<ModuleException>(() =>
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().AddClient<DuplicateVisualModule>().Build());
        Assert.Contains("MiningClient", vEx.Message, StringComparison.Ordinal);
        Assert.Contains("DuplicateVisualModule", vEx.Message, StringComparison.Ordinal);

        var sEx = Assert.Throws<ModuleException>(() =>
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().AddClient<DuplicateSoundModule>().Build());
        Assert.Contains("MiningClient", sEx.Message, StringComparison.Ordinal);
        Assert.Contains("DuplicateSoundModule", sEx.Message, StringComparison.Ordinal);

        var scEx = Assert.Throws<ModuleException>(() =>
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().AddClient<DuplicateScreenModule>().Build());
        Assert.Contains("MiningClient", scEx.Message, StringComparison.Ordinal);
        Assert.Contains("DuplicateScreenModule", scEx.Message, StringComparison.Ordinal);

        // Cross-collision between AddSound and AddEventSound in the shared sound namespace.
        var cross1 = Assert.Throws<ModuleException>(() =>
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().AddClient<CrossCollisionEventSoundModule>().Build());
        Assert.Contains("MiningClient", cross1.Message, StringComparison.Ordinal);
        Assert.Contains("CrossCollisionEventSoundModule", cross1.Message, StringComparison.Ordinal);

        var cross2 = Assert.Throws<ModuleException>(() =>
            new GameBuilder().Add<MiningShared>().AddClient<MiningClient>().AddClient<CrossCollisionSoundModule>().Build());
        Assert.Contains("MiningClient", cross2.Message, StringComparison.Ordinal);
        Assert.Contains("CrossCollisionSoundModule", cross2.Message, StringComparison.Ordinal);
    }
}
