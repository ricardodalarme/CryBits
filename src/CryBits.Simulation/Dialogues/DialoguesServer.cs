using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Dialogues;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class DialoguesServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<ChooseDialogue, DialogueChooseCommand>(static c =>
                new DialogueChooseCommand(c.Actor, c.Sequence, c.Command.Node, c.Command.Choice))
            .SendEvent<DialogueShownEvent>(static (in DialogueShownEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity))
            .SendEvent<DialogueClosedEvent>(static (in DialogueClosedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity));
    }
}
