using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Quests;

/// <summary>The server part of quests: registers <see cref="QuestSystem"/>.</summary>
public sealed class QuestsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem(services => new QuestSystem(
            ZoneServiceLookup.Require<PartyRegistry>(services),
            ZoneServiceLookup.Optional<VariableStore>(services),
            ZoneServiceLookup.Optional<IGameDay>(services),
            ZoneServiceLookup.Optional<QuestHistoryStore>(services)
        ));
    }
}
