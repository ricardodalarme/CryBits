using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>The server part of this feature's wire: who is told the map marks and explored chunks.</summary>
public sealed class MapsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new MapAreaSystem(
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<IGameDay>(services)
            ))
            .AddSystem(services => new MapNoteSystem(ZoneServiceLookup.Optional<VariableStore>(services)))
            .AddSystem(services => new ExploreSystem(ZoneServiceLookup.Optional<VariableStore>(services)))
            .SendEvent(static (in MapMarks f, IEventViewer viewer) => true)
            .SendEvent(static (in MapExplored f, IEventViewer viewer) => true);
    }
}
