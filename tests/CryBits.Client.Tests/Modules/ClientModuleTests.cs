using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Client.Input;
using CryBits.Client.Modules;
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
    public void The_client_loads_its_module_parts_from_a_temp_folder()
    {
        var folder = Directory.CreateTempSubdirectory("crybits-client-modules");
        try
        {
            var modules = folder.CreateSubdirectory(ModuleFolder.Name);
            foreach (var name in new[] { "Mining.Shared.dll", "Mining.Client.dll" })
            {
                File.Copy(
                    Path.Combine(AppContext.BaseDirectory, name),
                    Path.Combine(modules.FullName, name));
            }

            ClientModuleHost host = ClientModuleHost.Load(folder.FullName);

            Assert.True(host.Model.Components.Contains(typeof(MiningSkill)));
            Assert.True(host.Model.Commands.Contains(typeof(Mine)));
            Assert.Single(host.Client.Bindings, binding => binding.Key == InputControl.E);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
