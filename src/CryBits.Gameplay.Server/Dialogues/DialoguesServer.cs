using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Dialogues;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class DialoguesServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent(
                static (in DialogueShownEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in DialogueClosedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            );
    }
}
