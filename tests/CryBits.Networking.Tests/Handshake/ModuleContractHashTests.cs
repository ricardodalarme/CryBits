using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Errors;
using CryBits.Networking.Handshake;
using CryBits.Networking.Versioning;

namespace CryBits.Networking.Tests.Handshake;

/// <summary>Covers the game/module contract identity the handshake compares.</summary>
public sealed class ModuleContractHashTests
{
    private readonly record struct Extra(int Value);

    private sealed class TestModule : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<Extra>("test.extra");
    }

    private static GameModel EngineModel() => new GameBuilder().Add<RpgShared>().Build();

    private static GameModel ModuleModel() => new GameBuilder().Add<RpgShared>().Add<TestModule>().Build();

    [Fact]
    public void A_game_with_no_modules_keeps_the_engine_contract_hash()
    {
        var model = EngineModel();

        Assert.Equal(NetworkContract.HashFor(RpgShared.Model), NetworkContract.HashFor(model));
        Assert.Equal(NetworkContract.SummaryFor(RpgShared.Model), NetworkContract.SummaryFor(model));
    }

    [Fact]
    public void A_module_changes_the_hash_and_is_named_in_the_summary()
    {
        var model = ModuleModel();

        Assert.NotEqual(NetworkContract.HashFor(RpgShared.Model), NetworkContract.HashFor(model));
        Assert.Contains(NetworkContract.SummaryFor(model), line =>
            line.StartsWith("component test.extra ", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A_peer_without_the_module_is_refused_by_the_handshake()
    {
        var serverModel = ModuleModel();
        var server = new ServerHandshake(
            HandshakeTestData.ServerOptions() with
            {
                ContractHash = NetworkContract.HashFor(serverModel),
                Contract = NetworkContract.SummaryFor(serverModel),
            }
        );

        var step = server.AcceptClientHello(
            HandshakeTestData.Hello(schemaHash: NetworkContract.HashFor(RpgShared.Model)),
            0,
            100
        );

        Assert.True(step.IsRejected);
        Assert.Equal(ProtocolErrorCode.SchemaMismatch, step.Error!.Value.Code);
        Assert.Contains("Update required", step.Error.Value.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Peers_with_the_same_module_handshake()
    {
        var model = ModuleModel();
        var server = new ServerHandshake(
            HandshakeTestData.ServerOptions() with
            {
                ContractHash = NetworkContract.HashFor(model),
                Contract = NetworkContract.SummaryFor(model),
            }
        );

        var step = server.AcceptClientHello(
            HandshakeTestData.Hello(schemaHash: NetworkContract.HashFor(model)),
            0,
            100
        );

        Assert.Equal(HandshakeAction.SendServerHello, step.Action);
        Assert.Equal(ServerHandshakeState.AwaitingAuthResult, server.State);
    }
}
