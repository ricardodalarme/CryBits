using CryBits.Gameplay.Shared.Professions;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Professions;

/// <summary>The server part of this feature's wire: who is told what happened.</summary>
public sealed class ProfessionServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.SendEvent(
            static (in ProfessionLevelEvent f, IEventViewer viewer) =>
                f.Entity == viewer.Player && viewer.Sees(f.Entity)
        );
    }
}
