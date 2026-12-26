using System.Runtime.InteropServices;
using CryBits.Contracts.Events;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Events;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class EventsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<Interact, InteractCommand>(static c =>
                new InteractCommand(c.Actor, c.Sequence, c.Command.Target))
            .ReceiveCommand<UseEvent, EventInteractCommand>(static c =>
                new EventInteractCommand(c.Actor, c.Sequence, c.Command.Placement))
            .ReceiveCommand<AnswerEvent, EventAnswerCommand>(static c =>
                new EventAnswerCommand(c.Actor, c.Sequence, c.Command.Step, c.Command.Choice))
            .SendEvent<EventCueEvent, EventShown>(ShowCue);
    }

    // A cue concerns only the player the event runs for.
    private static bool ShowCue(in EventCueEvent fact, IEventViewer viewer, out EventShown shown)
    {
        if (fact.Entity != viewer.Player || !viewer.Sees(fact.Entity))
        {
            shown = default;
            return false;
        }

        var values = new string[fact.Values.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = fact.Values[index].ToString();
        }

        shown = new EventShown(
            fact.Entity, fact.Event, fact.Page, fact.Step, fact.Tick, ImmutableCollectionsMarshal.AsImmutableArray(values));
        return true;
    }
}
