using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Conditions;

/// <summary>The server part of conditions: registers the built-in condition handlers.</summary>
public sealed class ConditionsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        BuiltInConditionHandlers.Configure(server);
    }
}
