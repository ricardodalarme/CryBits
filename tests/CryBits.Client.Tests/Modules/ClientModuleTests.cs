using CryBits.Contracts.Events;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Client.Input;
using CryBits.Client.Modules;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Networking.Versioning;
using CryBits.Rendering.Views;
using Mining.Client;
using Mining.Shared;
using Xunit;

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

        ((ICommandSink)session).Send(new Mine(EntityHandle.None));

        Assert.Equal(1, session.ModuleCommandFailures);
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
    public void A_client_without_a_modules_folder_loads_the_engine_alone()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-client-no-modules");
        try
        {
            ClientModuleHost host = ClientModuleHost.Load(folder.FullName);

            Assert.Empty(host.Client.Bindings);
            Assert.Equal(NetworkContract.Hash, NetworkContract.HashFor(host.Model));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
