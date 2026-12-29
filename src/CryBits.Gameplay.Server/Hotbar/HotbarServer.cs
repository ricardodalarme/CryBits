using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Hotbar;

/// <summary>The server part of the hotbar: registers <see cref="HotbarSystem"/>.</summary>
public sealed class HotbarServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.AddSystem<HotbarSystem>();
    }
}
