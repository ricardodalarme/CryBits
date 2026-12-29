using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Vitals;

/// <summary>The server part of vitals: regeneration and custom vital systems.</summary>
public sealed class VitalsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem<VitalsRegenSystem>().AddSystem<CustomVitalsSystem>();
    }
}
