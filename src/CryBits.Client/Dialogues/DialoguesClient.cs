using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Events;

namespace CryBits.Client.Dialogues;

/// <summary>Turns this feature's events into what the screens read.</summary>
public sealed class DialoguesClient : IClientModule
{
    /// <inheritdoc />
    public void Configure(ClientBuilder client) =>
        client
            .AddState<DialogueState>(context => new DialogueState(context))
            .HandleEvent<DialogueShownEvent>(
                static (shown, events) =>
                    events.Publish(
                        DialogueShownRaised.Create(
                            (ulong)shown.Tick.Value,
                            events.KeyOf(shown.Entity),
                            shown.Speaker,
                            shown.Dialogue,
                            shown.Node,
                            shown.Choices
                        )
                    )
            )
            .HandleEvent<DialogueClosedEvent>(
                static (closed, events) =>
                    events.Publish(DialogueClosedRaised.Create((ulong)closed.Tick.Value, events.KeyOf(closed.Entity)))
            )
            .HandleEvent<EventShown>(
                static (cue, events) =>
                    events.Publish(
                        EventCueRaised.Create(
                            (ulong)cue.Tick.Value,
                            events.KeyOf(cue.Entity),
                            cue.Event.Value,
                            cue.Page,
                            cue.Step,
                            cue.Values
                        )
                    )
            )
            .HandleClientEvent<DialogueShownRaised>((shown, context) => context.State<DialogueState>().Read(shown))
            .HandleClientEvent<EventCueRaised>((cue, context) => context.State<DialogueState>().Read(cue))
            .HandleClientEvent<DialogueClosedRaised>((closed, context) => context.State<DialogueState>().Read(closed))
            .HandleClientEvent<ReplicaResetRaised>((_, context) => context.State<DialogueState>().ResetFromReplica());
}
