using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Cutscenes;

/// <summary>The server part of cutscenes: registers <see cref="CutsceneSystem"/>.</summary>
public sealed class CutscenesServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem(services => new CutsceneSystem(ZoneServiceLookup.Optional<VariableStore>(services)));
    }
}
