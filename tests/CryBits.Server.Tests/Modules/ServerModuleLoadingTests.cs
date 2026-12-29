using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Errors;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Networking.Versioning;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Modules;
using Mining.Server;
using Mining.Shared;

namespace CryBits.Server.Tests.Modules;

/// <summary>Loads modules from a game folder's <c>modules</c> directory the way the server starts.</summary>
public sealed class ServerModuleLoadingTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("crybits-server-modules");

    public void Dispose() => _folder.Delete(recursive: true);

    private string Modules()
    {
        var modules = _folder.CreateSubdirectory(ModuleFolder.Name);
        foreach (var name in new[] { "Mining.Shared.dll", "Mining.Server.dll", "Mining.Client.dll" })
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(modules.FullName, name));
        }

        return modules.FullName;
    }

    private void WriteOre(string json)
    {
        var ores = _folder.CreateSubdirectory("definitions/mygame.ore");
        File.WriteAllText(Path.Combine(ores.FullName, "copper.json"), json);
    }

    [Fact]
    public void A_game_folder_loads_its_shared_and_server_module_parts()
    {
        Modules();
        WriteOre( /*lang=json,strict*/
            """{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b", "name": "ore.copper.name", "experience": 25 }"""
        );
        var content = ReplicationTestKit.NewContent();

        var model = ServerGameState.LoadModules(_folder.FullName, content, out var definitions);

        Assert.True(model.Components.Contains(typeof(MiningSkill)));
        Assert.True(model.Components.Contains(typeof(OreNode)));
        Assert.True(model.Commands.Contains(typeof(Mine)));
        Assert.True(model.Events.Contains(typeof(Mined)));
        Assert.True(model.Server().HasSystem<MiningSystem>());
        Assert.True(model.Server().HasSystem<Gameplay.Server.Movement.MovementSystem>());
        Assert.Equal(25, Assert.Single(definitions.Get<OreDefinition>().Items).Experience);
        Assert.Contains(model.Warnings, warning => warning.Contains("Mining.Client.dll", StringComparison.Ordinal));
    }

    [Fact]
    public void A_game_folder_without_modules_loads_the_engine_alone()
    {
        var model = ServerGameState.LoadModules(_folder.FullName, ReplicationTestKit.NewContent(), out _);

        Assert.False(model.Components.Contains(typeof(MiningSkill)));
        Assert.Equal(NetworkContract.HashFor(RpgShared.Model), NetworkContract.HashFor(model));
        Assert.Empty(model.Warnings);
    }

    [Fact]
    public void Server_and_client_agree_on_the_module_contract_and_refuse_an_engine_only_peer()
    {
        Modules();
        WriteOre( /*lang=json,strict*/
            """{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b", "name": "ore.copper.name", "experience": 25 }"""
        );
        var content = ReplicationTestKit.NewContent();
        var server = ServerGameState.LoadModules(_folder.FullName, content, out _);
        var client = ClientModuleHost.Load(_folder.FullName, new BuiltInWindows());

        Assert.Equal(NetworkContract.HashFor(server), NetworkContract.HashFor(client.Model));
        Assert.NotEqual(NetworkContract.HashFor(RpgShared.Model), NetworkContract.HashFor(server));
        Assert.Contains(client.Warnings, warning => warning.Contains("Mining.Server.dll", StringComparison.Ordinal));

        var handshake = new ServerHandshake(
            new ServerHandshakeOptions(
                ProtocolVersion.Current,
                NetworkContract.HashFor(server),
                Guid.NewGuid(),
                30,
                30,
                content.Revision.Value,
                ContentHash.FromUtf8("manifest"),
                0,
                0,
                0,
                Contract: NetworkContract.SummaryFor(server)
            )
        );

        var refused = handshake.AcceptClientHello(
            new ClientHello(
                ProtocolVersion.Current,
                NetworkContract.HashFor(RpgShared.Model),
                "test",
                content.Revision.Value,
                0
            ),
            0,
            100
        );
        Assert.True(refused.IsRejected);
        Assert.Equal(ProtocolErrorCode.SchemaMismatch, refused.Error!.Value.Code);

        var matching = new ServerHandshake(
            new ServerHandshakeOptions(
                ProtocolVersion.Current,
                NetworkContract.HashFor(server),
                Guid.NewGuid(),
                30,
                30,
                content.Revision.Value,
                ContentHash.FromUtf8("manifest"),
                0,
                0,
                0,
                Contract: NetworkContract.SummaryFor(server)
            )
        );
        var accepted = matching.AcceptClientHello(
            new ClientHello(
                ProtocolVersion.Current,
                NetworkContract.HashFor(client.Model),
                "test",
                content.Revision.Value,
                0
            ),
            0,
            100
        );
        Assert.Equal(HandshakeAction.SendServerHello, accepted.Action);
    }

    [Fact]
    public void A_bad_module_file_is_named_in_the_error()
    {
        var modules = _folder.CreateSubdirectory(ModuleFolder.Name);
        File.WriteAllText(Path.Combine(modules.FullName, "broken.dll"), "not an assembly");

        var error = Assert.Throws<ModuleException>(() =>
            ServerGameState.LoadModules(_folder.FullName, ReplicationTestKit.NewContent(), out _)
        );

        Assert.Contains("broken.dll", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_module_added_twice_is_refused_by_name()
    {
        var modules = _folder.CreateSubdirectory(ModuleFolder.Name);
        var shared = Path.Combine(AppContext.BaseDirectory, "Mining.Shared.dll");
        File.Copy(shared, Path.Combine(modules.FullName, "Mining.Shared.dll"));
        File.Copy(shared, Path.Combine(modules.FullName, "Duplicate.Shared.dll"));

        var error = Assert.Throws<ModuleException>(() =>
            ServerGameState.LoadModules(_folder.FullName, ReplicationTestKit.NewContent(), out _)
        );

        Assert.Contains("Mining", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_module_definition_stops_startup_with_the_file_and_field()
    {
        Modules();
        WriteOre( /*lang=json,strict*/
            """{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b", "name": "ore.copper.name", "experience": 0 }"""
        );

        var error = Assert.Throws<ModuleException>(() =>
            ServerGameState.LoadModules(_folder.FullName, ReplicationTestKit.NewContent(), out _)
        );

        Assert.Contains("copper.json", error.Message, StringComparison.Ordinal);
        Assert.Contains("experience", error.Message, StringComparison.Ordinal);
    }
}
