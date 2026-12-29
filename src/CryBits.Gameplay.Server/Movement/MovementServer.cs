using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Movement;

/// <summary>The server part of movement: registers <see cref="MovementSystem"/>.</summary>
public sealed class MovementServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem(services => new MovementSystem(
            ZoneServiceLookup.Optional<VariableStore>(services),
            ZoneServiceLookup.Require<PartyRegistry>(services),
            ZoneServiceLookup.Optional<EventStage>(services),
            ZoneServiceLookup.Optional<IGameDay>(services)
        ));
    }
}
