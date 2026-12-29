using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Simulation.Modules;
using CryBits.Simulation.State;

namespace CryBits.Gameplay.Server.Saving;

/// <summary>The server part of character saving: registers <see cref="CharacterSaveSystem"/>.</summary>
public sealed class SavingServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem(services => new CharacterSaveSystem(
            ZoneServiceLookup.Require<ICharacterSaveSink>(services),
            ZoneServiceLookup.OptionalValue<CharacterSaveOptions>(services),
            variables: ZoneServiceLookup.Optional<VariableStore>(services),
            characterStates: ZoneServiceLookup.Optional<IReadOnlyList<ICharacterSaveState>>(services)
        ));
    }
}
